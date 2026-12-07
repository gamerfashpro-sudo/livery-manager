// Установка ZIP-архива аддона в папку Community.
// Порядок: проверить архив → распаковать во временную папку рядом с Community → заменить пакеты целиком.
// Временная папка не внутри Community: симулятор сканирует Community и не должен видеть полураспакованные файлы.
using System.IO.Compression;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public sealed record InstallRequest(string ArchivePath, string CommunityDir, string FolderHint, IProgress<double>? Progress = null)
{
    /// <summary>Куда складывать то, что в Community не кладётся (программы, .ptp, файлы без manifest.json). null — не складывать, а отказать ошибкой.</summary>
    public string? SaveDir { get; init; }
    /// <summary>Имя файла, как его назвал сайт; нужно, если скачан не архив, а отдельный файл.</summary>
    public string? FileName { get; init; }
    /// <summary>Категория аддона на сайте — подсказка для объяснения, если пакета нет.</summary>
    public bool IsUtility { get; init; }
    /// <summary>Распаковщик .ptp; null или недоступный — такие файлы сохраняются в Загрузки.</summary>
    public IPtpExtractor? Ptp { get; init; }
    /// <summary>Распаковщик RAR и 7z (7-Zip или tar.exe из Windows); null или недоступный — такие архивы сохраняются в Загрузки как есть.</summary>
    public IArchiveExtractor? Archives { get; init; }
    /// <summary>Что написано в инструкции автора на сайте (если удалось прочитать).</summary>
    public SiteAdvice Advice { get; init; }
}

public sealed record InstallResult(IReadOnlyList<string> Folders, IReadOnlyList<string> Warnings, bool Replaced)
{
    /// <summary>Папка (или файл) в Загрузках, куда попало содержимое, не подходящее для Community.</summary>
    public string? SavedPath { get; init; }
    /// <summary>Код причины (route.*); для пакетов с «лишними» файлами — route.extras.</summary>
    public string? SavedReason { get; init; }
    /// <summary>Подробности причины (например, текст ошибки распаковки .ptp).</summary>
    public string? SavedDetail { get; init; }
    public string? SavedNote => SavedReason == null ? null : Messages.Get(SavedReason, SavedDetail ?? SavedPath ?? "");
    /// <summary>Ливрея PMDG добавлена в пакет-компаньон (pmdg-aircraft-*-liveries); это общий пакет, поэтому в реестр установленного не пишется.</summary>
    public string? MergedPath { get; init; }
    public string? MergedNote { get; init; }
    /// <summary>Какие файлы добавлены в пакеты-компаньоны: по ним ливрею потом можно убрать.</summary>
    public IReadOnlyList<PmdgFile>? MergedFiles { get; init; }
}

public sealed record InstallLimits(int MaxEntries = 300_000, long MaxBytes = 64L << 30);

public sealed class PackageInstaller
{
    public const string StagingDirName = ".livery-catalog-tmp";

    private readonly InstallLimits _limits;
    private readonly Func<string, long?> _freeSpace;

    public PackageInstaller(InstallLimits? limits = null, Func<string, long?>? freeSpace = null)
    {
        _limits = limits ?? new InstallLimits();
        _freeSpace = freeSpace ?? DefaultFreeSpace;
    }

    private static long? DefaultFreeSpace(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch { return null; } // не смогли узнать — не блокируем установку
    }

    public InstallResult Install(InstallRequest req, CancellationToken ct = default) => Install(req, ct, 0);

    private InstallResult Install(InstallRequest req, CancellationToken ct, int depth)
    {
        switch (ArchiveSniffer.Detect(req.ArchivePath))
        {
            case ArchiveKind.Rar:
            case ArchiveKind.SevenZip:
            {
                var rar = ArchiveSniffer.Detect(req.ArchivePath) == ArchiveKind.Rar;
                string? failure = null;
                if (depth == 0 && req.Archives is { IsAvailable: true } extractor)
                {
                    // Распаковываем во временную папку, проверяем и собираем обычный zip: дальше всё идёт тем же путём, что и для zip
                    try { return InstallViaExtraction(req, extractor, ct, depth); }
                    catch (UserException e) when (req.SaveDir != null && e.Code is "archive.extractFailed" or "archive.noExtractor")
                    {
                        failure = Messages.Get(e.Code, e.Args);
                    }
                }
                if (req.SaveDir == null) throw new UserException(rar ? "archive.rar" : "archive.7z");
                if (failure != null) return SaveRaw(req, rar ? "route.rarFailed" : "route.7zFailed", rar ? ".rar" : ".7z", RawKind.Other, failure);
                return SaveRaw(req, rar ? "route.rar" : "route.7z", rar ? ".rar" : ".7z", RawKind.Other);
            }
            case ArchiveKind.Unknown:
                // Не архив: программу, PDF или другой файл сохраняем как есть; пустое и веб-страницу считаем ошибкой скачивания
                var raw = ContentClassifier.SniffRaw(req.ArchivePath);
                if (req.SaveDir == null || raw is RawKind.Empty or RawKind.Html) throw new UserException("archive.unknown");
                if (ContentClassifier.IsPtp(req.FileName ?? ""))
                {
                    if (TryPtp(req, new List<string> { req.ArchivePath }, ct, out var viaPtp, out var ptpError)) return viaPtp!;
                    return SaveRaw(req, ptpError == null ? "route.ptp" : "route.ptpFailed", ".ptp", raw, ptpError);
                }
                return SaveRaw(req, raw == RawKind.Program ? "route.program" : "route.file", "", raw);
        }

        var community = Path.GetFullPath(req.CommunityDir);
        if (!Directory.Exists(community)) throw new UserException("path.missing", community);

        ZipArchive zip;
        try { zip = ZipFile.OpenRead(req.ArchivePath); }
        catch (InvalidDataException e) { throw new UserException("archive.corrupt", e.Message); }

        using (zip)
        {
            var entries = Validate(zip);
            var names = entries.Select(e => e.Path).ToList();

            var byPath = entries.Where(e => !e.IsDirectory).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Entry, StringComparer.OrdinalIgnoreCase);
            bool IsMsfs(string manifestPath)
            {
                try { return !byPath.TryGetValue(manifestPath, out var e) || ContentClassifier.LooksLikeMsfsManifest(ContentClassifier.ReadManifestText(e)); }
                catch (Exception ex) when (ex is InvalidDataException or IOException) { return true; } // повреждённый архив обнаружится при распаковке
            }
            var roots = PackageLayout.FindPackages(names, IsMsfs, out var rejected);
            if (roots.Count == 0)
            {
                // Архив в архиве: внутри лежат zip с пакетами
                if (depth == 0 && TryNested(req, entries, ct) is { } nested) return nested;
                // Ливреи PMDG: без manifest.json, но с SimObjects\Airplanes\PMDG… — добавляем в пакет-компаньон
                if (PmdgLiveries.LooksLikePmdgLivery(names))
                {
                    try { return MergePmdg(req, entries, ct); }
                    catch (UserException e) when (req.SaveDir != null && e.Code is "pmdg.noTarget" or "pmdg.ambiguous" or "pmdg.layoutBroken" or "pmdg.p3d")
                    {
                        return SaveExtracted(req, entries, e.Code, ct, e.Args.FirstOrDefault()?.ToString());
                    }
                }
                // .ptp в архиве: распаковываем внешним компонентом, если он включён
                if (req.SaveDir != null && names.Any(ContentClassifier.IsPtp) && req.Ptp is { IsAvailable: true })
                {
                    var viaPtp = InstallPtpFromArchive(req, entries, ct, out var ptpError);
                    if (viaPtp != null) return viaPtp;
                    return SaveExtracted(req, entries, "route.ptpFailed", ct, ptpError);
                }
                if (req.SaveDir == null) throw new UserException(PackageLayout.LooksLikePtp(names) ? "pkg.ptp" : "pkg.none");
                return SaveExtracted(req, entries, ContentClassifier.ReasonFor(names, rejected, req.IsUtility), ct);
            }

            // Рядом с пакетами лежит программа или скрипт (.bat, .exe…): установщик автора, а не просто файлы. Он мог делать что-то ещё,
            // поэтому весь аддон остаётся единым целым в Загрузках и ничего не раскладывается по Community.
            // Исключение: на сайте прямо написано «скопируйте в Community» и об установщике ни слова.
            if (depth == 0 && req.SaveDir != null && req.Advice != SiteAdvice.CopyToCommunity && !roots.Any(r => r.IsArchiveRoot) &&
                entries.Any(e => !e.IsDirectory && ContentClassifier.IsProgram(e.Path) && !roots.Any(r => e.Path.StartsWith(r.Prefix, StringComparison.OrdinalIgnoreCase))))
                return SaveExtracted(req, entries, "route.installer", ct);

            var plan = PlanDestinations(roots, req.FolderHint);
            var toExtract = entries
                .Select(e => (e, root: plan.FirstOrDefault(p => p.Root.IsArchiveRoot || e.Path.StartsWith(p.Root.Prefix, StringComparison.OrdinalIgnoreCase))))
                .Where(x => x.root is not null && !x.e.IsDirectory)
                .ToList();
            var total = toExtract.Sum(x => x.e.Entry.Length);

            var parent = Directory.GetParent(community)?.FullName ?? community;
            var staging = Path.Combine(parent, StagingDirName, Guid.NewGuid().ToString("N"));
            CheckSpace(parent, total);

            var warnings = new List<string>();
            foreach (var p in plan.Where(p => !p.Root.HasLayout)) warnings.Add(Messages.Get("pkg.layoutMissing", p.Folder));

            try
            {
                Directory.CreateDirectory(staging);
                Extract(toExtract.Select(x => (x.e, x.root!)).ToList(), staging, total, req.Progress, ct);
                var replaced = Swap(plan.Select(p => p.Folder).ToList(), staging, community, ct);
                var done = new InstallResult(plan.Select(p => p.Folder).ToList(), warnings, replaced);
                return req.SaveDir == null || plan.Any(p => p.Root.IsArchiveRoot) ? done : WithExtras(done, req, entries, plan, ct);
            }
            finally
            {
                TryDelete(staging);
                TryDeleteIfEmpty(Path.Combine(parent, StagingDirName));
            }
        }
    }

    // ───────── RAR и 7z: распаковка внешней программой

    private InstallResult InstallViaExtraction(InstallRequest req, IArchiveExtractor extractor, CancellationToken ct, int depth)
    {
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(req.ArchivePath))!;
        var stage = Path.Combine(baseDir, "x-" + Guid.NewGuid().ToString("N"));
        var zipPath = stage + ".zip";
        try
        {
            if (_freeSpace(baseDir) is { } free && free < new FileInfo(req.ArchivePath).Length * 3L) throw new UserException("archive.noSpace");
            extractor.Extract(req.ArchivePath, stage, ct);
            CheckExtractedTree(stage);
            ZipFile.CreateFromDirectory(stage, zipPath, CompressionLevel.NoCompression, includeBaseDirectory: false);
            TryDelete(stage);
            return Install(req with { ArchivePath = zipPath }, ct, depth); // тот же уровень: для содержимого действуют все правила обычного zip
        }
        finally
        {
            TryDelete(stage);
            try { File.Delete(zipPath); } catch { }
        }
    }

    /// <summary>Чужая программа могла создать что угодно: ссылки и неподходящие имена не пропускаем, размер и число файлов ограничиваем.</summary>
    private void CheckExtractedTree(string stage)
    {
        var root = Path.GetFullPath(stage).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        long sum = 0; var count = 0;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var path in Directory.EnumerateFileSystemEntries(stage, "*", opts))
        {
            var full = Path.GetFullPath(path);
            var rel = full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full[root.Length..].Replace('\\', '/') : null;
            var attrs = File.GetAttributes(path);
            if (rel == null || attrs.HasFlag(FileAttributes.ReparsePoint) || !IsSafe(rel)) throw new UserException("archive.unsafe", rel ?? path);
            if (++count > _limits.MaxEntries) throw new UserException("archive.tooMany", count);
            if (!attrs.HasFlag(FileAttributes.Directory))
            {
                sum += new FileInfo(path).Length;
                if (sum > _limits.MaxBytes) throw new UserException("archive.tooBig", FormatBytes(sum));
            }
        }
    }

    // ───────── проверка архива

    private sealed record Item(string Path, ZipArchiveEntry Entry, bool IsDirectory);

    private List<Item> Validate(ZipArchive zip)
    {
        if (zip.Entries.Count > _limits.MaxEntries) throw new UserException("archive.tooMany", zip.Entries.Count);
        var list = new List<Item>(zip.Entries.Count);
        long sum = 0;
        foreach (var e in zip.Entries)
        {
            var path = e.FullName.Replace('\\', '/');
            if (IsJunk(path)) continue;
            if (!IsSafe(path)) throw new UserException("archive.unsafe", e.FullName);
            sum += e.Length;
            if (sum > _limits.MaxBytes) throw new UserException("archive.tooBig", FormatBytes(sum));
            list.Add(new Item(path, e, path.EndsWith('/')));
        }
        return list;
    }

    private static bool IsJunk(string p) =>
        p.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".DS_Store", StringComparison.OrdinalIgnoreCase);

    /// <summary>Путь внутри архива должен быть относительным и не выходить вверх (zip-slip), без дисков, потоков NTFS и имён устройств.</summary>
    public static bool IsSafe(string path)
    {
        if (path.Length == 0 || path.Contains('\0') || path.StartsWith('/') || path.Contains(':')) return false;
        foreach (var seg in path.Split('/'))
        {
            if (seg == "..") return false;
            if (seg.Length == 0 || seg == ".") continue;
            if (IsReservedName(seg)) return false;
        }
        return true;
    }

    private static bool IsReservedName(string seg)
    {
        var stem = seg.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
    }

    private sealed record Dest(PackageRoot Root, string Folder);

    private static List<Dest> PlanDestinations(List<PackageRoot> roots, string hint)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<Dest>();
        foreach (var r in roots)
        {
            var name = PackageLayout.SanitizeFolderName(r.FolderName ?? hint, "package");
            var unique = name; var n = 2;
            while (!used.Add(unique)) unique = $"{name}-{n++}";
            plan.Add(new Dest(r, unique));
        }
        // Манифест в корне архива — единственный пакет, остальные пути на него не влияют
        return plan.Any(p => p.Root.IsArchiveRoot) ? plan.Where(p => p.Root.IsArchiveRoot).Take(1).ToList() : plan;
    }

    private void CheckSpace(string where, long needed)
    {
        var free = _freeSpace(where);
        // С запасом 5%: файловая система округляет размеры кластеров
        if (free is { } f && f < needed + needed / 20) throw new UserException("disk.noSpace", FormatBytes(needed), FormatBytes(f));
    }

    // ───────── распаковка

    private void Extract(List<(Item item, Dest dest)> files, string staging, long total, IProgress<double>? progress, CancellationToken ct)
    {
        var stagingFull = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        long done = 0, lastReport = -1;
        var buffer = new byte[81920];

        foreach (var (item, dest) in files)
        {
            ct.ThrowIfCancellationRequested();
            var rel = dest.Root.IsArchiveRoot ? item.Path : item.Path[dest.Root.Prefix.Length..];
            var target = Path.GetFullPath(Path.Combine(staging, dest.Folder, rel.Replace('/', Path.DirectorySeparatorChar)));
            // Вторая линия защиты после IsSafe: итоговый путь обязан остаться внутри временной папки
            if (!target.StartsWith(stagingFull, StringComparison.Ordinal)) throw new UserException("archive.unsafe", item.Path);

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                using var src = item.Entry.Open();
                using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length);
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, n);
                    done += n;
                    // Размер в заголовке архива можно подделать, поэтому лимит проверяем и по фактическим байтам
                    if (done > _limits.MaxBytes) throw new UserException("archive.tooBig", FormatBytes(done));
                    if (progress != null && total > 0 && (done - lastReport) * 200 >= total) { lastReport = done; progress.Report(Math.Min(1.0, (double)done / total)); }
                }
            }
            catch (InvalidDataException e) { throw new UserException("archive.corrupt", e.Message); }
            catch (IOException e) when (e is not FileNotFoundException) { throw new UserException("install.io", e.Message); }
            catch (UnauthorizedAccessException e) { throw new UserException("install.io", e.Message); }

            try { File.SetLastWriteTimeUtc(target, item.Entry.LastWriteTime.UtcDateTime); } catch { /* дата не критична */ }
        }
        progress?.Report(1.0);
    }

    // ───────── ливреи PMDG

    private InstallResult MergePmdg(InstallRequest req, List<Item> entries, CancellationToken ct)
    {
        var parent = Directory.GetParent(Path.GetFullPath(req.CommunityDir))?.FullName ?? req.CommunityDir;
        var tmp = Path.Combine(parent, StagingDirName, "pmdg-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = entries.Where(i => !i.IsDirectory).ToList();
            Directory.CreateDirectory(tmp);
            Extract(files.Select(f => (f, new Dest(new PackageRoot("", false), "tree"))).ToList(), tmp, files.Sum(f => f.Entry.Length), req.Progress, ct);
            return MergeTree(Path.Combine(tmp, "tree"), req, ct);
        }
        finally { TryDelete(tmp); TryDeleteIfEmpty(Path.Combine(parent, StagingDirName)); }
    }

    private InstallResult MergeTree(string tree, InstallRequest req, CancellationToken ct)
    {
        var r = PmdgLiveries.InstallTree(tree, req.CommunityDir, _freeSpace, ct);
        return new InstallResult(Array.Empty<string>(), Array.Empty<string>(), false)
        {
            MergedPath = r.FirstPackagePath,
            MergedNote = Messages.Get("pmdg.merged", string.Join(", ", r.Packages), r.Files),
            MergedFiles = r.Added,
        };
    }

    /// <summary>.ptp внутри архива: распаковываем архив во временную папку, затем каждый .ptp — внешним компонентом.</summary>
    private InstallResult? InstallPtpFromArchive(InstallRequest req, List<Item> entries, CancellationToken ct, out string? error)
    {
        var parent = Directory.GetParent(Path.GetFullPath(req.CommunityDir))?.FullName ?? req.CommunityDir;
        var tmp = Path.Combine(parent, StagingDirName, "ptp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = entries.Where(i => !i.IsDirectory).ToList();
            Directory.CreateDirectory(tmp);
            Extract(files.Select(f => (f, new Dest(new PackageRoot("", false), "src"))).ToList(), tmp, files.Sum(f => f.Entry.Length), null, ct);
            var ptps = Directory.GetFiles(Path.Combine(tmp, "src"), "*.ptp", SearchOption.AllDirectories).ToList();
            return TryPtp(req, ptps, ct, out var result, out error) ? result : null;
        }
        finally { TryDelete(tmp); TryDeleteIfEmpty(Path.Combine(parent, StagingDirName)); }
    }

    /// <summary>Распаковывает .ptp и ставит результат в пакет-компаньон. false — не получилось, причина в error (файлы остаются как есть).</summary>
    private bool TryPtp(InstallRequest req, List<string> ptps, CancellationToken ct, out InstallResult? result, out string? error)
    {
        result = null; error = null;
        if (req.Ptp is not { IsAvailable: true }) return false;
        var parent = Directory.GetParent(Path.GetFullPath(req.CommunityDir))?.FullName ?? req.CommunityDir;
        var tmp = Path.Combine(parent, StagingDirName, "ptpout-" + Guid.NewGuid().ToString("N"));
        var merged = new List<InstallResult>();
        try
        {
            Directory.CreateDirectory(tmp);
            for (var i = 0; i < ptps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var tree = Path.Combine(tmp, i.ToString());
                req.Ptp.Extract(ptps[i], tree, ct);
                merged.Add(MergeTree(tree, req, ct));
            }
            if (merged.Count == 0) { error = Messages.Get("ptp.empty"); return false; }
            result = new InstallResult(Array.Empty<string>(), Array.Empty<string>(), false)
            {
                MergedPath = merged[0].MergedPath,
                MergedNote = merged.Count == 1 ? merged[0].MergedNote : string.Join(" ", merged.Select(m => m.MergedNote)),
                MergedFiles = merged.SelectMany(m => m.MergedFiles ?? Array.Empty<PmdgFile>()).ToList(),
            };
            return true;
        }
        catch (UserException e) { error = e.Message; return false; }
        finally { TryDelete(tmp); TryDeleteIfEmpty(Path.Combine(parent, StagingDirName)); }
    }

    // ───────── то, что в Community не кладётся: сохраняем в Загрузки

    /// <summary>Внутри архива лежат zip-архивы с пакетами: ставим пакеты из них. Глубина — один уровень.</summary>
    private InstallResult? TryNested(InstallRequest req, List<Item> entries, CancellationToken ct)
    {
        var inner = entries.Where(e => !e.IsDirectory && ContentClassifier.IsZipName(e.Path)).Take(30).ToList();
        if (inner.Count == 0) return null;
        var parent = Directory.GetParent(Path.GetFullPath(req.CommunityDir))?.FullName ?? req.CommunityDir;
        var tmp = Path.Combine(parent, StagingDirName, "nested-" + Guid.NewGuid().ToString("N"));
        var folders = new List<string>(); var warnings = new List<string>(); var replaced = false;
        try
        {
            Directory.CreateDirectory(tmp);
            var n = 0;
            foreach (var it in inner)
            {
                ct.ThrowIfCancellationRequested();
                var file = Path.Combine(tmp, $"{n++}.zip");
                try
                {
                    using (var src = it.Entry.Open()) using (var dst = File.Create(file)) src.CopyTo(dst);
                    var r = Install(req with { ArchivePath = file, FolderHint = Path.GetFileNameWithoutExtension(it.Path), SaveDir = null, Progress = null }, ct, 1);
                    folders.AddRange(r.Folders); warnings.AddRange(r.Warnings); replaced |= r.Replaced;
                }
                catch (UserException e) when (e.Code.StartsWith("pkg.") || e.Code.StartsWith("archive.")) { /* внутри нет пакета — пропускаем */ }
                catch (InvalidDataException) { /* повреждённый вложенный архив */ }
            }
        }
        catch (IOException e) { throw new UserException("install.io", e.Message); }
        finally { TryDelete(tmp); TryDeleteIfEmpty(Path.Combine(parent, StagingDirName)); }
        return folders.Count == 0 ? null : new InstallResult(folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), warnings, replaced);
    }

    /// <summary>Рядом с пакетами лежали программа или файлы для OC3 — кладём их в Загрузки, пакеты уже стоят в Community.</summary>
    private InstallResult WithExtras(InstallResult done, InstallRequest req, List<Item> entries, List<Dest> plan, CancellationToken ct)
    {
        var extras = entries.Where(e => !e.IsDirectory && !plan.Any(p => e.Path.StartsWith(p.Root.Prefix, StringComparison.OrdinalIgnoreCase))).ToList();
        if (extras.Count == 0 || !ContentClassifier.HasNotableExtras(extras.Select(e => e.Path))) return done;
        try
        {
            var saved = SaveExtracted(req, extras, "route.extras", ct);
            return done with { SavedPath = saved.SavedPath, SavedReason = "route.extras" };
        }
        catch (UserException e) { return done with { Warnings = done.Warnings.Append(e.Message).ToList() }; } // пакеты уже установлены, это не повод считать установку неудачной
    }

    private InstallResult SaveExtracted(InstallRequest req, List<Item> items, string reason, CancellationToken ct, string? detail = null)
    {
        var files = items.Where(i => !i.IsDirectory).ToList();
        var total = files.Sum(i => i.Entry.Length);
        var saveDir = Path.GetFullPath(req.SaveDir!);
        try { Directory.CreateDirectory(saveDir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserException("save.io", e.Message); }
        CheckSpace(saveDir, total);

        var leaf = UniqueDir(saveDir, PackageLayout.SanitizeFolderName(req.FolderHint, "addon"));
        // Единственная общая обёртка («Addon v1.2/…») лишняя: файлы кладём сразу в папку аддона
        var tops = files.Select(f => f.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)).ToList();
        var wrapper = tops.Count > 0 && tops.All(t => t.Length >= 2 && t[0].Equals(tops[0][0], StringComparison.OrdinalIgnoreCase)) && !ContentClassifier.IsSimDirName(tops[0][0]) ? tops[0][0] + "/" : "";
        var dest = new Dest(new PackageRoot(wrapper, false), leaf);
        try
        {
            Extract(files.Select(f => (f, dest)).ToList(), saveDir, total, req.Progress, ct);
        }
        catch { TryDelete(Path.Combine(saveDir, leaf)); throw; }
        return new InstallResult(Array.Empty<string>(), Array.Empty<string>(), false) { SavedPath = Path.Combine(saveDir, leaf), SavedReason = reason, SavedDetail = detail };
    }

    private InstallResult SaveRaw(InstallRequest req, string reason, string defaultExt, RawKind kind, string? detail = null)
    {
        var saveDir = Path.GetFullPath(req.SaveDir!);
        try { Directory.CreateDirectory(saveDir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserException("save.io", e.Message); }
        var leaf = UniqueDir(saveDir, PackageLayout.SanitizeFolderName(req.FolderHint, "addon"));
        var dir = Path.Combine(saveDir, leaf);

        var name = PackageLayout.SanitizeFolderName(Path.GetFileName((req.FileName ?? "").Replace('\\', '/')), "");
        if (name.Length == 0) name = PackageLayout.SanitizeFolderName(req.FolderHint, "addon");
        var ext = Path.GetExtension(name);
        if (ext.Length == 0 || ext.Length > 8) name += ContentClassifier.GuessExtension(kind, defaultExt);
        try { File.Move(req.ArchivePath, Path.Combine(dir, name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(dir);
            throw new UserException("save.io", e.Message);
        }
        req.Progress?.Report(1.0);
        return new InstallResult(Array.Empty<string>(), Array.Empty<string>(), false) { SavedPath = dir, SavedReason = reason, SavedDetail = detail };
    }

    /// <summary>Создаёт новую папку «имя», «имя (2)»… — чужие файлы пользователя никогда не перезаписываем.</summary>
    private static string UniqueDir(string parent, string name)
    {
        var unique = name; var n = 2;
        while (Directory.Exists(Path.Combine(parent, unique)) || File.Exists(Path.Combine(parent, unique))) unique = $"{name} ({n++})";
        Directory.CreateDirectory(Path.Combine(parent, unique));
        return unique;
    }

    // ───────── замена в Community

    /// <summary>Каждый пакет переносится целиком. Старая версия сначала уходит в резерв; если что-то пошло не так — всё возвращается назад.</summary>
    private static bool Swap(List<string> folders, string staging, string community, CancellationToken ct)
    {
        var backup = Path.Combine(staging, "_backup");
        var movedOld = new List<string>();
        var placedNew = new List<string>();
        var replaced = false;
        try
        {
            foreach (var f in folders)
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.Combine(community, f);
                if (Directory.Exists(target))
                {
                    Directory.CreateDirectory(backup);
                    Directory.Move(target, Path.Combine(backup, f));
                    movedOld.Add(f);
                    replaced = true;
                }
                Directory.Move(Path.Combine(staging, f), target);
                placedNew.Add(f);
            }
            return replaced;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Rollback(community, backup, movedOld, placedNew);
            throw new UserException("install.busy", folders.FirstOrDefault(f => !placedNew.Contains(f)) ?? folders[0]);
        }
        catch
        {
            Rollback(community, backup, movedOld, placedNew);
            throw;
        }
    }

    private static void Rollback(string community, string backup, List<string> movedOld, List<string> placedNew)
    {
        foreach (var f in placedNew) TryDelete(Path.Combine(community, f));
        foreach (var f in movedOld)
        {
            try { Directory.Move(Path.Combine(backup, f), Path.Combine(community, f)); } catch { /* оставляем резерв во временной папке */ }
        }
    }

    /// <summary>Убирает остатки прерванных установок. Вызывать при запуске приложения.</summary>
    public static void CleanupStale(string communityDir)
    {
        var parent = Directory.GetParent(Path.GetFullPath(communityDir))?.FullName;
        if (parent == null) return;
        var root = Path.Combine(parent, StagingDirName);
        if (!Directory.Exists(root)) return;
        foreach (var d in Directory.EnumerateDirectories(root)) TryDelete(d);
        TryDeleteIfEmpty(root);
    }

    internal static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* временные файлы не должны ронять установку */ }
    }

    private static void TryDeleteIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
    }

    public static string FormatBytes(long b) =>
        b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0.0} MB" : $"{b / 1024.0:0} KB";
}
