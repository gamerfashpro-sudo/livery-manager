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

    public async Task<AddonDetails> DetailsAsync(string id, string slug, CancellationToken ct = default)
    {
        var root = await _client.GetJsonAsync($"/backend/files/detail?id={Uri.EscapeDataString(id)}&slug={Uri.EscapeDataString(slug)}", ct);
        var d = FlightsimMapper.MapDetails(Unwrap(root));
        _onCards?.Invoke(new[] { (AddonCard)d });
        return d;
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
    /// Список самолётов для фильтра. Источник — подкатегории раздела «Liveries» (parent_id=1).
    /// Форма ответа fetch-subcategories не подтверждена, поэтому разбор терпимый, а при любой ошибке фильтр остаётся пустым, а не ломает каталог.
    /// </summary>
    public async Task<CatalogFacets> FacetsAsync(CancellationToken ct = default)
    {
        await _facetGate.WaitAsync(ct);
        try
        {
            if (_facets != null && DateTime.UtcNow - _facetsAt < TimeSpan.FromHours(6)) return _facets;
            try
            {
                var found = new Dictionary<string, FacetItem>(StringComparer.OrdinalIgnoreCase);
                for (var page = 1; page <= 20; page++)
                {
                    var root = await _client.GetJsonAsync($"/backend/search/fetch-subcategories?parent_id=1&sort=name&page={page}&per_page=100", ct);
                    var before = found.Count;
                    foreach (var it in Items(root))
                    {
                        var label = it.Str("name", it.Str("title", it.Str("label")));
                        var value = it.Str("slug", it.Str("value"));
                        if (label.Length > 0 && value.Length > 0) found.TryAdd(value, new FacetItem(value, label));
                    }
                    if (found.Count == before) break; // новых нет — страницы кончились
                }
                _facets = new CatalogFacets(found.Values.OrderBy(f => f.Label, StringComparer.OrdinalIgnoreCase).ToArray());
                _facetsAt = DateTime.UtcNow;
                return _facets;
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
