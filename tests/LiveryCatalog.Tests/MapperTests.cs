using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Contract;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class MapperTests
{
    public static void Register()
    {
        // ── размеры
        Test("размер: единицы и мусор", () =>
        {
            Eq((long)Math.Round(8.66 * 1048576), SizeParser.ToBytes("8.66 MB"));
            Eq(1L << 30, SizeParser.ToBytes("1 GB"));
            Eq((long)Math.Round(1.5 * 1073741824), SizeParser.ToBytes("1,5 GB"), "запятая");
            Eq(10L * 1024, SizeParser.ToBytes("10kb"));
            Eq(512L, SizeParser.ToBytes("512"));
            Eq(0L, SizeParser.ToBytes(""));
            Eq(0L, SizeParser.ToBytes("abc"));
            Eq(0L, SizeParser.ToBytes("5 parsecs"));
            Eq(0L, SizeParser.ToBytes(null));
        });

        // ── список (реальный ответ)
        Test("список: мета и 11 карточек", () =>
        {
            var p = FlightsimMapper.MapList(Fixture("list.json"));
            Eq(11, p.Items.Length); Eq(32786, p.Total); Eq(1, p.Page); Eq(11, p.PerPage); Eq(2981, p.TotalPages);
        });
        Test("список: поля первой карточки", () =>
        {
            var c = FlightsimMapper.MapList(Fixture("list.json")).Items[0];
            Eq("15033", c.Id); Eq("toolbar-pushback", c.Slug); Eq("AmbitiousPilots", c.Author);
            Eq("https://cdn.flightsim.to/images/22/toolbar-pushback-iCK7W.jpg?width=500", c.ThumbnailUrl);
            Seq(new[] { Sim.MSFS2020, Sim.MSFS2024 }, c.Sims);
            Eq(CardCategory.Utility, c.Category, "utilities"); Eq("", c.Aircraft, "baseProduct = null");
            Eq(805691L, c.Downloads); Eq(4.7, c.Rating); Eq((long)Math.Round(8.66 * 1048576), c.SizeBytes);
            True(c.UpdatedAt.StartsWith("2024-12-20"), c.UpdatedAt);
        });
        Test("список: категории сайта → категории интерфейса", () =>
        {
            var cats = FlightsimMapper.MapList(Fixture("list.json")).Items.Select(i => i.Category).ToHashSet();
            True(cats.Contains(CardCategory.Aircraft) && cats.Contains(CardCategory.AircraftMod) && cats.Contains(CardCategory.Other), string.Join(",", cats));
            Eq(CardCategory.Livery, FlightsimMapper.MapCategory("liveries"));
        });
        Test("список: у каждой карточки есть id, название, картинка и размер", () =>
        {
            foreach (var c in FlightsimMapper.MapList(Fixture("list.json")).Items)
            {
                True(c.Id.Length > 0 && c.Title.Length > 0 && c.ThumbnailUrl.StartsWith("https://"), c.Id);
                True(c.SizeBytes > 0, "размер " + c.Id);
            }
        });
        Test("список: симуляторы по строке сайта", () =>
        {
            Seq(new[] { Sim.MSFS2024 }, FlightsimMapper.MapSims(Parse("""{"simulator":"MSFS2024"}""")));
            Seq(new[] { Sim.MSFS2020 }, FlightsimMapper.MapSims(Parse("""{"simulator":"MSFS2020"}""")));
            Seq(new[] { Sim.MSFS2020, Sim.MSFS2024 }, FlightsimMapper.MapSims(Parse("""{"simulator":"MSFS2020/24"}""")));
            Eq(0, FlightsimMapper.MapSims(Parse("""{"simulator":"P3D"}""")).Length);
            Seq(new[] { Sim.MSFS2024 }, FlightsimMapper.MapSims(Parse("""{"simulator":"MSFS2020/24","msfs2020":false,"msfs2024":true}""")), "флаги точнее строки");
        });
        Test("список: пустой и битый ответ не роняют разбор", () =>
        {
            var p = FlightsimMapper.MapList(Parse("{}")); Eq(0, p.Items.Length);
            var c = FlightsimMapper.MapCard(Parse("""{"id":5,"rating":"4.5","downloads":"12","author":"Bob","baseProduct":"X"}"""));
            Eq("5", c.Id, "числовой id"); Eq(4.5, c.Rating); Eq(12L, c.Downloads); Eq("Bob", c.Author, "автор-строка"); Eq("X", c.Aircraft);
        });

        // ── подробности
        Test("подробности: поля", () =>
        {
            var d = FlightsimMapper.MapDetails(Fixture("detail.json"));
            Eq("76740", d.Id); Eq("Emirates", d.Airline); Eq("PMDG Boeing 777-300ER", d.Aircraft, "название, а не slug");
            Eq(549L, d.LikeCount); Eq(372, d.CommentCount); Eq(false, d.CommentsDisabled); Eq(false, d.DownloadsDisabled);
            Eq(96, d.RatingCount); Eq(4.9, d.Rating);
            Seq(new[] { Sim.MSFS2020, Sim.MSFS2024 }, d.Sims);
            Eq((long)Math.Round(844.46 * 1048576), d.SizeBytes);
            Eq("https://flightsim.to/addon/76740/emirates-main-pack-w-cabin-pmdg-b777-300er", d.SourceUrl);
            True(d.DescriptionHtml.Contains("<p>"), "HTML описания");
            Eq(11, d.Tags.Length); Eq("dubai", d.Tags[0]);
        });
        Test("подробности: оценки по звёздам", () =>
        {
            var r = FlightsimMapper.MapDetails(Fixture("detail.json")).Ratings;
            Eq(5, r.Count); Eq(93, r["5"]); Eq(1, r["4"]); Eq(0, r["3"]); Eq(1, r["2"]); Eq(1, r["1"]);
        });
        Test("подробности: галерея — главная первой, миниатюры через ?width=", () =>
        {
            var d = FlightsimMapper.MapDetails(Fixture("detail.json"));
            Eq(17, d.Images.Length);
            True(d.Images[0].Url.Contains("176187-1749903235"), "главная картинка (isMain) первая: " + d.Images[0].Url);
            True(d.Images.All(i => i.Url.StartsWith("https://cdn.flightsim.to/") && i.ThumbUrl == i.Url + "?width=320"), "миниатюры");
        });
        Test("подробности: главная картинка не первая в ответе — всё равно ставится первой", () =>
        {
            var d = FlightsimMapper.MapDetails(Parse("""{"id":1,"images":[{"url":"https://c/a.jpg","isMain":false},{"url":"https://c/b.jpg","isMain":true},{"url":"https://c/c.jpg","isMain":false}]}"""));
            Seq(new[] { "https://c/b.jpg", "https://c/a.jpg", "https://c/c.jpg" }, d.Images.Select(i => i.Url));
        });
        Test("подробности: версии с журналом изменений", () =>
        {
            var v = FlightsimMapper.MapDetails(Fixture("detail.json")).Versions;
            True(v.Length >= 1, "есть версии"); Eq("4.0", v[0].Version);
            True(v[0].Changelog.Contains("\r\n") && v[0].Changelog.Contains("OC3"), v[0].Changelog);
        });
        Test("подробности: без картинок берём миниатюру карточки; без HTML — экранируем описание", () =>
        {
            var d = FlightsimMapper.MapDetails(Parse("""{"id":1,"title":"T","thumbnail":"https://cdn.flightsim.to/a.jpg?width=500","description":"a <b>&</b> c","images":[]}"""));
            Eq(1, d.Images.Length); Eq("https://cdn.flightsim.to/a.jpg?width=500", d.Images[0].Url);
            Eq("<p>a &lt;b&gt;&amp;&lt;/b&gt; c</p>", d.DescriptionHtml);
            Eq(5, d.Ratings.Count, "оценки заполнены нулями"); Eq(0, d.Ratings["5"]);
        });
        Test("картинки: ?width= не дублируется", () =>
        {
            Eq("https://x/a.jpg?width=250", FlightsimMapper.WithWidth("https://x/a.jpg?width=250", 320));
            Eq("https://x/a.jpg?v=1&width=320", FlightsimMapper.WithWidth("https://x/a.jpg?v=1", 320));
            Eq("https://flightsim.to/x.png", FlightsimMapper.AbsoluteUrl("/x.png"));
            Eq("https://cdn.flightsim.to/x.png", FlightsimMapper.AbsoluteUrl("//cdn.flightsim.to/x.png"));
        });

        // ── комментарии
        Test("комментарии: страница, итоги, сводка", () =>
        {
            var c = FlightsimMapper.MapComments(Fixture("comments.json"));
            Eq(0, c.Page, "страницы с 0"); Eq(19, c.TotalPages); Eq(372, c.Total); Eq(20, c.Items.Length);
            True(c.Summary is { Lang: "en" } && c.Summary.Text.Length > 20, "сводка");
        });
        Test("комментарии: оценка, метка, ответы, текст без обработки", () =>
        {
            var c = FlightsimMapper.MapComments(Fixture("comments.json"));
            var first = c.Items[0];
            Eq("838144", first.Id); Eq("Paralyzer420", first.Author); Eq(5, first.Rating); Eq("feedback", first.Kind);
            True(first.Text.StartsWith("A6-ENV Is really nice"), first.Text);
            Eq(2, c.Items.Count(i => i.Kind == "bug"));
            True(c.Items.Any(i => i.Rating is null), "бывают комментарии без оценки");
            True(c.Items.Any(i => i.ParentId != null), "бывают ответы");
            True(c.Items.All(i => i.AvatarUrl.StartsWith("https://")), "аватары");
        });
        Test("комментарии: сводка только на первой странице, удалённые скрыты", () =>
        {
            var second = FlightsimMapper.MapComments(Parse("""{"summary":{"en":"x"},"pagination":{"page":2,"totalPages":3,"totalItems":50},"comments":[{"id":"1","content":"a","deleted":true},{"id":"2","content":"b","rating":9}]}"""));
            Eq(1, second.Page); Eq(null, second.Summary); Eq(1, second.Items.Length);
            Eq(null, second.Items[0].Rating, "оценка вне 1..5 отбрасывается");
        });

        // ── файлы
        Test("файлы: основной, 2024, конфигурации", () =>
        {
            var f = FlightsimMapper.MapFiles(Fixture("attachments.json"));
            Eq(3, f.Length); Seq(new[] { 0, 15095, 15093 }, f.Select(x => x.Id));
            Eq("Main Download", f[0].Title); Eq("2024 Version", f[1].Title);
            Eq("2024 77W UAE Pack by Atarium_WMyTS.zip", f[1].FileName);
            Eq((long)Math.Round(844.46 * 1048576), f[0].SizeBytes); Eq((long)Math.Round(1.70 * 1073741824), f[1].SizeBytes); Eq((long)Math.Round(7.38 * 1024), f[2].SizeBytes);
            Eq("4.0", f[0].Version);
        });

        // ── страницы
        Test("страницы: интерфейс 24 карточки поверх 11 на сайте", () =>
        {
            var p0 = PageSlicer.MakePlan(0, 24); Seq(new[] { 1, 2, 3 }, p0.ServerPages); Eq(0, p0.Skip); Eq(24, p0.Take);
            var p1 = PageSlicer.MakePlan(1, 24); Seq(new[] { 3, 4, 5 }, p1.ServerPages); Eq(2, p1.Skip);
            var p2 = PageSlicer.MakePlan(2, 24); Seq(new[] { 5, 6, 7 }, p2.ServerPages); Eq(4, p2.Skip);
        });
        Test("страницы: нарезка даёт непрерывную последовательность без дублей", () =>
        {
            // Сайт: страница n содержит номера (n-1)*11 .. n*11-1. Склеиваем все страницы интерфейса и ждём 0..N без пропусков.
            var all = new List<int>();
            for (var ui = 0; ui < 6; ui++)
            {
                var plan = PageSlicer.MakePlan(ui, 24);
                var fetched = plan.ServerPages.SelectMany(n => Enumerable.Range((n - 1) * 11, 11));
                all.AddRange(PageSlicer.Cut(fetched, plan));
            }
            Seq(Enumerable.Range(0, 144), all);
        });
        Test("страницы: другой размер и крайние значения", () =>
        {
            var p = PageSlicer.MakePlan(0, 11); Seq(new[] { 1 }, p.ServerPages);
            var q = PageSlicer.MakePlan(-5, 0); Eq(1, q.FirstServerPage); Eq(1, q.Take);
            var big = PageSlicer.MakePlan(10_000, 48); True(big.FirstServerPage > 40_000, "большие страницы без переполнения");
        });

        // ── JSON в сторону интерфейса
        Test("json: карточка — camelCase, строковые перечисления", () =>
        {
            var c = FlightsimMapper.MapList(Fixture("list.json")).Items.First(i => i.Category == CardCategory.AircraftMod);
            var j = Json.Serialize(c);
            True(j.Contains("\"thumbnailUrl\"") && j.Contains("\"sizeBytes\"") && j.Contains("\"isPremium\""), j);
            True(j.Contains("\"category\":\"aircraftMod\"") && j.Contains("\"sims\":[\"MSFS2020\",\"MSFS2024\"]"), j);
        });
        Test("json: подробности плоские, как AddonDetails extends AddonCard", () =>
        {
            var j = Json.Serialize(FlightsimMapper.MapDetails(Fixture("detail.json")));
            True(j.Contains("\"id\":\"76740\"") && j.Contains("\"images\":[") && j.Contains("\"likeCount\":549") && j.Contains("\"downloadsDisabled\":false"), j[..Math.Min(300, j.Length)]);
            True(j.Contains("\"ratings\":{\"5\":93"), "ключи оценок");
            True(!j.Contains("\"card\""), "без вложенного card");
        });
        Test("json: состояния загрузки без лишних полей", () =>
        {
            Eq("{\"kind\":\"idle\"}", Json.Serialize(DownloadState.Idle));
            Eq("{\"kind\":\"downloading\",\"percent\":42.5,\"speed\":1000}", Json.Serialize(DownloadState.Downloading(42.5, 1000)));
            Eq("{\"kind\":\"error\",\"message\":\"boom\"}", Json.Serialize(DownloadState.Error("boom")));
        });
        Test("json: null в контракте пишется явно", () =>
        {
            var j = Json.Serialize(new InstalledPackage("a", "A", Sim.MSFS2024, null, 5, null));
            Eq("{\"folder\":\"a\",\"title\":\"A\",\"sim\":\"MSFS2024\",\"version\":null,\"sizeBytes\":5,\"addonId\":null,\"kind\":\"community\"}", j);
            var s = Json.Serialize(new AppSettings(null, "C:\\x", Sim.MSFS2024, 0));
            Eq("{\"community2024\":null,\"community2020\":\"C:\\\\x\",\"preferredSim\":\"MSFS2024\",\"imageCacheBytes\":0,\"downloadsDir\":\"\"}", s);
        });
        Test("json: запрос каталога от интерфейса читается", () =>
        {
            var q = Json.Deserialize<CatalogQuery>("""{"search":"ural","sim":"MSFS2024","category":"livery","aircraft":"all","sort":"updated","page":2,"pageSize":24}""")!;
            Eq("ural", q.Search); Eq("MSFS2024", q.Sim); Eq(SortKey.Updated, q.Sort); Eq(2, q.Page); Eq(24, q.PageSize);
            foreach (var s in new[] { "popular", "trending", "newest", "updated", "downloads", "rating", "liked" })
                True(Json.Deserialize<CatalogQuery>($$"""{"search":"","sim":"all","category":"all","aircraft":"all","sort":"{{s}}","page":0,"pageSize":24}""") is not null, s);
        });
    }

    private static System.Text.Json.JsonElement Parse(string json)
    {
        using var d = System.Text.Json.JsonDocument.Parse(json);
        return d.RootElement.Clone();
    }
}
