using System.Text;
using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.77: по-точен внос на DXF — SPLINE като истинска крива и HATCH с дъги, елипси, сплайни и издутини.</summary>
public class DxfCurveTests
{
    const double Tol = CurveSample.Tol;

    /// <summary>DXF само със секция ENTITIES; двойките код/стойност.</summary>
    static CadDocument Import(params (int Code, string Val)[] pairs)
    {
        var sb = new StringBuilder();
        void G(int c, string v) => sb.Append(c).Append('\n').Append(v).Append('\n');
        G(0, "SECTION"); G(2, "ENTITIES");
        foreach (var (c, v) in pairs) G(c, v);
        G(0, "ENDSEC"); G(0, "EOF");
        return DxfImporter.ImportText(sb.ToString()).Doc;
    }

    static (int, string) C(int code, double v) => (code, v.ToString("R", Geo.Inv));
    static (int, string) C(int code, string v) => (code, v);

    static double Area(IReadOnlyList<Point> p)
    {
        double s = 0;
        for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a.X * b.Y - b.X * a.Y; }
        return Math.Abs(s) / 2;
    }

    /// <summary>Вписаната начупена линия губи лице: до обиколката × допуска (отклонение ≤ Tol навътре).</summary>
    static void AreaNear(double expected, double area, double perimeter) => Assert.InRange(area, expected - perimeter * Tol, expected + 1e-6);

    // ───────────── NURBS ─────────────

    [Fact]
    public void Rational_quadratic_circle_is_exact()
    {
        double w = Math.Sqrt(0.5), R = 10;
        var ctrl = new List<Point> { new(R, 0), new(R, R), new(0, R), new(-R, R), new(-R, 0), new(-R, -R), new(0, -R), new(R, -R), new(R, 0) };
        var wt = new List<double> { 1, w, 1, w, 1, w, 1, w, 1 };
        var U = new List<double> { 0, 0, 0, 0.25, 0.25, 0.5, 0.5, 0.75, 0.75, 1, 1, 1 };
        var pts = CurveSample.Nurbs(2, U, ctrl, wt);
        Assert.All(pts, p => Assert.Equal(R, ((Vector)p).Length, 9));
        for (int i = 0; i + 1 < pts.Count; i++)
            Assert.True(R - ((Vector)Geo.Mid(pts[i], pts[i + 1])).Length <= Tol + 1e-9);
        Assert.InRange(pts.Count, 40, 400);
    }

    static Point Bezier(double t) => new(30 * t + 30 * t * t - 20 * t * t * t, 60 * t * (1 - t));

    /// <summary>Разстояние от точката до кубичната крива на Безие (0,0) (10,20) (30,20) (40,0): x(t) расте, t се търси с разполовяване.</summary>
    static double OffBezier(Point p)
    {
        double lo = 0, hi = 1;
        for (int k = 0; k < 60; k++) { double m = (lo + hi) / 2; if (Bezier(m).X < p.X) lo = m; else hi = m; }
        return Math.Abs(Bezier(lo).Y - p.Y);
    }

    [Fact]
    public void Cubic_spline_entity_follows_the_curve()
    {
        var doc = Import(C(0, "SPLINE"), C(8, "0"), C(70, 8), C(71, 3), C(72, 8), C(73, 4),
            C(40, 0), C(40, 0), C(40, 0), C(40, 0), C(40, 1), C(40, 1), C(40, 1), C(40, 1),
            C(10, 0), C(20, 0), C(30, 0), C(10, 10), C(20, 20), C(30, 0), C(10, 30), C(20, 20), C(30, 0), C(10, 40), C(20, 0), C(30, 0));
        var p = Assert.IsType<PolylineEntity>(Assert.Single(doc.Entities));
        Assert.False(p.Closed);
        Assert.Equal(new Point(0, 0), p.Points[0]);
        Assert.Equal(new Point(40, 0), p.Points[^1]);
        Assert.All(p.Points, q => Assert.True(OffBezier(q) < 1e-9));
        Assert.Equal(15, p.Points.Max(q => q.Y), 2);   // върхът на кривата, не 20 (контролните точки)
        // хордите — до 0.01 мм от кривата
        for (int i = 0; i + 1 < p.Points.Count; i++)
            Assert.True(OffBezier(Geo.Mid(p.Points[i], p.Points[i + 1])) <= Tol * 1.01);
    }

    [Fact]
    public void Bad_knots_fall_back_to_clamped()
    {
        // грешен брой възли — затегнат равномерен вектор: кривата пак минава през крайните точки
        var pts = CurveSample.Nurbs(3, new List<double> { 0, 1, 2 }, new List<Point> { new(0, 0), new(10, 20), new(30, 20), new(40, 0) }, null);
        Assert.Equal(new Point(0, 0), pts[0]);
        Assert.Equal(new Point(40, 0), pts[^1]);
        Assert.All(pts, q => Assert.True(OffBezier(q) < 1e-9));
    }

    [Fact]
    public void Fit_point_spline_passes_through_the_points()
    {
        var fit = new[] { new Point(0, 0), new Point(10, 5), new Point(20, 0), new Point(30, -5), new Point(40, 0) };
        var pairs = new List<(int, string)> { C(0, "SPLINE"), C(8, "0"), C(70, 8), C(71, 3), C(74, fit.Length) };
        foreach (var f in fit) { pairs.Add(C(11, f.X)); pairs.Add(C(21, f.Y)); pairs.Add(C(31, 0)); }
        var p = Assert.IsType<PolylineEntity>(Assert.Single(Import(pairs.ToArray()).Entities));
        foreach (var f in fit) Assert.Contains(p.Points, q => Geo.Dist(q, f) < 1e-9);
        Assert.True(p.Points.Count > 20);
        Assert.True(p.Points.Where(q => q.X > 4 && q.X < 6).All(q => q.Y > 3));   // гладка крива над хордата (0,0)–(10,5)
    }

    [Fact]
    public void Closed_fit_spline_is_a_closed_polyline()
    {
        var fit = new[] { new Point(10, 0), new Point(0, 10), new Point(-10, 0), new Point(0, -10) };
        var pairs = new List<(int, string)> { C(0, "SPLINE"), C(8, "0"), C(70, 11), C(71, 3), C(74, fit.Length) };
        foreach (var f in fit) { pairs.Add(C(11, f.X)); pairs.Add(C(21, f.Y)); }
        var p = Assert.IsType<PolylineEntity>(Assert.Single(Import(pairs.ToArray()).Entities));
        Assert.True(p.Closed);
        foreach (var f in fit) Assert.Contains(p.Points, q => Geo.Dist(q, f) < 1e-9);
        Assert.InRange(Area(p.Points), 0.9 * Math.PI * 100, 1.1 * Math.PI * 100);   // почти окръжност
    }

    // ───────────── HATCH ─────────────

    static List<(int, string)> HatchHead(int paths, string pattern = "ANSI31", int solid = 0) => new()
    {
        C(0, "HATCH"), C(8, "0"), C(100, "AcDbHatch"), C(10, 0), C(20, 0), C(30, 0), C(210, 0), C(220, 0), C(230, 1),
        C(2, pattern), C(70, solid), C(71, 0), C(91, paths),
    };

    static List<(int, string)> PatternTail(double angle = 45, double scale = 1) => new()
    {
        C(75, 0), C(76, 1), C(52, 0), C(41, scale), C(77, 0), C(78, 1),
        C(53, angle), C(43, 0), C(44, 0), C(45, -2.245064030267288 * scale), C(46, 2.245064030267288 * scale), C(79, 0),
        C(98, 1), C(10, 3), C(20, 3),
    };

    static HatchEntity OneHatch(List<(int, string)> pairs)
    {
        var doc = Import(pairs.ToArray());
        return Assert.IsType<HatchEntity>(Assert.Single(doc.Entities));
    }

    [Fact]
    public void Polyline_path_with_bulges_is_a_slot()
    {
        var p = HatchHead(1);
        p.AddRange(new[] { C(92, 2 | 1), C(72, 1), C(73, 1), C(93, 4),
            C(10, 0), C(20, 0), C(42, 0), C(10, 20), C(20, 0), C(42, 1), C(10, 20), C(20, 10), C(42, 0), C(10, 0), C(20, 10), C(42, 1), C(97, 0) });
        p.AddRange(PatternTail(scale: 2));
        var h = OneHatch(p);
        var b = Assert.Single(h.Boundaries);
        AreaNear(200 + Math.PI * 25, Area(b), 40 + Math.PI * 10);
        Assert.InRange(b.Max(q => q.X), 25 - Tol, 25 + 1e-9);   // дъгата навън, не навътре
        Assert.InRange(b.Min(q => q.X), -5 - 1e-9, -5 + Tol);
        Assert.All(b.Where(q => q.X > 20), q => Assert.Equal(5, Geo.Dist(q, new Point(20, 5)), 9));
        Assert.Equal(6.35, h.Step, 6);   // ANSI31 × 2
        Assert.Equal(45, h.Angle, 9);
    }

    [Fact]
    public void Circle_edge_and_hole()
    {
        var p = HatchHead(2);
        // външен квадрат 40×40 от отсечки и кръгъл отвор R10 (един ръб — дъга 0…360)
        p.AddRange(new[] { C(92, 1), C(93, 4),
            C(72, 1), C(10, 0), C(20, 0), C(11, 40), C(21, 0), C(72, 1), C(10, 40), C(20, 0), C(11, 40), C(21, 40),
            C(72, 1), C(10, 40), C(20, 40), C(11, 0), C(21, 40), C(72, 1), C(10, 0), C(20, 40), C(11, 0), C(21, 0), C(97, 0),
            C(92, 16), C(93, 1), C(72, 2), C(10, 20), C(20, 20), C(40, 10), C(50, 0), C(51, 360), C(73, 1), C(97, 0) });
        p.AddRange(PatternTail());
        var h = OneHatch(p);
        Assert.Equal(2, h.Boundaries.Count);
        Assert.Equal(1600, Area(h.Boundaries[0]), 6);
        AreaNear(Math.PI * 100, Area(h.Boundaries[1]), Math.PI * 20);
        Assert.All(h.Boundaries[1], q => Assert.Equal(10, Geo.Dist(q, new Point(20, 20)), 9));
        // линиите на щриховката не влизат в отвора
        foreach (var pr in h.Prims().OfType<PLine>())
            Assert.True(Geo.Dist(Geo.Mid(pr.A, pr.B), new Point(20, 20)) > 9.9);
    }

    [Fact]
    public void Clockwise_arcs_use_the_autocad_angles()
    {
        // плочка 20×10 със заоблени краища, обиколена по часовника; дъгите — ccw = 0, ъглите — 360 − ъгъл
        var p = HatchHead(1);
        p.AddRange(new[] { C(92, 1), C(93, 4),
            C(72, 1), C(10, 0), C(20, 10), C(11, 20), C(21, 10),
            C(72, 2), C(10, 20), C(20, 5), C(40, 5), C(50, 270), C(51, 90), C(73, 0),   // от 90° по часовника до −90° (през 0°)
            C(72, 1), C(10, 20), C(20, 0), C(11, 0), C(21, 0),
            C(72, 2), C(10, 0), C(20, 5), C(40, 5), C(50, 90), C(51, 270), C(73, 0),    // от 270° по часовника до 90° (през 180°)
            C(97, 0) });
        p.AddRange(PatternTail());
        var b = Assert.Single(OneHatch(p).Boundaries);
        AreaNear(200 + Math.PI * 25, Area(b), 40 + Math.PI * 10);
        Assert.InRange(b.Max(q => q.X), 25 - Tol, 25 + 1e-9);   // дъгата навън, не навътре
        Assert.InRange(b.Min(q => q.X), -5 - 1e-9, -5 + Tol);
    }

    [Fact]
    public void Ellipse_edge_and_spline_edge()
    {
        var p = HatchHead(2);
        // пълна елипса 40×20 (ъгли 0…360)
        p.AddRange(new[] { C(92, 1), C(93, 1), C(72, 3), C(10, 100), C(20, 0), C(11, 20), C(21, 0), C(40, 0.5), C(50, 0), C(51, 360), C(73, 1), C(97, 0) });
        // отсечка (0,0)→(40,0) и кубичен сплайн-ръб обратно през (30,20) (10,20)
        p.AddRange(new[] { C(92, 1), C(93, 2),
            C(72, 1), C(10, 0), C(20, 0), C(11, 40), C(21, 0),
            C(72, 4), C(94, 3), C(73, 0), C(74, 0), C(95, 8), C(96, 4),
            C(40, 0), C(40, 0), C(40, 0), C(40, 0), C(40, 1), C(40, 1), C(40, 1), C(40, 1),
            C(10, 40), C(20, 0), C(10, 30), C(20, 20), C(10, 10), C(20, 20), C(10, 0), C(20, 0),
            C(97, 0) });
        p.AddRange(PatternTail());
        var h = OneHatch(p);
        Assert.Equal(2, h.Boundaries.Count);
        var el = h.Boundaries.First(b => b.Any(q => q.X > 50));
        AreaNear(Math.PI * 20 * 10, Area(el), 97);
        Assert.Equal(120, el.Max(q => q.X), 6);
        Assert.Equal(10, el.Max(q => q.Y), 0.02);
        var sp = h.Boundaries.First(b => b.All(q => q.X < 50));
        // лице под кубичната крива на Безие: ∫ y dx = ∫ 60t(1 − t)(30 + 60t − 60t²) dt = 420
        AreaNear(420, Area(sp), 100);
    }

    [Fact]
    public void Ellipse_edge_angles_are_angles_not_params()
    {
        // сектор от елипса 40×20: от 0° до 45° (ъгъл от центъра, не параметър) и обратно през центъра
        var p = HatchHead(1);
        p.AddRange(new[] { C(92, 1), C(93, 3),
            C(72, 3), C(10, 0), C(20, 0), C(11, 20), C(21, 0), C(40, 0.5), C(50, 0), C(51, 45), C(73, 1),
            C(72, 1), C(10, 8.94427190999916), C(20, 8.94427190999916), C(11, 0), C(21, 0),
            C(72, 1), C(10, 0), C(20, 0), C(11, 20), C(21, 0), C(97, 0) });
        p.AddRange(PatternTail());
        var b = Assert.Single(OneHatch(p).Boundaries);
        // краят на дъгата е на лъча под 45°: x = y = 20·10/√(10² + 20²) = 8.944
        Assert.Contains(b, q => Geo.Dist(q, new Point(8.94427190999916, 8.94427190999916)) < 1e-6);
        AreaNear(100 * Math.Atan2(2, 1), Area(b), 50);   // лице на сектора: a·b/2 · Δt, t = 0…atan 2
    }

    [Fact]
    public void Solid_fill_gets_dense_lines()
    {
        var p = HatchHead(1, "SOLID", 1);
        p.AddRange(new[] { C(92, 3), C(72, 0), C(73, 1), C(93, 4), C(10, 0), C(20, 0), C(10, 80), C(20, 0), C(10, 80), C(20, 40), C(10, 0), C(20, 40), C(97, 0),
            C(75, 0), C(76, 1), C(98, 1), C(10, 1), C(20, 1) });
        var h = OneHatch(p);
        Assert.Equal(1, h.Step, 9);   // 40 / 40
        Assert.Equal(4, Assert.Single(h.Boundaries).Count);
    }

    [Fact]
    public void Mirrored_hatch_flips_x()
    {
        var p = HatchHead(1);
        p[8] = C(230, -1);
        p.AddRange(new[] { C(92, 3), C(72, 1), C(73, 1), C(93, 2), C(10, 10), C(20, 0), C(42, 1), C(10, 30), C(20, 0), C(42, 1), C(97, 0) });
        p.AddRange(PatternTail(angle: 30));
        var h = OneHatch(p);
        var b = Assert.Single(h.Boundaries);
        Assert.All(b, q => Assert.Equal(10, Geo.Dist(q, new Point(-20, 0)), 9));   // окръжност R10 около (−20, 0)
        Assert.Equal(150, h.Angle, 9);
    }
}
