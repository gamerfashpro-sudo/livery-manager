using System.IO.Compression;
using System.Net;
using System.Text.Json;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Bridge;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;
using LiveryCatalog.Core.Services;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class DownloadTests
{
    private sealed class NoUi : IHostUi
    {
        public Task<string?> PickFolderAsync(Sim sim) => Task.FromResult<string?>(null);
        public void OpenUrl(string url) { }
        public void WindowCommand(string c) { }
    }

    private sealed class FakeSource : IDownloadSource
    {
        public Func<string, int, byte[]> Content = (_, _) => throw new InvalidOperationException();
        public Func<string, int, Task>? BeforeResolve;
        public Func<CancellationToken, Task>? DuringFetch;
        public List<string> Resolved = new();
        public int ActiveFetches, MaxActiveFetches;
        public async Task<DownloadTicket> ResolveAsync(string addonId, int fileId, CancellationToken ct)
        {
            if (BeforeResolve != null) await BeforeResolve(addonId, fileId);
            lock (Resolved) Resolved.Add($"{addonId}/{fileId}");
            return new DownloadTicket($"https://cdn/{addonId}/{fileId}", null);
        }
        public async Task FetchAsync(DownloadTicket t, string dest, IProgress<(long, long?)> progress, CancellationToken ct)
        {
            var now = Interlocked.Increment(ref ActiveFetches);
            lock (this) MaxActiveFetches = Math.Max(MaxActiveFetches, now);
            try
            {
                var parts = t.Url.Split('/'); var data = Content(parts[^2], int.Parse(parts[^1]));
                progress.Report((data.Length / 2, data.Length));
                if (DuringFetch != null) await DuringFetch(ct);
                await File.WriteAllBytesAsync(dest, data, ct);
                progress.Report((data.Length, data.Length));
            }
            finally { Interlocked.Decrement(ref ActiveFetches); }
        }
    }

    private sealed class FakeBrowser : IBrowserDownloader
    {
        public Func<string, byte[]> Content = _ => throw new InvalidOperationException();
        public Func<CancellationToken, Task>? During;
        public List<string> Pages = new(); public int Active, MaxActive;
        public List<bool> AutoClicks = new(); public List<string> Warmed = new();
        public void Warm(string pageUrl) { lock (Warmed) Warmed.Add(pageUrl); }
        public async Task<BrowserFile> DownloadAsync(string pageUrl, string destDir, string hint, IProgress<(long, long?)> progress, CancellationToken ct, bool autoClick = false)
        {
            lock (AutoClicks) AutoClicks.Add(autoClick);
            var now = Interlocked.Increment(ref Active); lock (this) MaxActive = Math.Max(MaxActive, now);
            try
            {
                lock (Pages) Pages.Add(pageUrl);
                if (During != null) await During(ct);
                var data = Content(pageUrl);
                var path = Path.Combine(destDir, "site-" + Guid.NewGuid().ToString("N") + ".bin");
                await File.WriteAllBytesAsync(path, data, ct);
                progress.Report((data.Length, data.Length));
                return new BrowserFile(path, "FromSite.zip");
            }
            finally { Interlocked.Decrement(ref Active); }
        }
    }

    private sealed class RarFake : IArchiveExtractor
    {
        public int Calls; public bool IsAvailable => true; public string Name => "fake";
        public void Extract(string archive, string outDir, CancellationToken ct)
        {
            Calls++; Directory.CreateDirectory(Path.Combine(outDir, "pk"));
            File.WriteAllText(Path.Combine(outDir, "pk", "manifest.json"), "{\"content_type\":\"LIVERY\",\"title\":\"T\",\"package_version\":\"1.0.0\",\"creator\":\"c\"}");
            File.WriteAllText(Path.Combine(outDir, "pk", "layout.json"), "{}");
        }
    }

    private sealed class Rig : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-test-" + Guid.NewGuid().ToString("N"));
        public string Community24 => Path.Combine(Root, "MSFS24", "Packages", "Community");
        public string Community20 => Path.Combine(Root, "MSFS20", "Packages", "Community");
        public FakeSource Source = new();
        public SettingsService Settings; public InstallRegistry Registry; public DownloadManager Mgr;
        public List<(string id, string kind, double? pct, string? msg)> Events = new();

        public string Saved => Path.Combine(Root, "Downloads", "Livery Catalog");
        public Rig(int maxParallel = 2, IBrowserDownloader? browser = null, IPtpExtractor? ptp = null, Func<AddonCard, CancellationToken, Task<string?>>? description = null, IArchiveExtractor? archives = null)
        {
            Directory.CreateDirectory(Community24); Directory.CreateDirectory(Community20);
            Settings = new SettingsService(new JsonStore<StoredSettings>(Path.Combine(Root, "app", "settings.json")), new SimLocator(_ => null, _ => false, _ => null), new NoUi(), systemDownloads: () => Path.Combine(Root, "Downloads"));
            Settings.SetPath(Sim.MSFS2024, Community24); Settings.SetPath(Sim.MSFS2020, Community20);
            Registry = new InstallRegistry(Path.Combine(Root, "app", "installed.json"));
            Mgr = new DownloadManager(Source, new PackageInstaller(), Registry, Settings,
                (id, st, _) => { lock (Events) { Events.Add((id, st.Kind, st.Percent, st.Message)); All.Add((id, st)); } },
                Path.Combine(Root, "tmp"), maxParallel: maxParallel, browser: browser, ptp: ptp, description: description, archives: archives);
        }

        public static byte[] Zip(params (string name, string content)[] files)
        {
            using var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var (n, c) in files) { var e = z.CreateEntry(n); using var w = new StreamWriter(e.Open()); w.Write(c); }
            return ms.ToArray();
        }
        public static byte[] Pkg(string folder, string title = "x") =>
            Zip(($"{folder}/manifest.json", $"{{\"title\":\"{title}\"}}"), ($"{folder}/layout.json", "{}"), ($"{folder}/a.txt", "a"));

        public List<(string id, DownloadState st)> All = new();
        public DownloadState Last(string id) { lock (Events) return All.Last(x => x.id == id).st; }
        public string[] Kinds(string id) { lock (Events) return Events.Where(e => e.id == id).Select(e => e.kind).ToArray(); }
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private static AddonCard Card(string id, string title = "Livery A", string version = "1.0") => new(
        id, "slug-" + id, title, "Author", "https://x/t.jpg", new[] { Sim.MSFS2024 }, CardCategory.Livery, "A320",
        10, 4.5, 3, 1000, version, false, false, "2025-01-01T00:00:00Z");

    private static void Wait(Rig r) => r.Mgr.WhenIdle().GetAwaiter().GetResult();

    public static void Register()
    {
        Test("Download: успех — очередь, загрузка, распаковка, установлено; папка и запись в реестре", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Pkg("livery-a");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024);
            Wait(r);
            var kinds = r.Kinds("1");
            Eq("queued", kinds[0]); Eq("installed", kinds[^1]);
            True(kinds.Contains("downloading") && kinds.Contains("extracting"), string.Join(",", kinds));
            True(File.Exists(Path.Combine(r.Community24, "livery-a", "manifest.json")));
            var e = r.Registry.FindByAddon(Sim.MSFS2024, "1");
            True(e != null, "запись в реестре"); Eq("livery-a", e!.Folder); Eq("1.0", e.Version);
            True(!Directory.Exists(Path.Combine(r.Root, "tmp")) || !Directory.GetFileSystemEntries(Path.Combine(r.Root, "tmp")).Any(), "временные файлы убраны");
        });

        Test("Download: прогресс идёт вверх и не превышает 100", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Pkg("p");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var pcts = r.Events.Where(e => e.kind == "downloading").Select(e => e.pct!.Value).ToArray();
            True(pcts.Length > 0 && pcts.All(p => p is >= 0 and <= 100), string.Join(",", pcts));
            True(pcts.SequenceEqual(pcts.OrderBy(x => x)), "не убывает");
        });

        Test("Download: два файла — оба ставятся, процент делится между ними, в реестре оба id файлов", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, f) => Rig.Pkg(f == 0 ? "main-pack" : "config-pack");
            r.Mgr.Start("5", Card("5"), new[] { 0, 2 }, Sim.MSFS2024); Wait(r);
            Eq("installed", r.Kinds("5")[^1]);
            True(Directory.Exists(Path.Combine(r.Community24, "main-pack")) && Directory.Exists(Path.Combine(r.Community24, "config-pack")));
            var e = r.Registry.Find(Sim.MSFS2024, "config-pack")!;
            Seq(new[] { 0, 2 }, e.FileIds);
            var p = r.Events.Where(x => x.kind == "downloading").Select(x => x.pct!.Value).ToArray();
            True(p.Any(v => v <= 50) && p.Any(v => v > 50), "второй файл идёт во второй половине шкалы: " + string.Join(",", p));
            Seq(new[] { "0", "2" }, r.Source.Resolved.Select(s => s.Split('/')[1]));
        });

        Test("Download: ставит в Community выбранного симулятора", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Pkg("only20");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2020); Wait(r);
            True(Directory.Exists(Path.Combine(r.Community20, "only20")) && !Directory.Exists(Path.Combine(r.Community24, "only20")));
            Eq(Sim.MSFS2020, r.Registry.FindByAddon(Sim.MSFS2020, "1")!.Sim);
        });

        Test("Download: не архив — ошибка с понятным текстом, ничего не установлено, временные файлы убраны", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => System.Text.Encoding.UTF8.GetBytes("<html>login</html>");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var last = r.Events.Last(); Eq("error", last.kind);
            True(last.msg!.Contains("ZIP"), last.msg);
            Eq(0, Directory.GetDirectories(r.Community24).Length);
            Eq(0, r.Registry.All().Count);
        });

        Test("Download: нет пути Community — ошибка, а не падение", () =>
        {
            using var r = new Rig();
            r.Settings.SetPath(Sim.MSFS2020, null);
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2020); Wait(r);
            Eq("error", r.Events.Last().kind);
            True(r.Events.Last().msg!.Contains("Community"));
            Eq(0, r.Source.Resolved.Count, "до сайта дело не дошло");
        });

        Test("Download: сайт отказал (Premium) — текст ошибки из ответа сайта", () =>
        {
            using var r = new Rig();
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.premium");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            True(r.Events.Last().msg!.Contains("подписк"), r.Events.Last().msg);
        });

        Test("Download: ошибка сети — текст из ErrorText, повтор после ошибки разрешён и проходит", () =>
        {
            using var r = new Rig();
            var fail = true;
            r.Source.BeforeResolve = (_, _) => fail ? throw new HttpRequestException("x", null, HttpStatusCode.ServiceUnavailable) : Task.CompletedTask;
            r.Source.Content = (_, _) => Rig.Pkg("p");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            True(r.Events.Last().msg!.Contains("503"), r.Events.Last().msg);
            fail = false;
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            Eq("installed", r.Events.Last().kind);
        });

        Test("Download: отмена во время загрузки — idle, ничего не установлено, без хвостов", () =>
        {
            using var r = new Rig();
            var started = new TaskCompletionSource();
            r.Source.Content = (_, _) => Rig.Pkg("p");
            r.Source.DuringFetch = async ct => { started.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); };
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024);
            started.Task.GetAwaiter().GetResult();
            r.Mgr.Cancel("1"); Wait(r);
            Eq("idle", r.Events.Last().kind);
            Eq(0, Directory.GetDirectories(r.Community24).Length);
            Eq(0, r.Mgr.States().Length, "отменённая загрузка не висит в списке");
        });

        Test("Download: CancelAll останавливает все идущие загрузки", () =>
        {
            using var r = new Rig(maxParallel: 3);
            var started = new CountdownEvent(3);
            r.Source.Content = (id, _) => Rig.Pkg("p" + id);
            r.Source.DuringFetch = async ct => { started.Signal(); await Task.Delay(Timeout.Infinite, ct); };
            for (var i = 1; i <= 3; i++) r.Mgr.Start(i.ToString(), Card(i.ToString()), new[] { 0 }, Sim.MSFS2024);
            started.Wait(TimeSpan.FromSeconds(10));
            r.Mgr.CancelAll(); Wait(r);
            for (var i = 1; i <= 3; i++) Eq("idle", r.Kinds(i.ToString())[^1]);
            Eq(0, Directory.GetDirectories(r.Community24).Length);
        });

        Test("Download: повторный Start для идущей загрузки игнорируется", () =>
        {
            using var r = new Rig();
            var gate = new TaskCompletionSource();
            r.Source.Content = (_, _) => Rig.Pkg("p");
            r.Source.DuringFetch = _ => gate.Task;
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024);
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024);
            gate.SetResult(); Wait(r);
            Eq(1, r.Source.Resolved.Count);
        });

        Test("Download: одновременно качается не больше заданного числа файлов", () =>
        {
            using var r = new Rig(maxParallel: 2);
            r.Source.Content = (id, _) => Rig.Pkg("p" + id);
            r.Source.DuringFetch = ct => Task.Delay(120, ct);
            for (var i = 1; i <= 5; i++) r.Mgr.Start(i.ToString(), Card(i.ToString()), new[] { 0 }, Sim.MSFS2024);
            Wait(r);
            Eq(2, r.Source.MaxActiveFetches);
            for (var i = 1; i <= 5; i++) Eq("installed", r.Kinds(i.ToString())[^1]);
        });

        Test("Download: пустой выбор файлов — ошибка", () =>
        {
            using var r = new Rig();
            r.Mgr.Start("1", Card("1"), Array.Empty<int>(), Sim.MSFS2024);
            Eq("error", r.Events.Last().kind);
        });

        Test("Download: States — активные и упавшие в этой сессии", () =>
        {
            using var r = new Rig();
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.premium");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var s = r.Mgr.States().Single(); Eq("error", s.State.Kind); Eq("1", s.Card.Id);
        });

        Test("Download: NoteCards — аддон только в Загрузках не «Установлен», но о новой версии сообщаем", () =>
        {
            using var r = new Rig();
            Directory.CreateDirectory(r.Saved);
            var dir = Path.Combine(r.Saved, "Tool"); Directory.CreateDirectory(dir);
            r.Registry.UpsertSaved(new SavedEntry("1", Sim.MSFS2024, "Tool", "1.0", "x", new[] { 0 }, dir));
            var seen = new List<(string, string)>();
            var mgr = new DownloadManager(r.Source, new PackageInstaller(), r.Registry, r.Settings, (id, st, _) => seen.Add((id, st.Kind)), Path.Combine(r.Root, "tmp"));
            mgr.NoteCards(new[] { Card("1", version: "1.0") });
            Eq(0, seen.Count, "та же версия — без «Установлено»");
            mgr.NoteCards(new[] { Card("1", version: "1.1") });
            Seq(new[] { ("1", "updateAvailable") }, seen);
            Directory.Delete(dir);
            seen.Clear(); var mgr2 = new DownloadManager(r.Source, new PackageInstaller(), r.Registry, r.Settings, (id, st, _) => seen.Add((id, st.Kind)), Path.Combine(r.Root, "tmp"));
            mgr2.NoteCards(new[] { Card("1", version: "1.1") });
            Eq(0, seen.Count, "папку убрали вручную — обновление не предлагаем");
        });

        Test("Download: NoteCards — установленный аддон помечается «Установлено», с другой версией «Есть обновление»", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Pkg("livery-a");
            r.Mgr.Start("1", Card("1", version: "1.0"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            r.Events.Clear();

            r.Mgr.NoteCards(new[] { Card("1", version: "1.0"), Card("2") });
            Eq(0, r.Events.Count, "эту загрузку интерфейс уже видел как «установлено», повторять незачем");

            // Новый запуск приложения: заданий нет, а в реестре аддон есть — интерфейс узнаёт об этом из каталога
            var fresh = new List<(string, string)>();
            var mgr2 = new DownloadManager(r.Source, new PackageInstaller(), r.Registry, r.Settings, (id, st, _) => fresh.Add((id, st.Kind)), Path.Combine(r.Root, "tmp"));
            mgr2.NoteCards(new[] { Card("1", version: "1.0"), Card("2") });
            Seq(new[] { ("1", "installed") }, fresh);

            r.Events.Clear();
            r.Mgr.NoteCards(new[] { Card("1", version: "1.1") });
            Eq("updateAvailable", r.Kinds("1").Single());

            r.Events.Clear();
            r.Mgr.NoteCards(new[] { Card("1", version: "1.1") });
            Eq(0, r.Events.Count, "без изменений событие не повторяется");
        });

        Test("Download: NoteCards — папку удалили вручную, значит не установлено", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Pkg("livery-a");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            Directory.Delete(Path.Combine(r.Community24, "livery-a"), true);
            r.Events.Clear();
            r.Mgr.NoteCards(new[] { Card("1") });
            Eq("idle", r.Kinds("1").Single(), "интерфейс должен узнать, что «Установлено» больше неверно");
            Eq(0, r.Mgr.States().Length);
        });

        Test("Мост: download.start → события download.state и downloads.states", () =>
        {
            using var r = new Rig();
            var posted = new List<string>();
            var router = new LiveryCatalog.Core.Bridge.BridgeRouter(m => { lock (posted) posted.Add(m); }, _ => { });
            r.Source.Content = (_, _) => Rig.Pkg("livery-a");
            var mgr = new DownloadManager(r.Source, new PackageInstaller(), r.Registry, r.Settings,
                LiveryCatalog.Core.Bridge.BridgeWiring.StateEmitter(router), Path.Combine(r.Root, "tmp"));
            LiveryCatalog.Core.Bridge.BridgeWiring.RegisterDownloads(router, mgr);

            var card = JsonSerializer.Serialize(Card("7"), Json.Options);
            router.HandleAsync($"{{\"type\":\"download.start\",\"payload\":{{\"id\":\"7\",\"card\":{card},\"fileIds\":[0],\"sim\":\"MSFS2024\"}}}}").GetAwaiter().GetResult();
            mgr.WhenIdle().GetAwaiter().GetResult();

            JsonElement[] ev; lock (posted) ev = posted.Select(p => JsonDocument.Parse(p).RootElement.Clone()).ToArray();
            True(ev.All(e => e.GetProperty("type").GetString() == "download.state"), "только события");
            var last = ev[^1].GetProperty("payload");
            Eq("7", last.GetProperty("id").GetString()); Eq("installed", last.GetProperty("state").GetProperty("kind").GetString());
            Eq("Livery A", last.GetProperty("card").GetProperty("title").GetString());
            True(ev[0].GetProperty("payload").GetProperty("state").GetProperty("kind").GetString() == "queued");

            router.HandleAsync("{\"type\":\"downloads.states\",\"id\":\"q\"}").GetAwaiter().GetResult();
            var resp = JsonDocument.Parse(posted[^1]).RootElement;
            True(resp.GetProperty("ok").GetBoolean()); Eq(1, resp.GetProperty("payload").GetArrayLength());
        });

        Test("DownloadResponse: ссылка, Premium, ошибка, captcha, мусор", () =>
        {
            JsonElement J(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }
            Eq("https://cdn.x/f.zip", DownloadResponse.Parse(J("{\"url\":\"https://cdn.x/f.zip\"}")).Url);
            Eq("https://cdn.x/f.zip", DownloadResponse.Parse(J("{\"data\":{\"url\":\"https://cdn.x/f.zip\"}}")).Url);
            Throws<UserException>(() => DownloadResponse.Parse(J("{\"upSellModal\":true}")), "подписк");
            Throws<UserException>(() => DownloadResponse.Parse(J("{\"upsellModal\":{\"x\":1}}")), "подписк");
            Eq("dl.captcha", Code(() => DownloadResponse.Parse(J("{\"error\":\"Turnstile token required\"}"))));
            Eq("dl.refused", Code(() => DownloadResponse.Parse(J("{\"message\":\"nope\"}"))));
            Eq("dl.noUrl", Code(() => DownloadResponse.Parse(J("{}"))));
            Eq("dl.noUrl", Code(() => DownloadResponse.Parse(J("{\"url\":\"javascript:alert(1)\"}"))));
            Eq("dl.noUrl", Code(() => DownloadResponse.Parse(J("{\"url\":\"file:///c:/x\"}"))));
            Eq("dl.noUrl", Code(() => DownloadResponse.Parse(J("[]"))));
            Eq("dl.noUrl", Code(() => DownloadResponse.Parse(J("{\"upSellModal\":false,\"url\":\"\"}"))));
        });

        Test("HttpFileFetcher: качает по сети с прогрессом; HTML и ошибки HTTP отклоняются; обрыв виден", () =>
        {
            using var listener = new HttpListener();
            var port = Random.Shared.Next(20000, 40000);
            listener.Prefixes.Add($"http://127.0.0.1:{port}/"); listener.Start();
            var payload = new byte[300_000]; Random.Shared.NextBytes(payload);
            var serve = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    HttpListenerContext c; try { c = await listener.GetContextAsync(); } catch { return; }
                    var path = c.Request.Url!.AbsolutePath;
                    if (path == "/ok") { c.Response.ContentLength64 = payload.Length; await c.Response.OutputStream.WriteAsync(payload); }
                    else if (path == "/html") { c.Response.ContentType = "text/html"; await c.Response.OutputStream.WriteAsync("<html/>"u8.ToArray()); }
                    else if (path == "/cut") { c.Response.ContentLength64 = payload.Length; await c.Response.OutputStream.WriteAsync(payload.AsMemory(0, 1000)); c.Response.Abort(); continue; }
                    else c.Response.StatusCode = 403;
                    c.Response.Close();
                }
            });
            try
            {
                var f = new HttpFileFetcher(new HttpClient(), retryDelays: new[] { TimeSpan.Zero });
                var dest = Path.Combine(Path.GetTempPath(), "lc-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var last = (0L, (long?)null);
                    f.FetchAsync($"http://127.0.0.1:{port}/ok", dest, new Progress0<(long, long?)>(p => last = p), default).GetAwaiter().GetResult();
                    Eq(payload.Length, (int)new FileInfo(dest).Length); Eq(payload.Length, (int)last.Item1); Eq((long?)payload.Length, last.Item2);
                    True(File.ReadAllBytes(dest).AsSpan().SequenceEqual(payload), "содержимое совпало");
                    Eq("dl.htmlInstead", Code(() => f.FetchAsync($"http://127.0.0.1:{port}/html", dest, new Progress0<(long, long?)>(_ => { }), default).GetAwaiter().GetResult()));
                    Throws<HttpRequestException>(() => f.FetchAsync($"http://127.0.0.1:{port}/403", dest, new Progress0<(long, long?)>(_ => { }), default).GetAwaiter().GetResult(), "403");
                    var cut = false;
                    try { f.FetchAsync($"http://127.0.0.1:{port}/cut", dest, new Progress0<(long, long?)>(_ => { }), default).GetAwaiter().GetResult(); }
                    catch (Exception e) when (e is IOException or HttpRequestException) { cut = true; }
                    True(cut, "обрыв соединения не должен выглядеть как успех");
                }
                finally { try { File.Delete(dest); } catch { } }
            }
            finally { listener.Stop(); }
        });

        Test("Download: установщик .exe — состояние saved, файлы в Загрузках, Community и реестр пусты", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Zip(("Setup.exe", "MZ"), ("readme.txt", "r"));
            r.Mgr.Start("9", Card("9", "Cool Tool"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("9");
            Eq("saved", st.Kind); True(st.Path != null && st.Path.StartsWith(r.Saved) && File.Exists(Path.Combine(st.Path, "Setup.exe")), st.Path ?? "");
            True(!string.IsNullOrEmpty(st.Message), "объяснение причины");
            Eq(0, Directory.GetDirectories(r.Community24).Length); True(r.Registry.FindByAddon(Sim.MSFS2024, "9") == null, "в реестре пусто");
        });

        Test("Download: пакеты и установщик в одном архиве — saved: всё в одной папке в Загрузках, Community пуст", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Zip(("pkg/manifest.json", "{\"title\":\"x\"}"), ("pkg/layout.json", "{}"), ("install.bat", "@echo off"));
            r.Mgr.Start("9", Card("9"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("9");
            Eq("saved", st.Kind); True(st.Path != null && File.Exists(Path.Combine(st.Path, "install.bat")) && File.Exists(Path.Combine(st.Path, "pkg", "manifest.json")), st.Path ?? "");
            True(!Directory.Exists(Path.Combine(r.Community24, "pkg")), "в Community ничего");
        });

        Test("Download: описание сайта говорит «скопируйте в Community» — пакет в Community, установщик в Загрузках", () =>
        {
            using var r = new Rig(description: (_, _) => Task.FromResult<string?>("<p>Copy the folder into your Community folder.</p>"));
            r.Source.Content = (_, _) => Rig.Zip(("pkg/manifest.json", "{\"title\":\"x\"}"), ("pkg/layout.json", "{}"), ("Tool/t.exe", "MZ"));
            r.Mgr.Start("9", Card("9"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("9");
            Eq("installed", st.Kind); True(st.Path != null && File.Exists(Path.Combine(st.Path, "t.exe")), st.Path ?? "");
            True(Directory.Exists(Path.Combine(r.Community24, "pkg")));
        });

        Test("Download: описание не читается (ошибка сайта) — решение по содержимому архива, загрузка не падает", () =>
        {
            using var r = new Rig(description: (_, _) => throw new HttpRequestException("503"));
            r.Source.Content = (_, _) => Rig.Zip(("pkg/manifest.json", "{\"title\":\"x\"}"), ("pkg/layout.json", "{}"), ("install.bat", "x"));
            r.Mgr.Start("9", Card("9"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            Eq("saved", r.Last("9").Kind);
        });

        Test("Download: два файла — один пакет, второй установщик: installed и путь в Загрузки", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, f) => f == 0 ? Rig.Pkg("pk") : Rig.Zip(("Setup.exe", "MZ"));
            r.Mgr.Start("9", Card("9"), new[] { 0, 1 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("9"); Eq("installed", st.Kind); True(st.Path != null, "путь");
            True(Directory.Exists(Path.Combine(r.Community24, "pk")));
        });

        Test("Download: ливрея PMDG в zip — «Установлено» с путём к пакету-компаньону, реестр не трогается", () =>
        {
            using var r = new Rig();
            var rel = "SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/x/";
            var comp = Path.Combine(r.Community24, "pmdg-aircraft-77w-liveries", "SimObjects", "Airplanes", "PMDG 777-300ER"); Directory.CreateDirectory(comp);
            r.Source.Content = (_, _) => Rig.Zip((rel + "texture.cfg", "c"), (rel + "a.png", "p"));
            r.Mgr.Start("9", Card("9"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("9");
            Eq("installed", st.Kind); Eq(Path.Combine(r.Community24, "pmdg-aircraft-77w-liveries"), st.Path); True(st.Message!.Contains("pmdg-aircraft-77w-liveries"), st.Message);
            True(r.Registry.FindByAddon(Sim.MSFS2024, "9") == null, "общий пакет в реестр не пишем, иначе «удалить» снесло бы все ливреи");
            True(File.Exists(Path.Combine(r.Community24, "pmdg-aircraft-77w-liveries", "layout.json")));
        });

        Test("Download: сайт просит проверку — открывается окно, файл оттуда ставится как обычный", () =>
        {
            var browser = new FakeBrowser { Content = _ => Rig.Pkg("from-site") };
            using var r = new Rig(browser: browser);
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.captcha");
            r.Mgr.Start("7", Card("7"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var kinds = r.Kinds("7");
            Eq("installed", kinds[^1]); True(kinds.Contains("waitingSite"), string.Join(",", kinds));
            True(Array.IndexOf(kinds, "waitingSite") < Array.IndexOf(kinds, "extracting"), "ожидание до распаковки");
            Eq("https://flightsim.to/addon/7/slug-7", browser.Pages.Single());
            True(Directory.Exists(Path.Combine(r.Community24, "from-site")));
            True(r.All.First(x => x.st.Kind == "waitingSite").st.Message!.Length > 10, "подсказка пользователю");
        });

        Test("Download: после требования проверки следующая загрузка не спрашивает API, а сразу открывает страницу; автонажатие только для основного файла", () =>
        {
            var browser = new FakeBrowser { Content = _ => Rig.Pkg("from-site") };
            using var r = new Rig(browser: browser);
            var asked = 0;
            r.Source.BeforeResolve = (_, _) => { Interlocked.Increment(ref asked); throw new UserException("dl.captcha"); };
            r.Mgr.Start("7", Card("7"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            r.Mgr.Start("8", Card("8"), new[] { 0, 1 }, Sim.MSFS2024); Wait(r);
            Eq(1, asked, "API спросили один раз, дальше сразу окно");
            Eq(3, browser.Pages.Count);
            Seq(new[] { true, true, false }, browser.AutoClicks); // файл 0 — нажимаем сами, файл 1 — нет: на странице можно задеть не ту кнопку
            Eq("installed", r.Last("8").Kind);
        });

        Test("Download: прогрев страницы — только для известной бесплатной карточки, без окна и при ошибке ничего не ломает", () =>
        {
            var browser = new FakeBrowser();
            using var r = new Rig(browser: browser);
            r.Mgr.NoteCards(new[] { Card("1"), Card("2") with { IsPremium = true } });
            r.Mgr.Prewarm("1"); r.Mgr.Prewarm("2"); r.Mgr.Prewarm("нет такой");
            Seq(new[] { "https://flightsim.to/addon/1/slug-1" }, browser.Warmed);
            using var r2 = new Rig(); r2.Mgr.NoteCards(new[] { Card("1") }); r2.Mgr.Prewarm("1"); // без окна сайта
        });

        Test("Download: ливрея PMDG — файлы запоминаются, в «Установленном» отдельная строка, удаление убирает только её", () =>
        {
            using var r = new Rig();
            var pkg = Path.Combine(r.Community24, "pmdg-aircraft-77w-liveries");
            var old = Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "old");
            Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(old, "t.cfg"), "o");
            File.WriteAllText(Path.Combine(pkg, "layout.json"), "{\"content\":[{\"path\":\"SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/old/t.cfg\",\"size\":1,\"date\":1}]}");
            r.Source.Content = (_, _) => Rig.Zip(("SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/new/a.cfg", "1"), ("SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/new/b.dds", "22"));
            r.Mgr.Start("9", Card("9"), new[] { 0 }, Sim.MSFS2024); Wait(r);

            var entry = r.Registry.AllPmdg().Single();
            Eq("9", entry.AddonId); Eq(2, entry.Files.Length); True(entry.Files.All(f => f.Package == "pmdg-aircraft-77w-liveries"));
            var svc = new InstalledService(r.Settings, r.Registry);
            var row = svc.ListAsync().GetAwaiter().GetResult().Single(p => p.Folder == "pmdg:9");
            Eq("Livery A", row.Title); Eq(3L, row.SizeBytes); Eq("9", row.AddonId);
            True(svc.InstalledByAddon().ContainsKey("9"), "карточка увидит «Установлено»");

            svc.RemoveAsync("pmdg:9", Sim.MSFS2024).GetAwaiter().GetResult();
            var fresh = Path.Combine(pkg, "SimObjects", "Airplanes", "PMDG 777-300ER", "liveries", "pmdg", "new");
            True(!Directory.Exists(fresh), "новая ливрея и её пустая папка убраны");
            True(File.Exists(Path.Combine(old, "t.cfg")), "чужая ливрея на месте");
            var paths = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(pkg, "layout.json")))!["content"]!.AsArray().Select(n => n!["path"]!.GetValue<string>()).ToList();
            Seq(new[] { "SimObjects/Airplanes/PMDG 777-300ER/liveries/pmdg/old/t.cfg" }, paths);
            Eq(0, r.Registry.AllPmdg().Count);
            True(svc.ListAsync().GetAwaiter().GetResult().All(p => p.Folder != "pmdg:9"));
        });

        Test("Download: RAR от сайта распаковывается переданным распаковщиком и ставится как обычный пакет", () =>
        {
            var x = new RarFake();
            using var r = new Rig(archives: x);
            r.Source.Content = (_, _) => new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0, 0, 1, 2, 3 };
            r.Mgr.Start("9", Card("9"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            Eq(1, x.Calls); Eq("installed", r.Events.Last(e => e.id == "9").kind);
            Eq(1, Directory.GetDirectories(r.Community24).Length);
            Eq(1, r.Registry.All().Count);
        });

        Test("Download: папка в Загрузках запоминается, видна строкой «downloads» и удаляется, Community не трогается", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Zip(("pkg/manifest.json", "{\"title\":\"x\"}"), ("pkg/layout.json", "{}"), ("install.bat", "@echo off"));
            r.Mgr.Start("5", Card("5"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var entry = r.Registry.AllSaved().Single();
            Eq("5", entry.AddonId); Eq(Sim.MSFS2024, entry.Sim); True(Directory.Exists(entry.Path), entry.Path);
            // чужая папка рядом с нашей лежит и должна уцелеть
            var foreign = Path.Combine(r.Saved, "foreign"); Directory.CreateDirectory(foreign); File.WriteAllText(Path.Combine(foreign, "keep.txt"), "k");
            File.WriteAllText(Path.Combine(r.Community24, "keep.txt"), "k");

            var svc = new InstalledService(r.Settings, r.Registry);
            var row = svc.ListAsync().GetAwaiter().GetResult().Single(p => p.Kind == "downloads");
            Eq("5", row.AddonId); Eq(DownloadsFolder.Prefix + Path.GetFileName(entry.Path), row.Folder);

            svc.RemoveAsync(row.Folder, Sim.MSFS2024).GetAwaiter().GetResult();
            True(!Directory.Exists(entry.Path), "папка аддона убрана");
            True(File.Exists(Path.Combine(foreign, "keep.txt")), "чужая папка в Загрузках цела");
            True(File.Exists(Path.Combine(r.Community24, "keep.txt")), "Community цел");
            Eq(0, r.Registry.AllSaved().Count);
            True(svc.ListAsync().GetAwaiter().GetResult().All(p => p.Kind != "downloads"));
        });

        Test("Download: удаление из Загрузок отклоняет чужие имена и записи вне папки Загрузок", () =>
        {
            using var r = new Rig();
            Directory.CreateDirectory(r.Saved);
            var outside = Path.Combine(r.Root, "outside"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "x.txt"), "x");
            var foreign = Path.Combine(r.Saved, "foreign"); Directory.CreateDirectory(foreign);
            r.Registry.UpsertSaved(new SavedEntry("1", Sim.MSFS2024, "Out", "1", "t", new[] { 0 }, outside));
            var svc = new InstalledService(r.Settings, r.Registry);
            foreach (var bad in new[] { "saved:..", "saved:", "saved:a/b", "saved:a\\b", "saved:C:x", "saved:foreign", "saved:outside" })
            {
                try { svc.RemoveAsync(bad, Sim.MSFS2024).GetAwaiter().GetResult(); throw new Exception("не отклонено: " + bad); }
                catch (UserException) { }
            }
            True(Directory.Exists(outside) && Directory.Exists(foreign), "ничего не удалено");
            True(svc.ListAsync().GetAwaiter().GetResult().All(p => p.Kind != "downloads"), "запись вне Загрузок не показывается");
        });

        Test("Registry: записи Загрузок переживают перезапуск, тот же путь заменяется, а не дублируется; битый файл не ломает запуск", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Zip(("Setup.exe", "MZ"));
            r.Mgr.Start("6", Card("6"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var e1 = r.Registry.AllSaved().Single();
            r.Registry.UpsertSaved(e1 with { Version = "2" });
            Eq(1, r.Registry.AllSaved().Count); Eq("2", r.Registry.AllSaved().Single().Version);
            var reopened = new InstallRegistry(Path.Combine(r.Root, "app", "installed.json"));
            Eq(1, reopened.AllSaved().Count); Eq(e1.Path, reopened.AllSaved().Single().Path);
            File.WriteAllText(Path.Combine(r.Root, "app", "installed.json.saved.json"), "{ не json");
            Eq(0, new InstallRegistry(Path.Combine(r.Root, "app", "installed.json")).AllSaved().Count);
        });

        Test("Download: проверка сайта без окна (нет браузерного пути) — прежняя ошибка dl.captcha", () =>
        {
            using var r = new Rig();
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.captcha");
            r.Mgr.Start("7", Card("7"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("7"); Eq("error", st.Kind); True(st.Message!.Contains("проверку") || st.Message.Contains("verification"), st.Message);
        });

        Test("Download: окно сайта закрыли — ошибка, ничего не поставлено", () =>
        {
            var browser = new FakeBrowser { During = _ => throw new UserException("dl.browserClosed") };
            using var r = new Rig(browser: browser);
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.captcha");
            r.Mgr.Start("7", Card("7"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            var st = r.Last("7"); Eq("error", st.Kind); True(st.Message!.Contains("Окно сайта закрыто"), st.Message);
            Eq(0, Directory.GetDirectories(r.Community24).Length);
        });

        Test("Download: отмена во время ожидания окна сайта — состояние idle", () =>
        {
            var started = new TaskCompletionSource();
            var browser = new FakeBrowser { During = async ct => { started.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); } };
            using var r = new Rig(browser: browser);
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.captcha");
            r.Mgr.Start("7", Card("7"), new[] { 0 }, Sim.MSFS2024);
            started.Task.Wait(5000);
            Eq("waitingSite", r.Last("7").Kind);
            r.Mgr.Cancel("7"); Wait(r);
            Eq("idle", r.Last("7").Kind);
        });

        Test("Download: окно сайта одно — две загрузки с проверкой идут по очереди", () =>
        {
            var browser = new FakeBrowser { Content = u => Rig.Pkg(u.Contains("/addon/1/") ? "one" : "two"), During = ct => Task.Delay(150, ct) };
            using var r = new Rig(browser: browser);
            r.Source.BeforeResolve = (_, _) => throw new UserException("dl.captcha");
            r.Mgr.Start("1", Card("1"), new[] { 0 }, Sim.MSFS2024); r.Mgr.Start("2", Card("2"), new[] { 0 }, Sim.MSFS2024); Wait(r);
            Eq(1, browser.MaxActive); Eq("installed", r.Last("1").Kind); Eq("installed", r.Last("2").Kind);
        });

        Test("Download: сохранённое остаётся в списке и не сбрасывается при показе карточки", () =>
        {
            using var r = new Rig();
            r.Source.Content = (_, _) => Rig.Zip(("Setup.exe", "MZ"));
            var card = Card("9"); r.Mgr.Start("9", card, new[] { 0 }, Sim.MSFS2024); Wait(r);
            r.Mgr.NoteCards(new[] { card });
            Eq("saved", r.Mgr.States().Single(e => e.Card.Id == "9").State.Kind);
        });

        Test("Мост: папку Загрузок до первого сохранения можно открыть — она создаётся; чужую не создаёт", () =>
        {
            using var r = new Rig();
            True(!Directory.Exists(r.Saved), "папки ещё нет");
            BridgeWiring.EnsureDownloadsDir(r.Saved, r.Settings);
            True(Directory.Exists(r.Saved) && BridgeWiring.IsAppFolder(r.Saved, r.Settings), "создана и разрешена");
            var other = Path.Combine(r.Root, "elsewhere");
            BridgeWiring.EnsureDownloadsDir(other, r.Settings);
            True(!Directory.Exists(other), "чужие пути не создаются");
        });

        Test("Мост: folder.open пускает только Загрузки и Community; чужие пути отклоняются", () =>
        {
            using var r = new Rig();
            Directory.CreateDirectory(r.Saved); var inside = Path.Combine(r.Saved, "Tool"); Directory.CreateDirectory(inside);
            True(BridgeWiring.IsAppFolder(inside, r.Settings), "внутри Загрузок");
            True(BridgeWiring.IsAppFolder(r.Saved, r.Settings), "сама папка Загрузок");
            True(BridgeWiring.IsAppFolder(r.Community24, r.Settings), "Community");
            True(!BridgeWiring.IsAppFolder(r.Root, r.Settings), "выше Загрузок нельзя");
            True(!BridgeWiring.IsAppFolder(r.Saved + "-evil", r.Settings), "соседняя папка с похожим именем");
            True(!BridgeWiring.IsAppFolder(Path.Combine(r.Saved, ".."), r.Settings), "выход через ..");
            True(!BridgeWiring.IsAppFolder("", r.Settings) && !BridgeWiring.IsAppFolder(Path.Combine(r.Saved, "нет-такой"), r.Settings), "пусто и несуществующее");
        });
    }

    private sealed class Progress0<T>(Action<T> on) : IProgress<T> { public void Report(T v) => on(v); }

    private static string Code(Action act)
    {
        try { act(); }
        catch (UserException e) { return e.Code; }
        throw new Exception("ожидалась UserException");

    }
}
