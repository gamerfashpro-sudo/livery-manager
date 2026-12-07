// Проверка обновлений: для каждого установленного через приложение аддона спрашиваем у сайта актуальную версию.
// Состояния «Есть обновление» выставляет DownloadManager.NoteCards: подробности аддона проходят через него же.
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;

namespace LiveryCatalog.Core.Services;

public sealed record UpdateInfo(string AddonId, string Title, string Installed, string Latest);
/// <summary>Checked — сколько аддонов спросили, Failed — на сколько сайт не ответил, Updates — у каких версия отличается.</summary>
public sealed record UpdateReport(int Checked, int Failed, UpdateInfo[] Updates);

public sealed class UpdateChecker
{
    /// <summary>За один раз спрашиваем не больше стольких аддонов и не больше трёх одновременно: сайт за Cloudflare, лишние запросы ему ни к чему.</summary>
    public const int MaxPerRun = 60;
    private const int Parallel = 3;

    private readonly CatalogService _catalog;
    private readonly InstallRegistry _registry;
    private readonly Action<string> _log;

    public UpdateChecker(CatalogService catalog, InstallRegistry registry, Action<string>? log = null)
    {
        _catalog = catalog; _registry = registry; _log = log ?? (_ => { });
    }

    private sealed record Target(string AddonId, string Title, string Version, string Slug);

    /// <summary>Один аддон может стоять и в Community, и в PMDG, и в Загрузках: спрашиваем один раз, версия берётся самая новая из записанных.</summary>
    private List<Target> Targets()
    {
        var all = _registry.All().Select(e => new Target(e.AddonId, e.Title, e.Version, e.Slug))
            .Concat(_registry.AllPmdg().Select(e => new Target(e.AddonId, e.Title, e.Version, e.Slug)))
            .Concat(_registry.AllSaved().Select(e => new Target(e.AddonId, e.Title, e.Version, e.Slug)));
        return all.GroupBy(t => t.AddonId).Select(g => g.OrderByDescending(t => t.Slug.Length).First()).Take(MaxPerRun).ToList();
    }

    public async Task<UpdateReport> CheckAsync(CancellationToken ct = default)
    {
        var targets = Targets();
        var found = new List<UpdateInfo>();
        var failed = 0;
        using var gate = new SemaphoreSlim(Parallel);
        await Task.WhenAll(targets.Select(async t =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var latest = await LatestAsync(t, ct);
                if (latest == null) { Interlocked.Increment(ref failed); return; }
                if (IsNewer(t.Version, latest))
                    lock (found) found.Add(new UpdateInfo(t.AddonId, t.Title, t.Version, latest));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e)
            {
                Interlocked.Increment(ref failed);
                _log($"Обновления: «{t.Title}» — {e.Message}");
            }
            finally { gate.Release(); }
        }));
        return new UpdateReport(targets.Count, failed, found.OrderBy(u => u.Title, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    // С slug — страница аддона; у записей старых версий приложения slug нет, тогда ищем по названию и берём тот же id
    private async Task<string?> LatestAsync(Target t, CancellationToken ct)
    {
        if (t.Slug.Length > 0) return (await _catalog.DetailsAsync(t.AddonId, t.Slug, ct)).Version;
        var page = await _catalog.QueryAsync(new CatalogQuery(t.Title, "all", "all", "all", SortKey.Popular, 0, 12), ct);
        return page.Items.FirstOrDefault(c => c.Id == t.AddonId)?.Version;
    }

    /// <summary>Пустая версия сайта — «не знаем», это не обновление; разные непустые строки считаем обновлением (у сайта версии вида 4.0, 3.01, v2).</summary>
    public static bool IsNewer(string installed, string latest) =>
        !string.IsNullOrWhiteSpace(latest) && !string.Equals(installed?.Trim() ?? "", latest.Trim(), StringComparison.OrdinalIgnoreCase);
}
