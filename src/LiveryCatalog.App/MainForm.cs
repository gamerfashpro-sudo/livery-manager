using System.Runtime.InteropServices;
using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Bridge;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;
using LiveryCatalog.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LiveryCatalog.App;

public sealed class MainForm : Form
{
    private const string Host = "app.livery.local";
    private const int ResizeGrip = 6;
    private static readonly Color Bg = Color.FromArgb(11, 13, 18);

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Bg };
    private readonly UiThread _ui;
    private CoreWebView2Environment? _env;
    private BridgeRouter? _router;
    private DownloadManager? _downloads;
    private PtpTool? _ptp;
    private WebViewTransport? _transport;
    private HttpClient? _http;

    public MainForm()
    {
        _ui = new UiThread(this);
        Text = "Livery catalog";
        // Иконка берётся из самого exe (ApplicationIcon): так она одинакова на панели задач, в Alt+Tab и в окнах сайта
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { /* без иконки работать можно */ }
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1360, 860);
        MinimumSize = new Size(1000, 640);
        RestorePlacement();
        BackColor = Bg;
        // Тонкая рамка вокруг окна: на ней ловится изменение размера (поверх WebView2 мышь до формы не доходит)
        Padding = new Padding(ResizeGrip);
        Controls.Add(_web);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try { await InitAsync(); }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this,
                "Не найден Microsoft Edge WebView2 Runtime. Установите его: https://developer.microsoft.com/microsoft-edge/webview2/\n\n" +
                "Microsoft Edge WebView2 Runtime is not installed. Install it from the address above.",
                "Livery catalog", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
        catch (Exception ex)
        {
            FileLog.Write("Запуск не удался: " + ex);
            MessageBox.Show(this, "Не удалось запустить приложение:\n" + ex.Message + "\n\nПодробности: " + AppPaths.Logs, "Livery catalog", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private async Task InitAsync()
    {
        _env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewData);
        await _web.EnsureCoreWebView2Async(_env);
        var core = _web.CoreWebView2;

        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsNonClientRegionSupportEnabled = true; // CSS app-region: drag на заголовке окна
#if DEBUG
        core.Settings.AreDevToolsEnabled = true;
#else
        core.Settings.AreDevToolsEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(Host, AppPaths.UiDir, CoreWebView2HostResourceAccessKind.Allow);

        // Интерфейс не должен уходить на чужие страницы, а новые окна открываются во внешнем браузере
        core.NavigationStarting += (_, e) => { if (!IsOwnUrl(e.Uri)) { e.Cancel = true; OpenExternal(e.Uri); } };
        core.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };

        BuildServices(core);
        core.WebMessageReceived += OnWebMessage;
        core.Navigate($"https://{Host}/index.html");
    }

    private static bool IsOwnUrl(string uri) => uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase);
    private void OpenExternal(string uri) { if (BridgeWiring.IsSafeExternalUrl(uri)) new HostUi(this, _ui).OpenUrl(uri); }

    private void BuildServices(CoreWebView2 core)
    {
        void Log(string m) => FileLog.Write(m);
        var host = new HostUi(this, _ui);
        _router = new BridgeRouter(PostToUi, Log);

        var cacheDir = Path.Combine(core.Profile.ProfilePath, "Cache");
        var settings = new SettingsService(
            new JsonStore<StoredSettings>(AppPaths.File("settings.json")), new SimLocator(), host,
            imageCacheBytes: () => DirSize(cacheDir), systemDownloads: KnownFolders.Downloads,
            clearImageCache: () => _ui.RunAsync(() => core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache)).GetAwaiter().GetResult());
        var favorites = new FavoritesService(new JsonStore<StoredFavorites>(AppPaths.File("favorites.json")));
        var registry = new InstallRegistry(AppPaths.File("installed.json"));
        var installed = new InstalledService(settings, registry);

        // Остатки прерванной установки рядом с Community
        foreach (var sim in new[] { Sim.MSFS2024, Sim.MSFS2020 })
            if (settings.CommunityFor(sim) is { Length: > 0 } dir && Directory.Exists(dir)) PackageInstaller.CleanupStale(dir);

        _transport = new WebViewTransport(_ui, _env!, Log);
        _http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(20) })
        { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(core.Settings.UserAgent);
        _http.DefaultRequestHeaders.Referrer = new Uri("https://flightsim.to/");

        DownloadManager? downloads = null;
        var api = new RetryingClient(_transport, log: Log); // временные сбои сайта (обрыв, 429, 5xx) повторяются сами
        var catalog = new CatalogService(api, log: Log, onCards: cards => downloads?.NoteCards(cards));
        var ptp = new PtpTool(Path.Combine(AppPaths.Root, "tools"));
        var archives = ExternalArchiveExtractor.Discover();
        Log(archives.IsAvailable ? $"Распаковка RAR/7z: {string.Join(", ", archives.Tools.Select(t => t.Path))}" : "Распаковка RAR/7z: ни 7-Zip, ни tar.exe не найдено");
        BridgeWiring.RegisterArchives(_router, archives);
        BridgeWiring.RegisterShortcuts(_router, new WindowsShortcuts());
        downloads = new DownloadManager(
            new FlightsimDownloadSource(api, new HttpFileFetcher(_http, log: Log)), new PackageInstaller(), registry, settings,
            BridgeWiring.StateEmitter(_router), AppPaths.Temp, Log, browser: new PageDownloadUi(this, _ui, _env!), ptp: ptp, archives: archives,
            description: async (card, ct) => (await catalog.DetailsAsync(card.Id, card.Slug, ct)).DescriptionHtml);
        _ptp = ptp;
        _downloads = downloads;
        var account = new AccountService(_transport, new LoginUi(this, _ui, _env!), Log);

        BridgeWiring.RegisterLocal(_router, settings, favorites, installed, host, Log);
        BridgeWiring.RegisterCatalog(_router, catalog);
        BridgeWiring.RegisterDownloads(_router, downloads);
        BridgeWiring.RegisterAccount(_router, account);
        BridgeWiring.RegisterPtp(_router, _ptp!);
        BridgeWiring.RegisterUpdates(_router, new UpdateChecker(catalog, registry, Log));
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsOwnUrl(e.Source)) return; // команды принимаем только от своего интерфейса
        var json = e.WebMessageAsJson;
        var router = _router;
        if (router != null) _ = Task.Run(() => router.HandleAsync(json));
    }

    private void PostToUi(string json) => _ui.Post(() => _web.CoreWebView2?.PostWebMessageAsJson(json));

    private static long DirSize(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch { return 0; }
    }

    // ───────── окно без рамки

    public void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        else
        {
            MaximizedBounds = Screen.FromControl(this).WorkingArea;
            WindowState = FormWindowState.Maximized;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Padding = WindowState == FormWindowState.Maximized ? Padding.Empty : new Padding(ResizeGrip);
    }

    private const int WM_NCHITTEST = 0x84;
    private const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
        {
            var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            var l = p.X < ResizeGrip; var r = p.X >= ClientSize.Width - ResizeGrip;
            var t = p.Y < ResizeGrip; var b = p.Y >= ClientSize.Height - ResizeGrip;
            var hit = (l, r, t, b) switch
            {
                (true, _, true, _) => HTTOPLEFT, (_, true, true, _) => HTTOPRIGHT,
                (true, _, _, true) => HTBOTTOMLEFT, (_, true, _, true) => HTBOTTOMRIGHT,
                (true, _, _, _) => HTLEFT, (_, true, _, _) => HTRIGHT,
                (_, _, true, _) => HTTOP, (_, _, _, true) => HTBOTTOM,
                _ => 0,
            };
            if (hit != 0) { m.Result = (IntPtr)hit; return; }
        }
        base.WndProc(ref m);
    }

    private static readonly JsonStore<WindowPlacement> PlacementStore = new(AppPaths.File("window.json"));

    /// <summary>Возвращает окно туда, где оно было закрыто; если монитора больше нет — по центру, как при первом запуске.</summary>
    private void RestorePlacement()
    {
        try
        {
            var saved = PlacementStore.Load();
            var areas = Screen.AllScreens.Select(s => new Rect(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height)).ToList();
            var r = WindowPlacementRules.Resolve(saved, areas, MinimumSize.Width, MinimumSize.Height);
            if (r is not { } rect) return;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(rect.X, rect.Y, rect.Width, rect.Height);
            if (saved.Maximized) WindowState = FormWindowState.Maximized;
        }
        catch (Exception ex) { FileLog.Write("Положение окна: " + ex.Message); }
    }

    private void SavePlacement()
    {
        try
        {
            if (WindowState == FormWindowState.Minimized) return;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            PlacementStore.Save(new WindowPlacement { X = b.X, Y = b.Y, Width = b.Width, Height = b.Height, Maximized = WindowState == FormWindowState.Maximized, Valid = true });
        }
        catch (Exception ex) { FileLog.Write("Положение окна: " + ex.Message); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        SavePlacement();
        // Останавливаем загрузки, чтобы не остались временные файлы и недоустановленные пакеты
        try
        {
            _downloads?.CancelAll();
            if (_downloads != null) Task.WhenAny(_downloads.WhenIdle(), Task.Delay(3000)).GetAwaiter().GetResult();
        }
        catch (Exception ex) { FileLog.Write("Закрытие: " + ex.Message); }
        _transport?.Dispose();
        _http?.Dispose();
    }
}
