using LiveryCatalog.Core;
using LiveryCatalog.Core.Services;

namespace LiveryCatalog.App;

/// <summary>Ярлык .lnk через WScript.Shell (есть в любой Windows). Целью служит текущий exe, значком — его собственная иконка.</summary>
internal sealed class WindowsShortcuts : IShortcutMaker
{
    private const string FileName = "Livery catalog.lnk";

    private static string PathFor(ShortcutPlace place) => Path.Combine(
        Environment.GetFolderPath(place == ShortcutPlace.Desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs), FileName);

    public bool Exists(ShortcutPlace place)
    {
        try { return File.Exists(PathFor(place)); } catch { return false; }
    }

    public string Create(ShortcutPlace place)
    {
        var exe = Environment.ProcessPath ?? throw new UserException("shortcut.failed", "не найден exe");
        var path = PathFor(place);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell недоступен");
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.IconLocation = exe + ",0";
            link.Description = "Livery catalog";
            link.Save();
            return path;
        }
        catch (Exception e) when (e is not UserException)
        {
            throw new UserException("shortcut.failed", e.Message);
        }
    }
}
