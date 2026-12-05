// Что установлено через приложение: какой аддон сайта лежит в какой папке и какой версии.
// Хранится отдельным файлом приложения, а не внутри пакетов, чтобы не добавлять в Community посторонние файлы.
using System.Text.Json;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public sealed record RegistryEntry(string Folder, Sim Sim, string AddonId, string Title, string Version, string InstalledAt, int[] FileIds);

public sealed class InstallRegistry
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<RegistryEntry> _entries = new();

    public InstallRegistry(string path)
    {
        _path = path;
        Load();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            _entries = JsonSerializer.Deserialize<List<RegistryEntry>>(File.ReadAllText(_path), Json.Options) ?? new();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // Повреждённый файл не должен ломать запуск: сохраняем копию и начинаем с пустого списка
            try { File.Move(_path, _path + ".broken", true); } catch { }
            _entries = new();
        }
    }

    public IReadOnlyList<RegistryEntry> All() { lock (_gate) return _entries.ToList(); }

    public RegistryEntry? Find(Sim sim, string folder)
    {
        lock (_gate) return _entries.FirstOrDefault(e => e.Sim == sim && e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
    }

    public RegistryEntry? FindByAddon(Sim sim, string addonId)
    {
        lock (_gate) return _entries.FirstOrDefault(e => e.Sim == sim && e.AddonId == addonId);
    }

    public void Upsert(RegistryEntry entry)
    {
        lock (_gate)
        {
            _entries.RemoveAll(e => e.Sim == entry.Sim && e.Folder.Equals(entry.Folder, StringComparison.OrdinalIgnoreCase));
            _entries.Add(entry);
            Save();
        }
    }

    public void Remove(Sim sim, string folder)
    {
        lock (_gate)
        {
            if (_entries.RemoveAll(e => e.Sim == sim && e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)) > 0) Save();
        }
    }

    // Запись через временный файл: при сбое питания остаётся целый старый файл, а не обрезанный новый
    private void Save()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, Json.Options));
        File.Move(tmp, _path, true);
    }
}
