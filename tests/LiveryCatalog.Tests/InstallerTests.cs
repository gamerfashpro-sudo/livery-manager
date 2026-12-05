using System.IO.Compression;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Installer;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class InstallerTests
{
    // Песочница: <tmp>/Packages/Community — как в настоящей установке (временная папка ставится рядом с Community)
    private sealed class Box : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-test-" + Guid.NewGuid().ToString("N"));
        public string Community => Path.Combine(Root, "Packages", "Community");
        public Box() { Directory.CreateDirectory(Community); }
        public string Zip(params (string name, string content)[] files)
        {
            var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".zip");
            using var fs = File.Create(path);
            using var z = new ZipArchive(fs, ZipArchiveMode.Create);
            foreach (var (name, content) in files)
            {
                var e = z.CreateEntry(name);
                using var w = new StreamWriter(e.Open());
                w.Write(content);
            }
            return path;
        }
        public string Raw(byte[] bytes) { var p = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".bin"); File.WriteAllBytes(p, bytes); return p; }
        public InstallRequest Req(string archive, string hint = "my-addon", IProgress<double>? pr = null) => new(archive, Community, hint, pr);
        public string[] CommunityEntries() => Directory.GetDirectories(Community).Select(Path.GetFileName).OrderBy(x => x).ToArray()!;
        public bool StagingLeft() => Directory.Exists(Path.Combine(Root, "Packages", PackageInstaller.StagingDirName));
        public string Read(string rel) => File.ReadAllText(Path.Combine(Community, rel.Replace('/', Path.DirectorySeparatorChar)));
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private static string ErrCode(Action act)
    {
        try { act(); }
        catch (UserException e) { return e.Code; }
        throw new Exception("ожидалась UserException");
    }

    private sealed class SyncProgress(Action<double> on) : IProgress<double> { public void Report(double v) => on(v); }

    public static void Register()
    {
        Test("установка: одна папка с manifest и layout", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("ural-a320/manifest.json", "{}"), ("ural-a320/layout.json", "{}"), ("ural-a320/SimObjects/a.cfg", "cfg"), ("readme.txt", "вне пакета"));
            var r = new PackageInstaller().Install(b.Req(zip));
            Seq(new[] { "ural-a320" }, r.Folders); Eq(false, r.Replaced); Eq(0, r.Warnings.Count);
            Eq("cfg", b.Read("ural-a320/SimObjects/a.cfg"));
            True(!File.Exists(Path.Combine(b.Community, "readme.txt")), "файлы вне пакета не копируются");
            True(!b.StagingLeft(), "временная папка убрана");
        });

        Test("установка: несколько пакетов в общей папке-обёртке", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("Pack v2/A/manifest.json", "{}"), ("Pack v2/A/layout.json", "{}"), ("Pack v2/B/manifest.json", "{}"), ("Pack v2/B/layout.json", "{}"), ("Pack v2/B/x.txt", "x"));
            var r = new PackageInstaller().Install(b.Req(zip));
            Seq(new[] { "A", "B" }, r.Folders); Seq(new[] { "A", "B" }, b.CommunityEntries());
            Eq("x", b.Read("B/x.txt"));
        });

        Test("установка: манифест в корне архива — имя папки из подсказки", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("manifest.json", "{}"), ("layout.json", "{}"), ("a/b.txt", "1"));
            var r = new PackageInstaller().Install(b.Req(zip, "cool: addon?"));
            Seq(new[] { "cool_ addon_" }, r.Folders); Eq("1", b.Read("cool_ addon_/a/b.txt"));
        });

        Test("установка: вложенный manifest внутри пакета не считается отдельным пакетом", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), ("pkg/sub/manifest.json", "{}"));
            Seq(new[] { "pkg" }, new PackageInstaller().Install(b.Req(zip)).Folders);
            True(File.Exists(Path.Combine(b.Community, "pkg", "sub", "manifest.json")), "вложенный файл на месте");
        });

        Test("обновление: старая версия заменяется целиком, лишние старые файлы уходят", () =>
        {
            using var b = new Box();
            var old = Path.Combine(b.Community, "pkg"); Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old, "old-only.txt"), "old"); File.WriteAllText(Path.Combine(old, "shared.txt"), "v1");
            var zip = b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), ("pkg/shared.txt", "v2"));
            var r = new PackageInstaller().Install(b.Req(zip));
            Eq(true, r.Replaced); Eq("v2", b.Read("pkg/shared.txt"));
            True(!File.Exists(Path.Combine(old, "old-only.txt")), "старый файл удалён");
            True(!b.StagingLeft(), "резерв убран");
        });

        Test("сбой посреди установки: уже заменённые пакеты возвращаются как были", () =>
        {
            using var b = new Box();
            // Пакет A уже стоит; на месте B лежит ФАЙЛ с таким именем — перенос B упадёт
            var a = Path.Combine(b.Community, "A"); Directory.CreateDirectory(a); File.WriteAllText(Path.Combine(a, "keep.txt"), "старое");
            File.WriteAllText(Path.Combine(b.Community, "B"), "я файл");
            var zip = b.Zip(("A/manifest.json", "{}"), ("A/layout.json", "{}"), ("A/new.txt", "новое"), ("B/manifest.json", "{}"), ("B/layout.json", "{}"));
            Eq("install.busy", ErrCode(() => new PackageInstaller().Install(b.Req(zip))));
            Eq("старое", b.Read("A/keep.txt")); True(!File.Exists(Path.Combine(a, "new.txt")), "новое не осталось");
            Eq("я файл", File.ReadAllText(Path.Combine(b.Community, "B")));
            True(!b.StagingLeft(), "временная папка убрана");
        });

        Test("безопасность: выход за пределы папки (zip-slip) отклоняется до записи на диск", () =>
        {
            foreach (var evil in new[] { "../evil.txt", "pkg/../../evil.txt", "/abs.txt", "C:\\evil.txt", "pkg\\..\\..\\evil.txt", "pkg/file.txt:stream", "pkg/CON.txt", "pkg/nul", "pkg/COM1.log" })
            {
                using var b = new Box();
                var zip = b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), (evil, "x"));
                Eq("archive.unsafe", ErrCode(() => new PackageInstaller().Install(b.Req(zip))), evil);
                True(b.CommunityEntries().Length == 0, "Community пуст после отказа: " + evil);
                True(!File.Exists(Path.Combine(b.Root, "evil.txt")) && !File.Exists(Path.Combine(b.Root, "Packages", "evil.txt")), "за пределы ничего не записано: " + evil);
            }
        });

        Test("безопасность: IsSafe на обычных путях", () =>
        {
            foreach (var ok in new[] { "pkg/a.txt", "pkg/sub dir/файл.png", "pkg/.hidden", "pkg/a..b/c", "pkg/console.txt.bak" }) True(PackageInstaller.IsSafe(ok), ok);
            foreach (var bad in new[] { "", "..", "a/../b", "/x", "a:b", "pkg/aux.png", "a\0b" }) True(!PackageInstaller.IsSafe(bad), bad);
        });

        Test("не пакет: нет manifest.json", () =>
        {
            using var b = new Box();
            Eq("pkg.none", ErrCode(() => new PackageInstaller().Install(b.Req(b.Zip(("liveries/a.dds", "x"), ("readme.txt", "y"))))));
            True(b.CommunityEntries().Length == 0, "ничего не поставлено");
        });

        Test("не пакет: файлы .ptp (импорт через OC3) — отдельное объяснение", () =>
        {
            using var b = new Box();
            var code = ErrCode(() => new PackageInstaller().Install(b.Req(b.Zip(("Emirates/A6-ENV.ptp", "x"), ("Instructions.pdf", "y")))));
            Eq("pkg.ptp", code); True(b.CommunityEntries().Length == 0, "в Community ничего");
        });

        Test("формат: RAR, 7z, неизвестное содержимое, повреждённый ZIP", () =>
        {
            using var b = new Box();
            Eq("archive.rar", ErrCode(() => new PackageInstaller().Install(b.Req(b.Raw(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0, 0 })))));
            Eq("archive.7z", ErrCode(() => new PackageInstaller().Install(b.Req(b.Raw(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 0 })))));
            Eq("archive.unknown", ErrCode(() => new PackageInstaller().Install(b.Req(b.Raw("<html>Cloudflare</html>"u8.ToArray())))));
            var good = File.ReadAllBytes(b.Zip(("pkg/manifest.json", "{}"), ("pkg/big.bin", new string('x', 50_000))));
            Eq("archive.corrupt", ErrCode(() => new PackageInstaller().Install(b.Req(b.Raw(good[..(good.Length / 2)])))));
            Eq("archive.unknown", ErrCode(() => new PackageInstaller().Install(b.Req(b.Raw(Array.Empty<byte>())))));
        });

        Test("формат: расширение не важно, важна сигнатура", () =>
        {
            using var b = new Box();
            var renamed = Path.Combine(b.Root, "download.rar");
            File.Copy(b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}")), renamed);
            Seq(new[] { "pkg" }, new PackageInstaller().Install(b.Req(renamed)).Folders);
        });

        Test("место на диске: отказ до распаковки", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), ("pkg/big.txt", new string('a', 10_000)));
            Eq("disk.noSpace", ErrCode(() => new PackageInstaller(freeSpace: _ => 1_000).Install(b.Req(zip))));
            True(b.CommunityEntries().Length == 0 && !b.StagingLeft(), "ничего не создано");
            Seq(new[] { "pkg" }, new PackageInstaller(freeSpace: _ => null).Install(b.Req(zip)).Folders); // место неизвестно — не блокируем
        });

        Test("лимиты: слишком много файлов и слишком большой размер", () =>
        {
            using var b = new Box();
            var many = b.Zip(Enumerable.Range(0, 20).Select(i => ($"pkg/f{i}.txt", "x")).Append(("pkg/manifest.json", "{}")).ToArray());
            Eq("archive.tooMany", ErrCode(() => new PackageInstaller(new InstallLimits(MaxEntries: 10)).Install(b.Req(many))));
            var big = b.Zip(("pkg/manifest.json", "{}"), ("pkg/data.bin", new string('z', 5_000)));
            Eq("archive.tooBig", ErrCode(() => new PackageInstaller(new InstallLimits(MaxBytes: 1_000)).Install(b.Req(big))));
        });

        Test("отмена: Community не тронут, временная папка убрана", () =>
        {
            using var b = new Box();
            var existing = Path.Combine(b.Community, "pkg"); Directory.CreateDirectory(existing); File.WriteAllText(Path.Combine(existing, "keep.txt"), "старое");
            var zip = b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), ("pkg/a.bin", new string('a', 200_000)), ("pkg/b.bin", new string('b', 200_000)));
            using var cts = new CancellationTokenSource();
            var req = b.Req(zip, pr: new SyncProgress(_ => cts.Cancel()));
            Throws<OperationCanceledException>(() => new PackageInstaller().Install(req, cts.Token));
            Eq("старое", b.Read("pkg/keep.txt")); True(!File.Exists(Path.Combine(existing, "a.bin")), "новое не попало");
            True(!b.StagingLeft(), "временная папка убрана");
        });

        Test("прогресс: растёт и заканчивается единицей", () =>
        {
            using var b = new Box();
            var seen = new List<double>();
            var zip = b.Zip(("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), ("pkg/a.bin", new string('a', 400_000)), ("pkg/b.bin", new string('b', 400_000)));
            new PackageInstaller().Install(b.Req(zip, pr: new SyncProgress(seen.Add)));
            True(seen.Count >= 2, "несколько отчётов"); Eq(1.0, seen[^1]);
            True(seen.Zip(seen.Skip(1), (x, y) => y >= x).All(x => x), "не убывает");
        });

        Test("предупреждение: нет layout.json", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("pkg/manifest.json", "{}"), ("pkg/a.txt", "1"))));
            Eq(1, r.Warnings.Count); True(r.Warnings[0].Contains("pkg"), r.Warnings[0]);
        });

        Test("мусор macOS игнорируется", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("__MACOSX/pkg/._manifest.json", "j"), ("pkg/manifest.json", "{}"), ("pkg/layout.json", "{}"), ("pkg/.DS_Store", "j"))));
            Seq(new[] { "pkg" }, r.Folders); True(!File.Exists(Path.Combine(b.Community, "pkg", ".DS_Store")), "DS_Store не скопирован");
        });

        Test("имена папок: недопустимые символы и имена устройств", () =>
        {
            Eq("a_b_c", PackageLayout.SanitizeFolderName("a/b\\c", "x"));
            Eq("x", PackageLayout.SanitizeFolderName("..", "x")); Eq("x", PackageLayout.SanitizeFolderName("  ", "x")); Eq("x", PackageLayout.SanitizeFolderName("...", "x"));
            Eq("_CON", PackageLayout.SanitizeFolderName("CON", "x")); Eq("_com3.txt", PackageLayout.SanitizeFolderName("com3.txt", "x"));
            Eq(120, PackageLayout.SanitizeFolderName(new string('a', 300), "x").Length);
        });

        Test("остатки прерванной установки убираются при запуске", () =>
        {
            using var b = new Box();
            var stale = Path.Combine(b.Root, "Packages", PackageInstaller.StagingDirName, "deadbeef", "pkg"); Directory.CreateDirectory(stale); File.WriteAllText(Path.Combine(stale, "x"), "1");
            PackageInstaller.CleanupStale(b.Community);
            True(!b.StagingLeft(), "убрано");
            PackageInstaller.CleanupStale(Path.Combine(b.Root, "нет такой", "Community")); // не падает
        });

        Test("язык сообщений переключается", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("a.txt", "x"));
            Messages.Lang = "en";
            try { new PackageInstaller().Install(b.Req(zip)); } catch (UserException e) { True(e.Message.Contains("manifest.json") && e.Message.Contains("isn't"), e.Message); }
            Messages.Lang = "ru";
            try { new PackageInstaller().Install(b.Req(zip)); } catch (UserException e) { True(e.Message.Contains("не ставится"), e.Message); }
        });
    }
}
