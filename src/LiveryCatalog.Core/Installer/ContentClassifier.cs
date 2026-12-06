// Решает, что делать со скачанным: пакет для Community или то, что туда класть нельзя (программа, .ptp для OC3, файлы без manifest.json…).
// Все признаки собраны здесь, чтобы их можно было проверять тестами по отдельности.
using System.Text;
using System.Text.Json;

namespace LiveryCatalog.Core.Installer;

public enum RawKind { Program, Pdf, Html, Empty, Other }

public static class ContentClassifier
{
    // Программы и установщики Windows. Сами по себе в Community бесполезны.
    private static readonly HashSet<string> ProgramExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".bat", ".cmd", ".ps1", ".vbs", ".jar", ".scr", ".com",
    };

    // Файлы, которые лежат в папках симулятора, но без manifest.json автоматически ставить некуда.
    private static readonly HashSet<string> SimFileExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bgl", ".mdl", ".dds", ".flt", ".pln", ".fltplan", ".wpr", ".spb", ".fx", ".xml",
    };
    private static readonly HashSet<string> SimFileName = new(StringComparer.OrdinalIgnoreCase)
    {
        "aircraft.cfg", "texture.cfg", "model.cfg", "cameras.cfg", "systems.cfg", "flight_model.cfg", "layout.json", "contentinfo.xml",
    };
    private static readonly HashSet<string> SimDirName = new(StringComparer.OrdinalIgnoreCase)
    {
        "simobjects", "html_ui", "contentinfo", "scenery", "modelbehaviordefs", "liveries", "texture", "airplanes", "legacy",
    };

    /// <summary>Папка с таким именем — часть структуры симулятора, а не обёртка архива.</summary>
    public static bool IsSimDirName(string name) => SimDirName.Contains(name) || name.Equals("community", StringComparison.OrdinalIgnoreCase) || name.StartsWith("pmdg-aircraft-", StringComparison.OrdinalIgnoreCase);

    public static bool IsProgram(string path) => ProgramExt.Contains(Path.GetExtension(path));
    public static bool IsPtp(string path) => path.EndsWith(".ptp", StringComparison.OrdinalIgnoreCase);
    public static bool IsZipName(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>Есть ли среди «лишних» файлов то, что стоит сохранить: программа или файл для OC3.</summary>
    public static bool HasNotableExtras(IEnumerable<string> paths) => paths.Any(p => IsProgram(p) || IsPtp(p));

    public static bool LooksLikeSimFiles(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            var parts = p.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (SimFileName.Contains(parts[^1]) || SimFileExt.Contains(Path.GetExtension(parts[^1]))) return true;
            for (var i = 0; i < parts.Length - 1; i++) if (SimDirName.Contains(parts[i])) return true;
        }
        return false;
    }

    /// <summary>Код причины, почему архив без пакета не ставится в Community. Порядок проверок — от самого определённого признака к общему.</summary>
    public static string ReasonFor(IReadOnlyCollection<string> paths, int rejectedManifests, bool categoryIsUtility)
    {
        if (paths.Any(IsPtp)) return "route.ptp";
        if (paths.Any(IsProgram)) return "route.program";
        if (rejectedManifests > 0) return "route.notMsfs";
        if (LooksLikeSimFiles(paths)) return "route.looseSim";
        if (categoryIsUtility) return "route.utility";
        if (paths.All(p => IsDocument(p))) return "route.docs";
        return "route.unknown";
    }

    private static readonly HashSet<string> DocExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".txt", ".md", ".rtf", ".doc", ".docx", ".odt", ".html", ".htm", ".url", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ini", ".nfo",
    };
    private static bool IsDocument(string p) => DocExt.Contains(Path.GetExtension(p));

    /// <summary>
    /// manifest.json настоящего пакета MSFS всегда содержит content_type/package_version/title/creator и т.п.
    /// Манифесты расширений браузера, веб-приложений и npm-пакетов отсеиваем. Пустой «{}» и JSON с комментариями пропускаем: симулятор их читает.
    /// </summary>
    public static bool LooksLikeMsfsManifest(string text)
    {
        text = text.TrimStart('﻿', ' ', '\t', '\r', '\n');
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            var root = doc.RootElement;
            foreach (var key in new[] { "content_type", "package_version", "minimum_game_version", "creator", "manufacturer", "title" })
                if (root.TryGetProperty(key, out _)) return true;
            if (root.TryGetProperty("manifest_version", out _) || root.TryGetProperty("start_url", out _) || root.TryGetProperty("short_name", out _)) return false;
            if (root.TryGetProperty("name", out _) && root.TryGetProperty("version", out _)) return false;
            return true;
        }
        catch (JsonException)
        {
            return text.Contains("content_type", StringComparison.OrdinalIgnoreCase) || text.Contains("package_version", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Не архив, а отдельный файл: по первым байтам понимаем, программа это или документ.</summary>
    public static RawKind SniffRaw(string path)
    {
        Span<byte> b = stackalloc byte[16];
        int n;
        using (var f = File.OpenRead(path)) n = f.Read(b);
        if (n == 0) return RawKind.Empty;
        if (n >= 2 && b[0] == 'M' && b[1] == 'Z') return RawKind.Program;                                  // exe, dll, scr
        if (n >= 8 && b[0] == 0xD0 && b[1] == 0xCF && b[2] == 0x11 && b[3] == 0xE0) return RawKind.Program; // msi (OLE)
        if (n >= 4 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F') return RawKind.Pdf;
        foreach (var c in b[..n]) { if (c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0xEF or 0xBB or 0xBF) continue; return c == (byte)'<' ? RawKind.Html : RawKind.Other; }
        return RawKind.Other;
    }

    /// <summary>Расширение для файла без имени: по содержимому.</summary>
    public static string GuessExtension(RawKind kind, string hintExt) =>
        hintExt.Length > 0 ? hintExt : kind switch { RawKind.Program => ".exe", RawKind.Pdf => ".pdf", _ => ".bin" };

    public static string ReadManifestText(System.IO.Compression.ZipArchiveEntry e, int maxBytes = 256 * 1024)
    {
        using var s = e.Open();
        var buf = new byte[Math.Min(maxBytes, (int)Math.Min(e.Length, int.MaxValue))];
        var read = 0; int n;
        while (read < buf.Length && (n = s.Read(buf, read, buf.Length - read)) > 0) read += n;
        return Encoding.UTF8.GetString(buf, 0, read);
    }
}
