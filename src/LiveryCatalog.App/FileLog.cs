using System.Text;

namespace LiveryCatalog.App;

/// <summary>Простой журнал в файл. Нужен, чтобы по нему разбирать сбои: у приложения нет консоли.</summary>
public static class FileLog
{
    private static readonly object Gate = new();
    private const long MaxBytes = 1_000_000;

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var path = Path.Combine(AppPaths.Logs, "app.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) File.Move(path, Path.Combine(AppPaths.Logs, "app.old.log"), true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch { /* журнал не должен ронять приложение */ }
    }
}
