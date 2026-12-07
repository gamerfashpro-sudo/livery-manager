// Перевод ответов flightsim.to в контракт интерфейса. Работает на JsonElement, чтобы не падать на лишних и отсутствующих полях.
using System.Net;
using System.Text.Json;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Api;

public static class FlightsimMapper
{
    public const string Site = "https://flightsim.to";

    public static CardCategory MapCategory(string? slug) => slug switch
    {
        "liveries" => CardCategory.Livery,
        "aircraft-enhancements" => CardCategory.AircraftMod,
        "aircraft" => CardCategory.Aircraft,
        "utilities" => CardCategory.Utility,
        _ => CardCategory.Other,
    };

    /// <summary>Значения сайта: MSFS2020, MSFS2024, MSFS2020/24. В подробностях есть ещё флаги msfs2020/msfs2024 — они точнее.</summary>
    public static Sim[] MapSims(JsonElement e)
    {
        if (e.Get("msfs2020") is not null || e.Get("msfs2024") is not null)
            return Flags(e.Bool("msfs2020"), e.Bool("msfs2024"));
        var s = e.Str("simulator").ToUpperInvariant();
        var has20 = s.Contains("2020");
        var has24 = s.Contains("2024") || s.Contains("/24");
        return Flags(has20, has24);
    }

    private static Sim[] Flags(bool y20, bool y24) =>
        (y20, y24) switch
        {
            (true, true) => new[] { Sim.MSFS2020, Sim.MSFS2024 },
            (true, false) => new[] { Sim.MSFS2020 },
            (false, true) => new[] { Sim.MSFS2024 },
            _ => Array.Empty<Sim>(),
        };

    private static string AuthorName(JsonElement e)
    {
        var a = e.Get("author");
        if (a is null) return "";
        return a.Value.ValueKind == JsonValueKind.Object ? a.Value.Str("name", a.Value.Str("username")) : a.Value.ToString();
    }

    public static AddonCard MapCard(JsonElement e) => new(
        Id: e.Str("id"),
        Slug: e.Str("slug"),
        Title: e.Str("title"),
        Author: AuthorName(e),
        ThumbnailUrl: AbsoluteUrl(e.Str("thumbnail")),
        Sims: MapSims(e),
        Category: MapCategory(e.Str("categorySlug")),
        // В списке baseProduct — название, в подробностях — slug, а название в baseProductLabel
        Aircraft: e.Str("baseProductLabel", e.Str("baseProduct")),
        Downloads: e.Long("downloads"),
        Rating: Math.Round(e.Dbl("rating"), 1),
        RatingCount: e.Int("ratingCount"),
        SizeBytes: SizeParser.ToBytes(e.Str("size")),
        Version: e.Str("version"),
        IsPremium: e.Bool("isPremium"),
        IsNew: e.Bool("isNew"),
        UpdatedAt: e.Str("updatedAt", e.Str("createdAt")));

    public sealed record ListPage(AddonCard[] Items, int Total, int Page, int PerPage, int TotalPages);

    /// <summary>Ответ fetch-addons: { data: [...], meta: { total, page, perPage, totalPages } }.</summary>
    public static ListPage MapList(JsonElement root)
    {
        var items = root.Items("data").Select(MapCard).ToArray();
        var meta = root.Get("meta") ?? default;
        return new ListPage(items, meta.Int("total", items.Length), meta.Int("page", 1), meta.Int("perPage", 11), meta.Int("totalPages", 1));
    }

    /// <summary>Уменьшенная копия картинки через ?width= (проверено на аватарах и миниатюрах списка).</summary>
    public static string WithWidth(string url, int width)
    {
        if (string.IsNullOrEmpty(url)) return url;
        var cut = url.IndexOf("width=", StringComparison.Ordinal);
        if (cut >= 0) return url; // ширина уже задана
        return url + (url.Contains('?') ? "&" : "?") + "width=" + width;
    }

    public static string AbsoluteUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        if (url.StartsWith("//", StringComparison.Ordinal)) return "https:" + url;
        if (url.StartsWith('/')) return Site + url;
        return url;
    }

    public static AddonDetails MapDetails(JsonElement e, int thumbWidth = 320)
    {
        var card = MapCard(e);

        // Главная картинка первой, остальные в порядке сайта
        var all = e.Items("images").Select(i => (url: AbsoluteUrl(i.Str("url")), main: i.Bool("isMain"))).Where(i => i.url.Length > 0).ToList();
        var ordered = all.Where(i => i.main).Concat(all.Where(i => !i.main)).Select(i => i.url).ToList();
        if (ordered.Count == 0 && card.ThumbnailUrl.Length > 0) ordered.Add(card.ThumbnailUrl);
        var images = ordered.Select(u => new GalleryImage(u, WithWidth(u, thumbWidth))).ToArray();

        var html = e.Str("fullDescription");
        if (html.Length == 0)
        {
            var plain = e.Str("description");
            html = plain.Length == 0 ? "" : "<p>" + WebUtility.HtmlEncode(plain) + "</p>";
        }

        // Оценки приходят как {"5-star": n, ...}; в контракт отдаём ключи "1".."5"
        var ratings = new Dictionary<string, int>();
        var r = e.Get("ratings") ?? default;
        for (var n = 5; n >= 1; n--) ratings[n.ToString()] = r.Int($"{n}-star");

        var versions = e.Items("versions")
            .Select(v => new VersionEntry(v.Str("version"), v.Str("date"), v.Str("changelog")))
            .ToArray();

        var tags = e.Items("tags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).Where(t => t.Length > 0).ToArray();

        return new AddonDetails(card)
        {
            Images = images,
            DescriptionHtml = html,
            LikeCount = e.Long("likeCount"),
            CommentCount = e.Int("commentCount"),
            CommentsDisabled = e.Bool("commentsDisabled"),
            DownloadsDisabled = e.Bool("stopDownloads"),
            Ratings = ratings,
            Versions = versions,
            Tags = tags,
            Airline = e.StrOrNull("airline"),
            CreatedAt = e.Str("createdAt"),
            SourceUrl = AbsoluteUrl(e.Str("link")),
            AircraftSlug = e.Str("baseProduct"),
        };
    }

    /// <summary>
    /// Ответ comments: { pinned, summary: {en,de,fr,date}, comments: [...], pagination: {page,totalPages,totalItems} }.
    /// Страницы на сайте с 1, в контракте с 0. Удалённые пропускаем. Сводка нужна только на первой странице.
    /// </summary>
    public static CommentsPage MapComments(JsonElement root)
    {
        var p = root.Get("pagination") ?? default;
        var page = Math.Max(0, p.Int("page", 1) - 1);

        var items = root.Items("comments")
            .Where(c => !c.Bool("deleted"))
            .Select(c => new Comment(
                Id: c.Str("id"),
                ParentId: c.StrOrNull("parentId"),
                Author: c.Str("author"),
                AvatarUrl: AbsoluteUrl(c.Str("avatar")),
                Text: c.Str("content"),
                Date: c.Str("date"),
                Rating: ValidRating(c.IntOrNull("rating")),
                Kind: c.StrOrNull("category"),
                Likes: c.Int("likes")))
            .ToArray();

        return new CommentsPage(items, page, Math.Max(1, p.Int("totalPages", 1)), p.Int("totalItems", items.Length), page == 0 ? MapSummary(root.Get("summary")) : null);
    }

    private static int? ValidRating(int? r) => r is >= 1 and <= 5 ? r : null;

    // Сайт пишет сводку на en, de, fr; русского нет — берём английский, затем остальные
    private static CommentsSummary? MapSummary(JsonElement? s)
    {
        if (s is null) return null;
        foreach (var lang in new[] { "en", "de", "fr" })
        {
            var text = s.Value.Str(lang);
            if (text.Length > 0) return new CommentsSummary(text, lang, s.Value.Str("date"));
        }
        return null;
    }

    /// <summary>Ответ attachments: { attachments: [{ id, fileName, fileTitle, fileSize, version, ... }] }. id 0 — основной файл.</summary>
    public static AddonFile[] MapFiles(JsonElement root) =>
        root.Items("attachments")
            .Select(a => new AddonFile(a.Int("id"), a.Str("fileTitle", "Download"), a.Str("fileName"), SizeParser.ToBytes(a.Str("fileSize")), a.Str("version")))
            .ToArray();
}
