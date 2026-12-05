namespace LiveryCatalog.App;

/// <summary>Где приложение хранит свои данные: %LOCALAPPDATA%\LiveryCatalog. Папка Community не используется.</summary>
public static class AppPaths
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiveryCatalog");
    public static string File(string name) => Path.Combine(Root, name);
    public static string WebViewData => Path.Combine(Root, "webview");
    public static string Temp => Path.Combine(Root, "tmp");
    public static string Logs => Path.Combine(Root, "logs");
    public static string UiDir => Path.Combine(AppContext.BaseDirectory, "ui");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Logs);
        // Остатки прерванных загрузок
        try { if (Directory.Exists(Temp)) Directory.Delete(Temp, true); } catch { }
        Directory.CreateDirectory(Temp);
    }
}
