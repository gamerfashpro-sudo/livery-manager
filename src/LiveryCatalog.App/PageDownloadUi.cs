using System.Runtime.InteropServices;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Api;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LiveryCatalog.App;

/// <summary>
/// Запасной путь скачивания, когда сайт просит проверку (Turnstile): открываем настоящую страницу аддона в том же профиле WebView2
/// (cookie входа и проверки общие), пользователь проходит проверку и жмёт Download, а мы перехватываем файл вместо диалога браузера.
/// </summary>
public sealed class PageDownloadUi : IBrowserDownloader
{
    private readonly Control _owner;
    private readonly UiThread _ui;
    private readonly CoreWebView2Environment _env;

    public PageDownloadUi(Control owner, UiThread ui, CoreWebView2Environment env) { _owner = owner; _ui = ui; _env = env; }

    public Task<BrowserFile> DownloadAsync(string pageUrl, string destDir, string hint, IProgress<(long done, long? total)> progress, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<BrowserFile>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (ct.IsCancellationRequested) { tcs.TrySetCanceled(ct); return tcs.Task; }

        _ui.Post(async () =>
        {
            var finished = false;
            var form = new Form
            {
                Text = "flightsim.to — Download", Size = new Size(1100, 800), StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(11, 13, 18),
            };
            var banner = new Label
            {
                Dock = DockStyle.Top, Height = 48, ForeColor = Color.White, BackColor = Color.FromArgb(37, 71, 140),
                Padding = new Padding(14, 0, 14, 0), TextAlign = ContentAlignment.MiddleLeft,
                Text = "Пройдите проверку на сайте и нажмите Download — файл скачается и установится сам. / Pass the check and press Download; the app does the rest."
                       + (hint.Length > 0 ? "  [" + hint + "]" : ""),
            };
            var view = new WebView2 { Dock = DockStyle.Fill };
            form.Controls.Add(view);
            form.Controls.Add(banner); // добавлен последним, поэтому прижимается к верхнему краю

            void Finish(Action<TaskCompletionSource<BrowserFile>> set)
            {
                if (finished) return;
                finished = true;
                set(tcs);
                try { form.Close(); } catch (Exception e) { FileLog.Write("Окно сайта: не закрылось: " + e.Message); }
            }

            form.FormClosed += (_, _) =>
            {
                if (!finished) { finished = true; tcs.TrySetException(new UserException("dl.browserClosed")); }
                try { view.Dispose(); } catch { }
            };
            var reg = ct.Register(() => _ui.Post(() => Finish(t => t.TrySetCanceled(ct))));
            _ = tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);

            try
            {
                form.Show(_owner);
                form.Activate();
                await view.EnsureCoreWebView2Async(_env);
                var core = view.CoreWebView2;
                core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); }; // всплывающие окна открываем в этом же окне
                core.DownloadStarting += (_, e) =>
                {
                    var op = e.DownloadOperation;
                    var name = SafeName(Path.GetFileName(e.ResultFilePath));
                    var target = Path.Combine(destDir, Guid.NewGuid().ToString("N") + "-" + name);
                    e.ResultFilePath = target;
                    e.Handled = true; // свой диалог и панель загрузок браузера не нужны
                    FileLog.Write($"Окно сайта: началось скачивание {op.Uri} как «{name}»");

                    long? Total() => op.TotalBytesToReceive is { } t && (long)t > 0 ? (long)t : null;
                    op.BytesReceivedChanged += (_, _) => progress.Report(((long)op.BytesReceived, Total()));
                    op.StateChanged += (_, _) =>
                    {
                        if (op.State == CoreWebView2DownloadState.Completed)
                        {
                            FileLog.Write("Окно сайта: файл получен");
                            Finish(t => t.TrySetResult(new BrowserFile(target, name)));
                        }
                        else if (op.State == CoreWebView2DownloadState.Interrupted)
                        {
                            FileLog.Write("Окно сайта: скачивание прервано: " + op.InterruptReason);
                            Finish(t => t.TrySetException(new UserException("dl.browserFailed", op.InterruptReason.ToString())));
                        }
                    };
                };
                core.Navigate(pageUrl);
            }
            catch (Exception e)
            {
                FileLog.Write("Окно сайта: " + e);
                Finish(t => t.TrySetException(e));
            }
        });
        return tcs.Task;
    }

    private static string SafeName(string? name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string((name ?? "").Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim();
        return s.Length == 0 ? "download.bin" : s.Length > 120 ? s[^120..] : s;
    }
}

/// <summary>Папка «Загрузки» из системы: пользователь мог перенести её с диска C.</summary>
internal static class KnownFolders
{
    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    public static string? Downloads()
    {
        try
        {
            if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
        catch (Exception e) { FileLog.Write("Папка Загрузки не определена: " + e.Message); return null; }
    }
}
