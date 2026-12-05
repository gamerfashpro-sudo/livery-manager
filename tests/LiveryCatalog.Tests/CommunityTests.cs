using System.Text;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class CommunityTests
{
    private sealed class Box : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-test-" + Guid.NewGuid().ToString("N"));
        public string Community => Path.Combine(Root, "Packages", "Community");
        public string RegPath => Path.Combine(Root, "app", "installed.json");
        public Box() { Directory.CreateDirectory(Community); }
        public string Pkg(string folder, string? manifest = "{\"title\":\"T\",\"package_version\":\"1.2.3\"}", int bytes = 0)
        {
            var d = Path.Combine(Community, folder); Directory.CreateDirectory(d);
            if (manifest != null) File.WriteAllText(Path.Combine(d, "manifest.json"), manifest);
            if (bytes > 0) File.WriteAllBytes(Path.Combine(d, "data.bin"), new byte[bytes]);
            return d;
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private static string Code(Action a) { try { a(); } catch (UserException e) { return e.Code; } throw new Exception("ожидалась UserException"); }

    public static void Register()
    {
        // ── путь Community
        Test("путь: проверка Community", () =>
        {
            using var b = new Box();
            Eq(b.Community, CommunityFolder.Validate(b.Community));
            Eq(b.Community, CommunityFolder.Validate("  \"" + b.Community + Path.DirectorySeparatorChar + "\" "), "кавычки, пробелы и слэш на конце");
            Eq("path.missing", Code(() => CommunityFolder.Validate(Path.Combine(b.Root, "Нет"))));
            Eq("path.notCommunity", Code(() => CommunityFolder.Validate(Path.Combine(b.Root, "Packages"))));
            var lower = Path.Combine(b.Root, "Other", "community"); Directory.CreateDirectory(lower);
            Eq(lower, CommunityFolder.Validate(lower), "название папки проверяется без учёта регистра");
            True(Directory.GetFiles(b.Community).Length == 0, "пробный файл не остался");
        });

        // ── реестр
        Test("реестр: сохраняется между запусками, ключ — симулятор и папка без учёта регистра", () =>
        {
            using var b = new Box();
            var r = new InstallRegistry(b.RegPath);
            r.Upsert(new RegistryEntry("Pkg", Sim.MSFS2024, "100", "Ural", "1.0", "2026-12-04T00:00:00Z", new[] { 0 }));
            r.Upsert(new RegistryEntry("Pkg", Sim.MSFS2020, "100", "Ural 2020", "0.9", "2026-12-04T00:00:00Z", new[] { 0 }));
            r.Upsert(new RegistryEntry("pkg", Sim.MSFS2024, "100", "Ural", "1.1", "2026-12-05T00:00:00Z", new[] { 0, 5 }));
            var r2 = new InstallRegistry(b.RegPath);
            Eq(2, r2.All().Count); Eq("1.1", r2.Find(Sim.MSFS2024, "PKG")!.Version); Eq("0.9", r2.Find(Sim.MSFS2020, "pkg")!.Version);
            Eq("100", r2.FindByAddon(Sim.MSFS2024, "100")!.AddonId);
            r2.Remove(Sim.MSFS2024, "Pkg"); Eq(1, new InstallRegistry(b.RegPath).All().Count);
            True(!File.Exists(b.RegPath + ".tmp"), "временный файл убран");
        });
        Test("реестр: повреждённый файл не ломает запуск", () =>
        {
            using var b = new Box();
            Directory.CreateDirectory(Path.GetDirectoryName(b.RegPath)!); File.WriteAllText(b.RegPath, "{ это не json");
            var r = new InstallRegistry(b.RegPath);
            Eq(0, r.All().Count); True(File.Exists(b.RegPath + ".broken"), "копия сохранена");
            r.Upsert(new RegistryEntry("a", Sim.MSFS2024, "1", "A", "1", "x", Array.Empty<int>())); Eq(1, new InstallRegistry(b.RegPath).All().Count);
        });

        // ── список установленного
        Test("список: пакеты, название и версия из манифеста, не-пакеты пропущены", () =>
        {
            using var b = new Box();
            b.Pkg("ural", "{\"title\":\"Ural A320\",\"package_version\":\"2.0.1\"}", 1000);
            b.Pkg("no-manifest", null, 5000);
            b.Pkg("broken", "{ не json", 10);
            var list = CommunityFolder.List(Sim.MSFS2024, b.Community, new InstallRegistry(b.RegPath));
            Seq(new[] { "broken", "ural" }, list.Select(p => p.Folder));
            var u = list.Single(p => p.Folder == "ural");
            Eq("Ural A320", u.Title); Eq("2.0.1", u.Version); Eq(null, u.AddonId); Eq(Sim.MSFS2024, u.Sim);
            True(u.SizeBytes >= 1000, "размер включает данные: " + u.SizeBytes);
            var br = list.Single(p => p.Folder == "broken"); Eq("broken", br.Title); Eq(null, br.Version);
        });
        Test("список: реестр приложения важнее манифеста и даёт id аддона", () =>
        {
            using var b = new Box();
            b.Pkg("ural"); var reg = new InstallRegistry(b.RegPath);
            reg.Upsert(new RegistryEntry("ural", Sim.MSFS2024, "15033", "Ural Airlines A320neo", "4.0", "x", new[] { 0 }));
            var p = CommunityFolder.List(Sim.MSFS2024, b.Community, reg).Single();
            Eq("Ural Airlines A320neo", p.Title); Eq("4.0", p.Version); Eq("15033", p.AddonId);
            Eq(null, CommunityFolder.List(Sim.MSFS2020, b.Community, reg).Single().AddonId, "запись другого симулятора не подмешивается");
        });
        Test("список: манифест с BOM, комментариями и запятой на конце читается", () =>
        {
            using var b = new Box();
            var d = b.Pkg("odd", null);
            File.WriteAllText(Path.Combine(d, "manifest.json"), "{\n // комментарий\n \"title\": \"Odd\", \"package_version\": \"3.3\",\n}", new UTF8Encoding(true));
            var p = CommunityFolder.List(Sim.MSFS2024, b.Community, new InstallRegistry(b.RegPath)).Single();
            Eq("Odd", p.Title); Eq("3.3", p.Version);
        });
        Test("список: размер не считает содержимое ссылок на другие диски", () =>
        {
            using var b = new Box();
            var outside = Path.Combine(b.Root, "elsewhere"); Directory.CreateDirectory(outside); File.WriteAllBytes(Path.Combine(outside, "huge.bin"), new byte[500_000]);
            var pkg = b.Pkg("linked", "{}", 100);
            Directory.CreateSymbolicLink(Path.Combine(pkg, "link"), outside);
            var p = CommunityFolder.List(Sim.MSFS2024, b.Community, new InstallRegistry(b.RegPath)).Single();
            True(p.SizeBytes < 10_000, "размер без ссылки: " + p.SizeBytes);
        });
        Test("список: пустая или отсутствующая папка", () =>
        {
            using var b = new Box();
            Eq(0, CommunityFolder.List(Sim.MSFS2024, b.Community, new InstallRegistry(b.RegPath)).Count);
            Eq(0, CommunityFolder.List(Sim.MSFS2024, Path.Combine(b.Root, "нет"), new InstallRegistry(b.RegPath)).Count);
        });

        // ── удаление
        Test("удаление: папка, реестр, файлы только для чтения", () =>
        {
            using var b = new Box();
            var d = b.Pkg("ural", "{}", 100); File.SetAttributes(Path.Combine(d, "data.bin"), FileAttributes.ReadOnly);
            var reg = new InstallRegistry(b.RegPath); reg.Upsert(new RegistryEntry("ural", Sim.MSFS2024, "1", "U", "1", "x", Array.Empty<int>()));
            b.Pkg("other");
            CommunityFolder.Remove(b.Community, Sim.MSFS2024, "ural", reg);
            True(!Directory.Exists(d), "папки нет"); True(Directory.Exists(Path.Combine(b.Community, "other")), "соседняя на месте");
            Eq(null, reg.Find(Sim.MSFS2024, "ural"));
        });
        Test("удаление: недопустимые имена не выходят за Community", () =>
        {
            using var b = new Box();
            var victim = Path.Combine(b.Root, "Packages", "Official"); Directory.CreateDirectory(victim);
            var reg = new InstallRegistry(b.RegPath);
            foreach (var bad in new[] { "", ".", "..", "../Official", "..\\Official", "a/b", "C:\\Windows", "x\0y" })
                Eq("remove.badName", Code(() => CommunityFolder.Remove(b.Community, Sim.MSFS2024, bad, reg)), "«" + bad + "»");
            True(Directory.Exists(victim) && Directory.Exists(b.Community), "ничего не удалено");
        });
        Test("удаление: уже нет папки — понятная ошибка и очистка записи", () =>
        {
            using var b = new Box(); var reg = new InstallRegistry(b.RegPath);
            reg.Upsert(new RegistryEntry("gone", Sim.MSFS2024, "1", "G", "1", "x", Array.Empty<int>()));
            Eq("remove.missing", Code(() => CommunityFolder.Remove(b.Community, Sim.MSFS2024, "gone", reg)));
            Eq(null, reg.Find(Sim.MSFS2024, "gone"));
        });
        Test("удаление: ссылку убираем, а то, куда она ведёт, не трогаем", () =>
        {
            using var b = new Box();
            var outside = Path.Combine(b.Root, "elsewhere", "pkg"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "manifest.json"), "{}");
            Directory.CreateSymbolicLink(Path.Combine(b.Community, "linked"), outside);
            CommunityFolder.Remove(b.Community, Sim.MSFS2024, "linked", new InstallRegistry(b.RegPath));
            True(!Directory.Exists(Path.Combine(b.Community, "linked")), "ссылка удалена");
            True(File.Exists(Path.Combine(outside, "manifest.json")), "оригинал цел");
        });

        // ── автопоиск папок
        Test("автопоиск: Microsoft Store и Steam для каждой версии", () =>
        {
            var env = new Dictionary<string, string> { ["LOCALAPPDATA"] = @"C:\U\AppData\Local", ["APPDATA"] = @"C:\U\AppData\Roaming" };
            string P(params string[] parts) => Path.Combine(parts);
            var existing = new HashSet<string> {
                P(env["LOCALAPPDATA"], "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache", "Packages", "Community"),
                P(env["APPDATA"], "Microsoft Flight Simulator", "Packages", "Community") };
            var loc = new SimLocator(k => env.GetValueOrDefault(k), existing.Contains, _ => null);
            Eq(P(env["LOCALAPPDATA"], "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache", "Packages", "Community"), loc.Find(Sim.MSFS2024), "2024 из Store");
            Eq(P(env["APPDATA"], "Microsoft Flight Simulator", "Packages", "Community"), loc.Find(Sim.MSFS2020), "2020 из Steam");
        });
        Test("автопоиск: UserCfg.opt с нестандартным путём важнее стандартного", () =>
        {
            var env = new Dictionary<string, string> { ["LOCALAPPDATA"] = @"C:\L", ["APPDATA"] = @"C:\R" };
            var cfgPath = Path.Combine(@"C:\L", "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache", "UserCfg.opt");
            var custom = Path.Combine(@"D:\Games\MSFS", "Community");
            var std = Path.Combine(@"C:\L", "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache", "Packages", "Community");
            var loc = new SimLocator(k => env.GetValueOrDefault(k), p => p == custom || p == std, p => p == cfgPath ? "{\r\n  InstalledPackagesPath \"D:\\Games\\MSFS\"\r\n}" : null);
            Eq(custom, loc.Find(Sim.MSFS2024));
            var noCustomDir = new SimLocator(k => env.GetValueOrDefault(k), p => p == std, p => p == cfgPath ? "InstalledPackagesPath \"D:\\Games\\MSFS\"" : null);
            Eq(std, noCustomDir.Find(Sim.MSFS2024), "путь из UserCfg ведёт в пустоту — берём стандартный");
        });
        Test("автопоиск: ничего не найдено и пустое окружение", () =>
        {
            Eq(null, new SimLocator(_ => null, _ => false, _ => null).Find(Sim.MSFS2024));
            Eq(null, new SimLocator(k => k == "APPDATA" ? @"C:\R" : null, _ => false, _ => null).Find(Sim.MSFS2020));
            Eq(null, SimLocator.ParseInstalledPackagesPath("Foo \"bar\"\nBaz"));
            Eq("E:\\x y", SimLocator.ParseInstalledPackagesPath("A 1\r\ninstalledpackagespath \"E:\\x y\"\r\n"));
        });
    }
}
