// Установка ZIP-архива аддона в папку Community.
// Порядок: проверить архив → распаковать во временную папку рядом с Community → заменить пакеты целиком.
// Временная папка не внутри Community: симулятор сканирует Community и не должен видеть полураспакованные файлы.
using System.IO.Compression;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public sealed record InstallRequest(string ArchivePath, string CommunityDir, string FolderHint, IProgress<double>? Progress = null);
public sealed record InstallResult(IReadOnlyList<string> Folders, IReadOnlyList<string> Warnings, bool Replaced);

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

    public InstallResult Install(InstallRequest req, CancellationToken ct = default)
    {
        switch (ArchiveSniffer.Detect(req.ArchivePath))
        {
            case ArchiveKind.Rar: throw new UserException("archive.rar");
            case ArchiveKind.SevenZip: throw new UserException("archive.7z");
            case ArchiveKind.Unknown: throw new UserException("archive.unknown");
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

            var roots = PackageLayout.FindPackages(names);
            if (roots.Count == 0) throw new UserException(PackageLayout.LooksLikePtp(names) ? "pkg.ptp" : "pkg.none");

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
                return new InstallResult(plan.Select(p => p.Folder).ToList(), warnings, replaced);
            }
            finally
            {
                TryDelete(staging);
                TryDeleteIfEmpty(Path.Combine(parent, StagingDirName));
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
