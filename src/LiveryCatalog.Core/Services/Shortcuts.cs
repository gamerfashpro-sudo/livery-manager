// Ярлыки приложения: на рабочем столе и в меню «Пуск». Само создание .lnk — в оболочке (COM Windows), здесь — интерфейс и мост.
namespace LiveryCatalog.Core.Services;

public enum ShortcutPlace { Desktop, StartMenu }

public interface IShortcutMaker
{
    bool Exists(ShortcutPlace place);
    /// <summary>Создаёт или заменяет ярлык и возвращает его путь. Ошибки — UserException.</summary>
    string Create(ShortcutPlace place);
}

public sealed record ShortcutStatus(bool Desktop, bool StartMenu);
