using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

/// <summary>
/// Стандартни детайли в 2D (опростено изобразяване по ISO 128 / БДС):
/// болт с шестостенна глава (ISO 4014 / ISO 4017), гайка ISO 4032, шайба ISO 7089,
/// сачмен лагер 62xx / 63xx (ISO 15). Всеки детайл е група с начало в (0, 0).
/// </summary>
public static class StdParts
{
    /// <summary>Метрична резба: d, стъпка P, ключ s, глава k (ISO 4017), гайка m (ISO 4032), шайба d1/d2/h (ISO 7089).</summary>
    public sealed record Metric(string Name, double D, double P, double S, double K, double M, double Wd1, double Wd2, double Wh);

    public static readonly Metric[] Sizes =
    {
        new("M3", 3, 0.5, 5.5, 2, 2.4, 3.2, 7, 0.5),
        new("M4", 4, 0.7, 7, 2.8, 3.2, 4.3, 9, 0.8),
        new("M5", 5, 0.8, 8, 3.5, 4.7, 5.3, 10, 1),
        new("M6", 6, 1, 10, 4, 5.2, 6.4, 12, 1.6),
        new("M8", 8, 1.25, 13, 5.3, 6.8, 8.4, 16, 1.6),
        new("M10", 10, 1.5, 16, 6.4, 8.4, 10.5, 20, 2),
        new("M12", 12, 1.75, 18, 7.5, 10.8, 13, 24, 2.5),
        new("M14", 14, 2, 21, 8.8, 12.8, 15, 28, 2.5),
        new("M16", 16, 2, 24, 10, 14.8, 17, 30, 3),
        new("M18", 18, 2.5, 27, 11.5, 15.8, 19, 34, 3),
        new("M20", 20, 2.5, 30, 12.5, 18, 21, 37, 3),
        new("M22", 22, 2.5, 34, 14, 19.4, 23, 39, 3),
        new("M24", 24, 3, 36, 15, 21.5, 25, 44, 4),
    };

    /// <summary>Сачмен лагер: вътрешен d, външен D, ширина B (ISO 15).</summary>
    public sealed record Bearing(string Name, double d, double D, double B);

    public static readonly Bearing[] Bearings62 =
    {
        new("6200", 10, 30, 9), new("6201", 12, 32, 10), new("6202", 15, 35, 11), new("6203", 17, 40, 12),
        new("6204", 20, 47, 14), new("6205", 25, 52, 15), new("6206", 30, 62, 16), new("6207", 35, 72, 17),
        new("6208", 40, 80, 18), new("6209", 45, 85, 19), new("6210", 50, 90, 20), new("6211", 55, 100, 21),
        new("6212", 60, 110, 22),
    };

    public static readonly Bearing[] Bearings63 =
    {
        new("6300", 10, 35, 11), new("6301", 12, 37, 12), new("6302", 15, 42, 13), new("6303", 17, 47, 14),
        new("6304", 20, 52, 15), new("6305", 25, 62, 17), new("6306", 30, 72, 19), new("6307", 35, 80, 21),
        new("6308", 40, 90, 23), new("6309", 45, 100, 25), new("6310", 50, 110, 27), new("6311", 55, 120, 29),
        new("6312", 60, 130, 31),
    };

    public enum View { Side, Top }

    const string K = "Контур", T = "Тънки", O = "Оси", H = "Скрити";

    static LineEntity L(double x1, double y1, double x2, double y2, string layer = K) => new() { P1 = new(x1, y1), P2 = new(x2, y2), Layer = layer };
    static CircleEntity C(double r, string layer = K, double x = 0, double y = 0) => new() { Center = new(x, y), Radius = r, Layer = layer };
    static PolylineEntity Hex(double s)
    {
        double e = s / Math.Cos(Math.PI / 6);
        var pts = Enumerable.Range(0, 6).Select(i => Geo.Polar(new Point(0, 0), e / 2, 60 * i)).ToList();
        return new PolylineEntity { Points = pts, Closed = true, Layer = K };
    }
    static IEnumerable<Entity2D> Cross(double r) => new Entity2D[] { L(-r, 0, r, 0, O), L(0, -r, 0, r, O) };

    /// <summary>Вътрешен диаметър на резбата (за изобразяване с тънка линия).</summary>
    public static double Minor(Metric m) => m.D - 1.2269 * m.P;

    /// <summary>Болт: отстрани — главата отляво, опорната ѝ повърхност в (0,0), оста по +X.</summary>
    public static GroupEntity Bolt(Metric m, double length, bool fullThread, View view)
    {
        double e = m.S / Math.Cos(Math.PI / 6), d1 = Minor(m), c = (m.D - d1) / 2;
        var l = new List<Entity2D>();
        if (view == View.Side)
        {
            double k = m.K, L0 = length;
            // глава (през върховете на шестостена)
            l.Add(new PolylineEntity { Points = new() { new(-k, -e / 2), new(0, -e / 2), new(0, e / 2), new(-k, e / 2) }, Closed = true, Layer = K });
            l.Add(L(-k, e / 4, 0, e / 4));
            l.Add(L(-k, -e / 4, 0, -e / 4));
            // стебло с фаска
            l.Add(new PolylineEntity { Points = new() { new(0, m.D / 2), new(L0 - c, m.D / 2), new(L0, d1 / 2), new(L0, -d1 / 2), new(L0 - c, -m.D / 2), new(0, -m.D / 2) }, Layer = K });
            l.Add(L(L0 - c, m.D / 2, L0 - c, -m.D / 2));
            // резба: тънки линии на вътрешния диаметър
            double b = fullThread ? L0 : Math.Min(L0, 2 * m.D + 6);
            double xs = L0 - b;
            l.Add(L(Math.Max(xs, 0), d1 / 2, L0 - c, d1 / 2, T));
            l.Add(L(Math.Max(xs, 0), -d1 / 2, L0 - c, -d1 / 2, T));
            if (xs > 0.01) l.Add(L(xs, m.D / 2, xs, -m.D / 2));
            l.Add(L(-k - 3, 0, L0 + 3, 0, O));
        }
        else
        {
            l.Add(Hex(m.S));
            l.Add(C(m.S / 2 * 0.95, K));
            l.AddRange(Cross(e / 2 + 3));
        }
        string std = fullThread ? "ISO 4017" : "ISO 4014";
        return new GroupEntity { Name = $"Болт {m.Name}×{Geo.F(length)} {std}", Children = l, Part = $"bolt|{m.Name}|{Geo.F(length)}|{(fullThread ? 1 : 0)}" };
    }

    /// <summary>Гайка: отстрани — опорната повърхност в x = 0, оста по +X.</summary>
    public static GroupEntity Nut(Metric m, View view)
    {
        double e = m.S / Math.Cos(Math.PI / 6), d1 = Minor(m);
        var l = new List<Entity2D>();
        if (view == View.Side)
        {
            l.Add(new PolylineEntity { Points = new() { new(0, -e / 2), new(m.M, -e / 2), new(m.M, e / 2), new(0, e / 2) }, Closed = true, Layer = K });
            l.Add(L(0, e / 4, m.M, e / 4));
            l.Add(L(0, -e / 4, m.M, -e / 4));
            l.Add(L(0, d1 / 2, m.M, d1 / 2, H));
            l.Add(L(0, -d1 / 2, m.M, -d1 / 2, H));
            l.Add(L(-3, 0, m.M + 3, 0, O));
        }
        else
        {
            l.Add(Hex(m.S));
            l.Add(C(m.S / 2 * 0.95, K));
            l.Add(C(d1 / 2, K));
            // външният диаметър на резбата — тънка дъга 3/4 окръжност
            l.Add(new ArcEntity { Center = new(0, 0), Radius = m.D / 2, StartAngle = 0, EndAngle = 270, Layer = T });
            l.AddRange(Cross(e / 2 + 3));
        }
        return new GroupEntity { Name = $"Гайка {m.Name} ISO 4032", Children = l, Part = $"nut|{m.Name}" };
    }

    /// <summary>Шайба: отстрани — опорната повърхност в x = 0.</summary>
    public static GroupEntity Washer(Metric m, View view)
    {
        var l = new List<Entity2D>();
        if (view == View.Side)
        {
            double h = m.Wh, r2 = m.Wd2 / 2, r1 = m.Wd1 / 2;
            l.Add(new RectEntity { P1 = new(0, -r2), P2 = new(h, r2), Layer = K });
            l.Add(L(0, r1, h, r1, H));
            l.Add(L(0, -r1, h, -r1, H));
            l.Add(L(-3, 0, h + 3, 0, O));
        }
        else
        {
            l.Add(C(m.Wd2 / 2));
            l.Add(C(m.Wd1 / 2));
            l.AddRange(Cross(m.Wd2 / 2 + 3));
        }
        return new GroupEntity { Name = $"Шайба {m.Name} ISO 7089", Children = l, Part = $"washer|{m.Name}" };
    }

    /// <summary>Сачмен лагер. Side = сечение през оста (оста по X, центърът в (0,0)); Top = изглед по оста.</summary>
    public static GroupEntity BearingPart(Bearing b, View view)
    {
        double dm = (b.d + b.D) / 2, dw = 0.3 * (b.D - b.d);
        double yi = dm / 2 - 0.3 * dw, yo = dm / 2 + 0.3 * dw, xn = 0.4 * dw, B2 = b.B / 2;
        var l = new List<Entity2D>();
        if (view == View.Side)
        {
            double step = Math.Max(1, Math.Round(b.D / 40, 1));
            foreach (double sg in new[] { 1.0, -1.0 })
            {
                Point P(double x, double y) => new(x, sg * y);
                var c = new Point(0, dm / 2);
                double a0 = Math.Atan2(yi - c.Y, xn) * 180 / Math.PI;      // ≈ −36.9°
                var inner = new List<Point> { P(-B2, b.d / 2), P(B2, b.d / 2), P(B2, yi) };
                for (int i = 0; i <= 16; i++) inner.Add(P(Geo.Polar(c, dw / 2, a0 - (180 + 2 * a0) * i / 16).X, Geo.Polar(c, dw / 2, a0 - (180 + 2 * a0) * i / 16).Y));
                inner.Add(P(-B2, yi));
                double a1 = Math.Atan2(yo - c.Y, xn) * 180 / Math.PI;      // ≈ +36.9°
                var outer = new List<Point> { P(B2, b.D / 2), P(-B2, b.D / 2), P(-B2, yo) };
                for (int i = 0; i <= 16; i++)
                {
                    var q = Geo.Polar(c, dw / 2, 180 - a1 - (180 - 2 * a1) * i / 16);
                    outer.Add(P(q.X, q.Y));
                }
                outer.Add(P(B2, yo));
                l.Add(new PolylineEntity { Points = inner, Closed = true, Layer = K });
                l.Add(new PolylineEntity { Points = outer, Closed = true, Layer = K });
                l.Add(new HatchEntity { Boundaries = new() { new List<Point>(inner) }, Angle = 45, Step = step, Layer = T });
                l.Add(new HatchEntity { Boundaries = new() { new List<Point>(outer) }, Angle = 135, Step = step, Layer = T });
                l.Add(C(dw / 2, K, 0, sg * dm / 2));
                l.Add(L(-B2 - 2, sg * dm / 2, B2 + 2, sg * dm / 2, O));
            }
            l.Add(L(-B2 - 4, 0, B2 + 4, 0, O));
        }
        else
        {
            l.Add(C(b.D / 2));
            l.Add(C(b.d / 2));
            l.Add(C(yo, T));
            l.Add(C(yi, T));
            l.Add(new CircleEntity { Center = new(0, 0), Radius = dm / 2, Layer = O });
            l.AddRange(Cross(b.D / 2 + 3));
        }
        return new GroupEntity { Name = $"Лагер {b.Name} ISO 15 ({Geo.F(b.d)}×{Geo.F(b.D)}×{Geo.F(b.B)})", Children = l, Part = $"bearing|{b.Name}" };
    }

    /// <summary>
    /// Параметрите на стандартен детайл: от полето Part, а за стари файлове — от името на групата
    /// („Болт M10×50 ISO 4017“, „Гайка M10 …“, „Шайба M10 …“, „Лагер 6204 …“).
    /// </summary>
    public static string? PartSpec(GroupEntity g)
    {
        if (!string.IsNullOrWhiteSpace(g.Part)) return g.Part;
        var mb = System.Text.RegularExpressions.Regex.Match(g.Name, @"^Болт (M\d+)×([\d.]+) ISO (401[47])");
        if (mb.Success) return $"bolt|{mb.Groups[1].Value}|{mb.Groups[2].Value}|{(mb.Groups[3].Value == "4017" ? 1 : 0)}";
        var mo = System.Text.RegularExpressions.Regex.Match(g.Name, @"^(Гайка|Шайба|Лагер) (\S+)");
        if (!mo.Success) return null;
        return (mo.Groups[1].Value switch { "Гайка" => "nut", "Шайба" => "washer", _ => "bearing" }) + "|" + mo.Groups[2].Value;
    }

    static double Num(string s) => Geo.TryNum(s, out var v) ? v : 0;

    /// <summary>
    /// 3D модел на стандартния детайл с оста по Z през (0, 0) — за преместване добавете към X/Y:
    /// болт — главата долу (z = 0…k), стеблото нагоре; гайка, шайба и лагер — от z = 0.
    /// Връща null, ако спецификацията не е позната.
    /// </summary>
    public static Solid3D? BuildSolid(string spec, string name)
    {
        var p = spec.Split('|');
        Solid3D? s = null;
        switch (p[0])
        {
            case "bolt" when p.Length >= 3:
            {
                var m = Sizes.FirstOrDefault(x => x.Name == p[1]);
                double len = Num(p[2]);
                if (m == null || len <= 0) return null;
                double d1 = Minor(m), c = (m.D - d1) / 2, r = m.D / 2, z0 = m.K;
                var head = new ExtrudeSolid { Outline = Hex(m.S).Points, Height = m.K };
                // стеблото влиза малко в главата, за да се слеят без процеп
                var shank = new RevolveSolid
                {
                    Profile = new() { new(0, z0 / 2), new(r, z0 / 2), new(r, z0 + len - c), new(d1 / 2, z0 + len), new(0, z0 + len) },
                    Segments = 48,
                };
                // слятата мрежа пази положението си спрямо оста в X/Y/Z
                s = Csg.UnionSolids(new Solid3D[] { head, shank });
                break;
            }
            case "nut" when p.Length >= 2:
            {
                var m = Sizes.FirstOrDefault(x => x.Name == p[1]);
                if (m == null) return null;
                s = new ExtrudeSolid { Outline = Hex(m.S).Points, Holes = new() { Geo.CirclePoints(new Point(0, 0), m.D / 2) }, Height = m.M };
                break;
            }
            case "washer" when p.Length >= 2:
            {
                var m = Sizes.FirstOrDefault(x => x.Name == p[1]);
                if (m == null) return null;
                s = new RevolveSolid { Profile = new() { new(m.Wd1 / 2, 0), new(m.Wd2 / 2, 0), new(m.Wd2 / 2, m.Wh), new(m.Wd1 / 2, m.Wh) } };
                break;
            }
            case "bearing" when p.Length >= 2:
            {
                var b = Bearings62.Concat(Bearings63).FirstOrDefault(x => x.Name == p[1]);
                if (b == null) return null;
                // пръстените от сечението (горната половина): x по оста → z, y → радиус
                var rings = BearingPart(b, View.Side).Children.OfType<PolylineEntity>().Where(pl => pl.Closed && pl.Points.All(q => q.Y > -1e-9)).ToList();
                var parts = rings.Select(pl => (Solid3D)new RevolveSolid { Profile = pl.Points.Select(q => new Point(q.Y, q.X + b.B / 2)).ToList() }).ToList();
                if (parts.Count == 0) return null;
                s = parts.Count == 1 ? parts[0] : Csg.UnionSolids(parts);
                break;
            }
        }
        if (s == null) return null;
        s.Name = name;
        s.Color = "#A8B0BA";
        return s;
    }

    /// <summary>Завърта групата около началото.</summary>
    public static GroupEntity Rotated(GroupEntity g, double deg)
    {
        if (Math.Abs(deg) < 1e-9) return g;
        var m = Matrix.Identity;
        m.Rotate(deg);
        g.Transform(m);
        return g;
    }
}
