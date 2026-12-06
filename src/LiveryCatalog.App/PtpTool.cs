using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Installer;

namespace LiveryCatalog.App;

/// <summary>
/// Компонент для .ptp: сторонний PtpExtractor (github.com/StarNumber12046/PMDG-Livery-Extractor).
/// Скачивается из последнего релиза автора только по команде пользователя и запускается лишь для распаковки .ptp.
/// </summary>
public sealed class PtpTool : IPtpTool
{
    public const string Repo = "StarNumber12046/PMDG-Livery-Extractor";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    private readonly string _dir;
    private readonly object _gate = new();

    public PtpTool(string toolsRoot) { _dir = Path.Combine(toolsRoot, "ptp"); }

    private string Exe => Path.Combine(_dir, "PtpExtractor.exe");
    private string Dll => Path.Combine(_dir, "CabLib.dll");
    private string Meta => Path.Combine(_dir, "tool.json");

    public bool IsAvailable => File.Exists(Exe) && File.Exists(Dll);

    public PtpStatus Status() => new(IsAvailable, IsAvailable ? ReadVersion() : null, "github.com/" + Repo);

    private string? ReadVersion()
    {
        try { using var d = JsonDocument.Parse(File.ReadAllText(Meta)); return d.RootElement.GetProperty("tag").GetString(); }
        catch { return null; }
    }

    public async Task<PtpStatus> InstallAsync(CancellationToken ct)
    {
        var zip = Path.Combine(Path.GetTempPath(), "ptp-" + Guid.NewGuid().ToString("N") + ".zip");
        var staging = _dir + ".new";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            req.Headers.UserAgent.ParseAdd("LiveryCatalog");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) throw new UserException("ptp.download", $"HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "?";
            string? url = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { url = a.GetProperty("browser_download_url").GetString(); break; }
            }
            // Качаем только с github.com: адрес приходит из ответа сервера, ему не доверяем вслепую
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host != "github.com")
                throw new UserException("ptp.download", "в релизе нет zip-архива");

            FileLog.Write($"Компонент .ptp: скачиваем {tag} ({url})");
            using (var dl = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!dl.IsSuccessStatusCode) throw new UserException("ptp.download", $"HTTP {(int)dl.StatusCode}");
                await using var src = await dl.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(zip);
                await src.CopyToAsync(dst, ct);
            }

            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            System.IO.Compression.ZipFile.ExtractToDirectory(zip, staging); // .NET проверяет пути внутри архива
            var exe = Directory.GetFiles(staging, "PtpExtractor.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null || !File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "CabLib.dll"))) throw new UserException("ptp.badPackage");

            lock (_gate)
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
                Directory.CreateDirectory(Path.GetDirectoryName(_dir)!);
                Directory.Move(Path.GetDirectoryName(exe)!, _dir);
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Exe)));
                File.WriteAllText(Meta, JsonSerializer.Serialize(new { tag, sha256 = hash, source = url, installedAt = DateTime.UtcNow }));
            }
            FileLog.Write($"Компонент .ptp: установлен {tag}");
            return Status();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException or KeyNotFoundException or InvalidDataException)
        {
            if (e is TaskCanceledException && ct.IsCancellationRequested) throw;
            FileLog.Write("Компонент .ptp: " + e);
            throw new UserException("ptp.download", e.Message);
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
        }
    }

    public PtpStatus Remove()
    {
        lock (_gate)
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
            catch (Exception e) { FileLog.Write("Компонент .ptp: не удалось удалить: " + e.Message); }
        }
        return Status();
    }

    public void Extract(string ptpPath, string outDir, CancellationToken ct)
    {
        if (!IsAvailable) throw new UserException("ptp.notInstalled");
        Directory.CreateDirectory(outDir);

        var psi = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _dir,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        psi.ArgumentList.Add(ptpPath);
        psi.ArgumentList.Add(outDir);

        using var p = Process.Start(psi) ?? throw new UserException("ptp.failed", "процесс не запустился");
        var output = new StringBuilder();
        DataReceivedEventHandler collect = (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        p.OutputDataReceived += collect; p.ErrorDataReceived += collect;
        p.BeginOutputReadLine(); p.BeginErrorReadLine();

        using var reg = ct.Register(() => Kill(p));
        if (!p.WaitForExit(5 * 60_000)) { Kill(p); throw new UserException("ptp.timeout"); }
        p.WaitForExit(); // дочитать вывод
        ct.ThrowIfCancellationRequested();

        string text; lock (output) text = output.ToString();
        FileLog.Write($"Компонент .ptp: {Path.GetFileName(ptpPath)} → код {p.ExitCode}");
        if (p.ExitCode != 0) throw new UserException("ptp.failed", LastLine(text));
        if (!Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories).Any()) throw new UserException("ptp.empty");
    }

    private static string LastLine(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return string.IsNullOrEmpty(line) ? "без пояснения" : (line.Length > 300 ? line[..300] : line);
    }

    private static void Kill(Process p) { try { if (!p.HasExited) p.Kill(true); } catch { } }
}
