// Распаковка RAR и 7z внешней программой, которая уже есть в системе: 7-Zip или tar.exe из Windows 10/11 (bsdtar, читает RAR и 7z).
// Свои распаковщики мы не пишем и в приложение ничего не вшиваем. Запуск — без оболочки, аргументы списком, ввод закрыт (пароль не спросить).
using System.Diagnostics;
using System.Text;

namespace LiveryCatalog.Core.Installer;

public interface IArchiveExtractor
{
    bool IsAvailable { get; }
    /// <summary>Чем распаковываем (для журнала и сообщений).</summary>
    string Name { get; }
    /// <summary>Распаковывает archive в пустую папку outDir. Ошибки — UserException.</summary>
    void Extract(string archive, string outDir, CancellationToken ct);
}

public enum ExtractorKind { SevenZip, Tar }

public sealed record ExtractorTool(ExtractorKind Kind, string Path);

public sealed class ExternalArchiveExtractor : IArchiveExtractor
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(20);

    private readonly IReadOnlyList<ExtractorTool> _tools;
    private readonly TimeSpan _timeout;

    public ExternalArchiveExtractor(IEnumerable<ExtractorTool> tools, TimeSpan? timeout = null)
    {
        _tools = tools.ToList();
        _timeout = timeout ?? DefaultTimeout;
    }

    public IReadOnlyList<ExtractorTool> Tools => _tools;
    public bool IsAvailable => _tools.Count > 0;
    public string Name => _tools.Count == 0 ? "" : System.IO.Path.GetFileNameWithoutExtension(_tools[0].Path);

    /// <summary>Что нашлось на этом компьютере: сначала 7-Zip (понимает любые RAR), затем tar.exe из Windows.</summary>
    public static ExternalArchiveExtractor Discover()
    {
        var found = new List<ExtractorTool>();
        void Add(ExtractorKind kind, string? path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && !found.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                found.Add(new ExtractorTool(kind, path));
        }

        foreach (var env in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432" })
            if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } pf) Add(ExtractorKind.SevenZip, System.IO.Path.Combine(pf, "7-Zip", "7z.exe"));
        foreach (var name in new[] { "7z.exe", "7z", "7zz" }) Add(ExtractorKind.SevenZip, OnPath(name));

        if (Environment.GetEnvironmentVariable("SystemRoot") is { Length: > 0 } sys) Add(ExtractorKind.Tar, System.IO.Path.Combine(sys, "System32", "tar.exe"));
        foreach (var name in new[] { "bsdtar" }) Add(ExtractorKind.Tar, OnPath(name));
        return new ExternalArchiveExtractor(found);
    }

    private static string? OnPath(string file)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = System.IO.Path.Combine(dir.Trim().Trim('"'), file); if (File.Exists(p)) return p; } catch { }
        }
        return null;
    }

    public void Extract(string archive, string outDir, CancellationToken ct)
    {
        if (_tools.Count == 0) throw new UserException("archive.noExtractor");
        Directory.CreateDirectory(outDir);
        UserException? last = null;
        foreach (var tool in _tools)
        {
            try { Run(tool, archive, outDir, ct); return; }
            catch (UserException e) when (e.Code == "archive.extractFailed")
            {
                last = e;
                // Первая программа не справилась (например, tar не знает этот вариант RAR) — пробуем следующую на чистой папке
                InstallerFiles.ClearDirectory(outDir);
            }
        }
        throw last ?? new UserException("archive.noExtractor");
    }

    private void Run(ExtractorTool tool, string archive, string outDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(tool.Path)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        if (tool.Kind == ExtractorKind.SevenZip)
        {
            // -y: на все вопросы «да»; -aoa: перезаписывать; -bd: без индикатора; -p-: пароль не спрашивать
            foreach (var a in new[] { "x", "-y", "-aoa", "-bd", "-p-", "-o" + outDir, "--", archive }) psi.ArgumentList.Add(a);
        }
        else
        {
            foreach (var a in new[] { "-xf", archive, "-C", outDir }) psi.ArgumentList.Add(a);
        }

        using var p = new Process { StartInfo = psi };
        var err = new StringBuilder();
        try
        {
            p.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            throw new UserException("archive.extractFailed", System.IO.Path.GetFileName(tool.Path), e.Message);
        }
        p.StandardInput.Close();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null && err.Length < 4000) err.AppendLine(e.Data); };
        p.OutputDataReceived += (_, e) => { if (e.Data != null && err.Length < 4000 && e.Data.Contains("ERROR", StringComparison.OrdinalIgnoreCase)) err.AppendLine(e.Data); };
        p.BeginErrorReadLine(); p.BeginOutputReadLine();

        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        if (!p.WaitForExit(_timeout))
        {
            try { p.Kill(true); } catch { }
            throw new UserException("archive.extractFailed", System.IO.Path.GetFileName(tool.Path), "время распаковки вышло");
        }
        p.WaitForExit(); // дочитать потоки
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0)
        {
            var text = err.ToString().Trim();
            throw new UserException("archive.extractFailed", System.IO.Path.GetFileName(tool.Path), text.Length == 0 ? "код " + p.ExitCode : Tail(text));
        }
    }

    private static string Tail(string s) => s.Length <= 300 ? s : "…" + s[^300..];
}

internal static class InstallerFiles
{
    /// <summary>Очищает папку, оставляя её саму.</summary>
    public static void ClearDirectory(string dir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFileSystemEntries(dir))
            {
                var a = File.GetAttributes(f);
                if (a.HasFlag(FileAttributes.Directory) && !a.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(f, true);
                else File.Delete(f);
            }
        }
        catch { /* следующая попытка всё равно упадёт с понятной ошибкой */ }
    }
}
