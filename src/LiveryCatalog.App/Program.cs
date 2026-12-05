using System.Diagnostics;

namespace LiveryCatalog.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Один экземпляр: второй запуск не должен писать в те же файлы и профиль WebView2
        using var mutex = new Mutex(true, @"Local\LiveryCatalog.SingleInstance", out var first);
        if (!first) return;

        AppPaths.EnsureCreated();
        ApplicationConfiguration.Initialize();

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => FileLog.Write("ThreadException: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => FileLog.Write("UnhandledException: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { FileLog.Write("UnobservedTask: " + e.Exception); e.SetObserved(); };

        FileLog.Write("Запуск " + (Process.GetCurrentProcess().MainModule?.FileName ?? ""));
        Application.Run(new MainForm());
    }
}
