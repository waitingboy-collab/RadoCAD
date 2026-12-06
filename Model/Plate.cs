using System.Windows;

namespace RadoCAD.Model;

/// <summary>Параметри на плоча (правоъгълник/квадрат) с отвори, подредени в решетка.</summary>
public sealed class PlateSpec
{
    public double X, Y;               // долен ляв ъгъл (или център, ако Centered)
    public bool Centered;
    public double Width = 100, Height = 100;
    public double HoleDiameter = 10;
    public int HolesX = 2, HolesY = 2;
    public double EdgeX = 15, EdgeY = 15; // отстояние от ръба до центъра на крайните отвори
    public bool PerimeterOnly;         // само отворите по края на решетката
    public double CenterHoleDiameter;  // 0 = без централен отвор
    public double Thickness = 10;      // за 3D
}

/// <summary>Генерира плоча с отвори като 2D обекти и като 3D тяло.</summary>
public static class Plate
{
    public readonly record struct Hole(Point C, double D);

    public static Point Origin(PlateSpec s)
        => s.Centered ? new Point(s.X - s.Width / 2, s.Y - s.Height / 2) : new Point(s.X, s.Y);

    /// <summary>Позиции на отворите между отстоянията от ръба (равна стъпка); 1 отвор = в средата.</summary>
    static double[] Positions(double start, double size, double edge, int n)
    {
        if (n <= 0) return Array.Empty<double>();
        if (n == 1) return new[] { start + size / 2 };
        double step = (size - 2 * edge) / (n - 1);
        return Enumerable.Range(0, n).Select(i => start + edge + i * step).ToArray();
    }

    public static double Step(double size, double edge, int n) => n > 1 ? (size - 2 * edge) / (n - 1) : 0;

    /// <summary>Проверява параметрите и връща отворите; при грешка — съобщение на български.</summary>
    public static string? Validate(PlateSpec s, out List<Hole> holes)
    {
        holes = new List<Hole>();
        if (s.Width <= 0 || s.Height <= 0) return "Ширината и височината трябва да са по-големи от 0.";
        if (s.HolesX < 0 || s.HolesY < 0 || s.HolesX > 50 || s.HolesY > 50) return "Броят отвори по X и по Y трябва да е от 0 до 50.";
        bool grid = s.HolesX > 0 && s.HolesY > 0;
        if (grid && s.HoleDiameter <= 0) return "Диаметърът на отворите трябва да е по-голям от 0.";
        if (s.CenterHoleDiameter < 0) return "Централният отвор не може да е отрицателен (0 = няма).";
        if (s.HolesX > 1 && s.Width - 2 * s.EdgeX <= 0) return "Отстоянието от ръба по X е твърде голямо за тази ширина.";
        if (s.HolesY > 1 && s.Height - 2 * s.EdgeY <= 0) return "Отстоянието от ръба по Y е твърде голямо за тази височина.";

        var o = Origin(s);
        if (grid)
        {
            var xs = Positions(o.X, s.Width, s.EdgeX, s.HolesX);
            var ys = Positions(o.Y, s.Height, s.EdgeY, s.HolesY);
            for (int j = 0; j < ys.Length; j++)
                for (int i = 0; i < xs.Length; i++)
                {
                    bool edge = i == 0 || j == 0 || i == xs.Length - 1 || j == ys.Length - 1;
                    if (s.PerimeterOnly && !edge) continue;
                    holes.Add(new Hole(new Point(xs[i], ys[j]), s.HoleDiameter));
                }
        }
        if (s.CenterHoleDiameter > 0)
            holes.Add(new Hole(new Point(o.X + s.Width / 2, o.Y + s.Height / 2), s.CenterHoleDiameter));

        var plate = new Rect(o.X, o.Y, s.Width, s.Height);
        foreach (var h in holes)
        {
            double r = h.D / 2;
            if (h.C.X - r <= plate.Left + 1e-9 || h.C.X + r >= plate.Right - 1e-9 ||
                h.C.Y - r <= plate.Top + 1e-9 || h.C.Y + r >= plate.Bottom - 1e-9)
                return $"Отвор Ø{Geo.F(h.D)} излиза извън плочата — увеличете отстоянието от ръба (най-малко {Geo.F(r)} мм) или намалете диаметъра.";
        }
        for (int a = 0; a < holes.Count; a++)
            for (int b = a + 1; b < holes.Count; b++)
                if (Geo.Dist(holes[a].C, holes[b].C) <= (holes[a].D + holes[b].D) / 2 + 1e-9)
                    return "Отворите се застъпват — намалете броя или диаметъра, или увеличете размера на плочата.";
        return null;
    }

    /// <summary>2D: контур, отвори и по желание осови линии и размери.</summary>
    public static List<Entity2D> To2D(PlateSpec s, List<Hole> holes, bool annotate)
    {
        var o = Origin(s);
        var list = new List<Entity2D> { new RectEntity { P1 = o, P2 = o + new Vector(s.Width, s.Height) } };
        foreach (var h in holes) list.Add(new CircleEntity { Center = h.C, Radius = h.D / 2 });
        if (!annotate) return list;

        foreach (var h in holes)
        {
            double e = h.D / 2 + Math.Max(2, h.D * 0.15);
            list.Add(new LineEntity { P1 = h.C - new Vector(e, 0), P2 = h.C + new Vector(e, 0), Layer = "Оси" });
            list.Add(new LineEntity { P1 = h.C - new Vector(0, e), P2 = h.C + new Vector(0, e), Layer = "Оси" });
        }
        double off = Math.Max(8, Math.Min(s.Width, s.Height) * 0.12);
        // Габарити
        list.Add(new DimensionEntity { P1 = o, P2 = o + new Vector(s.Width, 0), Offset = -off });
        list.Add(new DimensionEntity { P1 = o + new Vector(s.Width, 0), P2 = o + new Vector(s.Width, s.Height), Offset = -off });
        // Отстояния от ръба до първия отвор (горе и вляво)
        var first = holes.Where(h => Math.Abs(h.D - s.HoleDiameter) < 1e-9 && s.HolesX > 0 && s.HolesY > 0)
                         .OrderBy(h => h.C.X).ThenBy(h => h.C.Y).Cast<Hole?>().FirstOrDefault();
        if (first is Hole f)
        {
            var top = new Point(o.X, o.Y + s.Height);
            list.Add(new DimensionEntity { P1 = top, P2 = new Point(f.C.X, top.Y), Offset = off * 0.6 });
            list.Add(new DimensionEntity { P1 = o, P2 = new Point(o.X, f.C.Y), Offset = off * 0.6 });
            if (s.HolesX > 1)
            {
                double step = Step(s.Width, s.EdgeX, s.HolesX);
                list.Add(new DimensionEntity { P1 = new Point(f.C.X, top.Y), P2 = new Point(f.C.X + step, top.Y), Offset = off * 0.6 });
            }
            if (s.HolesY > 1)
            {
                double step = Step(s.Height, s.EdgeY, s.HolesY);
                list.Add(new DimensionEntity { P1 = new Point(o.X, f.C.Y), P2 = new Point(o.X, f.C.Y + step), Offset = off * 0.6 });
            }
            int n = holes.Count(h => Math.Abs(h.D - s.HoleDiameter) < 1e-9);
            list.Add(new TextEntity
            {
                Position = new Point(o.X, o.Y - off - Math.Max(6, off * 0.8)),
                Height = Math.Clamp(Math.Min(s.Width, s.Height) * 0.05, 2.5, 7),
                Text = $"{n} отв. Ø{Geo.F(s.HoleDiameter)}" + (s.CenterHoleDiameter > 0 ? $", централен Ø{Geo.F(s.CenterHoleDiameter)}" : ""),
            });
        }
        return list;
    }

    /// <summary>3D: екструдирана плоча с проходни отвори.</summary>
    public static ExtrudeSolid To3D(PlateSpec s, List<Hole> holes)
    {
        var o = Origin(s);
        return new ExtrudeSolid
        {
            Name = $"Плоча {Geo.F(s.Width)}×{Geo.F(s.Height)}×{Geo.F(s.Thickness)}",
            Outline = new List<Point> { new(0, 0), new(s.Width, 0), new(s.Width, s.Height), new(0, s.Height) },
            Holes = holes.Select(h => Geo.CirclePoints(new Point(h.C.X - o.X, h.C.Y - o.Y), h.D / 2)).ToList(),
            Height = s.Thickness,
            X = o.X, Y = o.Y,
        };
    }
}
