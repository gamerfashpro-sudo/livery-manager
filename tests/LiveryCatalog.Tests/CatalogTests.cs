using System.Text.Json;
using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Bridge;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Services;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class CatalogTests
{
    private sealed class FakeClient : IFlightsimClient
    {
        public List<string> Urls = new();
        public Func<string, JsonElement> Reply = _ => throw new InvalidOperationException("нет ответа");
        public Task<JsonElement> GetJsonAsync(string pathAndQuery, CancellationToken ct = default)
        {
            lock (Urls) Urls.Add(pathAndQuery);
            try { return Task.FromResult(Reply(pathAndQuery)); }
            catch (Exception e) { return Task.FromException<JsonElement>(e); }
        }
    }

    private static JsonElement Json(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }

    // Страница сайта из 11 карточек с id подряд: 1..11, 12..22 и т. д. Так видно, какой кусок вырезан.
    private static JsonElement ServerPage(string url, int total = 100)
    {
        var pm = System.Text.RegularExpressions.Regex.Match(url, @"[?&]page=(\d+)"); var page = pm.Success ? int.Parse(pm.Groups[1].Value) : 1;
        var items = Enumerable.Range(0, 11).Select(i =>
        {
            var id = (page - 1) * 11 + i + 1;
            return $"{{\"id\":{id},\"title\":\"T{id}\",\"slug\":\"t{id}\",\"author\":{{\"name\":\"A\"}},\"categorySlug\":\"liveries\",\"simulator\":\"MSFS2020/24\",\"baseProduct\":\"Plane\",\"thumbnail\":\"https://x/{id}.jpg?width=500\",\"rating\":4.5,\"ratingCount\":2,\"downloads\":10,\"size\":\"1 MB\",\"version\":\"1.0\",\"isPremium\":false,\"isNew\":false,\"link\":\"https://flightsim.to/file/{id}/t{id}\",\"createdAt\":\"2025-01-01T00:00:00Z\",\"updatedAt\":\"2025-01-02T00:00:00Z\"}}";
        });
        return Json($"{{\"data\":[{string.Join(",", items)}],\"meta\":{{\"total\":{total},\"page\":{page},\"perPage\":11,\"totalPages\":{(total + 10) / 11}}}}}");
    }

    private static CatalogQuery Q(int page = 0, int size = 24, string search = "", string sim = "all", string cat = "all", string aircraft = "all", SortKey sort = SortKey.Popular) =>
        new(search, sim, cat, aircraft, sort, page, size);

    public static void Register()
    {
        Test("Catalog: страница 24 из страниц сайта по 11 — нужные страницы и ровный срез", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u) };
            var res = new CatalogService(c).QueryAsync(Q(page: 1)).GetAwaiter().GetResult();
            // start=24 → сайт 3..5, пропустить 2: id 25..48
            Eq(24, res.Items.Length);
            Eq("25", res.Items[0].Id); Eq("48", res.Items[^1].Id);
            Seq(new[] { 3, 4, 5 }, c.Urls.Select(u => int.Parse(System.Text.RegularExpressions.Regex.Match(u, @"page=(\d+)").Groups[1].Value)).OrderBy(x => x));
            Eq(100, res.Total);
            True(res.HasMore);
        });

        Test("Catalog: последняя страница — hasMore=false", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u, total: 30) };
            var res = new CatalogService(c).QueryAsync(Q(page: 1)).GetAwaiter().GetResult();
            True(!res.HasMore, "24..30 — последняя страница");
        });

        Test("Catalog: «только бесплатные» добавляет free=1, по умолчанию параметра нет; из JSON моста freeOnly разбирается", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u) };
            var svc = new CatalogService(c);
            svc.QueryAsync(Q(size: 5)).GetAwaiter().GetResult();
            svc.QueryAsync(Q(size: 5) with { FreeOnly = true }).GetAwaiter().GetResult();
            True(!c.Urls[0].Contains("free="), c.Urls[0]);
            True(c.Urls[1].Contains("&free=1"), c.Urls[1]);
            var on = System.Text.Json.JsonSerializer.Deserialize<CatalogQuery>("{\"search\":\"\",\"sim\":\"all\",\"category\":\"all\",\"aircraft\":\"all\",\"sort\":\"popular\",\"page\":0,\"pageSize\":24,\"freeOnly\":true}", LiveryCatalog.Core.Contract.Json.Options)!;
            var off = System.Text.Json.JsonSerializer.Deserialize<CatalogQuery>("{\"search\":\"\",\"sim\":\"all\",\"category\":\"all\",\"aircraft\":\"all\",\"sort\":\"popular\",\"page\":0,\"pageSize\":24}", LiveryCatalog.Core.Contract.Json.Options)!;
            True(on.FreeOnly && !off.FreeOnly, "старый интерфейс без поля работает как раньше");
        });

        Test("Catalog: похожие — тот же самолёт и тип, самого аддона нет, не больше 8", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u) };
            var svc = new CatalogService(c);
            var res = svc.RelatedAsync("3", "pmdg-boeing-777-300er", "livery").GetAwaiter().GetResult();
            True(res.All(x => x.Id != "3"), "себя в похожих нет");
            Eq(8, res.Length);
            var u = c.Urls[0];
            True(u.Contains("product=pmdg-boeing-777-300er") && u.Contains("cat=liveries") && u.Contains("sort=popular"), u);
            c.Urls.Clear();
            Eq(0, svc.RelatedAsync("3", "", "livery").GetAwaiter().GetResult().Length);
            True(c.Urls.Count == 0, "без самолёта запроса нет");
            svc.RelatedAsync("3", "a320", "other").GetAwaiter().GetResult();
            var other = c.Urls[0]; c.Urls.Clear();
            svc.RelatedAsync("3", "a320", "all").GetAwaiter().GetResult();
            Eq(c.Urls[0], other, "«other» запрашивается как «все типы»");
            True(!other.Contains("cat=liveries&") && other.Contains("aircraft-enhancements"), other);
        });

        Test("Mapper: у подробностей есть slug самолёта (baseProduct)", () =>
        {
            Eq("pmdg-boeing-777-300er", FlightsimMapper.MapDetails(Fixture("detail.json")).AircraftSlug);
        });

        Test("Updates: версия на сайте другая — обновление найдено, карточка уходит в DownloadManager; та же или пустая — нет", () =>
        {
            var reg = new LiveryCatalog.Core.Installer.InstallRegistry(Path.Combine(Path.GetTempPath(), "lc-upd-" + Guid.NewGuid().ToString("N"), "i.json"));
            reg.Upsert(new("a", Sim.MSFS2024, "1", "Alpha", "1.0", "x", new[] { 0 }, "alpha"));
            reg.Upsert(new("b", Sim.MSFS2024, "2", "Beta", "3.0", "x", new[] { 0 }, "beta"));
            reg.Upsert(new("c", Sim.MSFS2024, "3", "Gamma", "1.0", "x", new[] { 0 }, "gamma"));
            var seen = new List<AddonCard>();
            var latest = new Dictionary<string, string> { ["1"] = "2.0", ["2"] = " 3.0 ", ["3"] = "" };
            var c = new FakeClient { Reply = u => { var id = System.Text.RegularExpressions.Regex.Match(u, @"id=(\d+)").Groups[1].Value; return Json($"{{\"id\":{id},\"slug\":\"s\",\"title\":\"T\",\"version\":\"{latest[id]}\"}}"); } };
            var rep = new UpdateChecker(new CatalogService(c, onCards: x => { lock (seen) seen.AddRange(x); }), reg).CheckAsync().GetAwaiter().GetResult();
            Eq(3, rep.Checked); Eq(0, rep.Failed);
            var u = rep.Updates.Single(); Eq("1", u.AddonId); Eq("1.0", u.Installed); Eq("2.0", u.Latest);
            Eq(3, seen.Count);
            True(c.Urls.All(x => x.StartsWith("/backend/files/detail?")), "со slug спрашиваем страницу аддона");
        });

        Test("Updates: один аддон в Community, PMDG и Загрузках — один запрос; без slug ищем по названию; сбой одного не роняет остальных", () =>
        {
            var reg = new LiveryCatalog.Core.Installer.InstallRegistry(Path.Combine(Path.GetTempPath(), "lc-upd-" + Guid.NewGuid().ToString("N"), "i.json"));
            reg.Upsert(new("a", Sim.MSFS2024, "5", "Same", "1.0", "x", new[] { 0 }, "same"));
            reg.UpsertPmdg(new("5", Sim.MSFS2024, "Same", "1.0", "x", new[] { 0 }, new[] { new LiveryCatalog.Core.Installer.PmdgFile("p", "r") }, "same"));
            reg.UpsertSaved(new("5", Sim.MSFS2024, "Same", "1.0", "x", new[] { 0 }, "/tmp/zz", "same"));
            reg.Upsert(new("old", Sim.MSFS2020, "7", "Old entry", "0.9", "x", new[] { 0 })); // запись старого приложения без slug
            reg.Upsert(new("bad", Sim.MSFS2024, "8", "Broken", "1.0", "x", new[] { 0 }, "bad"));
            var c = new FakeClient
            {
                Reply = u =>
                {
                    if (u.Contains("id=8")) throw new InvalidOperationException("HTTP 503");
                    if (u.Contains("id=5")) return Json("{\"id\":5,\"slug\":\"same\",\"title\":\"Same\",\"version\":\"1.0\"}");
                    var page = ServerPage(u); // id 1..11, нужного 7 среди них
                    return page;
                },
            };
            var rep = new UpdateChecker(new CatalogService(c), reg).CheckAsync().GetAwaiter().GetResult();
            Eq(3, rep.Checked); Eq(1, rep.Failed);
            Eq(1, c.Urls.Count(x => x.Contains("id=5")));
            True(c.Urls.Any(x => x.StartsWith("/backend/search/fetch-addons?") && x.Contains("q=Old%20entry")), "поиск по названию");
            var up = rep.Updates.Single(); Eq("7", up.AddonId); Eq("0.9", up.Installed); Eq("1.0", up.Latest);
        });

        Test("Updates: не больше 60 аддонов за раз", () =>
        {
            var reg = new LiveryCatalog.Core.Installer.InstallRegistry(Path.Combine(Path.GetTempPath(), "lc-upd-" + Guid.NewGuid().ToString("N"), "i.json"));
            for (var i = 1; i <= 75; i++) reg.Upsert(new("f" + i, Sim.MSFS2024, i.ToString(), "N" + i, "1", "x", new[] { 0 }, "s" + i));
            var c = new FakeClient { Reply = _ => Json("{\"id\":1,\"version\":\"1\"}") };
            var rep = new UpdateChecker(new CatalogService(c), reg).CheckAsync().GetAwaiter().GetResult();
            Eq(UpdateChecker.MaxPerRun, rep.Checked); Eq(UpdateChecker.MaxPerRun, c.Urls.Count);
        });

        Test("Updates: IsNewer — пустая версия сайта не обновление, регистр и пробелы не важны", () =>
        {
            True(UpdateChecker.IsNewer("1.0", "1.1")); True(!UpdateChecker.IsNewer("1.0", " 1.0 ")); True(!UpdateChecker.IsNewer("V2", "v2"));
            True(!UpdateChecker.IsNewer("1.0", "")); True(UpdateChecker.IsNewer("", "1.0"));
        });

        Test("Catalog: фильтры попадают в адрес и экранируются", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u) };
            new CatalogService(c).QueryAsync(Q(size: 5, search: "boeing & co ж", sim: "MSFS2024", cat: "livery", aircraft: "a320", sort: SortKey.Downloads)).GetAwaiter().GetResult();
            var u = c.Urls.Single();
            True(u.StartsWith("/backend/search/fetch-addons?"), u);
            True(u.Contains("sort=most_downloaded"), u);
            True(u.Contains("q=boeing%20%26%20co%20%D0%B6"), u);
            True(u.Contains("cat=liveries"), u);
            True(u.Contains("sim=msfs2024"), u);
            True(u.Contains("product=a320"), u);
            True(u.Contains("per_page=11"), u);
        });

        Test("Catalog: «все» не добавляет лишних параметров, кроме набора категорий приложения", () =>
        {
            var u = SearchParams.Build(Q(), 1);
            True(!u.Contains("sim="), u); True(!u.Contains("product="), u); True(!u.Contains("q="), u);
            True(u.Contains("cat=liveries%2Caircraft-enhancements%2Caircraft"), u);
        });

        Test("Catalog: имена параметров меняются в одном месте", () =>
        {
            var u = SearchParams.Build(Q(search: "x"), 2, new SearchParamNames(Search: "search", Page: "p"));
            True(u.Contains("search=x") && u.Contains("p=2") && !u.Contains("q=x"), u);
        });

        Test("Catalog: все семь сортировок отправляют разные значения", () =>
        {
            var vals = Enum.GetValues<SortKey>().Select(SearchParams.SortValue).ToArray();
            Eq(vals.Length, vals.Distinct().Count());
        });

        Test("Catalog: ошибка сайта доходит до вызывающего", () =>
        {
            var c = new FakeClient { Reply = _ => throw new HttpRequestException("boom", null, System.Net.HttpStatusCode.Forbidden) };
            Throws<HttpRequestException>(() => new CatalogService(c).QueryAsync(Q()).GetAwaiter().GetResult(), "boom");
        });

        Test("Catalog: onCards получает карточки каждой выдачи", () =>
        {
            var seen = new List<string>();
            var c = new FakeClient { Reply = u => ServerPage(u) };
            new CatalogService(c, onCards: cards => seen.AddRange(cards.Select(x => x.Id))).QueryAsync(Q(size: 3)).GetAwaiter().GetResult();
            Seq(new[] { "1", "2", "3" }, seen);
        });

        Test("Catalog: details — адрес с id и slug, разбор настоящего ответа", () =>
        {
            var c = new FakeClient { Reply = _ => Fixture("detail.json") };
            var d = new CatalogService(c).DetailsAsync("15033", "toolbar pushback").GetAwaiter().GetResult();
            Eq("/backend/files/detail?id=15033&slug=toolbar%20pushback", c.Urls.Single());
            True(d.Images.Length > 0 && d.DescriptionHtml.Length > 0);
        });

        Test("Catalog: details — ответ в обёртке data тоже разбирается", () =>
        {
            var inner = Fixture("detail.json");
            var wrapped = Json("{\"data\":" + inner.GetRawText() + "}");
            True(CatalogService.Unwrap(wrapped).TryGetProperty("id", out _));
            True(CatalogService.Unwrap(inner).TryGetProperty("id", out _));
        });

        Test("Catalog: комментарии — страница интерфейса 0 это страница сайта 1", () =>
        {
            var c = new FakeClient { Reply = _ => Fixture("comments.json") };
            var svc = new CatalogService(c);
            var p = svc.CommentsAsync("5", "s", 0).GetAwaiter().GetResult();
            True(c.Urls[0].Contains("page=1") && c.Urls[0].Contains("slug=s") && c.Urls[0].Contains("sort=desc"), c.Urls[0]);
            svc.CommentsAsync("5", "s", 2).GetAwaiter().GetResult();
            True(c.Urls[1].Contains("page=3"), c.Urls[1]);
            True(p.Items.Length > 0);
        });

        Test("Catalog: файлы — attachments", () =>
        {
            var c = new FakeClient { Reply = _ => Fixture("attachments.json") };
            var files = new CatalogService(c).FilesAsync("77").GetAwaiter().GetResult();
            Eq("/backend/files/attachments?id=77", c.Urls.Single());
            True(files.Length > 0);
        });

        Test("Catalog: список самолётов — разбор и кэш", () =>
        {
            var c = new FakeClient
            {
                Reply = u => u.Contains("fetch-filters") ? Json("{}") : u.Contains("page=1")
                    ? Json("{\"data\":[{\"name\":\"Boeing 737\",\"slug\":\"b737\"},{\"name\":\"Airbus A320\",\"slug\":\"a320\"}]}")
                    : Json("{\"data\":[]}")
            };
            var svc = new CatalogService(c);
            var f = svc.FacetsAsync().GetAwaiter().GetResult();
            Seq(new[] { "a320", "b737" }, f.Aircraft.Select(x => x.Value)); // отсортировано по названию
            var calls = c.Urls.Count;
            svc.FacetsAsync().GetAwaiter().GetResult();
            Eq(calls, c.Urls.Count, "второй вызов берётся из кэша");
        });

        Test("Catalog: список самолётов — при ошибке пустой, каталог не ломается", () =>
        {
            var log = new List<string>();
            var c = new FakeClient { Reply = _ => throw new HttpRequestException("403") };
            var f = new CatalogService(c, log: log.Add).FacetsAsync().GetAwaiter().GetResult();
            Eq(0, f.Aircraft.Length);
            True(log.Any(l => l.Contains("Список самолётов не загрузился")), "ошибка записана в журнал: " + string.Join("|", log));
        });

        Test("Catalog: маршруты регистрируются и отвечают через мост", () =>
        {
            var posted = new List<string>();
            var router = new BridgeRouter(m => { lock (posted) posted.Add(m); }, _ => { });
            var c = new FakeClient { Reply = u => ServerPage(u) };
            BridgeWiring.RegisterCatalog(router, new CatalogService(c));
            router.HandleAsync("{\"type\":\"catalog.query\",\"id\":\"1\",\"payload\":{\"search\":\"\",\"sim\":\"all\",\"category\":\"all\",\"aircraft\":\"all\",\"sort\":\"newest\",\"page\":0,\"pageSize\":2}}").GetAwaiter().GetResult();
            var msg = JsonDocument.Parse(posted.Single()).RootElement;
            True(msg.GetProperty("ok").GetBoolean(), posted.Single());
            Eq(2, msg.GetProperty("payload").GetProperty("items").GetArrayLength());
            True(c.Urls.Single().Contains("sort=newest"));
        });

        Test("Category: «утилиты» опознаются, фильтр и «все» включают их", () =>
        {
            Eq(CardCategory.Utility, FlightsimMapper.MapCategory("utilities"));
            Eq("utilities", SearchParams.CategorySlug("utility"));
            True(SearchParams.AllCategories.Split(',').Contains("utilities"));
            var u = SearchParams.Build(Q(cat: "utility"), 1);
            True(u.Contains("cat=utilities"), u);
            Eq("\"utility\"", System.Text.Json.JsonSerializer.Serialize(CardCategory.Utility, LiveryCatalog.Core.Contract.Json.Options));
            Eq(CardCategory.Utility, FlightsimMapper.MapList(Fixture("list.json")).Items.First(c => c.Title == "Toolbar Pushback").Category);
        });

        Test("Trending: адрес как у блока трендов сайта; страница 2 — page=2; без категории cat нет", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u) };
            var svc = new CatalogService(c);
            svc.TrendingAsync(new TrendingQuery(7, "all", 0, 24)).GetAwaiter().GetResult();
            Eq("/backend/files/trending?days=7&limit=24&recent=1", c.Urls[0]);
            svc.TrendingAsync(new TrendingQuery(30, "livery", 1, 24)).GetAwaiter().GetResult();
            Eq("/backend/files/trending?days=30&limit=24&cat=liveries&page=2&recent=1", c.Urls[1]);
        });

        Test("Trending: порядок и цифры сайта не меняются, hasMore по общему числу или по полной странице", () =>
        {
            var c = new FakeClient { Reply = u => ServerPage(u, total: 100) };
            var r = new CatalogService(c).TrendingAsync(new TrendingQuery(7, "all", 0, 11)).GetAwaiter().GetResult();
            Seq(Enumerable.Range(1, 11).Select(x => x.ToString()), r.Items.Select(i => i.Id));
            Eq(10L, r.Items[0].Downloads);
            True(r.HasMore); Eq(100, r.Total);

            var noMeta = new FakeClient { Reply = _ => Json("{\"data\":[{\"id\":1,\"title\":\"a\",\"slug\":\"a\",\"author\":{\"name\":\"x\"}}]}") };
            var r2 = new CatalogService(noMeta).TrendingAsync(new TrendingQuery(7, "all", 0, 24)).GetAwaiter().GetResult();
            True(!r2.HasMore, "в ответе меньше полной страницы — это конец");
        });

        Test("Trending: маршрут моста", () =>
        {
            var posted = new List<string>();
            var router = new BridgeRouter(m => { lock (posted) posted.Add(m); }, _ => { });
            var c = new FakeClient { Reply = u => ServerPage(u) };
            BridgeWiring.RegisterCatalog(router, new CatalogService(c));
            router.HandleAsync("{\"type\":\"catalog.trending\",\"id\":\"1\",\"payload\":{\"days\":7,\"category\":\"all\",\"page\":0,\"pageSize\":11}}").GetAwaiter().GetResult();
            var msg = JsonDocument.Parse(posted.Single()).RootElement;
            True(msg.GetProperty("ok").GetBoolean(), posted.Single()); Eq(11, msg.GetProperty("payload").GetProperty("items").GetArrayLength());
        });

        Test("Facets: все страницы подкатегорий до meta.total, дубли отбрасываются, сортировка по названию", () =>
        {
            string Page(int p) => p switch
            {
                1 => "{\"data\":[{\"name\":\"Zlin Z-50\",\"slug\":\"z50\"},{\"name\":\"Boeing 737\",\"slug\":\"b737\"}],\"meta\":{\"total\":3}}",
                2 => "{\"data\":[{\"name\":\"Airbus A320\",\"slug\":\"a320\"},{\"name\":\"Boeing 737\",\"slug\":\"b737\"}],\"meta\":{\"total\":3}}",
                _ => "{\"data\":[],\"meta\":{\"total\":3}}",
            };
            var c = new FakeClient { Reply = u => u.Contains("fetch-filters") ? throw new HttpRequestException("нет") : Json(Page(int.Parse(System.Text.RegularExpressions.Regex.Match(u, @"page=(\d+)").Groups[1].Value))) };
            var f = new CatalogService(c).FacetsAsync().GetAwaiter().GetResult();
            Seq(new[] { "a320", "b737", "z50" }, f.Aircraft.Select(x => x.Value));
            True(c.Urls.Where(u => !u.Contains("fetch-filters")).All(u => u.Contains("parent_id=1") && !u.Contains("sort=")), string.Join(" ", c.Urls));
            Eq(3, c.Urls.Count, "fetch-filters + две страницы подкатегорий; после достижения meta.total дальше не ходим");
        });

        Test("Facets: пустой ответ не кэшируется, следующий вызов пробует снова; чужая форма пишется в журнал", () =>
        {
            var log = new List<string>(); var n = 0;
            var c = new FakeClient { Reply = _ => { n++; return Json("{\"data\":[{\"x\":1}]}"); } };
            var svc = new CatalogService(c, log: log.Add);
            Eq(0, svc.FacetsAsync().GetAwaiter().GetResult().Aircraft.Length);
            var first = n; svc.FacetsAsync().GetAwaiter().GetResult();
            True(n > first, "повторный запрос");
            True(log.Any(l => l.Contains("неожиданной формы")), string.Join("|", log));
        });

        Test("Facets: самолёты берутся из baseProducts в fetch-filters, значение — id (параметр product)", () =>
        {
            var c = new FakeClient { Reply = _ => Json("{\"categories\":[],\"baseProducts\":[{\"id\":\"pmdg-737\",\"label\":\"PMDG 737\",\"count\":2341},{\"id\":\"fbw-a32nx\",\"label\":\"FlyByWire A32NX\",\"count\":4521},{\"id\":\"pmdg-737\",\"label\":\"дубль\"},{\"label\":\"без id\"}]}") };
            var f = new CatalogService(c).FacetsAsync().GetAwaiter().GetResult();
            Eq("/backend/search/fetch-filters", c.Urls.Single());
            Seq(new[] { "fbw-a32nx", "pmdg-737" }, f.Aircraft.Select(x => x.Value));
            Eq("PMDG 737", f.Aircraft.Single(x => x.Value == "pmdg-737").Label);
            Eq(2341, f.Aircraft.Single(x => x.Value == "pmdg-737").Count, "количество аддонов приходит с сайта");
            Eq(4521, f.Aircraft.Single(x => x.Value == "fbw-a32nx").Count);
        });

        Test("Facets: нет count или он отрицательный — 0, список не ломается; count уходит в интерфейс как count", () =>
        {
            var c = new FakeClient { Reply = _ => Json("{\"baseProducts\":[{\"id\":\"a\",\"label\":\"A\"},{\"id\":\"b\",\"label\":\"B\",\"count\":-5}]}") };
            var f = new CatalogService(c).FacetsAsync().GetAwaiter().GetResult();
            Seq(new[] { 0, 0 }, f.Aircraft.Select(x => x.Count));
            True(System.Text.Json.JsonSerializer.Serialize(new FacetItem("a", "A", 7), LiveryCatalog.Core.Contract.Json.Options).Contains("\"count\":7"));
        });
    }
}
