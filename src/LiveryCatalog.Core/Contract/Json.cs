using System.Text.Json;

namespace LiveryCatalog.Core.Contract;

public static class Json
{
    // Web = camelCase, без учёта регистра при чтении. null пишем явно: в контракте есть поля вида `string | null`.
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
