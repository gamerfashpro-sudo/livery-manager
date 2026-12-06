namespace LiveryCatalog.Core.Installer;

public sealed record PtpStatus(bool Installed, string? Version, string Source);

/// <summary>
/// Внешний компонент для чтения .ptp: сторонний экстрактор, который скачивается по желанию пользователя с GitHub автора.
/// В наши релизы он не входит (у него нет лицензии и есть закрытая DLL).
/// </summary>
public interface IPtpTool : IPtpExtractor
{
    PtpStatus Status();
    Task<PtpStatus> InstallAsync(CancellationToken ct);
    PtpStatus Remove();
}
