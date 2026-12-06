using System.Net;
using System.Text.Json;

namespace LiveryCatalog.Core.Api;

/// <summary>
/// Повторяет запросы к сайту при временных сбоях: обрыв сети, 429, 500, 502, 503, 504.
/// Ответы «нужно войти», «нужна проверка», «Premium» и любые другие 4xx повторять бессмысленно, они отдаются сразу.
/// Все запросы сайта — GET без побочных действий, поэтому повтор безопасен.
/// </summary>
public sealed class RetryingClient : IFlightsimClient
{
    private readonly IFlightsimClient _inner;
    private readonly int _attempts;
    private readonly TimeSpan[] _delays;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Action<string> _log;

    public RetryingClient(IFlightsimClient inner, int attempts = 3, TimeSpan[]? delays = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Action<string>? log = null)
    {
        _inner = inner; _attempts = Math.Max(1, attempts);
        _delays = delays ?? new[] { TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1.5) };
        _delay = delay ?? Task.Delay; _log = log ?? (_ => { });
    }

    public async Task<JsonElement> GetJsonAsync(string pathAndQuery, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await _inner.GetJsonAsync(pathAndQuery, ct); }
            catch (Exception e) when (attempt < _attempts && IsTransient(e, ct))
            {
                var wait = _delays[Math.Min(attempt - 1, _delays.Length - 1)];
                _log($"Сайт не ответил ({Short(e)}), попытка {attempt + 1} из {_attempts} через {wait.TotalMilliseconds:0} мс: {pathAndQuery.Split('?')[0]}");
                await _delay(wait, ct);
            }
        }
    }

    public static bool IsTransient(Exception e, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;                       // отмена пользователем
        if (e is OperationCanceledException) return true;                   // собственный таймаут запроса
        if (e is HttpRequestException h)
            return h.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
        return false;
    }

    private static string Short(Exception e) => e is HttpRequestException { StatusCode: { } s } ? $"HTTP {(int)s}" : e.GetType().Name;
}
