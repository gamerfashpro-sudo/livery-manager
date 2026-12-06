// Инструкция автора на странице аддона: что делать с архивом. Читается из описания, решение принимается осторожно.
using System.Net;
using System.Text.RegularExpressions;

namespace LiveryCatalog.Core.Installer;

public enum SiteAdvice
{
    /// <summary>В описании ничего определённого.</summary>
    None,
    /// <summary>Автор пишет, что содержимое надо просто положить в Community.</summary>
    CopyToCommunity,
    /// <summary>Автор пишет, что нужно запустить установщик (.bat, .exe).</summary>
    RunInstaller,
}

public static class InstallHints
{
    private static readonly Regex Tags = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex BeforePunct = new(@"\s+([.,;:!?])", RegexOptions.Compiled);

    // Фразы «запустите установщик»
    private static readonly Regex Installer = new(
        @"(run|launch|execute|use|double[\s-]?click|open)\W+(the\s+|our\s+|this\s+|included\s+)?(\w+\W+){0,3}?(installer|install\.bat|setup\.exe|\.bat\b|\.exe\b|batch file|setup file)" +
        @"|(installer|install\.bat|setup\.exe|batch file)\W+(is\s+)?(included|inside|provided|required|needed|will\s+install)" +
        @"|run\s+as\s+admin" +
        @"|запуст\w+\W+(\w+\W+){0,3}?(установщик|инсталлятор|install|setup|\.bat|\.exe|bat-?файл)" +
        @"|(установщик|инсталлятор|bat-?файл)\W+(в\s+архиве|внутри|прилагается|нужен|необходим)" +
        @"|от\s+имени\s+администратора",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Фразы «положите в Community»
    private static readonly Regex Copy = new(
        @"(copy|extract|unzip|unpack|drag|drop|move|place|put|install)\W+(\w+\W+){0,8}?(in|into|to|inside)\W+(\w+\W+){0,4}?community" +
        @"|(скопируйте|распакуйте|перенесите|положите|поместите|переместите|установите)\W+(\w+\W+){0,8}?(в|во|на)\W+(\w+\W+){0,4}?community",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string ToPlainText(string? html)
    {
        var t = (html ?? "").Replace("<br", " <br").Replace("</p>", " </p>").Replace("</li>", ". </li>");
        t = WebUtility.HtmlDecode(Tags.Replace(t, " "));
        return BeforePunct.Replace(Spaces.Replace(t, " "), "$1").Trim();
    }

    /// <summary>
    /// Если автор упоминает и установщик, и Community, верим установщику: он мог делать что-то ещё, поэтому ничего не раскладываем сами.
    /// «Положить в Community» засчитывается, только когда про установщик нет ни слова.
    /// </summary>
    public static SiteAdvice Analyze(string? descriptionHtml)
    {
        if (string.IsNullOrWhiteSpace(descriptionHtml)) return SiteAdvice.None;
        var text = ToPlainText(descriptionHtml);
        if (Installer.IsMatch(text)) return SiteAdvice.RunInstaller;
        if (Copy.IsMatch(text)) return SiteAdvice.CopyToCommunity;
        return SiteAdvice.None;
    }
}
