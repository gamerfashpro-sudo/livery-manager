// Ливреи PMDG для MSFS ставятся не отдельным пакетом, а добавляются в «компаньон» самолёта:
//   Community\pmdg-aircraft-77w-liveries\SimObjects\Airplanes\PMDG 777-300ER\liveries\pmdg\<ливрея>
// и записываются в layout.json этого пакета. Так делают OC3 и приложения с flightsim.to; здесь то же самое без OC3.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LiveryCatalog.Core.Installer;

/// <summary>Распаковка файлов .ptp (зашифрованный контейнер PMDG). Реализация живёт в оболочке: нужен внешний компонент.</summary>
public interface IPtpExtractor
{
    bool IsAvailable { get; }
    /// <summary>Распаковывает .ptp в outDir. Ошибки — UserException (текст для пользователя).</summary>
    void Extract(string ptpPath, string outDir, CancellationToken ct);
}

/// <summary>Файл, добавленный в пакет-компаньон: имя пакета в Community и путь внутри него (с «/»).</summary>
public sealed record PmdgFile(string Package, string Rel);

public sealed record PmdgInstallResult(IReadOnlyList<string> Packages, string FirstPackagePath, int Files, IReadOnlyList<PmdgFile> Added);

public static class PmdgLiveries
{
    private static readonly Regex Companion = new(@"^pmdg-aircraft-.+-liveries$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Имя папки самолёта из пути вида «…/SimObjects/Airplanes/PMDG 777-300ER/…»; null, если путь не про PMDG.</summary>
    public static bool TryParse(string path, out int simObjectsIndex, out string aircraft)
    {
        simObjectsIndex = -1; aircraft = "";
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 2 < parts.Length; i++)
        {
            if (!parts[i].Equals("SimObjects", StringComparison.OrdinalIgnoreCase) || !parts[i + 1].Equals("Airplanes", StringComparison.OrdinalIgnoreCase)) continue;
            if (!parts[i + 2].Contains("pmdg", StringComparison.OrdinalIgnoreCase) || i + 3 >= parts.Length) return false;
            simObjectsIndex = i; aircraft = parts[i + 2];
            return true;
        }
        return false;
    }

    /// <summary>В архиве есть ливреи PMDG для MSFS без собственного manifest.json.</summary>
    public static bool LooksLikePmdgLivery(IEnumerable<string> paths) => paths.Any(p => TryParse(p, out _, out _));

    /// <summary>Пакет-компаньон, в который надо добавить ливреи этого самолёта.</summary>
    public static string ResolveTarget(string communityDir, string aircraft)
    {
        var packages = Directory.Exists(communityDir)
            ? Directory.GetDirectories(communityDir).Where(d => Companion.IsMatch(Path.GetFileName(d))).ToList()
            : new List<string>();

        // 1) точное совпадение: в пакете уже есть папка этого самолёта
        var exact = packages.Where(p => Directory.Exists(Path.Combine(p, "SimObjects", "Airplanes")) &&
            Directory.GetDirectories(Path.Combine(p, "SimObjects", "Airplanes")).Any(d => Path.GetFileName(d).Equals(aircraft, StringComparison.OrdinalIgnoreCase))).ToList();
        if (exact.Count == 1) return exact[0];
        if (exact.Count > 1) throw new UserException("pmdg.ambiguous", aircraft);

        // 2) по обозначению PMDG в имени пакета (737-800 → pmdg-aircraft-738-liveries, 777-300ER → …-77w-liveries)
        var code = CodeFor(aircraft);
        if (code != null)
        {
            var named = packages.Where(p => Path.GetFileName(p).Equals($"pmdg-aircraft-{code}-liveries", StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 1) return named[0];
        }
        throw new UserException("pmdg.noTarget", aircraft);
    }

    /// <summary>Обозначение самолёта в имени пакетов PMDG по названию папки; null, если не знаем.</summary>
    public static string? CodeFor(string aircraft)
    {
        var a = aircraft.ToUpperInvariant().Replace('_', ' ');
        var m = Regex.Match(a, @"737[ -]*(\d)00");
        if (m.Success) return "73" + m.Groups[1].Value;
        if (Regex.IsMatch(a, @"777[ -]*(300ER|300 ER)")) return "77w";
        if (Regex.IsMatch(a, @"777[ -]*(200LR|200 LR)")) return "77l";
        if (Regex.IsMatch(a, @"777[ -]*(200ER|200 ER)")) return "772";
        if (Regex.IsMatch(a, @"777[ -]*(200F|F\b)")) return "77f";
        return null;
    }

    /// <summary>
    /// Ставит ливреи из распакованного дерева (корень содержит SimObjects/…) в пакеты-компаньоны и дописывает их в layout.json.
    /// Всё проверяется до первой записи: если пакет не найден или layout.json повреждён, Community не меняется.
    /// </summary>
    public static PmdgInstallResult InstallTree(string treeDir, string communityDir, Func<string, long?> freeSpace, CancellationToken ct)
    {
        var root = Path.GetFullPath(treeDir);
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Rel: Path.GetRelativePath(root, f).Replace('\\', '/')))
            .ToList();
        // Что копируем: всё, что лежит под …/SimObjects/Airplanes/PMDG…/; путь в пакете начинается с «SimObjects/»
        var plan = new List<(string Full, string Rel, string Aircraft)>();
        foreach (var f in files)
        {
            if (!TryParse(f.Rel, out var idx, out var aircraft)) continue;
            var rel = string.Join('/', f.Rel.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(idx));
            if (!PackageInstaller.IsSafe(rel)) throw new UserException("archive.unsafe", f.Rel);
            plan.Add((f.Full, rel, aircraft));
        }
        if (plan.Count == 0)
        {
            // Нет путей MSFS, зато есть папки Texture.* (не файл texture.cfg!) — это ливрея для P3D/FSX
            var p3d = files.Any(f => f.Rel.Split('/').SkipLast(1).Any(seg => seg.StartsWith("Texture.", StringComparison.OrdinalIgnoreCase)));
            throw p3d ? new UserException("pmdg.p3d") : new UserException("pmdg.noTarget", "PMDG");
        }

        var targets = plan.Select(p => p.Aircraft).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(a => a, a => ResolveTarget(communityDir, a), StringComparer.OrdinalIgnoreCase);

        // layout.json читаем и проверяем заранее
        var layouts = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var pkg in targets.Values.Distinct(StringComparer.OrdinalIgnoreCase))
            layouts[pkg] = ReadLayout(Path.Combine(pkg, "layout.json"), Path.GetFileName(pkg));

        var total = plan.Sum(p => new FileInfo(p.Full).Length);
        var free = freeSpace(communityDir);
        if (free is long fr && fr < total + (64L << 20)) throw new UserException("disk.noSpace", PackageInstaller.FormatBytes(total), PackageInstaller.FormatBytes(fr));

        var written = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plan)
        {
            ct.ThrowIfCancellationRequested();
            var pkg = targets[p.Aircraft];
            var dest = Path.Combine(pkg, p.Rel.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(p.Full, dest, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new UserException("install.io", e.Message);
            }
            if (!written.TryGetValue(pkg, out var list)) written[pkg] = list = new List<string>();
            list.Add(p.Rel);
        }

        foreach (var (pkg, rels) in written)
            WriteLayout(Path.Combine(pkg, "layout.json"), layouts[pkg], pkg, rels);

        var names = written.Keys.Select(Path.GetFileName).Cast<string>().ToList();
        var added = written.SelectMany(w => w.Value.Select(rel => new PmdgFile(Path.GetFileName(w.Key), rel))).ToList();
        return new PmdgInstallResult(names, written.Keys.First(), plan.Count, added);
    }

    private static JsonObject ReadLayout(string path, string pkgName)
    {
        if (!File.Exists(path)) return new JsonObject { ["content"] = new JsonArray() };
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
            if (node == null) throw new JsonException("не объект");
            node["content"] ??= new JsonArray();
            if (node["content"] is not JsonArray) throw new JsonException("content не массив");
            return node;
        }
        catch (JsonException) { throw new UserException("pmdg.layoutBroken", pkgName); } // чужой layout.json не перезаписываем
    }

    private static void WriteLayout(string path, JsonObject layout, string pkg, List<string> rels)
    {
        var content = (JsonArray)layout["content"]!;
        var mine = new HashSet<string>(rels, StringComparer.OrdinalIgnoreCase);
        for (var i = content.Count - 1; i >= 0; i--)
            if (content[i] is JsonObject o && o["path"]?.GetValue<string>() is { } p && mine.Contains(p.Replace('\\', '/'))) content.RemoveAt(i);
        foreach (var rel in rels.OrderBy(r => r, StringComparer.OrdinalIgnoreCase))
        {
            var fi = new FileInfo(Path.Combine(pkg, rel.Replace('/', Path.DirectorySeparatorChar)));
            content.Add(new JsonObject { ["path"] = rel, ["size"] = fi.Length, ["date"] = fi.LastWriteTimeUtc.ToFileTimeUtc() });
        }
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, layout.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true); // layout.json либо старый, либо новый целиком
    }

    /// <summary>
    /// Убирает ливреи, добавленные приложением: свои файлы, их строки в layout.json и опустевшие папки. Сам пакет-компаньон остаётся.
    /// Перед удалением проверяется всё (имя пакета, пути, layout.json), чтобы не оставить пакет наполовину разобранным.
    /// </summary>
    public static int Remove(string communityDir, IReadOnlyList<PmdgFile> files)
    {
        var community = Path.GetFullPath(communityDir);
        var byPackage = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            // Удаляем только внутри пакетов-компаньонов и только под SimObjects/Airplanes/PMDG…: запись реестра — это не повод стереть что угодно
            if (!Companion.IsMatch(f.Package) || !PackageInstaller.IsSafe(f.Rel) || !TryParse(f.Rel, out var idx, out _) || idx != 0)
                throw new UserException("remove.badName", f.Package + "/" + f.Rel);
            if (!byPackage.TryGetValue(f.Package, out var list)) byPackage[f.Package] = list = new List<string>();
            list.Add(f.Rel.Replace('\\', '/'));
        }

        var layouts = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var pkg in byPackage.Keys)
        {
            var dir = Path.Combine(community, pkg);
            if (Directory.Exists(dir)) layouts[pkg] = ReadLayout(Path.Combine(dir, "layout.json"), pkg);
        }

        var removed = 0;
        foreach (var (pkg, rels) in byPackage)
        {
            var root = Path.Combine(community, pkg);
            if (!Directory.Exists(root)) continue; // пакет удалили вручную: убирать нечего
            foreach (var rel in rels)
            {
                var path = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new UserException("remove.badName", rel);
                try
                {
                    if (!File.Exists(path)) continue;
                    var fi = new FileInfo(path);
                    if (fi.Attributes.HasFlag(FileAttributes.ReadOnly)) fi.Attributes = FileAttributes.Normal;
                    fi.Delete(); removed++;
                    // Опустевшие папки до корня пакета
                    for (var d = fi.Directory; d != null && !string.Equals(d.FullName.TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase); d = d.Parent)
                    {
                        if (d.EnumerateFileSystemInfos().Any()) break;
                        d.Delete();
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserException("remove.busy", pkg, e.Message); }
            }
            if (layouts.TryGetValue(pkg, out var layout)) DropFromLayout(Path.Combine(root, "layout.json"), layout, rels);
        }
        return removed;
    }

    private static void DropFromLayout(string path, JsonObject layout, List<string> rels)
    {
        if (!File.Exists(path)) return;
        var mine = new HashSet<string>(rels, StringComparer.OrdinalIgnoreCase);
        var content = (JsonArray)layout["content"]!;
        for (var i = content.Count - 1; i >= 0; i--)
            if (content[i] is JsonObject o && o["path"]?.GetValue<string>() is { } p && mine.Contains(p.Replace('\\', '/'))) content.RemoveAt(i);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, layout.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }
}
