// Работа с папкой Community: проверка пути, список пакетов, удаление.
using System.Text.Json;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public static class CommunityFolder
{
    /// <summary>Проверяет путь из настроек. Возвращает полный путь или бросает UserException с понятным текстом.</summary>
    public static string Validate(string path)
    {
        var full = Path.GetFullPath(path.Trim().Trim('"'));
        var root = Path.GetPathRoot(full) ?? "";
        if (full.Length > root.Length) full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); // без слэша на конце, чтобы пути сравнивались одинаково
        if (!Directory.Exists(full)) throw new UserException("path.missing", full);
        var name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!name.Equals("Community", StringComparison.OrdinalIgnoreCase)) throw new UserException("path.notCommunity");
        try
        {
            var probe = Path.Combine(full, ".livery-catalog-write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserException("path.notWritable", e.Message); }
        return full;
    }

    /// <summary>Пакеты в Community: папки с manifest.json. Название и версию берём из реестра, затем из манифеста.</summary>
    /// <param name="withSizes">false — размеры не считаем (-1): подсчёт по большой папке Community может занять минуты, список нужен сразу</param>
    /// <param name="cachedSize">известный размер по имени папки, если есть</param>
    public const long UnknownSize = -1;

    public static List<InstalledPackage> List(Sim sim, string communityDir, InstallRegistry registry, CancellationToken ct = default,
        bool withSizes = true, Func<string, long?>? cachedSize = null)
    {
        var result = new List<InstalledPackage>();
        if (!Directory.Exists(communityDir)) return result;
        foreach (var dir in Directory.EnumerateDirectories(communityDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var folder = Path.GetFileName(dir);
            var manifest = ReadManifest(Path.Combine(dir, "manifest.json"));
            if (manifest is null) continue; // не пакет MSFS
            var reg = registry.Find(sim, folder);
            result.Add(new InstalledPackage(
                Folder: folder,
                Title: reg?.Title is { Length: > 0 } t ? t : manifest.Title ?? folder,
                Sim: sim,
                Version: reg?.Version is { Length: > 0 } v ? v : manifest.Version,
                SizeBytes: cachedSize?.Invoke(dir) ?? (withSizes ? DirSize(dir, ct) : UnknownSize),
                AddonId: reg?.AddonId));
        }
        return result;
    }

    private sealed record Manifest(string? Title, string? Version);

    private static Manifest? ReadManifest(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var r = doc.RootElement;
            string? Get(string n) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Length > 0 ? v.GetString() : null;
            return new Manifest(Get("title"), Get("package_version"));
        }
        catch (JsonException) { return new Manifest(null, null); } // манифест с ошибкой — всё равно пакет
        catch (IOException) { return new Manifest(null, null); }
    }

    /// <summary>Размер папки. Ссылки (junction/symlink) не открываем: пользователи подключают так пакеты с других дисков.</summary>
    public static long DirSize(string dir, CancellationToken ct = default)
    {
        long sum = 0;
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var d = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(d)) { try { sum += new FileInfo(f).Length; } catch (IOException) { } }
                foreach (var s in Directory.EnumerateDirectories(d))
                    if (!new DirectoryInfo(s).Attributes.HasFlag(FileAttributes.ReparsePoint)) stack.Push(s);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* недоступную папку пропускаем */ }
        }
        return sum;
    }

    /// <summary>Удаляет пакет. Имя — только имя папки внутри Community; ссылку удаляем саму, не трогая то, на что она указывает.</summary>
    public static void Remove(string communityDir, Sim sim, string folder, InstallRegistry registry)
    {
        if (folder.Length == 0 || folder is "." or ".." || folder.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0)
            throw new UserException("remove.badName", folder);
        var community = Path.GetFullPath(communityDir);
        var target = Path.GetFullPath(Path.Combine(community, folder));
        if (!string.Equals(Path.GetDirectoryName(target), community.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
            throw new UserException("remove.badName", folder);
        if (!Directory.Exists(target)) { registry.Remove(sim, folder); throw new UserException("remove.missing", folder); }

        try
        {
            var info = new DirectoryInfo(target);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) info.Delete(false);
            else DeleteRecursive(info);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserException("remove.busy", folder, e.Message);
        }
        registry.Remove(sim, folder);
    }

    // Файлы только для чтения (бывают в архивах) мешают удалению — снимаем атрибут
    private static void DeleteRecursive(DirectoryInfo dir)
    {
        foreach (var f in dir.EnumerateFiles("*", SearchOption.AllDirectories))
            if (f.Attributes.HasFlag(FileAttributes.ReadOnly)) f.Attributes = FileAttributes.Normal;
        dir.Delete(true);
    }
}
