using LiveryCatalog.Core;
using LiveryCatalog.Core.Bridge;
using LiveryCatalog.Core.Services;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

// Положение окна и ярлыки
public static class SystemTests
{
    private static readonly Rect Main = new(0, 0, 1920, 1040);
    private static readonly Rect Second = new(1920, 0, 1280, 984);

    private static WindowPlacement P(int x, int y, int w, int h, bool max = false) => new() { X = x, Y = y, Width = w, Height = h, Maximized = max, Valid = true };

    internal sealed class FakeShortcuts : IShortcutMaker
    {
        public HashSet<ShortcutPlace> Made = new();
        public bool Fail;
        public bool Exists(ShortcutPlace p) => Made.Contains(p);
        public string Create(ShortcutPlace p) { if (Fail) throw new UserException("shortcut.failed", "доступ запрещён"); Made.Add(p); return "x.lnk"; }
    }

    public static void Register()
    {
        Test("Окно: сохранённое положение внутри экрана возвращается как есть", () =>
        {
            Eq(new Rect(100, 80, 1360, 860), WindowPlacementRules.Resolve(P(100, 80, 1360, 860), new[] { Main }, 1000, 640));
        });

        Test("Окно: нет сохранённого положения или мусор — null (окно по центру)", () =>
        {
            True(WindowPlacementRules.Resolve(new WindowPlacement(), new[] { Main }, 1000, 640) == null, "первый запуск");
            True(WindowPlacementRules.Resolve(P(0, 0, 0, 0), new[] { Main }, 1000, 640) == null, "нулевой размер");
            True(WindowPlacementRules.Resolve(P(0, 0, 99999, 800), new[] { Main }, 1000, 640) == null, "нелепая ширина");
            True(WindowPlacementRules.Resolve(P(10, 10, 1360, 860), Array.Empty<Rect>(), 1000, 640) == null, "нет экранов");
        });

        Test("Окно: монитор отключили и окно осталось за краем — null; видно больше 40% — оставляем", () =>
        {
            True(WindowPlacementRules.Resolve(P(2100, 100, 1360, 860), new[] { Main }, 1000, 640) == null, "окно целиком на пропавшем втором мониторе");
            True(WindowPlacementRules.Resolve(P(1700, 100, 1360, 860), new[] { Main }, 1000, 640) == null, "виден 220 из 1360 пикселей (16%)");
            True(WindowPlacementRules.Resolve(P(1000, 100, 1360, 860), new[] { Main }, 1000, 640) is not null, "виден 920 из 1360 (68%)");
        });

        Test("Окно: на втором мониторе, пока он подключён, положение сохраняется; на границе двух мониторов считается сумма", () =>
        {
            Eq(new Rect(2000, 50, 1100, 700), WindowPlacementRules.Resolve(P(2000, 50, 1100, 700), new[] { Main, Second }, 1000, 640));
            True(WindowPlacementRules.Resolve(P(1400, 100, 1000, 700), new[] { Main, Second }, 1000, 640) is not null, "окно через границу");
        });

        Test("Окно: больше экрана — уменьшаем до экрана, но не меньше минимума; слишком малое — увеличиваем до минимума", () =>
        {
            var r = WindowPlacementRules.Resolve(P(0, 0, 2500, 1500), new[] { Main }, 1000, 640)!.Value;
            Eq(1920, r.Width); Eq(1040, r.Height);
            var small = WindowPlacementRules.Resolve(P(50, 50, 300, 200), new[] { Main }, 1000, 640)!.Value;
            Eq(1000, small.Width); Eq(640, small.Height);
            var tiny = WindowPlacementRules.Resolve(P(0, 0, 1000, 640), new[] { new Rect(0, 0, 800, 500) }, 1000, 640)!.Value;
            Eq(1000, tiny.Width); Eq(640, tiny.Height); // экран меньше минимума: минимум важнее
        });

        Test("Окно: положение переживает запись и чтение файла, битый файл не мешает запуску", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "lc-win-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "window.json");
                var store = new JsonStore<WindowPlacement>(path);
                Eq(false, store.Load().Valid);
                store.Save(P(12, 34, 1200, 800, max: true));
                var back = new JsonStore<WindowPlacement>(path).Load();
                Eq(12, back.X); Eq(34, back.Y); Eq(1200, back.Width); Eq(800, back.Height); Eq(true, back.Maximized); Eq(true, back.Valid);
                File.WriteAllText(path, "{ не json");
                Eq(false, new JsonStore<WindowPlacement>(path).Load().Valid);
            }
            finally { Directory.Delete(dir, true); }
        });
    }
}
