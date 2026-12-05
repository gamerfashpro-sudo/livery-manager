// Связь с интерфейсом. Протокол описан в livery-ui/src/bridge/bridge.ts:
//   UI → C#:  { type, payload }            — команда
//             { type, id, payload }        — запрос, ждёт ответ
//   C# → UI:  { type: "response", id, ok, payload | error }  — ответ
//             { type, payload }            — событие
using System.Net.Http;
using LiveryCatalog.Core.Api;
using System.Text.Json;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Bridge;

public sealed class BridgeRouter
{
    private readonly Action<string> _post;
    private readonly Action<string> _log;
    private readonly Dictionary<string, Func<JsonElement, Task<object?>>> _requests = new();
    private readonly Dictionary<string, Action<JsonElement>> _commands = new();

    /// <param name="post">отправить JSON в интерфейс; может вызываться из любых потоков</param>
    public BridgeRouter(Action<string> post, Action<string>? log = null)
    {
        _post = post;
        _log = log ?? (_ => { });
    }

    public void Request<TIn, TOut>(string type, Func<TIn, Task<TOut>> handler) =>
        _requests[type] = async p => await handler(Read<TIn>(p));

    public void Request<TIn>(string type, Func<TIn, Task> handler) =>
        _requests[type] = async p => { await handler(Read<TIn>(p)); return null; };

    public void Request<TOut>(string type, Func<Task<TOut>> handler) =>
        _requests[type] = async _ => await handler();

    public void Command<TIn>(string type, Action<TIn> handler) =>
        _commands[type] = p => handler(Read<TIn>(p));

    public void Command(string type, Action handler) => _commands[type] = _ => handler();

    /// <summary>Событие от C# к интерфейсу, например смена состояния загрузки.</summary>
    public void Emit(string type, object? payload) => _post(Json.Serialize(new { type, payload }));

    private static T Read<T>(JsonElement p)
    {
        if (p.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return default!;
        return p.Deserialize<T>(Json.Options)!;
    }

    /// <summary>Разбирает одно сообщение от интерфейса. Завершается, когда ответ на запрос уже отправлен.</summary>
    public async Task HandleAsync(string json)
    {
        JsonElement root;
        string type; string? id = null; JsonElement payload = default;
        try
        {
            using var doc = JsonDocument.Parse(json);
            root = doc.RootElement.Clone();
            type = root.GetProperty("type").GetString() ?? "";
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String) id = idEl.GetString();
            if (root.TryGetProperty("payload", out var pl)) payload = pl;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _log("Сообщение от интерфейса не разобрано: " + Trim(json));
            return;
        }

        if (id != null)
        {
            if (!_requests.TryGetValue(type, out var handler)) { Respond(id, false, null, $"Unknown request: {type}"); return; }
            try { Respond(id, true, await handler(payload), null); }
            catch (Exception e) { Respond(id, false, null, ErrorText.From(e, _log, type)); }
            return;
        }

        if (!_commands.TryGetValue(type, out var cmd)) { _log("Неизвестная команда: " + type); return; }
        try { cmd(payload); }
        catch (Exception e) { _log($"Команда {type} упала: {e}"); }
    }

    private void Respond(string id, bool ok, object? payload, string? error) =>
        _post(ok
            ? Json.Serialize(new { type = "response", id, ok = true, payload })
            : Json.Serialize(new { type = "response", id, ok = false, error }));

    private static string Trim(string s) => s.Length <= 200 ? s : s[..200] + "…";
}

public static class ErrorText
{
    /// <summary>Что показать пользователю. Подробности внутренних ошибок уходят в журнал, а не на экран.</summary>
    public static string From(Exception e, Action<string>? log = null, string? context = null)
    {
        switch (e)
        {
            case UserException u: return u.Message;
            case OperationCanceledException: return Messages.Get("op.cancelled");
            case SiteHttpException s when s.SiteMessage is { Length: > 0 } text: return Messages.Get("net.httpMsg", (int)s.StatusCode!, text);
            case HttpRequestException h when h.StatusCode is { } code: return Messages.Get("net.http", (int)code);
            case HttpRequestException h: return Messages.Get("net.fail", h.Message);
            default:
                log?.Invoke($"Необработанная ошибка{(context == null ? "" : " в " + context)}: {e}");
                return Messages.Get("err.internal", e.GetType().Name);
        }
    }
}
