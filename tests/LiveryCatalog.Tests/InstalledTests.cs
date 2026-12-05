using LiveryCatalog.Core;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;
using LiveryCatalog.Core.Services;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class InstalledTests
{
    private sealed class NoUi : IHostUi
    {
        public Task<string?> PickFolderAsync(Sim sim) => Task.FromResult<string?>(null);
        public void OpenUrl(string url) { }
        public void WindowCommand(string c) { }
    }

    private sealed class Rig : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-test-" + Guid.NewGuid().ToString("N"));
        public string Community => Path.Combine(Root, "Packages", "Community");
        public SettingsService Settings; public InstallRegistry Registry; public InstalledService Svc;
        public List<(Sim sim, string folder, long size)> Sizes = new();
        public Rig()
        {
            Directory.CreateDirectory(Community);
            Settings = new SettingsService(new JsonStore<StoredSettings>(Path.Combine(Root, "app", "s.json")), new SimLocator(_ => null, _ => false, _ => null), new NoUi());
            Settings.SetPath(Sim.MSFS2024, Community);
            Registry = new InstallRegistry(Path.Combine(Root, "app", "i.json"));
            Svc = new InstalledService(Settings, Registry) { SizeReady = (s, f, z) => { lock (Sizes) Sizes.Add((s, f, z)); } };
        }
        public void Pkg(string name, int bytes)
        {
            var d = Path.Combine(Community, name); Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "manifest.json"), "{\"title\":\"" + name + "\"}");
            File.WriteAllBytes(Path.Combine(d, "data.bin"), new byte[bytes]);
        }
        public bool WaitSizes(int count) { for (var i = 0; i < 200; i++) { lock (Sizes) if (Sizes.Count >= count) return true; Thread.Sleep(25); } return false; }
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    public static void Register()
    {
        Test("Installed: список приходит сразу без размеров, размеры догоняют событиями", () =>
        {
            using var r = new Rig();
            r.Pkg("a", 1000); r.Pkg("b", 2000);
            var list = r.Svc.ListAsync().GetAwaiter().GetResult();
            Eq(2, list.Length);
            True(list.All(p => p.SizeBytes == CommunityFolder.UnknownSize), "размер сразу не считается");
            True(r.WaitSizes(2), "размеры должны прийти");
            lock (r.Sizes)
            {
                var a = r.Sizes.Single(x => x.folder == "a"); var b = r.Sizes.Single(x => x.folder == "b");
                Eq(Sim.MSFS2024, a.sim);
                True(a.size >= 1000 && a.size < 1100, a.size.ToString()); True(b.size >= 2000 && b.size < 2100, b.size.ToString());
            }
        });

        Test("Installed: второй вызов берёт посчитанное из памяти и новых событий не шлёт", () =>
        {
            using var r = new Rig();
            r.Pkg("a", 500);
            r.Svc.ListAsync().GetAwaiter().GetResult(); True(r.WaitSizes(1));
            var again = r.Svc.ListAsync().GetAwaiter().GetResult();
            True(again[0].SizeBytes >= 500, again[0].SizeBytes.ToString());
            Thread.Sleep(150); lock (r.Sizes) Eq(1, r.Sizes.Count);
        });

        Test("Installed: папку заменили (новое время изменения) — размер считается заново", () =>
        {
            using var r = new Rig();
            r.Pkg("a", 500);
            Directory.SetLastWriteTimeUtc(Path.Combine(r.Community, "a"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            r.Svc.ListAsync().GetAwaiter().GetResult(); True(r.WaitSizes(1));
            File.WriteAllBytes(Path.Combine(r.Community, "a", "data.bin"), new byte[5000]);
            Directory.SetLastWriteTimeUtc(Path.Combine(r.Community, "a"), new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc));
            var list = r.Svc.ListAsync().GetAwaiter().GetResult();
            Eq(CommunityFolder.UnknownSize, list[0].SizeBytes);
            True(r.WaitSizes(2)); lock (r.Sizes) True(r.Sizes[^1].size >= 5000);
        });

        Test("Installed: папки без manifest.json в список не попадают, пустой Community — пустой список", () =>
        {
            using var r = new Rig();
            Directory.CreateDirectory(Path.Combine(r.Community, "not-a-package"));
            Eq(0, r.Svc.ListAsync().GetAwaiter().GetResult().Length);
        });

        Test("Installed: старый синхронный режим List по-прежнему считает размеры", () =>
        {
            using var r = new Rig(); r.Pkg("a", 700);
            var l = CommunityFolder.List(Sim.MSFS2024, r.Community, r.Registry);
            True(l[0].SizeBytes >= 700);
        });
    }
}
