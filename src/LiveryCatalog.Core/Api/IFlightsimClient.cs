using System.Text.Json;

namespace LiveryCatalog.Core.Api;

/// <summary>
/// Транспорт к flightsim.to. В приложении это fetch из страницы сайта в скрытом WebView2 (cookie пользователя, Cloudflare),
/// в тестах — подставной ответ. Бросает HttpRequestException со StatusCode, если сайт ответил ошибкой.
/// </summary>
public interface IFlightsimClient
{
    /// <param name="pathAndQuery">например «/backend/files/detail?id=1&amp;slug=x»</param>
    Task<JsonElement> GetJsonAsync(string pathAndQuery, CancellationToken ct = default);
}
