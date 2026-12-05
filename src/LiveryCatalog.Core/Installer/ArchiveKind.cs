namespace LiveryCatalog.Core.Installer;

public enum ArchiveKind { Zip, Rar, SevenZip, Unknown }

public static class ArchiveSniffer
{
    /// <summary>Формат определяем по первым байтам, а не по расширению: сайт может отдать «.zip» с другим содержимым.</summary>
    public static ArchiveKind Detect(string path)
    {
        Span<byte> b = stackalloc byte[8];
        using var f = File.OpenRead(path);
        var n = f.Read(b);
        if (n >= 4 && b[0] == 'P' && b[1] == 'K' && (b[2] == 3 || b[2] == 5 || b[2] == 7)) return ArchiveKind.Zip; // обычный, пустой, разбитый
        if (n >= 6 && b[0] == 'R' && b[1] == 'a' && b[2] == 'r' && b[3] == '!') return ArchiveKind.Rar;
        if (n >= 6 && b[0] == '7' && b[1] == 'z' && b[2] == 0xBC && b[3] == 0xAF) return ArchiveKind.SevenZip;
        return ArchiveKind.Unknown;
    }
}
