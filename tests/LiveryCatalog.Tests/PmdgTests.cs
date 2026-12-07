// Ливреи PMDG: добавление в пакет pmdg-aircraft-*-liveries, layout.json, файлы .ptp через подменный распаковщик.
using System.IO.Compression;
using System.Text.Json.Nodes;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Installer;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class PmdgTests
{
    private sealed class FakePtp : IPtpExtractor
    {
        public bool IsAvailable { get; set; } = true;
        public Action<string, string>? OnExtract; public List<string> Calls = new();
        public void Extract(string ptpPath, string outDir, CancellationToken ct) { Calls.Add(Path.GetFileName(ptpPath)); Directory.CreateDirectory(outDir); OnExtract?.Invoke(ptpPath, outDir); }
    }

    private sealed class Box : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-pmdg-" + Guid.NewGuid().ToString("N"));
        public string Community => Path.Combine(Root, "Packages", "Community");
        public string Saved => Path.Combine(Root, "Downloads", "Livery Catalog");
        public Box() { Directory.CreateDirectory(Community); }
        public string Pkg(string name) => Path.Combine(Community, name);

        /// <summary>Пакет-компаньон с одной уже установленной ливреей и layout.json (плюс лишнее поле, которое трогать нельзя)</summary>
        public string Companion(string pkg = "pmdg-aircraft-77w-liveries", string aircraft = "PMDG 777-300ER", bool layout = true)
        {
            var dir = Path.Combine(Pkg(pkg), "SimObjects", "Airplanes", aircraft, "liveries", "pmdg", "old-livery");
            Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "texture.cfg"), "old");
            if (layout) File.WriteAllText(Path.Combine(Pkg(pkg), "layout.json"),
                "{\"extra\":\"keep\",\"content\":[{\"path\":\"SimObjects/Airplanes/" + aircraft + "/liveries/pmdg/old-livery/texture.cfg\",\"size\":3,\"date\":1}]}");
            return Pkg(pkg);
        }

        public string Zip(params (string name, string content)[] files)
        {
            var p = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".zip");
            using var fs = File.Create(p); using var z = new ZipArchive(fs, ZipArchiveMode.Create);
            foreach (var (n, c) in files) { var e = z.CreateEntry(n); using var w = new StreamWriter(e.Open()); w.Write(c); }
            return p;
        }
        public InstallRequest Req(string archive, IPtpExtractor? ptp = null, string? fileName = null) =>
            new(archive, Community, "My Livery") { SaveDir = Saved, Ptp = ptp, FileName = fileName };
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private static string MakeTree(Box b, string file)
    {
        var tree = Path.Combine(b.Root, "tree-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(tree, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new-livery");
        Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, file), "1");
        return tree;
    }
    private static T Throws2<T>(Action a) where T : Exception { try { a(); } catch (T e) { return e; } throw new Exception("исключение не брошено: " + typeof(T).Name); }

    private const string Rel77 = "SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/new-livery/";
    private static JsonArray Content(string pkgDir) => (JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(pkgDir, "layout.json")))!["content"]!;

    public static void Register()
    {
        Test("PMDG: разбор пути — только SimObjects/Airplanes/PMDG…/<файл>", () =>
        {
            True(PmdgLiveries.TryParse("SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/x/a.png", out var i, out var a) && i == 0 && a == "PMDG 777-300ER");
            True(PmdgLiveries.TryParse("Pack/simobjects/airplanes/PMDG_737_800/liveries/x.cfg", out i, out a) && i == 1 && a == "PMDG_737_800", "обёртка и регистр");
            True(!PmdgLiveries.TryParse("SimObjects/Airplanes/Cessna 172/liveries/x.cfg", out _, out _), "не PMDG");
            True(!PmdgLiveries.TryParse("SimObjects/Airplanes/PMDG 777-300ER", out _, out _), "папка без файлов");
            True(!PmdgLiveries.TryParse("a/b/c.txt", out _, out _));
        });

        Test("PMDG: обозначения самолётов для имени пакета", () =>
        {
            foreach (var (name, code) in new[] { ("PMDG 737-600", "736"), ("PMDG 737-700", "737"), ("PMDG 737-800", "738"), ("PMDG_737_900ER", "739"),
                                                  ("PMDG 777-300ER", "77w"), ("PMDG 777-200LR", "77l"), ("PMDG 777-200ER", "772"), ("PMDG 777F", "77f") })
                Eq<string?>(code, PmdgLiveries.CodeFor(name), name);
            Eq<string?>(null, PmdgLiveries.CodeFor("PMDG DC-6B"));
        });

        Test("PMDG: zip с ливреей добавляется в пакет-компаньон, остальное в нём не затронуто", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var r = new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "texture.cfg", "cfg"), (Rel77 + "tex/body.png", "PNGDATA"))));
            Eq(0, r.Folders.Count); Eq(pkg, r.MergedPath); True(r.MergedNote!.Contains("pmdg-aircraft-77w-liveries") && r.MergedNote.Contains("2"), r.MergedNote);
            Eq<string?>(null, r.SavedPath);
            Eq("PNGDATA", File.ReadAllText(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new-livery", "tex", "body.png")));
            True(File.Exists(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "old-livery", "texture.cfg")), "старая ливрея на месте");
        });

        Test("PMDG: layout.json — старые записи и лишние поля сохранены, новые с верным размером и путём через «/»", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "tex/body.png", "PNGDATA"))));
            var layout = JsonNode.Parse(File.ReadAllText(Path.Combine(pkg, "layout.json")))!;
            Eq("keep", (string)layout["extra"]!);
            var content = Content(pkg);
            Eq(2, content.Count);
            var mine = content.Single(c => ((string)c!["path"]!).EndsWith("new-livery/tex/body.png"))!;
            Eq(7L, (long)mine["size"]!); Eq(Rel77 + "tex/body.png", (string)mine["path"]!);
            True((long)mine["date"]! > 100_000_000_000_000L, "дата в формате FILETIME");
            True(content.Any(c => ((string)c!["path"]!).EndsWith("old-livery/texture.cfg")), "старая запись");
            True(!File.Exists(Path.Combine(pkg, "layout.json.tmp")), "временный файл убран");
        });

        Test("PMDG: повторная установка той же ливреи заменяет файлы и не плодит записи", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "v1"))));
            new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "version2"))));
            Eq(2, Content(pkg).Count);
            Eq(8L, (long)Content(pkg).Single(c => ((string)c!["path"]!).EndsWith("new-livery/a.cfg"))!["size"]!);
            Eq("version2", File.ReadAllText(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new-livery", "a.cfg")));
        });

        Test("PMDG: архив в папке-обёртке и несколько файлов лежат на тех же местах", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("Emirates pack/" + Rel77 + "a.cfg", "1"), ("Emirates pack/readme.txt", "r"))));
            Eq(pkg, r.MergedPath);
            True(File.Exists(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new-livery", "a.cfg")));
            True(!File.Exists(Path.Combine(pkg, "readme.txt")), "лишнее в пакет не попадает");
        });

        Test("PMDG: нет layout.json — создаётся новый", () =>
        {
            using var b = new Box(); var pkg = b.Companion(layout: false);
            new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "1"))));
            Eq(1, Content(pkg).Count);
        });

        Test("PMDG: папки самолёта в пакете ещё нет — пакет находится по обозначению (737-800 → …738-liveries)", () =>
        {
            using var b = new Box(); Directory.CreateDirectory(b.Pkg("pmdg-aircraft-738-liveries"));
            var r = new PackageInstaller().Install(b.Req(b.Zip(("SimObjects/Airplanes/PMDG 737-800/liveries/pmdg/x/a.cfg", "1"))));
            Eq(b.Pkg("pmdg-aircraft-738-liveries"), r.MergedPath);
            Eq(1, Content(b.Pkg("pmdg-aircraft-738-liveries")).Count);
        });

        Test("PMDG: нет пакета-компаньона — в Загрузки с причиной pmdg.noTarget, Community не тронут", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "1"))));
            Eq("pmdg.noTarget", r.SavedReason); True(r.SavedNote!.Contains("PMDG 777-300ER"), r.SavedNote);
            True(File.Exists(Path.Combine(r.SavedPath!, Rel77.Replace('/', Path.DirectorySeparatorChar) + "a.cfg")));
            Eq(0, Directory.GetDirectories(b.Community).Length);
        });

        Test("PMDG: layout.json повреждён — его не перезаписываем, файлы в Загрузки, в пакет ничего не скопировано", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            File.WriteAllText(Path.Combine(pkg, "layout.json"), "{ это не json");
            var r = new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "1"))));
            Eq("pmdg.layoutBroken", r.SavedReason);
            Eq("{ это не json", File.ReadAllText(Path.Combine(pkg, "layout.json")));
            True(!Directory.Exists(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new-livery")), "ничего не скопировано");
        });

        Test("PMDG: два пакета с одним самолётом — неоднозначность, ничего не пишем", () =>
        {
            using var b = new Box(); b.Companion("pmdg-aircraft-77w-liveries"); b.Companion("pmdg-aircraft-77w-extra-liveries");
            var r = new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "1"))));
            Eq("pmdg.ambiguous", r.SavedReason);
        });

        Test("PMDG: нет места — ошибка, ничего не скопировано", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            try { new PackageInstaller(freeSpace: _ => 10).Install(b.Req(b.Zip((Rel77 + "a.cfg", new string('x', 5000))))); throw new Exception("нужна ошибка"); }
            catch (UserException e) { Eq("disk.noSpace", e.Code); }
            True(!Directory.Exists(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new-livery")));
        });

        Test("PMDG: временные папки установки убираются", () =>
        {
            using var b = new Box(); b.Companion();
            new PackageInstaller().Install(b.Req(b.Zip((Rel77 + "a.cfg", "1"))));
            True(!Directory.Exists(Path.Combine(b.Root, "Packages", PackageInstaller.StagingDirName)), "staging убран");
        });

        // ───────── .ptp

        Test("ptp: в zip лежит .ptp, компонент включён — распаковывается и добавляется в пакет", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var fake = new FakePtp { OnExtract = (_, outDir) => { var d = Path.Combine(outDir, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "from-ptp"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "t.cfg"), "x"); } };
            var r = new PackageInstaller().Install(b.Req(b.Zip(("Emirates/A6-EGA.ptp", "ENCRYPTED"), ("Emirates/readme.txt", "r")), fake));
            Eq(pkg, r.MergedPath); Seq(new[] { "A6-EGA.ptp" }, fake.Calls);
            True(File.Exists(Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "from-ptp", "t.cfg")));
            True(Content(pkg).Any(c => ((string)c!["path"]!).EndsWith("from-ptp/t.cfg")), "запись в layout.json");
            Eq<string?>(null, r.SavedPath);
        });

        Test("ptp: несколько .ptp в одном архиве — все ставятся", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var n = 0;
            var fake = new FakePtp { OnExtract = (_, outDir) => { var d = Path.Combine(outDir, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "l" + n++); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "t.cfg"), "x"); } };
            var r = new PackageInstaller().Install(b.Req(b.Zip(("a.ptp", "1"), ("b.ptp", "2")), fake));
            Eq(2, fake.Calls.Count); Eq(3, Content(pkg).Count); Eq(pkg, r.MergedPath);
        });

        Test("ptp: сам файл .ptp (не архив) — тоже ставится", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var fake = new FakePtp { OnExtract = (_, outDir) => { var d = Path.Combine(outDir, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "direct"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "t.cfg"), "x"); } };
            var file = Path.Combine(b.Root, "dl.bin"); File.WriteAllBytes(file, new byte[] { 0x43, 0x52, 0x59, 0x50, 1, 2, 3, 4 });
            var r = new PackageInstaller().Install(b.Req(file, fake, "Livery.ptp"));
            Eq(pkg, r.MergedPath); Seq(new[] { "dl.bin" }, fake.Calls);
        });

        Test("ptp: компонент не включён — .ptp в Загрузки с подсказкой про компонент, распаковщик не вызывается", () =>
        {
            using var b = new Box(); b.Companion();
            var fake = new FakePtp { IsAvailable = false };
            var r = new PackageInstaller().Install(b.Req(b.Zip(("a.ptp", "1")), fake));
            Eq("route.ptp", r.SavedReason); Eq(0, fake.Calls.Count); True(r.SavedNote!.Contains("Настройках"), r.SavedNote);
            var file = Path.Combine(b.Root, "x.bin"); File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
            var r2 = new PackageInstaller().Install(b.Req(file, fake, "x.ptp"));
            Eq("route.ptp", r2.SavedReason); True(File.Exists(Path.Combine(r2.SavedPath!, "x.ptp")));
        });

        Test("ptp: распаковка не удалась — файлы в Загрузки, причина с текстом ошибки, Community не тронут", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var before = File.ReadAllText(Path.Combine(pkg, "layout.json"));
            var fake = new FakePtp { OnExtract = (_, _) => throw new UserException("save.io", "диск отвалился") };
            var r = new PackageInstaller().Install(b.Req(b.Zip(("a.ptp", "1")), fake));
            Eq("route.ptpFailed", r.SavedReason); True(r.SavedNote!.Contains("диск отвалился"), r.SavedNote);
            True(File.Exists(Path.Combine(r.SavedPath!, "a.ptp")));
            Eq(before, File.ReadAllText(Path.Combine(pkg, "layout.json")));
        });

        Test("ptp: внутри ливрея для P3D (Texture.*) — не ставим, говорим почему", () =>
        {
            using var b = new Box(); b.Companion();
            var fake = new FakePtp { OnExtract = (_, outDir) => { Directory.CreateDirectory(Path.Combine(outDir, "Texture.AAL")); File.WriteAllText(Path.Combine(outDir, "Texture.AAL", "a.dds"), "x"); File.WriteAllText(Path.Combine(outDir, "Aircraft.ini"), "[fltsim.0]"); } };
            var r = new PackageInstaller().Install(b.Req(b.Zip(("a.ptp", "1")), fake));
            Eq("route.ptpFailed", r.SavedReason); True(r.SavedNote!.Contains("P3D"), r.SavedNote);
        });

        Test("PMDG удаление: подделанная запись реестра (чужой пакет, выход из папки) отклоняется, ничего не стирается", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var keep = Path.Combine(b.Root, "victim.txt"); File.WriteAllText(keep, "x");
            foreach (var bad in new[] { new PmdgFile("Community-other", "SimObjects/Airplanes/PMDG 777-300ER/a.cfg"), new PmdgFile("pmdg-aircraft-77w-liveries", "../../../victim.txt"),
                new PmdgFile("pmdg-aircraft-77w-liveries", "manifest.json"), new PmdgFile("pmdg-aircraft-77w-liveries", "wrap/SimObjects/Airplanes/PMDG X/a.cfg"), new PmdgFile("..", "SimObjects/Airplanes/PMDG X/a") })
                Throws<UserException>(() => PmdgLiveries.Remove(b.Community, new[] { bad }), bad.Package + "/" + bad.Rel);
            True(File.Exists(keep) && File.Exists(Path.Combine(pkg, "layout.json")));
        });

        Test("PMDG удаление: layout.json повреждён — ошибка до удаления, файлы остаются", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            PmdgInstallResult r = PmdgLiveries.InstallTree(MakeTree(b, "a.cfg"), b.Community, _ => null, default);
            File.WriteAllText(Path.Combine(pkg, "layout.json"), "{ сломан");
            var e = Throws2<UserException>(() => PmdgLiveries.Remove(b.Community, r.Added));
            Eq("pmdg.layoutBroken", e.Code);
            True(File.Exists(Path.Combine(pkg, r.Added[0].Rel.Replace('/', Path.DirectorySeparatorChar))), "файл не тронут");
        });

        Test("PMDG удаление: файл уже убрали вручную или пакета нет — без ошибки", () =>
        {
            using var b = new Box(); var pkg = b.Companion();
            var r = PmdgLiveries.InstallTree(MakeTree(b, "a.cfg"), b.Community, _ => null, default);
            File.Delete(Path.Combine(pkg, r.Added[0].Rel.Replace('/', Path.DirectorySeparatorChar)));
            Eq(0, PmdgLiveries.Remove(b.Community, r.Added));
            Directory.Delete(pkg, true);
            Eq(0, PmdgLiveries.Remove(b.Community, r.Added));
        });

        Test("Реестр PMDG: повторная установка объединяет файлы, запись переживает перезапуск, битый файл не ломает запуск", () =>
        {
            using var b = new Box(); var path = Path.Combine(b.Root, "reg.json");
            var reg = new InstallRegistry(path);
            reg.UpsertPmdg(new PmdgEntry("1", LiveryCatalog.Core.Contract.Sim.MSFS2024, "T", "1.0", "x", new[] { 0 }, new[] { new PmdgFile("p", "SimObjects/Airplanes/PMDG X/a") }));
            reg.UpsertPmdg(new PmdgEntry("1", LiveryCatalog.Core.Contract.Sim.MSFS2024, "T", "1.1", "y", new[] { 0 }, new[] { new PmdgFile("P", "simobjects/airplanes/PMDG X/a"), new PmdgFile("p", "SimObjects/Airplanes/PMDG X/b") }));
            var again = new InstallRegistry(path).AllPmdg().Single();
            Eq("1.1", again.Version); Eq(2, again.Files.Length);
            File.WriteAllText(path + ".pmdg.json", "{ мусор");
            Eq(0, new InstallRegistry(path).AllPmdg().Count);
            True(File.Exists(path + ".pmdg.json.broken"));
        });

        Test("ptp: пустой результат распаковки и нет пакета-компаньона — в Загрузки", () =>
        {
            using var b = new Box();
            var fake = new FakePtp(); // ничего не создаёт
            var r = new PackageInstaller().Install(b.Req(b.Zip(("a.ptp", "1")), fake));
            Eq("route.ptpFailed", r.SavedReason);
        });

        Test("ptp: тексты причин PMDG есть на обоих языках", () =>
        {
            foreach (var k in new[] { "pmdg.merged", "pmdg.noTarget", "pmdg.ambiguous", "pmdg.layoutBroken", "pmdg.p3d", "route.ptpFailed", "ptp.empty" })
                foreach (var lang in new[] { "ru", "en" }) { Messages.Lang = lang; True(Messages.Get(k, "x", "y") != k && Messages.Get(k, "x", "y").Length > 10, k + " " + lang); }
            Messages.Lang = "ru";
        });
    }
}
