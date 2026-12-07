using System.Text.Json;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Bridge;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;
using LiveryCatalog.Core.Services;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class BridgeTests
{
    private sealed class FakeUi : IHostUi
    {
        public string? Picked; public List<string> Opened = new(); public List<string> Window = new();
        public Task<string?> PickFolderAsync(Sim sim) => Task.FromResult(Picked);
        public void OpenUrl(string url) => Opened.Add(url);
        public void WindowCommand(string c) => Window.Add(c);
    }

    private sealed class Rig : IDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "lc-test-" + Guid.NewGuid().ToString("N"));
        public List<string> Posted = new(); public List<string> Log = new();
        public FakeUi Ui = new(); public BridgeRouter Router = null!;
        public SettingsService Settings = null!; public FavoritesService Favorites = null!; public InstalledService Installed = null!; public InstallRegistry Registry = null!;
        public Dictionary<Sim, string> Standard = new();
        public string Community2024 => Path.Combine(Root, "MSFS24", "Packages", "Community");
        public string Community2020 => Path.Combine(Root, "MSFS20", "Packages", "Community");

        public Rig()
        {
            Directory.CreateDirectory(Community2024); Directory.CreateDirectory(Community2020);
            Build();
        }

        // Заново собираем сервисы над теми же файлами — так проверяем, что данные переживают перезапуск
        public void Build()
        {
            Posted.Clear();
            var locator = new FakeLocator(this).Make();
            Settings = new SettingsService(new JsonStore<StoredSettings>(Path.Combine(Root, "app", "settings.json")), locator, Ui);
            Favorites = new FavoritesService(new JsonStore<StoredFavorites>(Path.Combine(Root, "app", "favorites.json")));
            Registry = new InstallRegistry(Path.Combine(Root, "app", "installed.json"));
            Installed = new InstalledService(Settings, Registry);
            lock (Posted) { }
            Router = new BridgeRouter(m => { lock (Posted) Posted.Add(m); }, m => { lock (Log) Log.Add(m); });
            BridgeWiring.RegisterLocal(Router, Settings, Favorites, Installed, Ui, m => { lock (Log) Log.Add(m); });
        }

        public async Task<JsonElement> Ask(string type, string payloadJson = "null")
        {
            var id = Guid.NewGuid().ToString("N");
            int before; lock (Posted) before = Posted.Count;
            await Router.HandleAsync($"{{\"type\":\"{type}\",\"id\":\"{id}\",\"payload\":{payloadJson}}}");
            lock (Posted)
            {
                var msg = Posted.Skip(before).Select(p => JsonDocument.Parse(p).RootElement.Clone()).First(e => e.TryGetProperty("id", out var mid) && mid.GetString() == id);
                return msg;
            }
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private sealed class FakePtpTool : IPtpTool
    {
        public bool Installed; public bool Fail;
        public bool IsAvailable => Installed;
        public void Extract(string ptpPath, string outDir, CancellationToken ct) { }
        public PtpStatus Status() => new(Installed, Installed ? "v1.2" : null, "github.com/x/y");
        public Task<PtpStatus> InstallAsync(CancellationToken ct) { if (Fail) throw new UserException("ptp.download", "HTTP 404"); Installed = true; return Task.FromResult(Status()); }
        public PtpStatus Remove() { Installed = false; return Status(); }
    }

    private sealed class FakeLocator(Rig rig)
    {
        public SimLocator Make() => new(
            k => k == "LOCALAPPDATA" ? Path.Combine(rig.Root, "L") : null,
            p => rig.Standard.Values.Contains(p), _ => null);
    }

    private static void Ok(JsonElement r) { True(r.GetProperty("ok").GetBoolean(), "ожидался ok: " + r); }
    private static string Err(JsonElement r) { True(!r.GetProperty("ok").GetBoolean(), "ожидалась ошибка: " + r); return r.GetProperty("error").GetString()!; }

    public static void Register()
    {
        // Тесты асинхронные, а гарнесс синхронный, поэтому ждём внутри
        void A(string name, Func<Task> body) => Test(name, () => body().GetAwaiter().GetResult());

        A("мост: ярлыки — статус, создание на рабочем столе и в «Пуске», ошибки", async () =>
        {
            using var r = new Rig();
            var fake = new SystemTests.FakeShortcuts();
            BridgeWiring.RegisterShortcuts(r.Router, fake);
            var st = await r.Ask("shortcut.status"); Ok(st);
            Eq(false, st.GetProperty("payload").GetProperty("desktop").GetBoolean());
            var made = await r.Ask("shortcut.create", "{\"place\":\"desktop\"}"); Ok(made);
            Eq(true, made.GetProperty("payload").GetProperty("desktop").GetBoolean()); Eq(false, made.GetProperty("payload").GetProperty("startMenu").GetBoolean());
            var made2 = await r.Ask("shortcut.create", "{\"place\":\"startMenu\"}"); Ok(made2);
            Eq(true, made2.GetProperty("payload").GetProperty("startMenu").GetBoolean());
            var bad = await r.Ask("shortcut.create", "{\"place\":\"nowhere\"}");
            Eq(false, bad.GetProperty("ok").GetBoolean()); Eq(2, fake.Made.Count);
            fake.Made.Clear(); fake.Fail = true;
            var fail = await r.Ask("shortcut.create", "{\"place\":\"desktop\"}");
            Eq(false, fail.GetProperty("ok").GetBoolean()); True(fail.GetProperty("error").GetString()!.Contains("доступ запрещён"));
        });

        A("мост: archives.status — есть ли чем распаковывать RAR/7z", async () =>
        {
            using var r = new Rig();
            BridgeWiring.RegisterArchives(r.Router, new ExternalArchiveExtractor(new[] { new ExtractorTool(ExtractorKind.SevenZip, "/x/7z") }));
            var st = await r.Ask("archives.status"); Ok(st);
            Eq(true, st.GetProperty("payload").GetProperty("available").GetBoolean()); Eq("7z", st.GetProperty("payload").GetProperty("tool").GetString());
            using var r2 = new Rig();
            BridgeWiring.RegisterArchives(r2.Router, new ExternalArchiveExtractor(Array.Empty<ExtractorTool>()));
            var none = await r2.Ask("archives.status");
            Eq(false, none.GetProperty("payload").GetProperty("available").GetBoolean());
        });

        A("мост: компонент .ptp — статус, установка, удаление, ошибка скачивания", async () =>
        {
            using var r = new Rig();
            var tool = new FakePtpTool();
            BridgeWiring.RegisterPtp(r.Router, tool);
            var st = await r.Ask("ptp.status"); Ok(st);
            Eq(false, st.GetProperty("payload").GetProperty("installed").GetBoolean());
            Eq("github.com/x/y", st.GetProperty("payload").GetProperty("source").GetString());
            var on = await r.Ask("ptp.install"); Ok(on);
            Eq(true, on.GetProperty("payload").GetProperty("installed").GetBoolean()); Eq("v1.2", on.GetProperty("payload").GetProperty("version").GetString());
            var off = await r.Ask("ptp.remove"); Ok(off);
            Eq(false, off.GetProperty("payload").GetProperty("installed").GetBoolean());
            tool.Fail = true;
            Eq("Не удалось скачать компонент для .ptp: HTTP 404", Err(await r.Ask("ptp.install")));
        });

        A("мост: settings.get — форма ответа как в контракте", async () =>
        {
            using var r = new Rig();
            var res = await r.Ask("settings.get");
            Ok(res); var p = res.GetProperty("payload");
            Eq(JsonValueKind.Null, p.GetProperty("community2024").ValueKind); Eq("MSFS2024", p.GetProperty("preferredSim").GetString()); Eq(0, p.GetProperty("imageCacheBytes").GetInt32());
            Eq("response", res.GetProperty("type").GetString());
        });

        A("мост: задать и сбросить путь, ошибки понятным текстом", async () =>
        {
            using var r = new Rig();
            var ok = await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2024\",\"path\":{JsonSerializer.Serialize(r.Community2024)}}}");
            Ok(ok); Eq(r.Community2024, ok.GetProperty("payload").GetProperty("community2024").GetString());
            Eq("Папка не найдена", Err(await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2020\",\"path\":{JsonSerializer.Serialize(Path.Combine(r.Root, "Нет", "Community"))}}}"))[..16]);
            Eq("Нужна папка с названием Community.", Err(await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2020\",\"path\":{JsonSerializer.Serialize(Path.Combine(r.Root, "MSFS20", "Packages"))}}}")));
            Eq("Укажите путь к папке Community.", Err(await r.Ask("settings.setPath", "{\"sim\":\"MSFS2020\",\"path\":\"  \"}")));
            var cleared = await r.Ask("settings.setPath", "{\"sim\":\"MSFS2024\",\"path\":null}");
            Ok(cleared); Eq(JsonValueKind.Null, cleared.GetProperty("payload").GetProperty("community2024").ValueKind);
        });

        A("мост: язык переключает язык ошибок и переживает перезапуск", async () =>
        {
            using var r = new Rig();
            await r.Router.HandleAsync("{\"type\":\"settings.setLanguage\",\"payload\":{\"lang\":\"en\"}}");
            Eq("Enter the path to the Community folder.", Err(await r.Ask("settings.setPath", "{\"sim\":\"MSFS2024\",\"path\":\" \"}")));
            r.Build(); Eq("en", Messages.Lang, "после «перезапуска» язык восстановлен");
            Messages.Lang = "ru";
            await r.Router.HandleAsync("{\"type\":\"settings.setLanguage\",\"payload\":{\"lang\":\"ru\"}}");
        });

        A("мост: основной симулятор сохраняется", async () =>
        {
            using var r = new Rig();
            Ok(await r.Ask("settings.setPreferredSim", "{\"sim\":\"MSFS2020\"}"));
            r.Build(); Eq("MSFS2020", (await r.Ask("settings.get")).GetProperty("payload").GetProperty("preferredSim").GetString());
        });

        A("мост: выбор папки — путь или null при отмене", async () =>
        {
            using var r = new Rig(); r.Ui.Picked = @"D:\X\Community";
            Eq(@"D:\X\Community", (await r.Ask("settings.pickFolder", "{\"sim\":\"MSFS2024\"}")).GetProperty("payload").GetString());
            r.Ui.Picked = null;
            Eq(JsonValueKind.Null, (await r.Ask("settings.pickFolder", "{\"sim\":\"MSFS2024\"}")).GetProperty("payload").ValueKind);
        });

        A("мост: автопоиск заполняет только пустые пути", async () =>
        {
            using var r = new Rig();
            r.Standard[Sim.MSFS2024] = Path.Combine(r.Root, "L", "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache", "Packages", "Community");
            Directory.CreateDirectory(r.Standard[Sim.MSFS2024]);
            var first = (await r.Ask("settings.detect")).GetProperty("payload");
            Eq(1, first.GetProperty("found").GetArrayLength()); Eq("MSFS2024", first.GetProperty("found")[0].GetString());
            Eq(r.Standard[Sim.MSFS2024], first.GetProperty("settings").GetProperty("community2024").GetString());
            Eq(0, (await r.Ask("settings.detect")).GetProperty("payload").GetProperty("found").GetArrayLength());
            // Свой путь пользователя автопоиск не перезаписывает
            await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2024\",\"path\":{JsonSerializer.Serialize(r.Community2024)}}}");
            await r.Ask("settings.detect");
            Eq(r.Community2024, (await r.Ask("settings.get")).GetProperty("payload").GetProperty("community2024").GetString());
        });

        A("мост: избранное — порядок, удаление, сохранение", async () =>
        {
            using var r = new Rig();
            string Card(string id) => $"{{\"id\":\"{id}\",\"slug\":\"s{id}\",\"title\":\"T{id}\",\"author\":\"A\",\"thumbnailUrl\":\"\",\"sims\":[\"MSFS2024\"],\"category\":\"livery\",\"aircraft\":\"\",\"downloads\":1,\"rating\":4.5,\"ratingCount\":2,\"sizeBytes\":10,\"version\":\"1\",\"isPremium\":false,\"isNew\":false,\"updatedAt\":\"2026-01-01T00:00:00Z\"}}";
            foreach (var id in new[] { "1", "2", "3" }) await r.Router.HandleAsync($"{{\"type\":\"favorites.toggle\",\"payload\":{{\"id\":\"{id}\",\"favorite\":true,\"card\":{Card(id)}}}}}");
            await r.Router.HandleAsync($"{{\"type\":\"favorites.toggle\",\"payload\":{{\"id\":\"2\",\"favorite\":false,\"card\":{Card("2")}}}}}");
            await r.Router.HandleAsync($"{{\"type\":\"favorites.toggle\",\"payload\":{{\"id\":\"1\",\"favorite\":true,\"card\":{Card("1")}}}}}"); // повторное добавление поднимает наверх
            r.Build();
            var list = (await r.Ask("favorites.list")).GetProperty("payload");
            Seq(new[] { "1", "3" }, list.EnumerateArray().Select(c => c.GetProperty("id").GetString()!));
            Eq("livery", list[0].GetProperty("category").GetString()); Eq(4.5, list[0].GetProperty("rating").GetDouble());
        });

        A("мост: установленное и удаление через интерфейс", async () =>
        {
            using var r = new Rig();
            foreach (var (dir, name) in new[] { (r.Community2024, "ural"), (r.Community2020, "ural") })
            { var d = Path.Combine(dir, name); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "manifest.json"), "{\"title\":\"Ural\",\"package_version\":\"1.0\"}"); }
            await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2024\",\"path\":{JsonSerializer.Serialize(r.Community2024)}}}");
            await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2020\",\"path\":{JsonSerializer.Serialize(r.Community2020)}}}");
            var list = (await r.Ask("installed.list")).GetProperty("payload");
            Eq(2, list.GetArrayLength(), "одинаковое имя в двух Community — два пакета");
            Ok(await r.Ask("installed.remove", "{\"folder\":\"ural\",\"sim\":\"MSFS2020\"}"));
            True(Directory.Exists(Path.Combine(r.Community2024, "ural")) && !Directory.Exists(Path.Combine(r.Community2020, "ural")), "удалён пакет только нужного симулятора");
            Eq("Недопустимое имя папки: «../x».", Err(await r.Ask("installed.remove", "{\"folder\":\"../x\",\"sim\":\"MSFS2024\"}")));
            Eq(1, (await r.Ask("installed.list")).GetProperty("payload").GetArrayLength());
        });

        A("мост: список установленного приходит без размеров, размер догоняет событием installed.size", async () =>
        {
            using var r = new Rig();
            var d = Path.Combine(r.Community2024, "ural"); Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "manifest.json"), "{\"title\":\"Ural\"}"); File.WriteAllBytes(Path.Combine(d, "x.bin"), new byte[4000]);
            await r.Ask("settings.setPath", $"{{\"sim\":\"MSFS2024\",\"path\":{JsonSerializer.Serialize(r.Community2024)}}}");
            var item = (await r.Ask("installed.list")).GetProperty("payload")[0];
            Eq(-1L, item.GetProperty("sizeBytes").GetInt64());
            JsonElement? ev = null;
            for (var i = 0; i < 200 && ev is null; i++)
            {
                lock (r.Posted) ev = r.Posted.Select(p => JsonDocument.Parse(p).RootElement.Clone()).FirstOrDefault(e => e.GetProperty("type").GetString() == "installed.size");
                if (ev.GetValueOrDefault().ValueKind == JsonValueKind.Undefined) { ev = null; Thread.Sleep(25); }
            }
            True(ev is not null, "событие размера");
            var pl = ev!.Value.GetProperty("payload");
            Eq("ural", pl.GetProperty("folder").GetString()); Eq("MSFS2024", pl.GetProperty("sim").GetString()); True(pl.GetProperty("sizeBytes").GetInt64() >= 4000);
        });

        A("мост: внешние ссылки — только http и https", async () =>
        {
            using var r = new Rig();
            foreach (var u in new[] { "https://flightsim.to/addon/1", "http://example.com", "javascript:alert(1)", "file:///C:/Windows/System32/calc.exe", "ms-msdt:/id", "//evil.com", "calc.exe", "" })
                await r.Router.HandleAsync($"{{\"type\":\"link.open\",\"payload\":{{\"url\":{JsonSerializer.Serialize(u)}}}}}");
            Seq(new[] { "https://flightsim.to/addon/1", "http://example.com" }, r.Ui.Opened);
            True(r.Log.Count(l => l.StartsWith("link.open отклонён")) == 6, string.Join("|", r.Log));
        });

        A("мост: команды окна", async () =>
        {
            using var r = new Rig();
            foreach (var t in new[] { "window.minimize", "window.maximizeToggle", "window.close" }) await r.Router.HandleAsync($"{{\"type\":\"{t}\"}}");
            Seq(new[] { "minimize", "maximizeToggle", "close" }, r.Ui.Window);
        });

        A("мост: неизвестный запрос, битый JSON, падающая команда", async () =>
        {
            using var r = new Rig();
            Eq("Unknown request: nope", Err(await r.Ask("nope")));
            await r.Router.HandleAsync("{ не json"); await r.Router.HandleAsync("[]"); await r.Router.HandleAsync("{\"id\":\"1\"}");
            True(r.Log.Count(l => l.StartsWith("Сообщение от интерфейса не разобрано")) == 3, string.Join("|", r.Log));
            lock (r.Posted) True(r.Posted.Count == 1, "на мусор ответов не шлём");
            await r.Router.HandleAsync("{\"type\":\"favorites.toggle\",\"payload\":{\"id\":5}}"); // payload неверной формы — не роняет приложение
            True(r.Log.Any(l => l.StartsWith("Команда favorites.toggle упала")), "ошибка команды записана в журнал");
        });

        A("мост: внутренняя ошибка не показывает стек пользователю, но попадает в журнал", async () =>
        {
            using var r = new Rig();
            r.Router.Request("boom", () => Task.FromException<int>(new InvalidOperationException("секретные детали")));
            r.Router.Request("http", () => Task.FromException<int>(new System.Net.Http.HttpRequestException("x", null, System.Net.HttpStatusCode.ServiceUnavailable)));
            var e = Err(await r.Ask("boom"));
            True(e.Contains("InvalidOperationException") && !e.Contains("секретные"), e);
            True(r.Log.Any(l => l.Contains("секретные детали") && l.Contains("boom")), "в журнале подробности");
            Eq("flightsim.to ответил ошибкой (HTTP 503).", Err(await r.Ask("http")));
        });

        A("мост: события и параллельные запросы", async () =>
        {
            using var r = new Rig();
            r.Router.Emit("download.state", new { id = "7", state = DownloadState.Downloading(10, 5) });
            lock (r.Posted) Eq("{\"type\":\"download.state\",\"payload\":{\"id\":\"7\",\"state\":{\"kind\":\"downloading\",\"percent\":10,\"speed\":5}}}", r.Posted[^1]);
            var all = await Task.WhenAll(Enumerable.Range(0, 60).Select(async i => (i, res: await r.Ask("settings.get"))));
            Eq(60, all.Length); True(all.All(x => x.res.GetProperty("ok").GetBoolean()), "все ответили");
            lock (r.Posted) Eq(61, r.Posted.Count);
        });
    }
}
