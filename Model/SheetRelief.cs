using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using Clipper2Lib;

namespace RadoCAD.Model;

/// <summary>0.64: ъглови изрязвания в развивката — там, където се срещат две огъвки (кутия, тава), материалът,
/// който би се огънал и от двете, се изрязва, а краят на съседния фланец се подрязва до ивицата на огъвката.</summary>
public partial class SheetFeature
{
    [DisplayName("Ъглови изрязвания")] public bool CornerRelief { get; set; } = true;
    [DisplayName("Зазор в ъглите (мм)")] public double ReliefGap { get; set; }

    /// <summary>Колко материал е изрязан в ъглите (мм², за обобщението и проверките).</summary>
    [JsonIgnore, Browsable(false)] public double ReliefArea { get; private set; }

    const int Prec = 8;

    static PathsD ToPaths(IEnumerable<List<Point>> loops) => new(loops.Select(l => new PathD(l.Select(p => new PointD(p.X, p.Y)))));
    static List<Point> ToPoints(PathD p) => p.Select(q => new Point(q.x, q.y)).ToList();
    static double AreaOf(PathsD p) => Math.Abs(p.Sum(x => Clipper.Area(x)));

    /// <summary>Контурите на развивката с ъгловите изрязвания (непроменени, ако огъвките не се срещат в материала).</summary>
    List<List<Point>> Relieve(List<List<Point>> loops, List<(Point A, Point B, double Angle)> bends)
    {
        ReliefArea = 0;
        if (!CornerRelief || bends.Count < 2 || loops.Count == 0) return loops;
        if (ReliefGap < 0) throw new InvalidOperationException("Зазорът в ъглите не може да е отрицателен.");
        var box = Geo.BoundsOf(loops.SelectMany(l => l));
        double big = 4 * (box.Width + box.Height) + 100;
        var mat = ToPaths(loops);
        var strips = new List<PathsD>();
        var dirs = new List<Vector>();
        foreach (var (a, b, ang) in bends)
        {
            var d = b - a;
            if (d.Length < 1e-9) return loops;   // Steps казва коя линия е с нулева дължина
            d.Normalize();
            var n = new Vector(-d.Y, d.X);
            double h = SheetMetal.Allowance(Radius, Thickness, KValue, ang) / 2 + ReliefGap;
            var pts = new[] { a - d * big - n * h, a + d * big - n * h, a + d * big + n * h, a - d * big + n * h };
            strips.Add(new PathsD { new PathD(pts.Select(p => new PointD(p.X, p.Y))) });
            dirs.Add(d);
        }
        // 1) където се застъпват ивиците на две огъвки (ъгълът)
        var corners = new PathsD();
        for (int i = 0; i < bends.Count; i++)
            for (int j = i + 1; j < bends.Count; j++)
            {
                if (Math.Abs(Vector.CrossProduct(dirs[i], dirs[j])) < 1e-9) continue;
                var x = Clipper.Intersect(Clipper.Intersect(strips[i], strips[j], FillRule.NonZero, Prec), mat, FillRule.EvenOdd, Prec);
                if (AreaOf(x) > 1e-9) corners.AddRange(x);
            }
        if (corners.Count == 0) return loops;
        // 2) парчетата от ивицата на огъвка, които не са по нейната линия, а опират в ъгъла (краят на съседния фланец)
        var cut = new PathsD(corners);
        var near = Clipper.InflatePaths(corners, 1e-4, JoinType.Miter, EndType.Polygon, 2, Prec);
        var rest = Clipper.Difference(mat, corners, FillRule.EvenOdd, Prec);
        for (int i = 0; i < bends.Count; i++)
        {
            foreach (var piece in Clipper.Intersect(rest, strips[i], FillRule.EvenOdd, Prec))
            {
                if (!Clipper.IsPositive(piece) || Math.Abs(Clipper.Area(piece)) < 1e-9) continue;
                var poly = ToPoints(piece);
                var (a, b, _) = bends[i];
                bool own = Enumerable.Range(1, 99).Any(k => Geo.PointInPolygon(a + (b - a) * (k / 100.0), poly));
                if (own) continue;
                if (AreaOf(Clipper.Intersect(new PathsD { piece }, near, FillRule.NonZero, Prec)) > 1e-12) cut.Add(piece);
            }
        }
        cut = Clipper.Union(cut, new PathsD(), FillRule.NonZero, Prec);
        // само контурите, които изрязването засяга, минават през Clipper (другите — отворите — остават точно както са)
        var touched = new List<List<Point>>();
        var kept = new List<List<Point>>();
        foreach (var l in loops)
            (AreaOf(Clipper.Intersect(ToPaths(new[] { l }), cut, FillRule.NonZero, Prec)) > 1e-9 ? touched : kept).Add(l);
        if (touched.Count == 0) return loops;
        var src = ToPaths(touched);
        var res = Clipper.Difference(src, cut, FillRule.EvenOdd, Prec);
        ReliefArea = Math.Abs(AreaOf(Clipper.Union(src, new PathsD(), FillRule.EvenOdd, Prec)) - AreaOf(res));
        var outLoops = res.Where(p => Math.Abs(Clipper.Area(p)) > 1e-9).Select(ToPoints).ToList();
        // първо външните (най-голямата площ), после отворите — както ги подрежда FromOutlines
        outLoops = outLoops.OrderByDescending(p => Math.Abs(Geo.SignedArea(p))).ToList();
        outLoops.AddRange(kept);
        return outLoops;
    }
}
