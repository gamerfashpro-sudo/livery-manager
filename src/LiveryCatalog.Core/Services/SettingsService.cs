using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;

namespace LiveryCatalog.Core.Services;

public sealed class StoredSettings
{
    public string? Community2024 { get; set; }
    public string? Community2020 { get; set; }
    public Sim PreferredSim { get; set; } = Sim.MSFS2024;
    public string Language { get; set; } = "ru";
    /// <summary>Свой путь для того, что не ставится в Community; null — обычная папка Загрузки системы.</summary>
    public string? DownloadsDir { get; set; }
}

/// <summary>Системные диалоги и окно: реализует оболочка приложения, а ядро видит только этот интерфейс.</summary>
public interface IHostUi
{
    /// <summary>Диалог выбора папки; null — пользователь отменил.</summary>
    Task<string?> PickFolderAsync(Sim sim);
    void OpenUrl(string url);
    void WindowCommand(string command); // minimize, maximizeToggle, close
    /// <summary>Открыть папку в Проводнике. По умолчанию ничего не делает (тесты).</summary>
    void OpenFolder(string path) { }
}

public sealed class SettingsService
{
    private readonly JsonStore<StoredSettings> _store;
    private readonly SimLocator _locator;
    private readonly IHostUi _ui;
    private readonly Func<long> _imageCacheBytes;
    private readonly Action _clearImageCache;
    private readonly Func<string?> _systemDownloads;
    private readonly object _gate = new();
    private StoredSettings _s;

    public SettingsService(JsonStore<StoredSettings> store, SimLocator locator, IHostUi ui, Func<long>? imageCacheBytes = null, Action? clearImageCache = null, Func<string?>? systemDownloads = null)
    {
        _store = store; _locator = locator; _ui = ui;
        _systemDownloads = systemDownloads ?? (() => null);
        _imageCacheBytes = imageCacheBytes ?? (() => 0);
        _clearImageCache = clearImageCache ?? (() => { });
        _s = store.Load();
        Messages.Lang = _s.Language == "en" ? "en" : "ru";
    }

    public AppSettings Get() { lock (_gate) return Snapshot(); }

    private AppSettings Snapshot() => new(_s.Community2024, _s.Community2020, _s.PreferredSim, _imageCacheBytes(), DownloadsDirLocked());

    /// <summary>Куда складывается всё, что не ставится в Community: «Загрузки\Livery Catalog».</summary>
    public string DownloadsDir() { lock (_gate) return DownloadsDirLocked(); }

    private string DownloadsDirLocked()
    {
        if (!string.IsNullOrWhiteSpace(_s.DownloadsDir)) return _s.DownloadsDir!;
        var sys = _systemDownloads();
        if (string.IsNullOrWhiteSpace(sys)) sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Path.Combine(sys, "Livery Catalog");
    }

    public string? CommunityFor(Sim sim) { lock (_gate) return sim == Sim.MSFS2024 ? _s.Community2024 : _s.Community2020; }

    /// <summary>null — сбросить путь. Пустая строка — ошибка пользователя.</summary>
    public AppSettings SetPath(Sim sim, string? path)
    {
        string? valid = null;
        if (path != null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new UserException("path.empty");
            valid = CommunityFolder.Validate(path);
        }
        lock (_gate)
        {
            if (sim == Sim.MSFS2024) _s.Community2024 = valid; else _s.Community2020 = valid;
            _store.Save(_s);
            return Snapshot();
        }
    }

    public AppSettings SetPreferredSim(Sim sim)
    {
        lock (_gate) { _s.PreferredSim = sim; _store.Save(_s); return Snapshot(); }
    }

    public void SetLanguage(string lang)
    {
        var l = lang == "en" ? "en" : "ru";
        Messages.Lang = l;
        lock (_gate) { _s.Language = l; _store.Save(_s); }
    }

    public Task<string?> PickFolderAsync(Sim sim) => _ui.PickFolderAsync(sim);

    /// <summary>Заполняет только ещё не заданные пути. found — что нашли и записали.</summary>
    public (AppSettings settings, Sim[] found) Detect()
    {
        var found = new List<Sim>();
        lock (_gate)
        {
            foreach (var sim in new[] { Sim.MSFS2024, Sim.MSFS2020 })
            {
                var cur = sim == Sim.MSFS2024 ? _s.Community2024 : _s.Community2020;
                if (!string.IsNullOrEmpty(cur)) continue;
                var path = _locator.Find(sim);
                if (path == null) continue;
                try { path = CommunityFolder.Validate(path); } catch (UserException) { continue; } // нашли, но писать туда нельзя
                if (sim == Sim.MSFS2024) _s.Community2024 = path; else _s.Community2020 = path;
                found.Add(sim);
            }
            if (found.Count > 0) _store.Save(_s);
            return (Snapshot(), found.ToArray());
        }
    }

    public AppSettings ClearImageCache()
    {
        _clearImageCache();
        return Get();
    }
}
