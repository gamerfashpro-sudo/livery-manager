using System.Diagnostics;
using LiveryCatalog.Core.Contract;
using LiveryCatalog.Core.Services;

namespace LiveryCatalog.App;

/// <summary>Системные диалоги и управление окном для ядра.</summary>
public sealed class HostUi : IHostUi
{
    private readonly MainForm _form;
    private readonly UiThread _ui;
    public HostUi(MainForm form, UiThread ui) { _form = form; _ui = ui; }

    public Task<string?> PickFolderAsync(Sim sim) => _ui.Run<string?>(() =>
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = sim == Sim.MSFS2024 ? "Папка Community для MSFS 2024 / Community folder for MSFS 2024"
                                                : "Папка Community для MSFS 2020 / Community folder for MSFS 2020",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        return dlg.ShowDialog(_form) == DialogResult.OK ? dlg.SelectedPath : null;
    });

    // Адрес уже проверен в BridgeWiring (только http и https)
    public void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { FileLog.Write("Не удалось открыть ссылку: " + e.Message); }
    }

    // Путь уже проверен в BridgeWiring.IsAppFolder (только Загрузки приложения и Community)
    public void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); }
        catch (Exception e) { FileLog.Write("Не удалось открыть папку: " + e.Message); }
    }

    public void WindowCommand(string command) => _ui.Post(() =>
    {
        switch (command)
        {
            case "minimize": _form.WindowState = FormWindowState.Minimized; break;
            case "maximizeToggle": _form.ToggleMaximize(); break;
            case "close": _form.Close(); break;
        }
    });
}
