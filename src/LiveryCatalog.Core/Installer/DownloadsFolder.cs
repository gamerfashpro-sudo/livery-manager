// Удаление того, что приложение положило в свою папку Загрузок (установщики, программы, файлы для OC3).
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public static class DownloadsFolder
{
    /// <summary>Признак строки «из Загрузок» в списке установленного: после него идёт имя папки внутри Загрузок приложения.</summary>
    public const string Prefix = "saved:";

    /// <summary>Имя элемента внутри папки Загрузок или null, если путь не лежит прямо в ней.</summary>
    public static string? LeafIn(string downloadsDir, string path)
    {
        try
        {
            var root = Path.GetFullPath(downloadsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Path.GetDirectoryName(full);
            if (parent == null || !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase)) return null;
            var leaf = Path.GetFileName(full);
            return leaf.Length == 0 ? null : leaf;
        }
        catch { return null; }
    }

    /// <summary>
    /// Удаляет запись из Загрузок. Берём только то, что лежит прямо в папке Загрузок приложения и записано в реестре;
    /// ссылку удаляем саму, не трогая то, на что она указывает. Сам аддон, который установщик успел поставить в систему, не затрагивается.
    /// </summary>
    public static void Remove(string downloadsDir, Sim sim, string folder, InstallRegistry registry)
    {
        if (folder.Length == 0 || folder is "." or ".." || folder.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0)
            throw new UserException("remove.badName", folder);
        var entry = registry.AllSaved().FirstOrDefault(e => e.Sim == sim && string.Equals(LeafIn(downloadsDir, e.Path), folder, StringComparison.OrdinalIgnoreCase))
            ?? throw new UserException("remove.missing", folder);
        var target = Path.GetFullPath(entry.Path);

        try
        {
            if (Directory.Exists(target))
            {
                var info = new DirectoryInfo(target);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) info.Delete(false);
                else
                {
                    foreach (var f in info.EnumerateFiles("*", SearchOption.AllDirectories))
                        if (f.Attributes.HasFlag(FileAttributes.ReadOnly)) f.Attributes = FileAttributes.Normal;
                    info.Delete(true);
                }
            }
            else if (File.Exists(target))
            {
                File.SetAttributes(target, FileAttributes.Normal);
                File.Delete(target);
            }
            else
            {
                registry.RemoveSaved(sim, entry.Path);
                throw new UserException("remove.missing", folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserException("remove.busy", folder, e.Message);
        }
        registry.RemoveSaved(sim, entry.Path);
    }
}
