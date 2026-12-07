// Положение окна между запусками. Чистая логика без WinForms: что сохранять и как вернуть окно, если монитор исчез.
namespace LiveryCatalog.Core.Services;

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
    /// <summary>Есть ли сохранённое положение (пустой файл — первый запуск).</summary>
    public bool Valid { get; set; }
}

public readonly record struct Rect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public long IntersectionArea(Rect o)
    {
        var w = Math.Min(Right, o.Right) - Math.Max(X, o.X);
        var h = Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y);
        return w > 0 && h > 0 ? (long)w * h : 0;
    }
}

public static class WindowPlacementRules
{
    /// <summary>Минимум видимой площади окна на экранах: иначе окно «уехало» за край (отключили монитор) и его не достать.</summary>
    public const double MinVisible = 0.4;

    /// <summary>
    /// Куда поставить окно: сохранённый прямоугольник, подогнанный под минимальный размер и уменьшенный под рабочую область, если он больше экрана;
    /// null — положение не годится, окно ставим по центру как при первом запуске.
    /// </summary>
    public static Rect? Resolve(WindowPlacement saved, IReadOnlyList<Rect> workAreas, int minWidth, int minHeight)
    {
        if (!saved.Valid || workAreas.Count == 0) return null;
        var w = Math.Max(saved.Width, minWidth);
        var h = Math.Max(saved.Height, minHeight);
        if (saved.Width <= 0 || saved.Height <= 0 || saved.Width > 20000 || saved.Height > 20000) return null;
        var r = new Rect(saved.X, saved.Y, w, h);
        var visible = workAreas.Sum(a => r.IntersectionArea(a));
        if (visible < (long)(r.Width * (long)r.Height * MinVisible)) return null;
        // Не больше экрана, на котором окно в основном находится
        var home = workAreas.OrderByDescending(a => r.IntersectionArea(a)).First();
        if (r.Width > home.Width) r = r with { Width = Math.Max(minWidth, home.Width) };
        if (r.Height > home.Height) r = r with { Height = Math.Max(minHeight, home.Height) };
        return r;
    }
}
