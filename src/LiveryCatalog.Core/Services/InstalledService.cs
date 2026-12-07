using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;

namespace LiveryCatalog.Core.Services;

public sealed class InstalledService
{
    /// <summary>Признак строки PMDG в списке установленного: настоящих папок с «:» в имени не бывает.</summary>
    public const string PmdgPrefix = "pmdg:";
    private readonly SettingsService _settings;
    private readonly InstallRegistry _registry;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    // Размер папки считается долго (в Community бывают десятки гигабайт и сотни тысяч файлов), поэтому считаем в фоне и запоминаем.
    // Ключ включает время изменения папки: переустановка создаёт папку заново и размер пересчитается.
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _sizeJob;

    /// <summary>Вызывается, когда размер очередной папки посчитан: (симулятор, папка, байты).</summary>
    public Action<Sim, string, long>? SizeReady { get; set; }

    public InstalledService(SettingsService settings, InstallRegistry registry, Action<string>? log = null)
    {
        _settings = settings; _registry = registry; _log = log ?? (_ => { });
    }

    private static string Key(Sim sim, string dir)
    {
        DateTime t; try { t = Directory.GetLastWriteTimeUtc(dir); } catch { t = default; }
        return $"{sim}|{dir}|{t.Ticks}";
    }

    public Task<InstalledPackage[]> ListAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        var all = new List<(Sim sim, string dir, InstalledPackage pkg)>();
        foreach (var sim in new[] { Sim.MSFS2024, Sim.MSFS2020 })
        {
            if (_settings.CommunityFor(sim) is not { Length: > 0 } community) continue;
            foreach (var p in CommunityFolder.List(sim, community, _registry, ct, withSizes: false, cachedSize: d => { lock (_gate) return _sizes.TryGetValue(Key(sim, d), out var v) ? v : null; }))
                all.Add((sim, Path.Combine(community, p.Folder), p));
        }

        // Ливреи PMDG живут внутри общих пакетов-компаньонов: показываем их отдельными строками и умеем убрать
        foreach (var e in _registry.AllPmdg())
        {
            if (_settings.CommunityFor(e.Sim) is not { Length: > 0 } community) continue;
            var present = e.Files.Where(f => File.Exists(Path.Combine(community, f.Package, f.Rel.Replace('/', Path.DirectorySeparatorChar)))).ToList();
            if (present.Count == 0) continue; // файлы убрали вручную
            long size = 0; foreach (var f in present) try { size += new FileInfo(Path.Combine(community, f.Package, f.Rel.Replace('/', Path.DirectorySeparatorChar))).Length; } catch { }
            all.Add((e.Sim, community, new InstalledPackage(PmdgPrefix + e.AddonId, e.Title, e.Sim, e.Version, size, e.AddonId, "pmdg")));
        }

        // Установщики, программы и прочее, что лежит в Загрузках приложения: показываем как «папка в Загрузках»
        var downloads = _settings.DownloadsDir();
        foreach (var e in _registry.AllSaved())
        {
            var leaf = DownloadsFolder.LeafIn(downloads, e.Path);
            if (leaf == null || !(Directory.Exists(e.Path) || File.Exists(e.Path))) continue; // другая папка Загрузок или убрали вручную
            long size;
            if (File.Exists(e.Path)) { try { size = new FileInfo(e.Path).Length; } catch { size = 0; } }
            else { lock (_gate) size = _sizes.TryGetValue(Key(e.Sim, e.Path), out var v) ? v : CommunityFolder.UnknownSize; }
            all.Add((e.Sim, e.Path, new InstalledPackage(DownloadsFolder.Prefix + leaf, e.Title, e.Sim, e.Version, size, e.AddonId, "downloads")));
        }

        var missing = all.Where(x => x.pkg.SizeBytes == CommunityFolder.UnknownSize).Select(x => (x.sim, x.dir, x.pkg.Folder)).ToList();
        if (missing.Count > 0) StartSizeJob(missing);
        return all.Select(x => x.pkg).ToArray();
    }, ct);

    private void StartSizeJob(List<(Sim sim, string dir, string folder)> missing)
    {
        CancellationTokenSource cts;
        lock (_gate) { _sizeJob?.Cancel(); _sizeJob = cts = new CancellationTokenSource(); }
        _ = Task.Run(() =>
        {
            foreach (var (sim, dir, folder) in missing)
            {
                if (cts.IsCancellationRequested) return;
                try
                {
                    var key = Key(sim, dir);
                    var size = CommunityFolder.DirSize(dir, cts.Token);
                    lock (_gate) _sizes[key] = size;
                    SizeReady?.Invoke(sim, folder, size);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) { _log($"Размер папки {folder}: {e.Message}"); }
            }
        });
    }

    public Task RemoveAsync(string folder, Sim sim) => Task.Run(() =>
    {
        if (folder.StartsWith(DownloadsFolder.Prefix, StringComparison.Ordinal))
        {
            DownloadsFolder.Remove(_settings.DownloadsDir(), sim, folder[DownloadsFolder.Prefix.Length..], _registry);
            _log($"Из Загрузок убрано: {folder[DownloadsFolder.Prefix.Length..]}");
            return;
        }
        var dir = _settings.CommunityFor(sim) ?? throw new UserException("path.notSet");
        if (folder.StartsWith(PmdgPrefix, StringComparison.Ordinal))
        {
            var entry = _registry.FindPmdg(sim, folder[PmdgPrefix.Length..]) ?? throw new UserException("remove.missing", folder);
            var n = PmdgLiveries.Remove(dir, entry.Files);
            _registry.RemovePmdg(sim, entry.AddonId);
            _log($"PMDG «{entry.Title}»: убрано файлов {n}");
            return;
        }
        CommunityFolder.Remove(dir, sim, folder, _registry);
    });

    /// <summary>Что из каталога уже стоит: id аддона → версия. Нужно, чтобы показать «Установлено» и «Есть обновление».</summary>
    public Dictionary<string, (Sim sim, string version)> InstalledByAddon()
    {
        var map = new Dictionary<string, (Sim, string)>();
        foreach (var e in _registry.All())
        {
            var dir = _settings.CommunityFor(e.Sim);
            if (dir == null || !Directory.Exists(Path.Combine(dir, e.Folder))) continue; // папку удалили вручную
            map[e.AddonId] = (e.Sim, e.Version);
        }
        foreach (var e in _registry.AllPmdg())
        {
            var dir = _settings.CommunityFor(e.Sim);
            if (dir == null || !e.Files.Any(f => File.Exists(Path.Combine(dir, f.Package, f.Rel.Replace('/', Path.DirectorySeparatorChar))))) continue;
            map[e.AddonId] = (e.Sim, e.Version);
        }
        return map;
    }
}
