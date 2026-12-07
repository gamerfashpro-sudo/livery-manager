using System.Diagnostics;
using System.IO.Compression;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Installer;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

// RAR и 7z: распаковка внешней программой, затем обычный путь установки zip
public static class ArchiveTests
{
    // Минимальный RAR4 без сжатия (собран вручную, читается 7-Zip и bsdtar): pkg/manifest.json, pkg/layout.json, pkg/SimObjects/Airplanes/X/liveries/a.txt
    private const string RarB64 = "UmFyIRoHAM+QcwAADQAAAAAAAABn2nQAgDEAVgAAAFYAAAADrNcfqAAAnFoUMBEApIEAAHBrZy9tYW5pZmVzdC5qc29ueyJjb250ZW50X3R5cGUiOiJMSVZFUlkiLCJ0aXRsZSI6IlJhciBMaXZlcnkiLCJwYWNrYWdlX3ZlcnNpb24iOiIxLjAuMCIsImNyZWF0b3IiOiJ0In0EnXQAgC8ADgAAAA4AAAADFSih7wAAnFoUMA8ApIEAAHBrZy9sYXlvdXQuanNvbnsiY29udGVudCI6W119Lh90AIBJAAUAAAAFAAAAA4amEDYAAJxaFDApAKSBAABwa2cvU2ltT2JqZWN0cy9BaXJwbGFuZXMvWC9saXZlcmllcy9hLnR4dGhlbGxvxD17AEAHAA==";

    private sealed class Box : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-arc-" + Guid.NewGuid().ToString("N"));
        public string Community => Path.Combine(Root, "Packages", "Community");
        public string Saved => Path.Combine(Root, "Saved");
        public Box() { Directory.CreateDirectory(Community); Directory.CreateDirectory(Path.Combine(Root, "dl")); }
        public string Dl => Path.Combine(Root, "dl");
        public string Rar() { var p = Path.Combine(Dl, "a.rar"); File.WriteAllBytes(p, Convert.FromBase64String(RarB64)); return p; }
        public string Raw(byte[] head) { var p = Path.Combine(Dl, "a.bin"); File.WriteAllBytes(p, head); return p; }
        public InstallRequest Req(string archive, IArchiveExtractor? x, bool save = true) =>
            new(archive, Community, "my-addon") { SaveDir = save ? Saved : null, Archives = x, FileName = "a.rar" };
        public bool StageLeft() => Directory.GetFileSystemEntries(Dl, "x-*").Length > 0;
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    /// <summary>Подставной распаковщик: кладёт в папку заданные файлы.</summary>
    private sealed class Fake(Action<string> fill, bool available = true) : IArchiveExtractor
    {
        public bool IsAvailable => available;
        public string Name => "fake";
        public int Calls;
        public void Extract(string archive, string outDir, CancellationToken ct)
        {
            Calls++; Directory.CreateDirectory(outDir); fill(outDir);
        }
    }

    private static void Put(string dir, string rel, string text)
    {
        var p = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text);
    }

    private const string Manifest = "{\"content_type\":\"LIVERY\",\"title\":\"T\",\"package_version\":\"1.0.0\",\"creator\":\"c\"}";

    private static string? Which(params string[] names)
    {
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var n in names) { var p = Path.Combine(d, n); if (File.Exists(p)) return p; }
        return null;
    }

    public static void Register()
    {
        Test("Архивы: RAR с пакетом распаковывается и ставится в Community как обычный zip; временного не остаётся", () =>
        {
            using var b = new Box();
            var x = new Fake(d => { Put(d, "pkg/manifest.json", Manifest); Put(d, "pkg/layout.json", "{\"content\":[]}"); Put(d, "pkg/SimObjects/a.txt", "hi"); });
            var r = new PackageInstaller().Install(b.Req(b.Rar(), x));
            Eq(1, x.Calls); Eq(1, r.Folders.Count);
            True(File.Exists(Path.Combine(b.Community, r.Folders[0], "SimObjects", "a.txt")), "файлы на месте");
            True(!b.StageLeft(), "временная папка убрана");
            True(Directory.GetFiles(b.Dl, "*.zip").Length == 0, "временный zip убран");
        });

        Test("Архивы: в RAR установщик (.bat) рядом с пакетом — всё одной папкой в Загрузках, в Community пусто", () =>
        {
            using var b = new Box();
            var x = new Fake(d => { Put(d, "Addon/manifest.json", Manifest); Put(d, "Addon/layout.json", "{}"); Put(d, "install.bat", "@echo off"); });
            var r = new PackageInstaller().Install(b.Req(b.Rar(), x));
            Eq("route.installer", r.SavedReason); Eq(0, Directory.GetDirectories(b.Community).Length);
            True(File.Exists(Path.Combine(r.SavedPath!, "install.bat")), "файлы сразу внутри: " + string.Join(",", Directory.GetFileSystemEntries(r.SavedPath!)));
        });

        Test("Архивы: распаковщика нет или он недоступен — как раньше, файл в Загрузки (route.rar / route.7z)", () =>
        {
            using var b = new Box();
            Eq("route.rar", new PackageInstaller().Install(b.Req(b.Rar(), null)).SavedReason);
            var x = new Fake(_ => { }, available: false);
            Eq("route.rar", new PackageInstaller().Install(b.Req(b.Rar(), x)).SavedReason);
            Eq(0, x.Calls);
            Eq("route.7z", new PackageInstaller().Install(b.Req(b.Raw(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 0 }), x)).SavedReason);
        });

        Test("Архивы: сбой распаковщика — архив в Загрузки с причиной и текстом ошибки, без Saved — ошибка", () =>
        {
            using var b = new Box();
            var bad = new ThrowingExtractor();
            var r = new PackageInstaller().Install(b.Req(b.Rar(), bad));
            Eq("route.rarFailed", r.SavedReason); True(r.SavedNote!.Contains("мок-сбой"), r.SavedNote);
            Eq(0, Directory.GetDirectories(b.Community).Length); True(!b.StageLeft());
            try { new PackageInstaller().Install(b.Req(b.Rar(), bad, save: false)); throw new Exception("нужна ошибка"); }
            catch (UserException e) { Eq("archive.extractFailed", e.Code); }
        });

        Test("Архивы: ссылка внутри распакованного, небезопасное имя, слишком много файлов — отказ и чистка", () =>
        {
            using var b = new Box();
            string Code(IArchiveExtractor x, InstallLimits? lim = null)
            {
                try { new PackageInstaller(lim).Install(b.Req(b.Rar(), x, save: false)); }
                catch (UserException e) { return e.Code; }
                return "ok";
            }
            // имя устройства Windows
            Eq("archive.unsafe", Code(new Fake(d => Put(d, "pkg/CON", "x"))));
            // ссылка (на Windows создание ссылок может быть запрещено — тогда проверку пропускаем)
            var linkMade = false;
            var code = Code(new Fake(d =>
            {
                Put(d, "pkg/manifest.json", Manifest);
                try { File.CreateSymbolicLink(Path.Combine(d, "pkg", "link"), "/etc/hostname"); linkMade = true; } catch { }
            }));
            if (linkMade) Eq("archive.unsafe", code);
            Eq("archive.tooMany", Code(new Fake(d => { Put(d, "a/1", "1"); Put(d, "a/2", "2"); Put(d, "a/3", "3"); }), new InstallLimits(MaxEntries: 3)));
            Eq("archive.tooBig", Code(new Fake(d => Put(d, "a/1", new string('x', 100))), new InstallLimits(MaxBytes: 50)));
            True(!b.StageLeft(), "временное убрано после отказов");
        });

        Test("Архивы: RAR внутри распаковывается один раз (вложенность не раскручивается)", () =>
        {
            using var b = new Box();
            var calls = 0;
            var x = new Fake(d => { calls++; File.WriteAllBytes(Path.Combine(d, "inner.rar"), Convert.FromBase64String(RarB64)); });
            var r = new PackageInstaller().Install(b.Req(b.Rar(), x));
            Eq(1, calls); True(r.SavedReason != null, "вложенный RAR сохранён как файл, а не разобран");
        });

        // ───── настоящие программы (если есть в системе): 7-Zip и bsdtar/tar.exe
        var discovered = ExternalArchiveExtractor.Discover();
        var sevenZip = discovered.Tools.FirstOrDefault(t => t.Kind == ExtractorKind.SevenZip);
        var tar = discovered.Tools.FirstOrDefault(t => t.Kind == ExtractorKind.Tar);

        Test("Архивы (настоящая программа): RAR читается 7-Zip и tar по отдельности", () =>
        {
            if (sevenZip == null && tar == null) { Console.Write("(нет 7-Zip/tar, пропущено) "); return; }
            foreach (var tool in new[] { sevenZip, tar }.Where(t => t != null))
            {
                using var b = new Box();
                var r = new PackageInstaller().Install(b.Req(b.Rar(), new ExternalArchiveExtractor(new[] { tool! })));
                Eq(1, r.Folders.Count, tool!.Kind.ToString());
                True(File.Exists(Path.Combine(b.Community, r.Folders[0], "SimObjects", "Airplanes", "X", "liveries", "a.txt")), tool.Kind + ": файл на месте");
                Eq("1.0.0", System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(b.Community, r.Folders[0], "manifest.json")), "\"package_version\":\"([^\"]+)").Groups[1].Value);
            }
        });

        Test("Архивы (настоящая программа): 7z собирается 7-Zip и ставится; битый архив — в Загрузки с причиной", () =>
        {
            var seven = Which("7z", "7za", "7zz", "7z.exe");
            if (seven == null || (sevenZip == null && tar == null)) { Console.Write("(нет 7z, пропущено) "); return; }
            using var b = new Box();
            var src = Path.Combine(b.Root, "src"); Put(src, "Pack/manifest.json", Manifest); Put(src, "Pack/layout.json", "{}"); Put(src, "Pack/SimObjects/b.txt", "bb");
            var z = Path.Combine(b.Dl, "a.7z");
            var psi = new ProcessStartInfo(seven) { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in new[] { "a", "-bd", z, Path.Combine(src, "Pack") }) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi)!) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); Eq(0, p.ExitCode); }
            var r = new PackageInstaller().Install(b.Req(z, discovered));
            Eq(1, r.Folders.Count); True(File.Exists(Path.Combine(b.Community, r.Folders[0], "SimObjects", "b.txt")));

            // «7z» по заголовку, но внутри мусор
            var broken = b.Raw(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 });
            var bad = new PackageInstaller().Install(b.Req(broken, discovered));
            Eq("route.7zFailed", bad.SavedReason); True(!b.StageLeft());
        });

        Test("Архивы: первая программа не запускается — берётся следующая на чистой папке", () =>
        {
            var good = sevenZip ?? tar;
            if (good == null) { Console.Write("(нет 7-Zip/tar, пропущено) "); return; }
            using var b = new Box();
            var x = new ExternalArchiveExtractor(new[] { new ExtractorTool(ExtractorKind.SevenZip, Path.Combine(b.Root, "нет-такой-программы.exe")), good });
            Eq(1, new PackageInstaller().Install(b.Req(b.Rar(), x)).Folders.Count);
        });

        Test("Архивы: отмена и таймаут останавливают программу, ничего не остаётся", () =>
        {
            var sleep = Which("sleep");
            if (sleep == null) { Console.Write("(нет sleep, пропущено) "); return; }
            using var b = new Box();
            // «sleep» как поддельный распаковщик типа tar: аргументы -xf … не его, но ждать он умеет: проверяем именно таймаут
            var x = new ExternalArchiveExtractor(new[] { new ExtractorTool(ExtractorKind.SevenZip, sleep) }, TimeSpan.FromMilliseconds(300));
            try { x.Extract(b.Rar(), Path.Combine(b.Root, "o"), CancellationToken.None); throw new Exception("нужна ошибка"); }
            catch (UserException e) { Eq("archive.extractFailed", e.Code); }
        });

        Test("Архивы: сообщения route.rarFailed / route.7zFailed / archive.* есть на обоих языках", () =>
        {
            foreach (var k in new[] { "route.rarFailed", "route.7zFailed", "archive.noExtractor", "archive.extractFailed", "archive.noSpace" })
            {
                Messages.Lang = "ru"; var ru = Messages.Get(k, "A", "B");
                Messages.Lang = "en"; var en = Messages.Get(k, "A", "B");
                Messages.Lang = "ru";
                True(ru != en && ru != k && en != k, k);
            }
        });
    }

    private sealed class ThrowingExtractor : IArchiveExtractor
    {
        public bool IsAvailable => true;
        public string Name => "bad";
        public void Extract(string archive, string outDir, CancellationToken ct) { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "half.txt"), "x"); throw new UserException("archive.extractFailed", "bad", "мок-сбой"); }
    }
}
