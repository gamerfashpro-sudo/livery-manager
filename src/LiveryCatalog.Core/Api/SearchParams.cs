// Параметры основного поиска fetch-addons.
// ВАЖНО: имена параметров фильтров (q, cat, sim, aircraft) пока НЕ подтверждены реальным запросом — это предположение
// по аналогии с «магазином» сайта. Подтверждённые: page, per_page, sort. Когда будет образец запроса из вкладки Network,
// править нужно только значения по умолчанию в SearchParamNames и CategorySlug/SimValue.
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Api;

public sealed record SearchParamNames(
    string Search = "q",
    string Category = "cat",
    string Sim = "sim",
    string Aircraft = "product",
    string Sort = "sort",
    string Page = "page",
    string PerPage = "per_page",
    string Free = "free");

public static class SearchParams
{
    public static string SortValue(SortKey s) => s switch
    {
        SortKey.Popular => "popular",
        SortKey.Trending => "trending",
        SortKey.Newest => "newest",
        SortKey.Updated => "updated",
        SortKey.Downloads => "most_downloaded",
        SortKey.Rating => "rating",
        SortKey.Liked => "most_liked",
        _ => "popular",
    };

    /// <summary>Фильтр «Все категории» — это только то, что нужно приложению, а не весь сайт.</summary>
    public const string AllCategories = "liveries,aircraft-enhancements,aircraft,utilities";

    public static string? CategorySlug(string category) => category switch
    {
        "livery" => "liveries",
        "aircraftMod" => "aircraft-enhancements",
        "aircraft" => "aircraft",
        "utility" => "utilities",
        "all" or "" => AllCategories,
        _ => null,
    };

    public static string? SimValue(string sim) => sim switch
    {
        "MSFS2024" => "msfs2024",
        "MSFS2020" => "msfs2020",
        _ => null, // all — параметр не передаём
    };

    public static string Build(CatalogQuery q, int serverPage, SearchParamNames? names = null, int perPage = PageSlicer.ServerPerPage)
    {
        names ??= new SearchParamNames();
        var parts = new List<(string k, string v)>
        {
            (names.Sort, SortValue(q.Sort)),
            (names.Page, serverPage.ToString()),
            (names.PerPage, perPage.ToString()),
        };
        if (!string.IsNullOrWhiteSpace(q.Search)) parts.Add((names.Search, q.Search.Trim()));
        if (CategorySlug(q.Category) is { } cat) parts.Add((names.Category, cat));
        if (SimValue(q.Sim) is { } sim) parts.Add((names.Sim, sim));
        if (!string.IsNullOrEmpty(q.Aircraft) && q.Aircraft != "all") parts.Add((names.Aircraft, q.Aircraft));
        if (q.FreeOnly) parts.Add((names.Free, "1")); // из кода сайта; живым запросом не проверено
        return "/backend/search/fetch-addons?" + string.Join("&", parts.Select(p => $"{p.k}={Uri.EscapeDataString(p.v)}"));
    }
}
