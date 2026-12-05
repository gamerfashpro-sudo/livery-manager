// Находит в списке путей архива пакеты MSFS: папки, в которых лежит manifest.json.
namespace LiveryCatalog.Core.Installer;

public sealed record PackageRoot(string Prefix, bool HasLayout)
{
    /// <summary>Путь внутри архива с «/» в конце; пустая строка — пакет лежит прямо в корне архива.</summary>
    public bool IsArchiveRoot => Prefix.Length == 0;
    public string? FolderName => IsArchiveRoot ? null : Prefix.TrimEnd('/').Split('/').Last();
}

public static class PackageLayout
{
    /// <param name="entryPaths">пути файлов архива, разделитель «/»</param>
    public static List<PackageRoot> FindPackages(IEnumerable<string> entryPaths) => FindPackages(entryPaths, null, out _);

    /// <param name="isMsfsManifest">проверка содержимого manifest.json по его пути в архиве; null — верим имени файла</param>
    /// <param name="rejected">сколько манифестов отсеяно как «не от MSFS»</param>
    public static List<PackageRoot> FindPackages(IEnumerable<string> entryPaths, Func<string, bool>? isMsfsManifest, out int rejected)
    {
        rejected = 0;
        var files = entryPaths.Where(p => p.Length > 0 && !p.EndsWith('/')).ToList();
        var set = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);

        var roots = new List<string>();
        foreach (var p in files)
        {
            if (!Path.GetFileName(p).Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) continue;
            if (p.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)) continue;
            if (isMsfsManifest != null && !isMsfsManifest(p)) { rejected++; continue; }
            var i = p.LastIndexOf('/');
            roots.Add(i < 0 ? "" : p[..(i + 1)]);
        }

        // Вложенные манифесты (внутри уже найденного пакета) пакетами не считаем
        var top = roots.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(r => !roots.Any(o => o.Length < r.Length && r.StartsWith(o, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return top.Select(r => new PackageRoot(r, set.Contains(r + "layout.json") || set.Any(x => x.Equals(r + "layout.json", StringComparison.OrdinalIgnoreCase)))).ToList();
    }

    public static bool LooksLikePtp(IEnumerable<string> entryPaths) =>
        entryPaths.Any(p => p.EndsWith(".ptp", StringComparison.OrdinalIgnoreCase));

    /// <summary>Безопасное имя папки: без разделителей, управляющих символов и зарезервированных имён Windows.</summary>
    public static string SanitizeFolderName(string name, string fallback)
    {
        // Набор Windows задан явно: на другой ОС Path.GetInvalidFileNameChars() короче, а папка в итоге создаётся именно в Windows
        const string bad = "<>:\"/\\|?*";
        var s = new string(name.Select(c => bad.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (s.Length == 0 || s is "." or "..") s = fallback;
        var stem = s.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            s = "_" + s;
        return s.Length > 120 ? s[..120] : s;
    }
}
