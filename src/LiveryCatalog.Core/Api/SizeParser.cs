using System.Globalization;

namespace LiveryCatalog.Core.Api;

public static class SizeParser
{
    /// <summary>«844.46 MB», «1.70 GB», «7.38 KB» → байты. Единицы считаем по 1024, как на сайте. Непонятная строка → 0.</summary>
    public static long ToBytes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var s = text.Trim().Replace(',', '.');
        var i = 0;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
        if (i == 0 || !double.TryParse(s[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return 0;
        var unit = s[i..].Trim().ToUpperInvariant();
        var mul = unit switch
        {
            "" or "B" => 1L,
            "KB" or "KIB" or "K" => 1L << 10,
            "MB" or "MIB" or "M" => 1L << 20,
            "GB" or "GIB" or "G" => 1L << 30,
            "TB" or "TIB" or "T" => 1L << 40,
            _ => 0L,
        };
        return mul == 0 ? 0 : (long)Math.Round(n * mul);
    }
}
