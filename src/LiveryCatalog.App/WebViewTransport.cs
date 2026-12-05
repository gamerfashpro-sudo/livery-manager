using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using LiveryCatalog.Core.Api;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LiveryCatalog.App;

/// <summary>
/// Запросы к flightsim.to из скрытого окна WebView2, которое открыто на самом сайте: fetch выполняется со страницы,
/// поэтому с cookie пользователя (вход, Cloudflare) и без проблем с CORS. Окно живёт за пределами экрана.
/// </summary>
public sealed class WebViewTransport : IFlightsimClient, IDisposable
{
    private const string Home = "https://flightsim.to/";
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(60);

    private readonly UiThread _ui;
    private readonly CoreWebView2Environment _env;
    private readonly Action<string> _log;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<FetchResult>> _pending = new();
    private readonly object _initGate = new();
    private Task? _init;
    private Form? _host;
    private WebView2? _view;

    private sealed record FetchResult(int Status, string Body, string? Error);

    public WebViewTransport(UiThread ui, CoreWebView2Environment env, Action<string> log) { _ui = ui; _env = env; _log = log; }

    /// <summary>User-Agent браузера: тот же используем для скачивания файлов, чтобы сайт видел один и тот же клиент.</summary>
    public string? UserAgent { get; private set; }

    public Task EnsureReadyAsync()
    {
        lock (_initGate) return _init ??= _ui.RunAsync(InitAsync);
    }

    private async Task InitAsync()
    {
        _host = new Form
        {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-20000, -20000), Size = new Size(1000, 700),
        };
        _view = new WebView2 { Dock = DockStyle.Fill };
        _host.Controls.Add(_view);
        _host.Show();

        await _view.EnsureCoreWebView2Async(_env);
        var core = _view.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.IsMuted = true;
        core.NewWindowRequested += (_, e) => e.Handled = true; // сайт не должен открывать окна
        core.WebMessageReceived += OnMessage;
        UserAgent = core.Settings.UserAgent;

        await NavigateHomeAsync();
    }

    private async Task NavigateHomeAsync()
    {
        var core = _view!.CoreWebView2;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? s, CoreWebView2NavigationCompletedEventArgs e) { core.NavigationCompleted -= Handler; done.TrySetResult(e.IsSuccess); }
        core.NavigationCompleted += Handler;
        core.Navigate(Home);
        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        if (finished != done.Task) { core.NavigationCompleted -= Handler; throw new HttpRequestException("flightsim.to не открылся за 30 секунд"); }
        if (!await done.Task) throw new HttpRequestException("flightsim.to не открылся (нет сети?)");
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var json = e.TryGetWebMessageAsString();
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var id = r.GetProperty("id").GetString()!;
            if (!_pending.TryRemove(id, out var tcs)) return;
            tcs.TrySetResult(r.TryGetProperty("error", out var err)
                ? new FetchResult(0, "", err.GetString())
                : new FetchResult(r.GetProperty("status").GetInt32(), r.GetProperty("body").GetString() ?? "", null));
        }
        catch (Exception ex) { _log("Транспорт: не разобрано сообщение страницы: " + ex.Message); }
    }

    public async Task<JsonElement> GetJsonAsync(string pathAndQuery, CancellationToken ct = default)
    {
        // Только API сайта: путь приходит из ядра, но проверка дешёвая и исключает fetch на чужие адреса
        if (!pathAndQuery.StartsWith("/backend/", StringComparison.Ordinal)) throw new ArgumentException("Только /backend/: " + pathAndQuery);
        await EnsureReadyAsync();

        var res = await FetchAsync(pathAndQuery, ct);
        if (IsChallenge(res))
        {
            // Cloudflare ещё проверял браузер: перезагружаем главную страницу и пробуем один раз ещё
            _log("Cloudflare ответил проверкой, повтор после перезагрузки страницы");
            await _ui.RunAsync(NavigateHomeAsync);
            await Task.Delay(1500, ct);
            res = await FetchAsync(pathAndQuery, ct);
        }

        if (res.Error != null) throw new HttpRequestException("сеть: " + res.Error);
        if (res.Status is < 200 or > 299)
        {
            var ex = SiteHttpException.FromBody((HttpStatusCode)res.Status, res.Body);
            _log($"HTTP {res.Status} на {pathAndQuery}: {ex.BodySnippet}"); // тело ответа объясняет причину отказа
            throw ex;
        }
        try
        {
            using var doc = JsonDocument.Parse(res.Body);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            // 200, но не JSON: обычно страница проверки или входа вместо ответа API
            _log("Ответ не JSON: " + (res.Body.Length > 200 ? res.Body[..200] : res.Body));
            throw new HttpRequestException("ответ сайта не похож на данные", null, HttpStatusCode.BadGateway);
        }
    }

    private static bool IsChallenge(FetchResult r) =>
        r.Status is 403 or 503 && (r.Body.Contains("Just a moment", StringComparison.OrdinalIgnoreCase) || r.Body.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase));

    private async Task<FetchResult> FetchAsync(string path, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<FetchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        // Данные вставляются как JSON-строки, а не склеиваются в код
        var script = $$"""
            (async () => {
              const id = {{JsonSerializer.Serialize(id)}};
              try {
                const r = await fetch({{JsonSerializer.Serialize(path)}}, { credentials: 'include', headers: { 'Accept': 'application/json' } });
                const body = await r.text();
                window.chrome.webview.postMessage(JSON.stringify({ id, status: r.status, body }));
              } catch (e) {
                window.chrome.webview.postMessage(JSON.stringify({ id, error: String(e) }));
              }
            })();
            """;
        try
        {
            await _ui.RunAsync(async () => { await _view!.CoreWebView2.ExecuteScriptAsync(script); });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(FetchTimeout);
            await using var _ = timeout.Token.Register(() => tcs.TrySetCanceled());
            try { return await tcs.Task; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException("flightsim.to не ответил за минуту"); }
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public void Dispose()
    {
        try { _ui.Post(() => { _view?.Dispose(); _host?.Dispose(); }); } catch { }
    }
}
