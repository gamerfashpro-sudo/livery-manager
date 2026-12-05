using System.Net;
using System.Text.Json;

namespace LiveryCatalog.Core.Api;

/// <summary>Сайт ответил ошибкой. Из тела ответа достаём текст ошибки: он объясняет причину лучше, чем один код.</summary>
public sealed class SiteHttpException : HttpRequestException
{
    public string? SiteMessage { get; }
    public bool UpSell { get; }
    public string BodySnippet { get; }

    public SiteHttpException(HttpStatusCode status, string? siteMessage, bool upSell, string bodySnippet)
        : base($"HTTP {(int)status}" + (string.IsNullOrEmpty(siteMessage) ? "" : ": " + siteMessage), null, status)
    {
        SiteMessage = siteMessage; UpSell = upSell; BodySnippet = bodySnippet;
    }

    /// <summary>Сайт отвечает JSON вида { error | message, upSellModal }. HTML и пустое тело дают только код.</summary>
    public static SiteHttpException FromBody(HttpStatusCode status, string? body)
    {
        body ??= "";
        var snippet = body.Length > 300 ? body[..300] : body;
        string? msg = null; var upsell = false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (r.ValueKind == JsonValueKind.Object)
            {
                msg = r.Str("error", r.Str("message"));
                if (msg.Length == 0) msg = null;
                upsell = IsSet(r, "upSellModal") || IsSet(r, "upsellModal");
            }
        }
        catch (JsonException) { /* не JSON — например страница Cloudflare */ }
        if (msg is { Length: > 300 }) msg = msg[..300];
        return new SiteHttpException(status, msg, upsell, snippet);
    }

    private static bool IsSet(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.Object);
}
