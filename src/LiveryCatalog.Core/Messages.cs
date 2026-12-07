// Тексты ошибок, которые C# показывает пользователю. Язык переключается вместе с интерфейсом.
namespace LiveryCatalog.Core;

public static class Messages
{
    public static string Lang { get; set; } = "ru";

    private static readonly Dictionary<string, (string ru, string en)> Table = new()
    {
        ["archive.noExtractor"] = ("Для RAR и 7z нужна программа 7-Zip или tar.exe из Windows 10/11: ни одной не нашли.", "RAR and 7z need 7-Zip or the tar.exe that ships with Windows 10/11; neither was found."),
        ["archive.extractFailed"] = ("Не удалось распаковать архив программой {0}: {1}", "Could not unpack the archive with {0}: {1}"),
        ["archive.noSpace"] = ("Мало места на диске, чтобы распаковать архив.", "Not enough disk space to unpack the archive."),
        ["archive.rar"] = ("Архив в формате RAR. Такие архивы пока не поддерживаются, распакуйте его вручную в папку Community.",
                           "The archive is RAR. This format isn't supported yet; extract it into the Community folder manually."),
        ["archive.7z"] = ("Архив в формате 7z. Такие архивы пока не поддерживаются, распакуйте его вручную в папку Community.",
                          "The archive is 7z. This format isn't supported yet; extract it into the Community folder manually."),
        ["archive.unknown"] = ("Скачанный файл не похож на ZIP-архив.", "The downloaded file doesn't look like a ZIP archive."),
        ["archive.corrupt"] = ("Архив повреждён или скачан не полностью: {0}", "The archive is damaged or incomplete: {0}"),
        ["archive.unsafe"] = ("В архиве есть путь, который выходит за пределы папки установки: «{0}». Установка остановлена.",
                              "The archive contains a path that escapes the install folder: “{0}”. Installation stopped."),
        ["archive.tooBig"] = ("Распакованный размер архива ({0}) выглядит ненормально большим. Установка остановлена.",
                              "The extracted size of the archive ({0}) looks abnormally large. Installation stopped."),
        ["archive.tooMany"] = ("В архиве слишком много файлов ({0}). Установка остановлена.", "The archive has too many files ({0}). Installation stopped."),
        ["disk.noSpace"] = ("Не хватает места на диске: нужно {0}, свободно {1}.", "Not enough disk space: need {0}, {1} free."),
        ["pkg.none"] = ("В архиве нет пакета для MSFS (нет файла manifest.json), поэтому в Community он не ставится.",
                        "The archive has no MSFS package (no manifest.json), so it isn't installed into Community."),
        ["pkg.ptp"] = ("Этот аддон ставится не копированием в Community, а импортом файла .ptp через OC3. Откройте архив и следуйте инструкции автора.",
                       "This add-on isn't installed by copying into Community; its .ptp file is imported with OC3. Open the archive and follow the author's instructions."),
        ["pkg.layoutMissing"] = ("В пакете «{0}» нет layout.json, симулятор может его не увидеть.", "Package “{0}” has no layout.json; the simulator may not see it."),
        ["install.busy"] = ("Не удалось заменить папку «{0}»: она занята другой программой. Закройте симулятор и повторите.",
                            "Couldn't replace the folder “{0}”: it is in use. Close the simulator and try again."),
        ["install.io"] = ("Не удалось записать файлы в Community: {0}", "Couldn't write files into Community: {0}"),
        ["path.missing"] = ("Папка не найдена: {0}", "Folder not found: {0}"),
        ["path.notCommunity"] = ("Нужна папка с названием Community.", "The folder must be named Community."),
        ["path.notWritable"] = ("В эту папку нельзя записывать: {0}", "This folder isn't writable: {0}"),
        ["path.empty"] = ("Укажите путь к папке Community.", "Enter the path to the Community folder."),
        ["path.notSet"] = ("Папка Community для этого симулятора не задана в настройках.", "The Community folder for this simulator isn't set in Settings."),
        ["op.cancelled"] = ("Отменено.", "Cancelled."),
        ["net.http"] = ("flightsim.to ответил ошибкой (HTTP {0}).", "flightsim.to returned an error (HTTP {0})."),
        ["net.fail"] = ("Нет связи с flightsim.to: {0}", "Couldn't reach flightsim.to: {0}"),
        ["err.internal"] = ("Внутренняя ошибка ({0}). Подробности записаны в журнал.", "Internal error ({0}). Details were written to the log."),
        ["net.httpMsg"] = ("flightsim.to ответил ошибкой (HTTP {0}): {1}", "flightsim.to returned an error (HTTP {0}): {1}"),
        ["dl.noUrl"] = ("flightsim.to не вернул ссылку на файл.", "flightsim.to didn't return a download link."),
        ["dl.premium"] = ("Этот файл доступен только по подписке или лимит скачиваний исчерпан. Откройте страницу аддона на сайте.",
                          "This file requires a subscription or your download limit is reached. Open the add-on page on the site."),
        ["dl.captcha"] = ("Сайт просит пройти проверку. Откройте страницу аддона и нажмите Download там.",
                          "The site asks for a verification. Open the add-on page and press Download there."),
        ["dl.refused"] = ("flightsim.to отказал в скачивании: {0}", "flightsim.to refused the download: {0}"),
        ["dl.login"] = ("Для скачивания нужно войти на flightsim.to: Настройки → Аккаунт → Войти.",
                        "You need to sign in to flightsim.to to download: Settings → Account → Sign in."),
        ["dl.badFile"] = ("Не выбран ни один файл для скачивания.", "No file selected for download."),
        ["dl.htmlInstead"] = ("Вместо файла пришла веб-страница. Возможно, нужно войти на flightsim.to.", "A web page came back instead of a file. You may need to sign in to flightsim.to."),
        ["save.io"] = ("Не удалось сохранить файлы в Загрузки: {0}", "Couldn't save the files to Downloads: {0}"),
        ["route.program"] = ("В архиве программа или установщик (.exe, .msi), а не пакет для Community. Сохранено в Загрузки: запустите установщик сами.",
                             "The download is a program or installer (.exe, .msi), not a Community package. Saved to Downloads: run the installer yourself."),
        ["route.installer"] = ("В аддоне есть установщик (.bat или .exe), поэтому он оставлен целиком в Загрузках, в Community ничего не раскладывалось. Запустите установщик по инструкции автора.",
                               "This add-on includes an installer (.bat or .exe), so it was kept whole in Downloads and nothing was placed in Community. Run the installer following the author's instructions."),
        ["route.ptp"] = ("Это ливрея для OC3 (файлы .ptp), в Community она не ставится. Сохранено в Загрузки: импортируйте файл через OC3 или включите в Настройках компонент для .ptp, и такие ливреи будут ставиться сами.",
                         "This is an OC3 livery (.ptp files); it isn't installed into Community. Saved to Downloads: import it with OC3 or turn on the .ptp component in Settings so such liveries install themselves."),
        ["route.looseSim"] = ("В архиве файлы для симулятора без manifest.json (SimObjects, текстуры и т.п.), автоматически класть их некуда. Сохранено в Загрузки: разместите по инструкции автора.",
                              "The archive has simulator files without a manifest.json (SimObjects, textures…), so there is no automatic place for them. Saved to Downloads: place them following the author's instructions."),
        ["route.notMsfs"] = ("manifest.json в архиве не от пакета MSFS, поэтому в Community он не ставится. Сохранено в Загрузки.",
                             "The manifest.json in the archive isn't from an MSFS package, so it isn't installed into Community. Saved to Downloads."),
        ["route.utility"] = ("Это утилита, а не пакет для Community. Сохранено в Загрузки.", "This is a utility, not a Community package. Saved to Downloads."),
        ["route.docs"] = ("В архиве только документы или изображения, пакета для Community нет. Сохранено в Загрузки.",
                          "The archive holds only documents or images; there is no Community package. Saved to Downloads."),
        ["route.unknown"] = ("В архиве нет пакета MSFS (manifest.json), поэтому в Community он не ставится. Сохранено в Загрузки.",
                             "The archive has no MSFS package (manifest.json), so it isn't installed into Community. Saved to Downloads."),
        ["route.rar"] = ("Архив RAR: не нашлось 7-Zip или tar.exe, чтобы заглянуть внутрь, поэтому сами не ставим. Сохранён в Загрузки: установите 7-Zip (бесплатно) и скачайте снова, либо распакуйте вручную.",
                         "RAR archive: neither 7-Zip nor tar.exe was found to look inside, so it isn't installed automatically. Saved to Downloads: install 7-Zip (free) and download again, or extract it manually."),
        ["route.7z"] = ("Архив 7z: не нашлось 7-Zip или tar.exe, чтобы заглянуть внутрь, поэтому сами не ставим. Сохранён в Загрузки: установите 7-Zip (бесплатно) и скачайте снова, либо распакуйте вручную.",
                        "7z archive: neither 7-Zip nor tar.exe was found to look inside, so it isn't installed automatically. Saved to Downloads: install 7-Zip (free) and download again, or extract it manually."),
        ["route.rarFailed"] = ("Архив RAR не удалось распаковать автоматически. {0} Сохранён в Загрузки: распакуйте вручную.",
                               "The RAR archive could not be unpacked automatically. {0} Saved to Downloads: extract it manually."),
        ["route.7zFailed"] = ("Архив 7z не удалось распаковать автоматически. {0} Сохранён в Загрузки: распакуйте вручную.",
                              "The 7z archive could not be unpacked automatically. {0} Saved to Downloads: extract it manually."),
        ["route.file"] = ("Скачан не архив, а отдельный файл. Сохранён в Загрузки.", "The download is a single file, not an archive. Saved to Downloads."),
        ["route.extras"] = ("Пакет установлен в Community. Остальное из архива (программа или файлы для OC3) сохранено в Загрузки.",
                            "The package is installed into Community. The rest of the archive (a program or OC3 files) is saved to Downloads."),
        ["dl.waitSite"] = ("Сайт просит проверку: откроется окно flightsim.to. Пройдите проверку и нажмите Download, остальное приложение сделает само.",
                           "The site asks for a verification: a flightsim.to window will open. Pass the check and press Download; the app does the rest."),
        ["dl.browserClosed"] = ("Окно сайта закрыто, файл не получен.", "The site window was closed; no file was received."),
        ["dl.browserFailed"] = ("Скачивание через окно сайта оборвалось: {0}", "The download in the site window was interrupted: {0}"),
        ["pmdg.merged"] = ("Ливрея PMDG добавлена в пакет {0} (файлов: {1}).", "PMDG livery added to the {0} package ({1} files)."),
        ["pmdg.noTarget"] = ("Не нашли в Community пакет pmdg-aircraft-…-liveries для самолёта «{0}»: самолёт не установлен или у него другое имя. Сохранено в Загрузки: добавьте ливрею вручную.",
                             "No pmdg-aircraft-…-liveries package for «{0}» was found in Community: the aircraft isn't installed or is named differently. Saved to Downloads: add the livery manually."),
        ["pmdg.ambiguous"] = ("Для самолёта «{0}» нашлось несколько пакетов-компаньонов, не знаем, в какой класть. Сохранено в Загрузки.",
                              "Several companion packages matched «{0}», so we don't know which one to use. Saved to Downloads."),
        ["pmdg.layoutBroken"] = ("layout.json в пакете {0} не читается, поэтому мы его не трогаем. Сохранено в Загрузки.",
                                 "The layout.json in {0} can't be read, so we leave it alone. Saved to Downloads."),
        ["pmdg.p3d"] = ("Это ливрея для P3D/FSX (папки Texture.*), в MSFS она не работает. Сохранено в Загрузки.",
                        "This is a P3D/FSX livery (Texture.* folders) and doesn't work in MSFS. Saved to Downloads."),
        ["route.ptpFailed"] = ("Не удалось распаковать .ptp: {0} Файлы сохранены в Загрузки.", "Couldn't unpack the .ptp: {0} The files are saved to Downloads."),
        ["ptp.empty"] = ("В файле .ptp нет ливрей.", "The .ptp contains no liveries."),
        ["ptp.notInstalled"] = ("Компонент для .ptp не установлен. Включите его в Настройках.", "The .ptp component isn't installed. Turn it on in Settings."),
        ["ptp.download"] = ("Не удалось скачать компонент для .ptp: {0}", "Couldn't download the .ptp component: {0}"),
        ["ptp.badPackage"] = ("В скачанном архиве нет PtpExtractor.exe или CabLib.dll, компонент не установлен.", "The downloaded archive has no PtpExtractor.exe or CabLib.dll; the component wasn't installed."),
        ["ptp.failed"] = ("Распаковщик .ptp завершился с ошибкой: {0}", "The .ptp extractor failed: {0}"),
        ["ptp.timeout"] = ("Распаковщик .ptp не ответил за 5 минут.", "The .ptp extractor didn't finish in 5 minutes."),
        ["shortcut.badPlace"] = ("Неизвестное место для ярлыка: «{0}».", "Unknown shortcut location: “{0}”."),
        ["shortcut.failed"] = ("Не удалось создать ярлык: {0}", "Couldn't create the shortcut: {0}"),
        ["remove.badName"] = ("Недопустимое имя папки: «{0}».", "Invalid folder name: “{0}”."),
        ["remove.missing"] = ("«{0}» уже нет на диске.", "“{0}” is already gone from disk."),
        ["remove.busy"] = ("Не удалось удалить «{0}»: {1}", "Couldn't remove “{0}”: {1}"),
    };

    public static string Get(string key, params object[] args)
    {
        var s = Table.TryGetValue(key, out var t) ? (Lang == "en" ? t.en : t.ru) : key;
        return args.Length == 0 ? s : string.Format(s, args);
    }
}

/// <summary>Ошибка с понятным пользователю текстом. Code нужен тестам и журналу.</summary>
public sealed class UserException : Exception
{
    public string Code { get; }
    public object[] Args { get; }
    public UserException(string code, params object[] args) : base(Messages.Get(code, args)) { Code = code; Args = args; }
}
