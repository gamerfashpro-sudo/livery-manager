// Какой запрос интерфейса какому сервису отдаётся.
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;
using LiveryCatalog.Core.Services;

namespace LiveryCatalog.Core.Bridge;

public static class BridgeWiring
{
    private sealed record SimArg(Sim Sim);
    private sealed record PathArg(Sim Sim, string? Path);
    private sealed record LangArg(string Lang);
    private sealed record ToggleArg(string Id, bool Favorite, AddonCard Card);
    private sealed record RemoveArg(string Folder, Sim Sim);
    private sealed record UrlArg(string Url);
    private sealed record PathOnlyArg(string Path);
    private sealed record DetailsArg(string Id, string Slug);
    private sealed record CommentsArg(string Id, string Slug, int Page);
    private sealed record FilesArg(string Id);
    private sealed record RelatedArg(string Id, string Aircraft, string Category);
    private sealed record StartArg(string Id, AddonCard Card, int[] FileIds, Sim Sim);
    private sealed record IdArg(string Id);
    private sealed record StateEvent(string Id, DownloadState State, AddonCard? Card);
    private sealed record SizeEvent(Sim Sim, string Folder, long SizeBytes);
    private sealed record DetectResult(AppSettings Settings, Sim[] Found);

    /// <summary>Только http и https: адрес приходит из интерфейса, а значит и из текста чужого описания.</summary>
    public static bool IsSafeExternalUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    /// <summary>Папки Загрузок приложения до первого сохранения нет: если просят открыть именно её, создаём.</summary>
    public static void EnsureDownloadsDir(string path, SettingsService settings)
    {
        try
        {
            var want = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var dir = Path.GetFullPath(settings.DownloadsDir()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(want, dir, StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(dir);
        }
        catch { /* путь некорректный или нет прав: дальше IsAppFolder его отклонит */ }
    }

    /// <summary>Путь лежит внутри папки Загрузок приложения или одной из папок Community и существует.</summary>
    public static bool IsAppFolder(string path, SettingsService settings)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0')) return false;
        string full;
        try { full = Path.GetFullPath(path); } catch { return false; }
        if (!Directory.Exists(full)) return false;
        var roots = new[] { settings.DownloadsDir(), settings.CommunityFor(Sim.MSFS2024), settings.CommunityFor(Sim.MSFS2020) };
        foreach (var r in roots)
        {
            if (string.IsNullOrEmpty(r)) continue;
            var root = Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if ((full + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static void RegisterLocal(BridgeRouter r, SettingsService settings, FavoritesService favorites, InstalledService installed, IHostUi ui, Action<string>? log = null)
    {
        installed.SizeReady = (sim, folder, size) => r.Emit("installed.size", new SizeEvent(sim, folder, size));
        r.Command("window.minimize", () => ui.WindowCommand("minimize"));
        r.Command("window.maximizeToggle", () => ui.WindowCommand("maximizeToggle"));
        r.Command("window.close", () => ui.WindowCommand("close"));
        r.Command<LangArg>("settings.setLanguage", a => settings.SetLanguage(a.Lang));
        r.Command<UrlArg>("link.open", a =>
        {
            if (IsSafeExternalUrl(a.Url)) ui.OpenUrl(a.Url);
            else log?.Invoke("link.open отклонён: " + a.Url);
        });
        r.Command<PathOnlyArg>("folder.open", a =>
        {
            // Открываем только папки приложения: Загрузки и Community, чтобы интерфейс не мог запускать произвольные пути
            EnsureDownloadsDir(a.Path, settings);
            if (IsAppFolder(a.Path, settings)) ui.OpenFolder(a.Path);
            else log?.Invoke("folder.open отклонён: " + a.Path);
        });
        r.Command<ToggleArg>("favorites.toggle", a => favorites.Toggle(a.Id, a.Favorite, a.Card));

        r.Request("settings.get", () => Task.FromResult(settings.Get()));
        r.Request<PathArg, AppSettings>("settings.setPath", a => Task.Run(() => settings.SetPath(a.Sim, a.Path)));
        r.Request<SimArg, AppSettings>("settings.setPreferredSim", a => Task.FromResult(settings.SetPreferredSim(a.Sim)));
        r.Request<SimArg, string?>("settings.pickFolder", a => settings.PickFolderAsync(a.Sim));
        r.Request("settings.detect", () => Task.Run(() => { var (s, f) = settings.Detect(); return new DetectResult(s, f); }));
        r.Request("settings.clearImageCache", () => Task.Run(settings.ClearImageCache));
        r.Request("favorites.list", () => Task.FromResult(favorites.List()));
        r.Request("installed.list", () => installed.ListAsync());
        r.Request<RemoveArg>("installed.remove", a => installed.RemoveAsync(a.Folder, a.Sim));
    }

    /// <summary>Запросы, которым нужен сайт flightsim.to.</summary>
    public static void RegisterUpdates(BridgeRouter r, UpdateChecker updates) =>
        r.Request("updates.check", () => updates.CheckAsync());

    public static void RegisterCatalog(BridgeRouter r, CatalogService catalog)
    {
        r.Request<CatalogQuery, CatalogPage>("catalog.query", q => catalog.QueryAsync(q));
        r.Request("catalog.facets", () => catalog.FacetsAsync());
        r.Request<TrendingQuery, CatalogPage>("catalog.trending", q => catalog.TrendingAsync(q));
        r.Request<DetailsArg, AddonDetails>("addon.details", a => catalog.DetailsAsync(a.Id, a.Slug));
        r.Request<CommentsArg, CommentsPage>("addon.comments", a => catalog.CommentsAsync(a.Id, a.Slug, a.Page));
        r.Request<FilesArg, AddonFile[]>("addon.files", a => catalog.FilesAsync(a.Id));
        r.Request<RelatedArg, AddonCard[]>("addon.related", a => catalog.RelatedAsync(a.Id, a.Aircraft, a.Category));
    }

    /// <summary>Событие смены состояния загрузки для интерфейса. Передайте его в DownloadManager как emit.</summary>
    public static Action<string, DownloadState, AddonCard?> StateEmitter(BridgeRouter r) =>
        (id, state, card) => r.Emit("download.state", new StateEvent(id, state, card));

    public static void RegisterDownloads(BridgeRouter r, DownloadManager downloads)
    {
        r.Request("downloads.states", () => Task.FromResult(downloads.States()));
        r.Command<StartArg>("download.start", a => downloads.Start(a.Id, a.Card, a.FileIds, a.Sim));
        r.Command<IdArg>("download.cancel", a => downloads.Cancel(a.Id));
        r.Command<IdArg>("download.warm", a => downloads.Prewarm(a.Id));
    }

    /// <summary>Чем распаковываются RAR и 7z на этом компьютере (для строки в Настройках).</summary>
    public sealed record ArchivesStatus(bool Available, string Tool);

    public static void RegisterArchives(BridgeRouter r, IArchiveExtractor archives) =>
        r.Request("archives.status", () => Task.FromResult(new ArchivesStatus(archives.IsAvailable, archives.Name)));

    private sealed record ShortcutArg(string Place);

    public static void RegisterShortcuts(BridgeRouter r, IShortcutMaker maker)
    {
        ShortcutStatus Status() => new(maker.Exists(ShortcutPlace.Desktop), maker.Exists(ShortcutPlace.StartMenu));
        r.Request("shortcut.status", () => Task.FromResult(Status()));
        r.Request<ShortcutArg, ShortcutStatus>("shortcut.create", a =>
        {
            var place = a.Place switch { "desktop" => ShortcutPlace.Desktop, "startMenu" => ShortcutPlace.StartMenu, _ => throw new UserException("shortcut.badPlace", a.Place) };
            maker.Create(place);
            return Task.FromResult(Status());
        });
    }

    public static void RegisterPtp(BridgeRouter r, IPtpTool tool)
    {
        r.Request("ptp.status", () => Task.FromResult(tool.Status()));
        r.Request("ptp.install", () => tool.InstallAsync(CancellationToken.None));
        r.Request("ptp.remove", () => Task.FromResult(tool.Remove()));
    }

    public static void RegisterAccount(BridgeRouter r, AccountService account)
    {
        r.Request("account.status", () => account.StatusAsync());
        r.Request("account.login", () => account.LoginAsync());
    }
}
