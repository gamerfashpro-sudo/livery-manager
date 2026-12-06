using System.Diagnostics;
using System.Text.Json;

namespace LiveryCatalog.Core.Api;

public sealed record DownloadTicket(string Url, string? FileName);

/// <summary>Откуда берётся файл: узнать ссылку и скачать. В приложении — сайт flightsim.to, в тестах — подставной источник.</summary>
public interface IDownloadSource
{
    Task<DownloadTicket> ResolveAsync(string addonId, int fileId, CancellationToken ct);
    /// <summary>Скачивает в destPath. progress: (скачано байт, всего байт или null).</summary>
    Task FetchAsync(DownloadTicket ticket, string destPath, IProgress<(long done, long? total)> progress, CancellationToken ct);
}

public sealed record BrowserFile(string Path, string? FileName);

/// <summary>
/// Скачивание через настоящую страницу сайта: открывается окно, пользователь проходит проверку (Turnstile) и жмёт Download,
/// а приложение перехватывает файл. Нужно, когда API без проверки файл не отдаёт.
/// </summary>
public interface IBrowserDownloader
{
    /// <param name="pageUrl">страница аддона на сайте</param>
    /// <param name="destDir">куда положить скачанный файл</param>
    /// <param name="hint">подсказка в окне, например «файл 1 из 2»</param>
    /// <param name="autoClick">само нажимать кнопки Download на странице (только когда нужен основной файл аддона: иначе можно скачать не тот)</param>
    Task<BrowserFile> DownloadAsync(string pageUrl, string destDir, string hint, IProgress<(long done, long? total)> progress, CancellationToken ct, bool autoClick = false);

    /// <summary>Заранее загрузить страницу аддона в фоне, чтобы к нажатию «Скачать» она уже была открыта. По умолчанию ничего не делает.</summary>
    void Warm(string pageUrl) { }
}

/// <summary>
/// Разбор ответа files/download. Форма (url / upSellModal / error) взята из кода сайта, живым ответом пока не подтверждена,
/// поэтому разбор терпимый: ссылку ищем в нескольких местах.
/// </summary>
public static class DownloadResponse
{
    public static DownloadTicket Parse(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (Truthy(root, "upSellModal") || Truthy(root, "upsellModal")) throw new UserException("dl.premium");

            var url = root.Str("url");
            if (url.Length == 0 && root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object) url = d.Str("url");
            if (url.Length == 0) url = root.Str("downloadUrl");

            if (url.Length > 0)
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
                    throw new UserException("dl.noUrl");
                return new DownloadTicket(url, root.Str("fileName") is { Length: > 0 } fn ? fn : null);
            }

            var msg = root.Str("error", root.Str("message"));
            if (msg.Length > 0)
            {
                if (msg.Contains("turnstile", StringComparison.OrdinalIgnoreCase) || msg.Contains("captcha", StringComparison.OrdinalIgnoreCase))
                    throw new UserException("dl.captcha");
                throw new UserException("dl.refused", msg);
            }
        }
        throw new UserException("dl.noUrl");
    }

    private static bool Truthy(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.Object;
}

/// <summary>
/// Скачивание файла по прямой ссылке через HttpClient. Cookie сайта не нужны, если ссылка подписана (проверится на живом сайте).
/// При обрыве или зависании соединения докачивает с того места, где остановились (заголовок Range); если сервер докачку
/// не поддерживает, начинает файл заново. Файл на сотни мегабайт не приходится качать с нуля из-за одного сбоя.
/// </summary>
public sealed class HttpFileFetcher
{
    private readonly HttpClient _http;
    private readonly TimeSpan[] _retryDelays;
    private readonly TimeSpan _stall;
    private readonly Action<string> _log;

    /// <param name="retryDelays">паузы перед повторами; число повторов = длина массива</param>
    /// <param name="stallTimeout">сколько ждать новых данных, прежде чем считать соединение зависшим</param>
    public HttpFileFetcher(HttpClient http, TimeSpan[]? retryDelays = null, TimeSpan? stallTimeout = null, Action<string>? log = null)
    {
        _http = http;
        _retryDelays = retryDelays ?? new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8) };
        _stall = stallTimeout ?? TimeSpan.FromSeconds(60);
        _log = log ?? (_ => { });
    }

    public async Task FetchAsync(string url, string destPath, IProgress<(long done, long? total)> progress, CancellationToken ct)
    {
        long done = 0; long? total = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await OnceAsync(url, destPath, progress, ct, () => done, d => done = d, () => total, t => total = t);
                return;
            }
            catch (Exception e) when (attempt < _retryDelays.Length && IsTransient(e, ct))
            {
                _log($"Загрузка прервалась ({e.GetType().Name}: {e.Message}), получено {done} байт; повтор {attempt + 1} из {_retryDelays.Length} через {_retryDelays[attempt].TotalSeconds:0.#} с");
                await Task.Delay(_retryDelays[attempt], ct);
            }
        }
    }

    private static bool IsTransient(Exception e, CancellationToken ct) =>
        !ct.IsCancellationRequested && e switch
        {
            UserException => false,
            IOException => true,
            HttpRequestException h => h.StatusCode is null or System.Net.HttpStatusCode.RequestTimeout or System.Net.HttpStatusCode.TooManyRequests
                or System.Net.HttpStatusCode.InternalServerError or System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable or System.Net.HttpStatusCode.GatewayTimeout,
            _ => false,
        };

    private async Task OnceAsync(string url, string destPath, IProgress<(long done, long? total)> progress, CancellationToken ct,
        Func<long> getDone, Action<long> setDone, Func<long?> getTotal, Action<long?> setTotal)
    {
        var have = getDone();
        if (have > 0 && (!File.Exists(destPath) || new FileInfo(destPath).Length != have)) { have = 0; setDone(0); setTotal(null); } // файл не тот, что мы писали: качаем заново
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        var append = false;
        if (have > 0 && resp.StatusCode == System.Net.HttpStatusCode.PartialContent && resp.Content.Headers.ContentRange?.From == have)
        {
            append = true;
            if (resp.Content.Headers.ContentRange.Length is { } len) setTotal(len);
        }
        else if (have > 0 && resp.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            setDone(0); setTotal(null);
            throw new IOException("сервер не принял докачку, начинаем сначала"); // следующая попытка пойдёт без Range
        }
        else
        {
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)resp.StatusCode, null, resp.StatusCode);
            if (resp.Content.Headers.ContentType?.MediaType is "text/html") throw new UserException("dl.htmlInstead");
            setDone(0);                                   // сервер отдал файл целиком (200): Range проигнорирован
            setTotal(resp.Content.Headers.ContentLength);
        }

        var all = getTotal();
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(destPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buf = new byte[1 << 16];
        var done = getDone(); var last = Stopwatch.GetTimestamp();
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            watchdog.CancelAfter(_stall);                 // таймер сбрасывается при каждом чтении
            int n;
            try { n = await src.ReadAsync(buf, watchdog.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException($"сервер молчит больше {_stall.TotalSeconds:0} с"); }
            if (n == 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n; setDone(done);
            if (Stopwatch.GetElapsedTime(last) > TimeSpan.FromMilliseconds(150)) { progress.Report((done, all)); last = Stopwatch.GetTimestamp(); }
        }
        progress.Report((done, all));
        if (all is { } t && done != t) throw new IOException($"получено {done} из {t} байт");
    }
}
