using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Api;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LiveryCatalog.App;

/// <summary>Окно без кражи фокуса при показе: пока страница грузится в фоне, пользователь не должен это замечать.</summary>
internal sealed class SiteForm : Form
{
    protected override bool ShowWithoutActivation => true;
}

/// <summary>
/// Запасной путь скачивания, когда сайт просит проверку (Turnstile): настоящая страница аддона в том же профиле WebView2
/// (cookie входа и проверки общие). Окно одно и живёт всё время работы приложения: вне загрузки оно «припарковано» за краем экрана
/// и не мешает, поэтому страницу можно открыть заранее (Warm), пока человек читает описание. Во время загрузки окно показывается,
/// кнопки Download нажимаются сами (настоящими кликами мыши через DevTools), а файл перехватывается вместо диалога браузера.
/// Саму проверку Cloudflare приложение не обходит: она проходит на странице так же, как в обычном браузере.
/// </summary>
public sealed class PageDownloadUi : IBrowserDownloader
{
    private const int OffScreen = -32000;
    private const int MaxClicks = 8;
    private static readonly TimeSpan WarmTtl = TimeSpan.FromMinutes(3); // токен проверки живёт недолго: старую страницу открываем заново

    // Кнопки Download до и после проверки. Совпадение только по всему тексту кнопки («Download count» не подходит).
    // Возвращает «x|y|текст» центра кнопки или пустую строку.
    private const string ClickProbe = """
        (() => {
          const want = /^(download( now| file| free| addon)?|free download|скачать( файл)?|start download|continue to download|get file)$/i;
          const shown = e => { const r = e.getBoundingClientRect(), s = getComputedStyle(e);
            return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none' && +s.opacity !== 0; };
          for (const e of document.querySelectorAll('button, a, [role="button"], input[type="button"], input[type="submit"]')) {
            const text = (e.innerText || e.value || e.getAttribute('aria-label') || '').trim();
            if (!want.test(text) || !shown(e)) continue;
            if (e.disabled || e.getAttribute('aria-disabled') === 'true') continue;
            if (e.closest('nav, header, footer')) continue;
            if (e.tagName === 'A' && e.href) {
              const u = new URL(e.href, location.href);
              if (u.origin !== location.origin && !/\.(zip|rar|7z|exe|msi)(\?|$)/i.test(u.pathname)) continue;
            }
            const n = +(e.dataset.lcClicks || 0), at = +(e.dataset.lcAt || 0);
            if (n >= 3 || Date.now() - at < 2500) continue;
            e.scrollIntoView({ block: 'center', inline: 'center' });
            const r = e.getBoundingClientRect();
            e.dataset.lcClicks = n + 1; e.dataset.lcAt = Date.now();
            return Math.round(r.left + r.width / 2) + '|' + Math.round(r.top + r.height / 2) + '|' + text;
          }
          return '';
        })()
        """;

    private sealed class Active
    {
        public required TaskCompletionSource<BrowserFile> Tcs;
        public required string DestDir;
        public required IProgress<(long done, long? total)> Progress;
        public required bool AutoClick;
        public CancellationTokenRegistration Reg;
        public bool Done;
    }

    private readonly Control _owner;
    private readonly UiThread _ui;
    private readonly CoreWebView2Environment _env;

    // Всё ниже трогаем только из UI-потока
    private SiteForm? _form;
    private WebView2? _view;
    private Label? _banner;
    private Task? _ready;
    private System.Windows.Forms.Timer? _clicker, _idle;
    private string? _loadedUrl;
    private DateTime _loadedAt;
    private Active? _active;
    private int _clicks;
    private bool _clicking;

    public PageDownloadUi(Control owner, UiThread ui, CoreWebView2Environment env) { _owner = owner; _ui = ui; _env = env; }

    // ───────── прогрев

    public void Warm(string pageUrl) => _ui.Post(async () =>
    {
        try
        {
            if (_active != null) return;
            await EnsureWindow();
            if (_loadedUrl == pageUrl && DateTime.UtcNow - _loadedAt < WarmTtl) return;
            Load(pageUrl);
            FileLog.Write("Окно сайта: страница прогревается заранее: " + pageUrl);
            RestartIdle();
        }
        catch (Exception e) { FileLog.Write("Окно сайта: прогрев не удался: " + e.Message); }
    });

    // ───────── скачивание

    public Task<BrowserFile> DownloadAsync(string pageUrl, string destDir, string hint, IProgress<(long done, long? total)> progress, CancellationToken ct, bool autoClick = false)
    {
        var tcs = new TaskCompletionSource<BrowserFile>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (ct.IsCancellationRequested) { tcs.TrySetCanceled(ct); return tcs.Task; }

        _ui.Post(async () =>
        {
            try
            {
                await EnsureWindow();
                if (_active != null) { tcs.TrySetException(new InvalidOperationException("окно сайта занято другой загрузкой")); return; }
                var a = new Active { Tcs = tcs, DestDir = destDir, Progress = progress, AutoClick = autoClick };
                _active = a;
                a.Reg = ct.Register(() => _ui.Post(() => Finish(a, t => t.TrySetCanceled(ct))));
                _idle?.Stop();
                _clicks = 0;

                if (_loadedUrl == pageUrl && DateTime.UtcNow - _loadedAt < WarmTtl) FileLog.Write("Окно сайта: страница уже была открыта заранее");
                else Load(pageUrl);

                Reveal((autoClick
                    ? "Идёт проверка сайта, кнопки Download нажимаются сами. Если появится галочка «Я не робот», отметьте её. / The app presses Download for you; tick “I'm not a robot” if it appears."
                    : "Пройдите проверку на сайте и нажмите Download на нужном файле. / Pass the check and press Download on the file you need.")
                    + (hint.Length > 0 ? "  [" + hint + "]" : ""));
                if (autoClick) StartClicker();
            }
            catch (Exception e)
            {
                FileLog.Write("Окно сайта: " + e);
                tcs.TrySetException(e);
            }
        });
        return tcs.Task;
    }

    // ───────── окно

    private Task EnsureWindow() => _ready ??= CreateWindow();

    private async Task CreateWindow()
    {
        try
        {
            var form = new SiteForm
            {
                Text = "flightsim.to — Download", Size = new Size(1100, 800), StartPosition = FormStartPosition.Manual,
                Location = new Point(OffScreen, OffScreen), ShowInTaskbar = false, BackColor = Color.FromArgb(11, 13, 18),
                Icon = (_owner as Form)?.Icon,
            };
            var banner = new Label
            {
                Dock = DockStyle.Top, Height = 48, ForeColor = Color.White, BackColor = Color.FromArgb(37, 71, 140),
                Padding = new Padding(14, 0, 14, 0), TextAlign = ContentAlignment.MiddleLeft,
            };
            var view = new WebView2 { Dock = DockStyle.Fill };
            form.Controls.Add(view);
            form.Controls.Add(banner); // добавлен последним, поэтому прижимается к верхнему краю

            // Закрытие крестиком не уничтожает окно: прячем за край экрана, а ждущую загрузку завершаем ошибкой
            form.FormClosing += (_, e) =>
            {
                if (e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                if (_active is { } a) Finish(a, t => t.TrySetException(new UserException("dl.browserClosed")));
                else Park();
            };

            form.Show(_owner);
            await view.EnsureCoreWebView2Async(_env);
            var core = view.CoreWebView2;
            core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); }; // всплывающие окна открываем в этом же окне
            core.DownloadStarting += OnDownloadStarting;
            _form = form; _view = view; _banner = banner;
        }
        catch
        {
            _ready = null; // следующая попытка создаст окно заново
            throw;
        }
    }

    private void Load(string url)
    {
        _loadedUrl = url; _loadedAt = DateTime.UtcNow;
        _view!.CoreWebView2.Navigate(url);
    }

    private void Reveal(string text)
    {
        if (_form == null || _banner == null) return;
        var b = _owner.RectangleToScreen(_owner.ClientRectangle);
        _form.Location = new Point(b.Left + Math.Max(0, (b.Width - _form.Width) / 2), b.Top + Math.Max(0, (b.Height - _form.Height) / 2));
        _banner.Text = text;
        _form.Activate();
    }

    private void Park()
    {
        _clicker?.Stop();
        if (_form != null) _form.Location = new Point(OffScreen, OffScreen);
    }

    /// <summary>Страница, которую давно не открывали, освобождается: вкладка в фоне не должна жить вечно.</summary>
    private void RestartIdle()
    {
        _idle ??= new System.Windows.Forms.Timer { Interval = (int)WarmTtl.TotalMilliseconds + 30_000 };
        _idle.Tick -= OnIdle; _idle.Tick += OnIdle;
        _idle.Stop(); _idle.Start();
    }

    private void OnIdle(object? s, EventArgs e)
    {
        _idle?.Stop();
        if (_active != null || _view?.CoreWebView2 == null) return;
        _loadedUrl = null;
        _view.CoreWebView2.Navigate("about:blank");
    }

    private void Finish(Active a, Action<TaskCompletionSource<BrowserFile>> set)
    {
        if (a.Done) return;
        a.Done = true;
        a.Reg.Dispose();
        set(a.Tcs);
        if (_active == a) _active = null;
        Park();
        try { _loadedUrl = null; _view?.CoreWebView2?.Navigate("about:blank"); } catch (Exception e) { FileLog.Write("Окно сайта: не очистилось: " + e.Message); }
    }

    // ───────── перехват файла

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var a = _active;
        if (a == null || a.Done) { e.Cancel = true; return; } // файл, который никто не ждёт (например, от прогретой страницы), не качаем

        var op = e.DownloadOperation;
        var name = SafeName(Path.GetFileName(e.ResultFilePath));
        var target = Path.Combine(a.DestDir, Guid.NewGuid().ToString("N") + "-" + name);
        e.ResultFilePath = target;
        e.Handled = true; // свой диалог и панель загрузок браузера не нужны
        _clicker?.Stop(); // файл пошёл, больше ничего нажимать не нужно
        FileLog.Write($"Окно сайта: началось скачивание {op.Uri} как «{name}»");

        long? Total() => op.TotalBytesToReceive is { } t && (long)t > 0 ? (long)t : null;
        op.BytesReceivedChanged += (_, _) => a.Progress.Report(((long)op.BytesReceived, Total()));
        op.StateChanged += (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.Completed)
            {
                FileLog.Write("Окно сайта: файл получен");
                Finish(a, t => t.TrySetResult(new BrowserFile(target, name)));
            }
            else if (op.State == CoreWebView2DownloadState.Interrupted)
            {
                FileLog.Write("Окно сайта: скачивание прервано: " + op.InterruptReason);
                Finish(a, t => t.TrySetException(new UserException("dl.browserFailed", op.InterruptReason.ToString())));
            }
        };
    }

    // ───────── автонажатие

    private void StartClicker()
    {
        _clicker ??= new System.Windows.Forms.Timer { Interval = 900 };
        _clicker.Tick -= OnClickTick; _clicker.Tick += OnClickTick;
        _clicker.Start();
    }

    private async void OnClickTick(object? sender, EventArgs e)
    {
        if (_clicking || _active is not { AutoClick: true, Done: false } || _view?.CoreWebView2 == null) return;
        if (_clicks >= MaxClicks) { _clicker?.Stop(); FileLog.Write("Окно сайта: лимит автонажатий, дальше вручную"); return; }
        _clicking = true;
        try
        {
            var raw = await _view.CoreWebView2.ExecuteScriptAsync(ClickProbe);
            var found = JsonSerializer.Deserialize<string>(raw) ?? "";
            if (found.Length == 0) return;
            var parts = found.Split('|', 3);
            if (parts.Length < 3 || !double.TryParse(parts[0], CultureInfo.InvariantCulture, out var x) || !double.TryParse(parts[1], CultureInfo.InvariantCulture, out var y)) return;
            await MouseClick(_view.CoreWebView2, x, y);
            _clicks++;
            FileLog.Write($"Окно сайта: нажали «{parts[2]}» ({_clicks})");
        }
        catch (Exception ex) { FileLog.Write("Окно сайта: автонажатие не удалось: " + ex.Message); }
        finally { _clicking = false; }
    }

    private static async Task MouseClick(CoreWebView2 core, double x, double y)
    {
        string Ev(string type, bool button) =>
            string.Create(CultureInfo.InvariantCulture, $"{{\"type\":\"{type}\",\"x\":{x},\"y\":{y}{(button ? ",\"button\":\"left\",\"clickCount\":1" : "")}}}");
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Ev("mouseMoved", false));
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Ev("mousePressed", true));
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Ev("mouseReleased", true));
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
