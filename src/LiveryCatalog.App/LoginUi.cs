using LiveryCatalog.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LiveryCatalog.App;

/// <summary>
/// Окно входа: настоящая страница flightsim.to/login в том же профиле WebView2, что и скрытый транспорт,
/// поэтому cookie входа и проверки Cloudflare общие. Логин и пароль приложение не видит и не хранит.
/// </summary>
public sealed class LoginUi : IAccountUi
{
    private readonly Control _owner;
    private readonly UiThread _ui;
    private readonly CoreWebView2Environment _env;
    private Form? _open;

    public LoginUi(Control owner, UiThread ui, CoreWebView2Environment env) { _owner = owner; _ui = ui; _env = env; }

    public Task OpenLoginAsync()
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(async () =>
        {
            if (_open is { IsDisposed: false }) { _open.Activate(); _open.FormClosed += (_, _) => closed.TrySetResult(); return; }
            var form = new Form
            {
                Text = "flightsim.to — вход / sign in", Size = new Size(1000, 760), StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(11, 13, 18), Icon = (_owner as Form)?.Icon,
            };
            var view = new WebView2 { Dock = DockStyle.Fill };
            form.Controls.Add(view);
            form.FormClosed += (_, _) => { view.Dispose(); _open = null; closed.TrySetResult(); };
            _open = form;
            form.Show(_owner);
            try
            {
                await view.EnsureCoreWebView2Async(_env);
                var core = view.CoreWebView2;
                core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); }; // всплывающие окна входа открываем в этом же окне
                core.DocumentTitleChanged += (_, _) => form.Text = core.DocumentTitle;
                core.Navigate("https://flightsim.to/login");
            }
            catch (Exception e)
            {
                FileLog.Write("Окно входа: " + e);
                form.Close();
            }
        });
        return closed.Task;
    }
}
