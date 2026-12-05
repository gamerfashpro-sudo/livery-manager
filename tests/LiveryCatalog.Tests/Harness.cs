// Мини-фреймворк без внешних пакетов: NuGet в песочнице недоступен. Код возврата ≠ 0, если что-то упало.
using System.Diagnostics;
using System.Text.Json;

namespace LiveryCatalog.Tests;

public static class T
{
    private static readonly List<(string name, Action run)> All = new();
    public static void Test(string name, Action run) => All.Add((name, run));

    public static void True(bool cond, string what = "") { if (!cond) throw new Exception("ожидалось true. " + what); }
    public static void Eq<A>(A expected, A actual, string what = "")
    {
        if (!EqualityComparer<A>.Default.Equals(expected, actual))
            throw new Exception($"{what} ожидалось «{expected}», получено «{actual}»");
    }
    public static void Seq<A>(IEnumerable<A> expected, IEnumerable<A> actual, string what = "")
    {
        var e = expected.ToArray(); var a = actual.ToArray();
        if (!e.SequenceEqual(a)) throw new Exception($"{what} ожидалось [{string.Join(", ", e)}], получено [{string.Join(", ", a)}]");
    }
    public static void Throws<TEx>(Action act, string? contains = null) where TEx : Exception
    {
        try { act(); }
        catch (TEx ex) { if (contains != null && !ex.Message.Contains(contains)) throw new Exception($"текст ошибки «{ex.Message}» не содержит «{contains}»"); return; }
        throw new Exception($"ожидалось исключение {typeof(TEx).Name}");
    }

    public static JsonElement Fixture(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", file);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    public static int Run(string[] args)
    {
        var filter = args.FirstOrDefault();
        int pass = 0, fail = 0;
        foreach (var (name, run) in All)
        {
            if (filter != null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            var sw = Stopwatch.StartNew();
            try { run(); pass++; Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { fail++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }
        Console.WriteLine($"\n{pass}/{pass + fail} {(fail == 0 ? "ALL PASS" : "FAILED")}");
        return fail == 0 ? 0 : 1;
    }
}
