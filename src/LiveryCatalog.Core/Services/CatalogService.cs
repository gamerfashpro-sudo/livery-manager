using System.Text.Json;
using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Services;

public sealed class CatalogService
{
    private readonly IFlightsimClient _client;
    private readonly SearchParamNames _names;
    private readonly Action<string> _log;
    private readonly Action<IReadOnlyList<AddonCard>>? _onCards;
    private readonly SemaphoreSlim _facetGate = new(1, 1);
    private CatalogFacets? _facets;
    private DateTime _facetsAt;

    /// <param name="onCards">вызывается для каждой пачки карточек из каталога: так находим аддоны, у которых вышло обновление</param>
    public CatalogService(IFlightsimClient client, SearchParamNames? names = null, Action<string>? log = null, Action<IReadOnlyList<AddonCard>>? onCards = null)
    {
        _client = client; _names = names ?? new SearchParamNames(); _log = log ?? (_ => { }); _onCards = onCards;
    }

    /// <summary>Интерфейс просит страницу своего размера, сайт отдаёт по 11: берём нужные страницы сайта и вырезаем кусок.</summary>
    public async Task<CatalogPage> QueryAsync(CatalogQuery q, CancellationToken ct = default)
    {
        var plan = PageSlicer.MakePlan(q.Page, q.PageSize);
        var pages = await Task.WhenAll(plan.ServerPages.Select(async n =>
            FlightsimMapper.MapList(await _client.GetJsonAsync(SearchParams.Build(q, n, _names), ct))));

        var items = PageSlicer.Cut(pages.SelectMany(p => p.Items), plan);
        var total = pages[0].Total;
        _onCards?.Invoke(items);
        return new CatalogPage(items, total, (long)(Math.Max(0, q.Page) + 1) * Math.Max(1, q.PageSize) < total);
    }

    /// <summary>
    /// Раздел «Тренды» сайта: files/trending?days=&limit=&cat=&page=&recent=1 — те же параметры, что у блока трендов на главной сайта.
    /// Страница у сайта своего размера, поэтому берём limit = размер страницы интерфейса.
    /// </summary>
    public async Task<CatalogPage> TrendingAsync(TrendingQuery q, CancellationToken ct = default)
    {
        var size = Math.Clamp(q.PageSize, 1, 48);
        var page = Math.Max(0, q.Page) + 1;
        var parts = new List<string> { $"days={Math.Clamp(q.Days, 1, 365)}", $"limit={size}" };
        if (SearchParams.CategorySlug(q.Category) is { } cat && q.Category is not ("all" or "")) parts.Add("cat=" + Uri.EscapeDataString(cat));
        if (page > 1) parts.Add("page=" + page);
        parts.Add("recent=1");

        var res = FlightsimMapper.MapList(await _client.GetJsonAsync("/backend/files/trending?" + string.Join("&", parts), ct));
        _onCards?.Invoke(res.Items);
        // Если сайт не прислал общее число, считаем, что дальше есть страница, пока эта заполнена целиком
        var hasMore = res.Total > res.Items.Length && res.Total > 0
            ? (long)page * size < res.Total
            : res.Items.Length >= size;
        return new CatalogPage(res.Items, Math.Max(res.Total, (page - 1) * size + res.Items.Length), hasMore);
    }

    public async Task<AddonDetails> DetailsAsync(string id, string slug, CancellationToken ct = default)
    {
        var root = await _client.GetJsonAsync($"/backend/files/detail?id={Uri.EscapeDataString(id)}&slug={Uri.EscapeDataString(slug)}", ct);
        var d = FlightsimMapper.MapDetails(Unwrap(root));
        _onCards?.Invoke(new[] { (AddonCard)d });
        return d;
    }

    /// <summary>
    /// «Похожие»: то же, что открывает человек на сайте по фильтру «самолёт» (тот же тип аддонов, самые популярные), без самого аддона.
    /// Отдельного запроса сайта «related» мы не проверяли, поэтому берём проверенный поиск каталога.
    /// </summary>
    public async Task<AddonCard[]> RelatedAsync(string id, string aircraftSlug, string category, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(aircraftSlug)) return Array.Empty<AddonCard>();
        var cat = category is "livery" or "aircraftMod" or "aircraft" or "utility" ? category : "all";
        var page = await QueryAsync(new CatalogQuery("", "all", cat, aircraftSlug, SortKey.Popular, 0, 12), ct);
        return page.Items.Where(c => c.Id != id).Take(8).ToArray();
    }

    public async Task<CommentsPage> CommentsAsync(string id, string slug, int page, CancellationToken ct = default)
    {
        var url = $"/backend/files/comments?id={Uri.EscapeDataString(id)}&slug={Uri.EscapeDataString(slug)}&page={Math.Max(0, page) + 1}&sort=desc";
        return FlightsimMapper.MapComments(await _client.GetJsonAsync(url, ct));
    }

    public async Task<AddonFile[]> FilesAsync(string id, CancellationToken ct = default) =>
        FlightsimMapper.MapFiles(await _client.GetJsonAsync($"/backend/files/attachments?id={Uri.EscapeDataString(id)}", ct));

    // Если сайт заворачивает ответ в { data: {...} }, достаём внутренний объект
    public static JsonElement Unwrap(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && !root.TryGetProperty("id", out _) && root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : root;

    /// <summary>
    /// Список самолётов для фильтра: baseProducts из search/fetch-filters (так делает сайт), запасной путь — подкатегории раздела «Liveries».
    /// Сайт отдаёт их страницами; идём по страницам, пока не получим всё (meta.total) или пока не перестанут появляться новые.
    /// Форма элементов подтверждена только по коду сайта, поэтому разбор терпимый, а при ошибке фильтр остаётся пустым, а не ломает каталог.
    /// </summary>
    public async Task<CatalogFacets> FacetsAsync(CancellationToken ct = default)
    {
        await _facetGate.WaitAsync(ct);
        try
        {
            if (_facets != null && _facets.Aircraft.Length > 0 && DateTime.UtcNow - _facetsAt < TimeSpan.FromHours(6)) return _facets;
            try
            {
                var found = new Dictionary<string, FacetItem>(StringComparer.OrdinalIgnoreCase);

                // Основной источник — фильтры сайта: fetch-filters отдаёт baseProducts [{id,label,count}], id идёт в параметр product
                try
                {
                    var filters = await _client.GetJsonAsync("/backend/search/fetch-filters", ct);
                    foreach (var it in filters.Items("baseProducts"))
                    {
                        var value = it.Str("id", it.Str("slug", it.Str("value")));
                        var label = it.Str("label", it.Str("name", it.Str("title")));
                        if (value.Length > 0 && label.Length > 0) found.TryAdd(value, new FacetItem(value, label, Math.Max(0, it.Int("count", it.Int("total", 0)))));
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { _log("fetch-filters: " + e.Message); }

                var fallback = found.Count == 0;
                for (var page = 1; fallback && page <= 100; page++) // запасной путь: подкатегории раздела Liveries
                {
                    var root = await _client.GetJsonAsync($"/backend/search/fetch-subcategories?parent_id=1&page={page}&per_page=100", ct);
                    var before = found.Count; var seen = 0;
                    foreach (var it in Items(root))
                    {
                        seen++;
                        var label = it.Str("name", it.Str("title", it.Str("label")));
                        var value = it.Str("slug", it.Str("value"));
                        if (label.Length > 0 && value.Length > 0) found.TryAdd(value, new FacetItem(value, label));
                        else if (seen == 1) _log("Подкатегория неожиданной формы: " + it.GetRawText()[..Math.Min(300, it.GetRawText().Length)]);
                    }
                    var total = root.TryGetProperty("meta", out var meta) ? meta.Int("total", meta.Int("total_count", 0)) : 0;
                    if (found.Count == before || seen == 0 || (total > 0 && found.Count >= total)) break;
                }
                var result = new CatalogFacets(found.Values.OrderBy(f => f.Label, StringComparer.OrdinalIgnoreCase).ToArray());
                _log($"Самолётов в фильтре: {result.Aircraft.Length}");
                if (result.Aircraft.Length > 0) { _facets = result; _facetsAt = DateTime.UtcNow; } // пустой результат не кэшируем
                return result;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _log("Список самолётов не загрузился: " + e.Message);
                return new CatalogFacets(Array.Empty<FacetItem>());
            }
        }
        finally { _facetGate.Release(); }
    }

    private static IEnumerable<JsonElement> Items(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array ? root.EnumerateArray()
        : root.Items("data").Any() ? root.Items("data")
        : root.Items("subcategories");
}
