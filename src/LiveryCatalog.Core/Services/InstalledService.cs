using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;

namespace LiveryCatalog.Core.Services;

public sealed class InstalledService
{
    private readonly SettingsService _settings;
    private readonly InstallRegistry _registry;

    public InstalledService(SettingsService settings, InstallRegistry registry) { _settings = settings; _registry = registry; }

    public Task<InstalledPackage[]> ListAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        var all = new List<InstalledPackage>();
        foreach (var sim in new[] { Sim.MSFS2024, Sim.MSFS2020 })
            if (_settings.CommunityFor(sim) is { Length: > 0 } dir) all.AddRange(CommunityFolder.List(sim, dir, _registry, ct));
        return all.ToArray();
    }, ct);

    public Task RemoveAsync(string folder, Sim sim) => Task.Run(() =>
    {
        var dir = _settings.CommunityFor(sim) ?? throw new UserException("path.notSet");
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
        return map;
    }
}
