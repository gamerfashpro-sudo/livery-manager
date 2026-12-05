using System.Text.Json;
using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Services;

/// <summary>Небольшой JSON-файл с настройками или списком. Запись через временный файл; повреждённый файл откладывается в «.broken».</summary>
public sealed class JsonStore<T> where T : class, new()
{
    private readonly string _path;
    private readonly object _gate = new();
    public JsonStore(string path) => _path = path;

    public T Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return new T();
                return JsonSerializer.Deserialize<T>(File.ReadAllText(_path), Json.Options) ?? new T();
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                try { File.Move(_path, _path + ".broken", true); } catch { }
                return new T();
            }
        }
    }

    public void Save(T value)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json.Options));
            File.Move(tmp, _path, true);
        }
    }
}
