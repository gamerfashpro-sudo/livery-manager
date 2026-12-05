using System.Net;
using LiveryCatalog.Core.Api;

namespace LiveryCatalog.Core.Api;

/// <summary>Скачивание с flightsim.to: ссылку даёт сайт (с cookie пользователя), сам файл качается напрямую.</summary>
public sealed class FlightsimDownloadSource : IDownloadSource
{
    private readonly IFlightsimClient _client;
    private readonly HttpFileFetcher _fetcher;

    public FlightsimDownloadSource(IFlightsimClient client, HttpFileFetcher fetcher) { _client = client; _fetcher = fetcher; }

    public async Task<DownloadTicket> ResolveAsync(string addonId, int fileId, CancellationToken ct)
    {
        try
        {
            var root = await _client.GetJsonAsync($"/backend/files/download?id={Uri.EscapeDataString(addonId)}&attachment={fileId}", ct);
            return DownloadResponse.Parse(root);
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new UserException("dl.login");
        }
    }

    public Task FetchAsync(DownloadTicket ticket, string destPath, IProgress<(long done, long? total)> progress, CancellationToken ct) =>
        _fetcher.FetchAsync(ticket.Url, destPath, progress, ct);
}
