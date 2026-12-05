// Ищет папки Community в стандартных местах установки MSFS 2020 и 2024.
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public sealed class SimLocator
{
    private readonly Func<string, string?> _env;
    private readonly Func<string, bool> _dirExists;
    private readonly Func<string, string?> _readFile;

    public SimLocator(Func<string, string?>? env = null, Func<string, bool>? dirExists = null, Func<string, string?>? readFile = null)
    {
        _env = env ?? Environment.GetEnvironmentVariable;
        _dirExists = dirExists ?? Directory.Exists;
        _readFile = readFile ?? (p => { try { return File.Exists(p) ? File.ReadAllText(p) : null; } catch (IOException) { return null; } });
    }

    // Microsoft Store (пакеты в %LOCALAPPDATA%\Packages) и Steam (данные в %APPDATA%).
    // Имена пакетов Store: MSFS 2020 — Microsoft.FlightSimulator_8wekyb3d8bbwe, MSFS 2024 — Microsoft.Limitless_8wekyb3d8bbwe.
    private IEnumerable<string> BaseDirs(Sim sim)
    {
        var local = _env("LOCALAPPDATA"); var roaming = _env("APPDATA");
        var store = sim == Sim.MSFS2024 ? "Microsoft.Limitless_8wekyb3d8bbwe" : "Microsoft.FlightSimulator_8wekyb3d8bbwe";
        var steam = sim == Sim.MSFS2024 ? "Microsoft Flight Simulator 2024" : "Microsoft Flight Simulator";
        if (!string.IsNullOrEmpty(local)) yield return Path.Combine(local, "Packages", store, "LocalCache");
        if (!string.IsNullOrEmpty(roaming)) yield return Path.Combine(roaming, steam);
    }

    /// <summary>
    /// Папка Community для симулятора или null. Сначала смотрим UserCfg.opt: если игру ставили не по умолчанию,
    /// путь указан в строке InstalledPackagesPath. Потом — стандартное расположение.
    /// </summary>
    public string? Find(Sim sim)
    {
        foreach (var b in BaseDirs(sim))
        {
            var cfg = _readFile(Path.Combine(b, "UserCfg.opt"));
            var custom = cfg is null ? null : ParseInstalledPackagesPath(cfg);
            if (custom != null)
            {
                var c = Path.Combine(custom, "Community");
                if (_dirExists(c)) return c;
            }
            var std = Path.Combine(b, "Packages", "Community");
            if (_dirExists(std)) return std;
        }
        return null;
    }

    /// <summary>Строка вида: InstalledPackagesPath "D:\MSFS 2024".</summary>
    public static string? ParseInstalledPackagesPath(string cfg)
    {
        foreach (var raw in cfg.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("InstalledPackagesPath", StringComparison.OrdinalIgnoreCase)) continue;
            var a = line.IndexOf('"'); var b = line.LastIndexOf('"');
            if (a >= 0 && b > a) return line[(a + 1)..b];
        }
        return null;
    }
}
