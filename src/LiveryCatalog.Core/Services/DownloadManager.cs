// Очередь загрузок: узнать ссылку → скачать во временную папку → установить в Community → записать в реестр.
using System.Diagnostics;
using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Bridge;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Installer;

namespace LiveryCatalog.Core.Services;

public sealed class DownloadManager
{
    private sealed class Job
    {
        public required AddonCard Card;
        public required CancellationTokenSource Cts;
        public DownloadState State = DownloadState.Queued;
    }

    private readonly IDownloadSource _source;
    private readonly PackageInstaller _installer;
    private readonly InstallRegistry _registry;
    private readonly SettingsService _settings;
    private readonly Action<string, DownloadState, AddonCard?> _emit;
    private readonly Action<string> _log;
    private readonly string _tempDir;
    private readonly SemaphoreSlim _slots;
    private readonly IBrowserDownloader? _browser;
    private readonly IPtpExtractor? _ptp;
    private readonly IArchiveExtractor? _archives;
    private readonly Func<AddonCard, CancellationToken, Task<string?>>? _description; // описание аддона с сайта: из него читаем инструкцию автора
    private readonly SemaphoreSlim _browserGate = new(1); // окно сайта одно: проверки идут по очереди
    private DateTime _siteWantsCheckAt = DateTime.MinValue; // когда сайт в последний раз потребовал проверку
    private static readonly TimeSpan CheckMemory = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Dictionary<string, Job> _jobs = new();           // активные и упавшие в этой сессии
    private readonly Dictionary<string, DownloadState> _derived = new(); // «Установлено» / «Есть обновление» для карточек, которые видели
    private readonly Dictionary<string, AddonCard> _cards = new();
    private readonly List<Task> _running = new();

    public DownloadManager(IDownloadSource source, PackageInstaller installer, InstallRegistry registry, SettingsService settings,
        Action<string, DownloadState, AddonCard?> emit, string tempDir, Action<string>? log = null, int maxParallel = 2, IBrowserDownloader? browser = null, IPtpExtractor? ptp = null,
        Func<AddonCard, CancellationToken, Task<string?>>? description = null, IArchiveExtractor? archives = null)
    {
        _archives = archives;
        _browser = browser; _ptp = ptp; _description = description;
        _source = source; _installer = installer; _registry = registry; _settings = settings;
        _emit = emit; _tempDir = tempDir; _log = log ?? (_ => { });
        _slots = new SemaphoreSlim(maxParallel);
    }

    /// <summary>Карточку открыли: заранее грузим страницу аддона в окне сайта, чтобы проверка шла, пока человек читает описание.</summary>
    public void Prewarm(string id)
    {
        AddonCard? card;
        lock (_gate) { if (!_cards.TryGetValue(id, out card)) return; }
        if (_browser == null || card.IsPremium) return;
        try { _browser.Warm(SitePage(card)); } catch (Exception e) { _log("Прогрев страницы: " + e.Message); }
    }

    // ───────── запросы интерфейса

    public DownloadEntry[] States()
    {
        lock (_gate)
        {
            var list = new List<DownloadEntry>();
            foreach (var (id, job) in _jobs) list.Add(new DownloadEntry(job.Card, job.State));
            foreach (var (id, st) in _derived)
                if (!_jobs.ContainsKey(id) && _cards.TryGetValue(id, out var c)) list.Add(new DownloadEntry(c, st));
            return list.ToArray();
        }
    }

    public void Start(string id, AddonCard card, int[] fileIds, Sim sim)
    {
        if (fileIds.Length == 0) { Fail(id, card, new UserException("dl.badFile")); return; }
        Job job;
        lock (_gate)
        {
            if (_jobs.TryGetValue(id, out var existing) && IsActive(existing.State)) return; // повторное нажатие
            job = new Job { Card = card, Cts = new CancellationTokenSource() };
            _jobs[id] = job;
            _cards[id] = card;
        }
        Set(id, job, DownloadState.Queued);
        var task = Task.Run(() => RunAsync(id, job, fileIds.Distinct().ToArray(), sim));
        lock (_gate) { _running.RemoveAll(t => t.IsCompleted); _running.Add(task); }
    }

    public void Cancel(string id)
    {
        Job? job;
        lock (_gate) _jobs.TryGetValue(id, out job);
        try { job?.Cts.Cancel(); } catch (ObjectDisposedException) { /* загрузка уже закончилась */ }
    }

    public void CancelAll()
    {
        string[] ids; lock (_gate) ids = _jobs.Where(j => IsActive(j.Value.State)).Select(j => j.Key).ToArray();
        foreach (var id in ids) Cancel(id);
    }

    /// <summary>Для тестов и закрытия приложения: дождаться всех загрузок.</summary>
    public Task WhenIdle()
    {
        Task[] all; lock (_gate) all = _running.ToArray();
        return Task.WhenAll(all);
    }

    // ───────── карточки из каталога: показываем «Установлено» и «Есть обновление»

    public void NoteCards(IReadOnlyList<AddonCard> cards)
    {
        var installed = new InstalledLookup(_registry, _settings);
        foreach (var c in cards)
        {
            DownloadState next;
            lock (_gate)
            {
                _cards[c.Id] = c;
                if (_jobs.TryGetValue(c.Id, out var j) && (IsActive(j.State) || j.State.Kind is "error" or "saved")) continue;
            }
            var found = installed.Find(c.Id);
            next = found is null ? DownloadState.Idle
                 : SameVersion(found.Value.version, c.Version) ? DownloadState.Installed : DownloadState.UpdateAvailable;
            // Аддон, лежащий только в Загрузках (установщик), «Установлен» не показываем: неизвестно, запускали ли его. Но о новой версии сообщаем.
            if (found is null && installed.FindSaved(c.Id) is { } sv && !SameVersion(sv.version, c.Version)) next = DownloadState.UpdateAvailable;

            bool changed;
            lock (_gate)
            {
                // Что интерфейс видел последним: производное состояние или «Установлено» после нашей же загрузки
                var had = _derived.TryGetValue(c.Id, out var old) ? old.Kind
                        : _jobs.TryGetValue(c.Id, out var done) && done.State.Kind == "installed" ? "installed" : "idle";
                changed = had != next.Kind;
                if (next.Kind == "idle") { _derived.Remove(c.Id); _jobs.Remove(c.Id); }
                else { _derived[c.Id] = next; if (_jobs.TryGetValue(c.Id, out var j2) && j2.State.Kind == "installed") _jobs.Remove(c.Id); }
            }
            if (changed) _emit(c.Id, next, c);
        }
    }

    private static bool SameVersion(string a, string b) =>
        string.IsNullOrWhiteSpace(b) || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private sealed class InstalledLookup
    {
        private readonly Dictionary<string, (Sim sim, string version)> _map = new();
        private readonly Dictionary<string, (Sim sim, string version)> _saved = new();
        public InstalledLookup(InstallRegistry reg, SettingsService settings)
        {
            foreach (var e in reg.All())
            {
                var dir = settings.CommunityFor(e.Sim);
                if (dir == null || !Directory.Exists(Path.Combine(dir, e.Folder))) continue; // папку удалили вручную
                _map[e.AddonId] = (e.Sim, e.Version);
            }
            foreach (var e in reg.AllPmdg())
            {
                var dir = settings.CommunityFor(e.Sim);
                if (dir == null || !e.Files.Any(f => File.Exists(Path.Combine(dir, f.Package, f.Rel.Replace('/', Path.DirectorySeparatorChar))))) continue;
                _map[e.AddonId] = (e.Sim, e.Version);
            }
            foreach (var e in reg.AllSaved())
                if (Directory.Exists(e.Path) || File.Exists(e.Path)) _saved[e.AddonId] = (e.Sim, e.Version);
        }
        public (Sim sim, string version)? Find(string id) => _map.TryGetValue(id, out var v) ? v : null;
        public (Sim sim, string version)? FindSaved(string id) => _saved.TryGetValue(id, out var v) ? v : null;
    }

    // ───────── сама загрузка

    private static bool IsActive(DownloadState s) => s.Kind is "queued" or "downloading" or "extracting" or "waitingSite";

    private void Set(string id, Job job, DownloadState st)
    {
        lock (_gate) job.State = st;
        _emit(id, st, job.Card);
    }

    private void Fail(string id, AddonCard card, Exception e)
    {
        var job = new Job { Card = card, Cts = new CancellationTokenSource() };
        lock (_gate) _jobs[id] = job;
        Set(id, job, DownloadState.Error(ErrorText.From(e, _log, "download")));
    }

    private async Task RunAsync(string id, Job job, int[] fileIds, Sim sim)
    {
        var ct = job.Cts.Token;
        var temp = Path.Combine(_tempDir, Guid.NewGuid().ToString("N"));
        var slotTaken = false;
        try
        {
            await _slots.WaitAsync(ct);
            slotTaken = true;

            var community = _settings.CommunityFor(sim) ?? throw new UserException("path.notSet");
            Directory.CreateDirectory(temp);

            var folders = new List<string>();
            SiteAdvice? advice = null;
            var pmdgFiles = new List<PmdgFile>();
            string? savedPath = null, savedNote = null; // что не подошло для Community и лежит в Загрузках
            var savedPaths = new List<string>();
            string? mergedPath = null, mergedNote = null; // ливреи PMDG, добавленные в пакет-компаньон
            var saveDir = _settings.DownloadsDir();
            for (var i = 0; i < fileIds.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var archive = Path.Combine(temp, $"{i}.dl");
                string? fileName = null;

                var sw = Stopwatch.StartNew(); long lastBytes = 0; var lastT = TimeSpan.Zero; double speed = 0;
                var prog = new SyncProgress<(long done, long? total)>(p =>
                {
                    var now = sw.Elapsed;
                    if ((now - lastT).TotalMilliseconds >= 500) { speed = (p.done - lastBytes) / (now - lastT).TotalSeconds; lastBytes = p.done; lastT = now; }
                    var within = p.total is > 0 ? Math.Clamp((double)p.done / p.total.Value, 0, 1) : 0;
                    Set(id, job, DownloadState.Downloading(Math.Round((i + within) / fileIds.Length * 100, 1), Math.Max(0, speed)));
                });

                DownloadTicket? ticket = null;
                // Сайт только что требовал проверку — второй раз спрашивать API бесполезно, сразу открываем страницу
                var knownCheck = _browser != null && DateTime.UtcNow - _siteWantsCheckAt < CheckMemory;
                if (knownCheck) _log($"{job.Card.Title}: проверка сайта уже требовалась, сразу открываем страницу аддона");
                else
                {
                    try { ticket = await _source.ResolveAsync(id, fileIds[i], ct); }
                    catch (UserException e) when (e.Code == "dl.captcha" && _browser != null)
                    {
                        _siteWantsCheckAt = DateTime.UtcNow;
                        _log($"{job.Card.Title}: сайт просит проверку, открываем страницу аддона в окне");
                    }
                }

                if (ticket != null)
                {
                    await _source.FetchAsync(ticket, archive, prog, ct);
                    fileName = ticket.FileName;
                }
                else
                {
                    Set(id, job, DownloadState.WaitingSite(Messages.Get("dl.waitSite")));
                    var hint = fileIds.Length > 1 ? $"{i + 1} / {fileIds.Length}" : "";
                    await _browserGate.WaitAsync(ct);
                    try
                    {
                        var got = await _browser!.DownloadAsync(SitePage(job.Card), temp, hint, prog, ct, autoClick: fileIds[i] == 0);
                        archive = got.Path; fileName = got.FileName;
                    }
                    finally { _browserGate.Release(); }
                }

                Set(id, job, DownloadState.Extracting);
                advice ??= await ReadAdviceAsync(job.Card, ct);
                var result = _installer.Install(new InstallRequest(archive, community, job.Card.Title)
                {
                    SaveDir = saveDir, FileName = fileName, IsUtility = job.Card.Category == CardCategory.Utility, Ptp = _ptp, Archives = _archives, Advice = advice.Value,
                }, ct);
                folders.AddRange(result.Folders);
                foreach (var w in result.Warnings) _log($"{job.Card.Title}: {w}");
                if (result.SavedPath != null)
                {
                    savedPath = result.SavedPath; savedNote = result.SavedNote;
                    savedPaths.Add(result.SavedPath);
                    _log($"{job.Card.Title}: {result.SavedReason} → {result.SavedPath}");
                }
                if (result.MergedFiles is { Count: > 0 }) pmdgFiles.AddRange(result.MergedFiles);
                if (result.MergedPath != null)
                {
                    mergedPath = result.MergedPath; mergedNote = mergedNote == null ? result.MergedNote : mergedNote + " " + result.MergedNote;
                    _log($"{job.Card.Title}: {result.MergedNote}");
                }
                try { File.Delete(archive); } catch { /* временная папка всё равно удаляется в конце */ } // место нужно следующему файлу
            }

            var now2 = DateTime.UtcNow.ToString("o");
            foreach (var f in folders.Distinct(StringComparer.OrdinalIgnoreCase))
                _registry.Upsert(new RegistryEntry(f, sim, id, job.Card.Title, job.Card.Version, now2, fileIds, job.Card.Slug));

            foreach (var sp in savedPaths.Distinct(StringComparer.OrdinalIgnoreCase))
                _registry.UpsertSaved(new SavedEntry(id, sim, job.Card.Title, job.Card.Version, now2, fileIds, sp, job.Card.Slug));

            if (pmdgFiles.Count > 0)
                _registry.UpsertPmdg(new PmdgEntry(id, sim, job.Card.Title, job.Card.Version, now2, fileIds, pmdgFiles.ToArray(), job.Card.Slug));

            lock (_gate) _derived.Remove(id);
            if (folders.Count == 0 && savedPath != null) Set(id, job, DownloadState.Saved(savedNote ?? "", savedPath));
            else if (folders.Count == 0 && mergedPath != null) Set(id, job, DownloadState.InstalledWithExtras(mergedNote ?? "", mergedPath));
            else if (savedPath != null) Set(id, job, DownloadState.InstalledWithExtras(savedNote ?? "", savedPath));
            else Set(id, job, DownloadState.Installed);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_gate) _jobs.Remove(id);
            _emit(id, DownloadState.Idle, job.Card);
        }
        catch (Exception e)
        {
            Set(id, job, DownloadState.Error(ErrorText.From(e, _log, "download " + id)));
        }
        finally
        {
            if (slotTaken) _slots.Release();
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception e) { _log("Не удалось убрать временные файлы: " + e.Message); }
            job.Cts.Dispose();
        }
    }

    /// <summary>Страница аддона на сайте: https://flightsim.to/addon/{id}/{slug}.</summary>

    /// <summary>Инструкция автора из описания аддона. Не получилось прочитать — считаем, что её нет: решение примется по содержимому архива.</summary>
    private async Task<SiteAdvice> ReadAdviceAsync(AddonCard card, CancellationToken ct)
    {
        if (_description == null) return SiteAdvice.None;
        try
        {
            var advice = InstallHints.Analyze(await _description(card, ct));
            if (advice != SiteAdvice.None) _log($"{card.Title}: в описании сайта инструкция «{advice}»");
            return advice;
        }
        catch (Exception e) when (e is not OperationCanceledException) { _log($"{card.Title}: описание не прочитано ({e.Message})"); return SiteAdvice.None; }
    }

    internal static string SitePage(AddonCard c) =>
        $"https://flightsim.to/addon/{Uri.EscapeDataString(c.Id)}" + (string.IsNullOrWhiteSpace(c.Slug) ? "" : "/" + Uri.EscapeDataString(c.Slug));

    /// <summary>Progress без SynchronizationContext: сообщение уходит сразу в том же потоке, а не откладывается в пул.</summary>
    private sealed class SyncProgress<T>(Action<T> on) : IProgress<T> { public void Report(T v) => on(v); }
}
