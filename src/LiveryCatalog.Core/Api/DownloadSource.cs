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
    Task<BrowserFile> DownloadAsync(string pageUrl, string destDir, string hint, IProgress<(long done, long? total)> progress, CancellationToken ct);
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

/// <summary>Скачивание файла по прямой ссылке через HttpClient. Cookie сайта не нужны, если ссылка подписана (проверится на живом сайте).</summary>
public sealed class HttpFileFetcher
{
    private readonly HttpClient _http;
    public HttpFileFetcher(HttpClient http) { _http = http; }

    public async Task FetchAsync(string url, string destPath, IProgress<(long done, long? total)> progress, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)resp.StatusCode, null, resp.StatusCode);
        if (resp.Content.Headers.ContentType?.MediaType is "text/html") throw new UserException("dl.htmlInstead");

        var total = resp.Content.Headers.ContentLength;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buf = new byte[1 << 16];
        long done = 0; var last = Stopwatch.GetTimestamp();
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if (Stopwatch.GetElapsedTime(last) > TimeSpan.FromMilliseconds(150)) { progress.Report((done, total)); last = Stopwatch.GetTimestamp(); }
        }
        progress.Report((done, total));
        if (total is { } t && done != t) throw new IOException($"получено {done} из {t} байт");
    }
}
