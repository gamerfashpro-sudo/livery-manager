using System.Net;
using System.Text.Json;
using LiveryCatalog.Core.Api;

namespace LiveryCatalog.Core.Services;

public sealed record AccountStatus(bool LoggedIn, string? Name);

/// <summary>Окно входа открывает оболочка приложения: ядро видит только этот интерфейс.</summary>
public interface IAccountUi
{
    /// <summary>Показывает страницу входа flightsim.to и возвращается, когда пользователь закрыл окно.</summary>
    Task OpenLoginAsync();
}

public sealed class AccountService
{
    private readonly IFlightsimClient _client;
    private readonly IAccountUi _ui;
    private readonly Action<string> _log;

    public AccountService(IFlightsimClient client, IAccountUi ui, Action<string>? log = null)
    {
        _client = client; _ui = ui; _log = log ?? (_ => { });
    }

    /// <summary>
    /// Вошёл ли пользователь. Форма ответа user/me не подтверждена, поэтому: 401/403 или пустой ответ — не вошёл,
    /// объект с именем или id — вошёл. Сетевая ошибка не значит «не вошёл», её отдаём наружу.
    /// </summary>
    public async Task<AccountStatus> StatusAsync(CancellationToken ct = default)
    {
        JsonElement root;
        try { root = await _client.GetJsonAsync("/backend/user/me", ct); }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new AccountStatus(false, null);
        }
        return Parse(root);
    }

    public static AccountStatus Parse(JsonElement root)
    {
        var u = root;
        foreach (var key in new[] { "data", "user" })
            if (u.ValueKind == JsonValueKind.Object && u.TryGetProperty(key, out var inner) && inner.ValueKind == JsonValueKind.Object) u = inner;
        if (u.ValueKind != JsonValueKind.Object) return new AccountStatus(false, null);

        var name = u.Str("username", u.Str("name", u.Str("displayName")));
        var hasId = u.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.Number or JsonValueKind.String && id.ToString() is { Length: > 0 } s && s != "0";
        return name.Length > 0 || hasId ? new AccountStatus(true, name.Length > 0 ? name : null) : new AccountStatus(false, null);
    }

    public async Task<AccountStatus> LoginAsync(CancellationToken ct = default)
    {
        await _ui.OpenLoginAsync();
        return await StatusAsync(ct);
    }
}
