// Терпимое чтение JSON сайта: нет поля или другой тип — берём значение по умолчанию, а не падаем.
using System.Globalization;
using System.Text.Json;

namespace LiveryCatalog.Core.Api;

internal static class JsonRead
{
    public static JsonElement? Get(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null && v.ValueKind != JsonValueKind.Undefined
            ? v : null;

    public static string Str(this JsonElement e, string name, string fallback = "")
    {
        var v = e.Get(name);
        return v is null ? fallback : v.Value.ValueKind switch
        {
            JsonValueKind.String => v.Value.GetString() ?? fallback,
            JsonValueKind.Number => v.Value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback,
        };
    }

    public static string? StrOrNull(this JsonElement e, string name)
    {
        var s = e.Str(name);
        return s.Length == 0 ? null : s;
    }

    public static long Long(this JsonElement e, string name, long fallback = 0)
    {
        var v = e.Get(name);
        if (v is null) return fallback;
        if (v.Value.ValueKind == JsonValueKind.Number)
            return v.Value.TryGetInt64(out var l) ? l : (long)Math.Round(v.Value.GetDouble());
        if (v.Value.ValueKind == JsonValueKind.String && long.TryParse(v.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
        return fallback;
    }

    public static int Int(this JsonElement e, string name, int fallback = 0) => (int)Math.Clamp(e.Long(name, fallback), int.MinValue, int.MaxValue);

    public static int? IntOrNull(this JsonElement e, string name) => e.Get(name) is null ? null : e.Int(name);

    public static double Dbl(this JsonElement e, string name, double fallback = 0)
    {
        var v = e.Get(name);
        if (v is null) return fallback;
        if (v.Value.ValueKind == JsonValueKind.Number) return v.Value.GetDouble();
        if (v.Value.ValueKind == JsonValueKind.String && double.TryParse(v.Value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
        return fallback;
    }

    public static bool Bool(this JsonElement e, string name, bool fallback = false)
    {
        var v = e.Get(name);
        if (v is null) return fallback;
        return v.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.Value.GetDouble() != 0,
            JsonValueKind.String => v.Value.GetString() is "1" or "true" or "True",
            _ => fallback,
        };
    }

    public static IEnumerable<JsonElement> Items(this JsonElement e, string name)
    {
        var v = e.Get(name);
        return v is { ValueKind: JsonValueKind.Array } ? v.Value.EnumerateArray() : Enumerable.Empty<JsonElement>();
    }
}
