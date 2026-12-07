// Что установлено через приложение: какой аддон сайта лежит в какой папке и какой версии.
// Хранится отдельным файлом приложения, а не внутри пакетов, чтобы не добавлять в Community посторонние файлы.
using System.Text.Json;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Installer;

public sealed record RegistryEntry(string Folder, Sim Sim, string AddonId, string Title, string Version, string InstalledAt, int[] FileIds, string Slug = "");

/// <summary>Ливрея PMDG, добавленная в пакеты-компаньоны: общий пакет не удалить целиком, поэтому помним её файлы.</summary>
public sealed record PmdgEntry(string AddonId, Sim Sim, string Title, string Version, string InstalledAt, int[] FileIds, PmdgFile[] Files, string Slug = "");

/// <summary>Папка (или файл) в Загрузках приложения: установщики, программы и всё, что не ставится в Community.</summary>
public sealed record SavedEntry(string AddonId, Sim Sim, string Title, string Version, string InstalledAt, int[] FileIds, string Path, string Slug = "");

public sealed class InstallRegistry
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<RegistryEntry> _entries = new();
    private List<PmdgEntry> _pmdg = new();
    private string PmdgPath => _path + ".pmdg.json";
    private List<SavedEntry> _saved = new();
    private string SavedPath => _path + ".saved.json";

    public InstallRegistry(string path)
    {
        _path = path;
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(SavedPath)) _saved = JsonSerializer.Deserialize<List<SavedEntry>>(File.ReadAllText(SavedPath), Json.Options) ?? new();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            try { File.Move(SavedPath, SavedPath + ".broken", true); } catch { }
            _saved = new();
        }
        try
        {
            if (File.Exists(PmdgPath)) _pmdg = JsonSerializer.Deserialize<List<PmdgEntry>>(File.ReadAllText(PmdgPath), Json.Options) ?? new();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            try { File.Move(PmdgPath, PmdgPath + ".broken", true); } catch { }
            _pmdg = new();
        }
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

    public IReadOnlyList<SavedEntry> AllSaved() { lock (_gate) return _saved.ToList(); }

    public SavedEntry? FindSaved(Sim sim, string path)
    {
        lock (_gate) return _saved.FirstOrDefault(e => e.Sim == sim && SamePath(e.Path, path));
    }

    /// <summary>Тот же путь — та же запись: повторная установка не плодит дубликаты.</summary>
    public void UpsertSaved(SavedEntry entry)
    {
        lock (_gate)
        {
            _saved.RemoveAll(e => e.Sim == entry.Sim && SamePath(e.Path, entry.Path));
            _saved.Add(entry);
            SaveSaved();
        }
    }

    public void RemoveSaved(Sim sim, string path)
    {
        lock (_gate) { if (_saved.RemoveAll(e => e.Sim == sim && SamePath(e.Path, path)) > 0) SaveSaved(); }
    }

    private static bool SamePath(string a, string b)
    {
        static string N(string p) { try { return System.IO.Path.GetFullPath(p).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar); } catch { return p; } }
        return string.Equals(N(a), N(b), StringComparison.OrdinalIgnoreCase);
    }

    private void SaveSaved()
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(SavedPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = SavedPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_saved, Json.Options));
        File.Move(tmp, SavedPath, true);
    }

    public IReadOnlyList<PmdgEntry> AllPmdg() { lock (_gate) return _pmdg.ToList(); }

    public PmdgEntry? FindPmdg(Sim sim, string addonId)
    {
        lock (_gate) return _pmdg.FirstOrDefault(e => e.Sim == sim && e.AddonId == addonId);
    }

    /// <summary>Повторная установка того же аддона заменяет запись целиком: файлы объединяются, чтобы ничего не осталось неучтённым.</summary>
    public void UpsertPmdg(PmdgEntry entry)
    {
        lock (_gate)
        {
            var old = _pmdg.FirstOrDefault(e => e.Sim == entry.Sim && e.AddonId == entry.AddonId);
            var files = (old?.Files ?? Array.Empty<PmdgFile>()).Concat(entry.Files).DistinctBy(f => (f.Package.ToLowerInvariant(), f.Rel.ToLowerInvariant())).ToArray();
            _pmdg.RemoveAll(e => e.Sim == entry.Sim && e.AddonId == entry.AddonId);
            _pmdg.Add(entry with { Files = files });
            SavePmdg();
        }
    }

    public void RemovePmdg(Sim sim, string addonId)
    {
        lock (_gate) { if (_pmdg.RemoveAll(e => e.Sim == sim && e.AddonId == addonId) > 0) SavePmdg(); }
    }

    private void SavePmdg()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(PmdgPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = PmdgPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_pmdg, Json.Options));
        File.Move(tmp, PmdgPath, true);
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
