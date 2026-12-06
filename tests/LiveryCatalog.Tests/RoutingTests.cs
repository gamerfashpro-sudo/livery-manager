// Что уходит в Community, а что в Загрузки: каждый признак проверяется отдельно.
using System.IO.Compression;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Installer;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class RoutingTests
{
    private sealed class Box : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-route-" + Guid.NewGuid().ToString("N"));
        public string Community => Path.Combine(Root, "Packages", "Community");
        public string Saved => Path.Combine(Root, "Downloads", "Livery Catalog");
        public Box() { Directory.CreateDirectory(Community); }

        public byte[] ZipBytes(params (string name, string content)[] files)
        {
            using var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var (n, c) in files) { var e = z.CreateEntry(n); using var w = new StreamWriter(e.Open()); w.Write(c); }
            return ms.ToArray();
        }
        public string File_(byte[] bytes, string name = "f.bin") { var p = Path.Combine(Root, Guid.NewGuid().ToString("N") + "-" + name); File.WriteAllBytes(p, bytes); return p; }
        public string Zip(params (string, string)[] files) => File_(ZipBytes(files), "a.zip");
        public InstallRequest Req(string archive, string title = "My Addon", string? fileName = null, bool utility = false) =>
            new(archive, Community, title) { SaveDir = Saved, FileName = fileName, IsUtility = utility };
        public string[] CommunityEntries() => Directory.Exists(Community) ? Directory.GetDirectories(Community).Select(Path.GetFileName).OrderBy(x => x).ToArray()! : Array.Empty<string>();
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private const string Manifest = "{\"content_type\":\"LIVERY\",\"title\":\"T\",\"package_version\":\"1.0\"}";

    public static void Register()
    {
        Test("Маршрут: архив с установщиком .exe — в Загрузки целиком, в Community пусто", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("Setup/Setup.exe", "MZ"), ("Readme.txt", "hi"))));
            Eq(0, r.Folders.Count); Eq("route.program", r.SavedReason);
            True(File.Exists(Path.Combine(r.SavedPath!, "Setup", "Setup.exe")), "exe распакован");
            True(r.SavedPath!.StartsWith(b.Saved), r.SavedPath!);
            Eq(0, b.CommunityEntries().Length);
        });

        Test("Маршрут: .ptp (OC3) — в Загрузки с причиной route.ptp", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("Emirates/A6.ptp", "x"), ("Instructions.pdf", "y"))));
            Eq("route.ptp", r.SavedReason); True(File.Exists(Path.Combine(r.SavedPath!, "Emirates", "A6.ptp")));
        });

        Test("Маршрут: файлы симулятора без manifest.json — route.looseSim", () =>
        {
            using var b = new Box();
            foreach (var files in new[] { new[] { ("SimObjects/Airplanes/X/aircraft.cfg", "c") }, new[] { ("liveries/a.dds", "x") }, new[] { ("Scenery/a.bgl", "x") }, new[] { ("html_ui/a.js", "x") } })
            {
                var r = new PackageInstaller().Install(b.Req(b.Zip(files)));
                Eq("route.looseSim", r.SavedReason, files[0].Item1);
            }
        });

        Test("Маршрут: только документы — route.docs; неопределённое — route.unknown; утилита — route.utility", () =>
        {
            using var b = new Box();
            Eq("route.docs", new PackageInstaller().Install(b.Req(b.Zip(("a.pdf", "x"), ("b.png", "x")))).SavedReason);
            Eq("route.unknown", new PackageInstaller().Install(b.Req(b.Zip(("data/blob.xyz", "x")))).SavedReason);
            Eq("route.utility", new PackageInstaller().Install(b.Req(b.Zip(("data/blob.xyz", "x")), utility: true)).SavedReason);
        });

        Test("Маршрут: manifest.json не от MSFS (расширение браузера, npm) не считается пакетом", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("ext/manifest.json", "{\"manifest_version\":3,\"name\":\"x\",\"version\":\"1\"}"), ("ext/a.js", "x"))));
            Eq("route.notMsfs", r.SavedReason); Eq(0, b.CommunityEntries().Length);
            var r2 = new PackageInstaller().Install(b.Req(b.Zip(("app/manifest.json", "{\"name\":\"app\",\"version\":\"1.0.0\"}"), ("app/a.js", "x"))));
            Eq("route.notMsfs", r2.SavedReason);
        });

        Test("Маршрут: настоящий манифест MSFS, пустой «{}» и JSON с комментариями — пакет", () =>
        {
            foreach (var m in new[] { Manifest, "{}", "{\n // c\n \"title\":\"x\",\n}" })
                True(ContentClassifier.LooksLikeMsfsManifest(m), m);
            foreach (var m in new[] { "[]", "не json", "{\"manifest_version\":2}", "{\"short_name\":\"a\"}" })
                True(!ContentClassifier.LooksLikeMsfsManifest(m), m);
            True(ContentClassifier.LooksLikeMsfsManifest("﻿" + Manifest), "BOM");
            True(ContentClassifier.LooksLikeMsfsManifest("{ content_type: oops"), "сломанный JSON, но с ключом MSFS");
        });

        Test("Маршрут: пакеты рядом с установщиком (.bat) — весь аддон целиком в Загрузки, в Community ничего", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("pkg-a/manifest.json", Manifest), ("pkg-a/layout.json", "{}"), ("pkg-b/manifest.json", Manifest), ("install.bat", "@echo off"), ("readme.txt", "r"))));
            Eq(0, r.Folders.Count); Eq("route.installer", r.SavedReason);
            True(File.Exists(Path.Combine(r.SavedPath!, "install.bat")), "bat в папке аддона");
            True(File.Exists(Path.Combine(r.SavedPath!, "pkg-a", "manifest.json")) && File.Exists(Path.Combine(r.SavedPath!, "pkg-b", "manifest.json")), "пакеты рядом с ним, ничего не потеряно");
            Eq(0, b.CommunityEntries().Length);
        });

        Test("Маршрут: установщик внутри самого пакета не отменяет установку (это часть пакета)", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("pkg/manifest.json", Manifest), ("pkg/layout.json", "{}"), ("pkg/tools/helper.exe", "MZ"))));
            Seq(new[] { "pkg" }, r.Folders); Eq<string?>(null, r.SavedPath);
        });

        Test("Маршрут: в описании сайта «скопируйте в Community» — пакеты в Community, установщик в Загрузки (как раньше)", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("pkg/manifest.json", Manifest), ("pkg/layout.json", "{}"), ("Tool/tool.exe", "MZ"), ("Tool/readme.txt", "r"))) with { Advice = SiteAdvice.CopyToCommunity });
            Seq(new[] { "pkg" }, r.Folders); Eq("route.extras", r.SavedReason);
            True(File.Exists(Path.Combine(r.SavedPath!, "tool.exe")) || File.Exists(Path.Combine(r.SavedPath!, "Tool", "tool.exe")), "exe в Загрузках");
            True(!File.Exists(Path.Combine(r.SavedPath!, "pkg", "manifest.json")), "пакет в Загрузки не дублируется");
            Seq(new[] { "pkg" }, b.CommunityEntries());
        });

        Test("Маршрут: лишняя обёртка архива не создаёт вложенную папку, а папки симулятора не срезаются", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("My Addon v2/install.bat", "x"), ("My Addon v2/files/a.dds", "1"))));
            True(File.Exists(Path.Combine(r.SavedPath!, "install.bat")) && File.Exists(Path.Combine(r.SavedPath!, "files", "a.dds")), "файлы сразу в папке аддона");
            using var b2 = new Box();
            var r2 = new PackageInstaller().Install(b2.Req(b2.Zip(("SimObjects/Airplanes/X/aircraft.cfg", "1"), ("SimObjects/Airplanes/X/b.cfg", "1"))));
            True(File.Exists(Path.Combine(r2.SavedPath!, "SimObjects", "Airplanes", "X", "aircraft.cfg")), "SimObjects сохранён");
        });

        Test("Подсказки сайта: установщик, копирование в Community, смешанные и пустые описания", () =>
        {
            SiteAdvice A(string html) => InstallHints.Analyze(html);
            Eq(SiteAdvice.CopyToCommunity, A("<p>Extract the zip and copy the folder into your Community folder.</p>"));
            Eq(SiteAdvice.CopyToCommunity, A("<li>Скопируйте папку в Community</li>"));
            Eq(SiteAdvice.CopyToCommunity, A("Drag the livery folder to the Community folder, then start the sim."));
            Eq(SiteAdvice.RunInstaller, A("Run the installer (install.bat) and follow the steps."));
            Eq(SiteAdvice.RunInstaller, A("<p>Double-click <b>Setup.exe</b> to install</p>"));
            Eq(SiteAdvice.RunInstaller, A("Запустите установщик от имени администратора"));
            Eq(SiteAdvice.RunInstaller, A("Run install.bat, it copies files to Community automatically"));
            Eq(SiteAdvice.None, A("Fully compatible with MSFS 2020 and 2024. 4K textures, custom sounds."));
            Eq(SiteAdvice.None, A(""));
            Eq(SiteAdvice.None, A(null));
            Eq("Run the installer. Then enjoy it.", InstallHints.ToPlainText("<p>Run the <b>installer</b>.</p><p>Then enjoy&nbsp;it.</p>"));
        });

        Test("Маршрут: пакет и просто readme — ничего лишнего в Загрузки не идёт", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.Zip(("pkg/manifest.json", Manifest), ("pkg/layout.json", "{}"), ("readme.txt", "r"))));
            Eq<string?>(null, r.SavedPath); Eq<string?>(null, r.SavedReason);
            True(!Directory.Exists(b.Saved), "папка загрузок не создавалась");
        });

        Test("Маршрут: zip внутри zip — пакеты из вложенных архивов ставятся", () =>
        {
            using var b = new Box();
            var inner1 = b.ZipBytes(("liv-one/manifest.json", Manifest), ("liv-one/layout.json", "{}"));
            var inner2 = b.ZipBytes(("liv-two/manifest.json", Manifest), ("liv-two/layout.json", "{}"));
            var outer = Path.Combine(b.Root, "outer.zip");
            using (var fs = File.Create(outer)) using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var (n, d) in new[] { ("Packs/one.zip", inner1), ("Packs/two.zip", inner2) }) { using var s = z.CreateEntry(n).Open(); s.Write(d); }
            }
            var r = new PackageInstaller().Install(b.Req(outer));
            Seq(new[] { "liv-one", "liv-two" }, r.Folders.OrderBy(x => x)); Seq(new[] { "liv-one", "liv-two" }, b.CommunityEntries());
            True(!Directory.Exists(Path.Combine(b.Root, "Packages", PackageInstaller.StagingDirName)), "временная папка убрана");
        });

        Test("Маршрут: zip внутри zip без пакетов — всё сохраняется в Загрузки", () =>
        {
            using var b = new Box();
            var inner = b.ZipBytes(("a.txt", "x"));
            var outer = Path.Combine(b.Root, "o.zip");
            using (var fs = File.Create(outer)) using (var z = new ZipArchive(fs, ZipArchiveMode.Create)) { using var s = z.CreateEntry("x.zip").Open(); s.Write(inner); }
            var r = new PackageInstaller().Install(b.Req(outer));
            Eq(0, r.Folders.Count); True(r.SavedPath != null && File.Exists(Path.Combine(r.SavedPath, "x.zip")));
        });

        Test("Маршрут: скачан сам .exe (MZ) — файл в Загрузки под именем сайта", () =>
        {
            using var b = new Box();
            var r = new PackageInstaller().Install(b.Req(b.File_(new byte[] { (byte)'M', (byte)'Z', 0x90, 0, 3, 0, 0, 0 }), fileName: "FSLiveryTool.exe"));
            Eq("route.program", r.SavedReason); True(File.Exists(Path.Combine(r.SavedPath!, "FSLiveryTool.exe")));
        });

        Test("Маршрут: .msi (OLE), pdf, неизвестный файл — сохраняются; имя без расширения получает подходящее", () =>
        {
            using var b = new Box();
            var msi = new PackageInstaller().Install(b.Req(b.File_(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }), fileName: "tool.msi"));
            Eq("route.program", msi.SavedReason);
            var pdf = new PackageInstaller().Install(b.Req(b.File_("%PDF-1.7 abc"u8.ToArray()), fileName: "manual"));
            Eq("route.file", pdf.SavedReason); True(File.Exists(Path.Combine(pdf.SavedPath!, "manual.pdf")), Directory.GetFiles(pdf.SavedPath!).FirstOrDefault() ?? "");
            var other = new PackageInstaller().Install(b.Req(b.File_(new byte[] { 1, 2, 3, 4, 5 })));
            Eq("route.file", other.SavedReason);
        });

        Test("Маршрут: RAR и 7z уходят в Загрузки как есть; веб-страница и пустой файл остаются ошибкой", () =>
        {
            using var b = new Box();
            var rar = new PackageInstaller().Install(b.Req(b.File_(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0, 0 }), fileName: "pack.rar"));
            Eq("route.rar", rar.SavedReason); True(File.Exists(Path.Combine(rar.SavedPath!, "pack.rar")));
            var z7 = new PackageInstaller().Install(b.Req(b.File_(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 0 })));
            Eq("route.7z", z7.SavedReason); True(Directory.GetFiles(z7.SavedPath!).Single().EndsWith(".7z"));
            Throws<UserException>(() => new PackageInstaller().Install(b.Req(b.File_("<html>Cloudflare</html>"u8.ToArray()))));
            Throws<UserException>(() => new PackageInstaller().Install(b.Req(b.File_(Array.Empty<byte>()))));
        });

        Test("Маршрут: одно и то же имя дважды — вторая папка «(2)», чужие файлы не затираются", () =>
        {
            using var b = new Box();
            var a = new PackageInstaller().Install(b.Req(b.Zip(("t.exe", "MZ")), "Tool"));
            var c = new PackageInstaller().Install(b.Req(b.Zip(("t.exe", "MZ")), "Tool"));
            True(a.SavedPath != c.SavedPath && c.SavedPath!.EndsWith("Tool (2)"), a.SavedPath + " | " + c.SavedPath);
            True(File.Exists(Path.Combine(a.SavedPath!, "t.exe")) && File.Exists(Path.Combine(c.SavedPath, "t.exe")));
        });

        Test("Маршрут: опасные пути в архиве без пакета тоже останавливают установку, ничего не остаётся", () =>
        {
            using var b = new Box();
            Throws<UserException>(() => new PackageInstaller().Install(b.Req(b.Zip(("../evil.exe", "MZ")))));
            True(!Directory.Exists(b.Saved) || !Directory.GetFileSystemEntries(b.Saved).Any(), "в Загрузках пусто");
        });

        Test("Маршрут: без SaveDir поведение прежнее — ошибки pkg.none и pkg.ptp", () =>
        {
            using var b = new Box();
            var req = new InstallRequest(b.Zip(("a/b.txt", "x")), b.Community, "x");
            try { new PackageInstaller().Install(req); throw new Exception("нужна ошибка"); } catch (UserException e) { Eq("pkg.none", e.Code); }
        });

        Test("Маршрут: нет места в Загрузках — понятная ошибка, ничего не создано", () =>
        {
            using var b = new Box();
            var zip = b.Zip(("t.exe", new string('x', 10_000)));
            try { new PackageInstaller(freeSpace: _ => 100).Install(b.Req(zip)); throw new Exception("нужна ошибка"); } catch (UserException e) { Eq("disk.noSpace", e.Code); }
            True(!Directory.Exists(b.Saved) || !Directory.GetFileSystemEntries(b.Saved).Any(), "пусто");
        });

        Test("Маршрут: тексты причин есть на обоих языках", () =>
        {
            foreach (var k in new[] { "route.program", "route.ptp", "route.looseSim", "route.notMsfs", "route.utility", "route.docs", "route.unknown", "route.rar", "route.7z", "route.file", "route.extras", "dl.waitSite", "dl.browserClosed", "save.io" })
                foreach (var lang in new[] { "ru", "en" })
                {
                    Messages.Lang = lang;
                    True(Messages.Get(k) != k && Messages.Get(k).Length > 10, k + " " + lang);
                }
            Messages.Lang = "ru";
        });
    }
}
