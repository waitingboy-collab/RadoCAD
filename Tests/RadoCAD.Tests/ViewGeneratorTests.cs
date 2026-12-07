using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

public class ViewGeneratorTests
{
    static ViewResult View(Solid3D s, ViewKind k, bool hidden = true)
        => ViewGenerator.MakeView(ViewGenerator.CollectTriangles(new[] { s }), k, hidden);

    static bool HasSeg(ViewResult v, Point a, Point b, bool? hidden = null, double tol = 1e-4)
        => v.Lines.Any(s => (hidden == null || s.Hidden == hidden) &&
            (T.Near(s.A, a, tol) && T.Near(s.B, b, tol) || T.Near(s.A, b, tol) && T.Near(s.B, a, tol)));

    /// <summary>Сумарна дължина на видимите линии, лежащи върху отсечката a–b.</summary>
    static double CoveredLength(ViewResult v, Point a, Point b, bool hidden = false)
        => v.Lines.Where(s => s.Hidden == hidden && Geo.DistToSegment(s.A, a, b) < 1e-4 && Geo.DistToSegment(s.B, a, b) < 1e-4)
                  .Sum(s => Geo.Dist(s.A, s.B));

    [Fact]
    public void Box_front_view_is_a_rectangle_without_hidden_lines()
    {
        var box = new BoxSolid { Width = 50, Depth = 30, Height = 20, X = 10, Y = 5, Z = 0 };
        var v = View(box, ViewKind.Front);
        var b = v.Bounds;
        T.AssertEq(50, b.Width); T.AssertEq(20, b.Height); T.AssertEq(10, b.Left); T.AssertEq(0, b.Top);
        Assert.DoesNotContain(v.Lines, s => s.Hidden);
        T.AssertEq(50, CoveredLength(v, new(10, 0), new(60, 0)));
        T.AssertEq(50, CoveredLength(v, new(10, 20), new(60, 20)));
        T.AssertEq(20, CoveredLength(v, new(10, 0), new(10, 20)));
        T.AssertEq(20, CoveredLength(v, new(60, 0), new(60, 20)));
        // нищо по диагоналите на стените (триъгълниците не се виждат)
        Assert.DoesNotContain(v.Lines, s => Math.Abs(s.A.X - s.B.X) > 1e-6 && Math.Abs(s.A.Y - s.B.Y) > 1e-6);
    }

    [Fact]
    public void Box_top_and_left_views_have_the_right_size()
    {
        var box = new BoxSolid { Width = 50, Depth = 30, Height = 20 };
        var top = View(box, ViewKind.Top).Bounds;
        T.AssertEq(50, top.Width); T.AssertEq(30, top.Height);
        var left = View(box, ViewKind.Left).Bounds;
        T.AssertEq(30, left.Width); T.AssertEq(20, left.Height);
    }

    [Fact]
    public void Cylinder_top_view_is_a_circle_and_front_view_a_rectangle()
    {
        var cyl = new CylinderSolid { Radius = 15, Height = 40, Segments = 64 };
        var top = View(cyl, ViewKind.Top);
        T.AssertEq(30, top.Bounds.Width, 1e-3); T.AssertEq(30, top.Bounds.Height, 1e-3);
        Assert.All(top.Lines.Where(s => !s.Hidden), s =>
        {
            T.AssertEq(15, Geo.Dist(s.A, new Point(0, 0)), 1e-3);
            T.AssertEq(15, Geo.Dist(s.B, new Point(0, 0)), 1e-3);
        });
        var front = View(cyl, ViewKind.Front, hidden: false);
        T.AssertEq(30, front.Bounds.Width, 1e-3); T.AssertEq(40, front.Bounds.Height, 1e-6);
        // силуетите вляво и вдясно
        Assert.True(CoveredLength(front, new(-15, 0), new(-15, 40)) > 39.9);
        Assert.True(CoveredLength(front, new(15, 0), new(15, 40)) > 39.9);
        // ръбовете между сегментите на страничната повърхност НЕ са линии в изгледа
        Assert.DoesNotContain(front.Lines, s => Math.Abs(s.A.X) < 14.9 && Math.Abs(s.A.X - s.B.X) < 1e-9 && Math.Abs(s.A.Y - s.B.Y) > 1);
    }

    static ExtrudeSolid PlateWithHole() => new()
    {
        Outline = new() { new(0, 0), new(60, 0), new(60, 40), new(0, 40) },
        Holes = new() { Geo.CirclePoints(new Point(30, 20), 8, 48) },
        Height = 10,
    };

    [Fact]
    public void Plate_with_hole_front_view_shows_the_hole_as_hidden_lines()
    {
        var v = View(PlateWithHole(), ViewKind.Front);
        T.AssertEq(60, v.Bounds.Width, 1e-3); T.AssertEq(10, v.Bounds.Height, 1e-3);
        // скрити линии на x = 30 ± 8 по цялата височина
        Assert.True(CoveredLength(v, new(22, 0), new(22, 10), hidden: true) > 9.99);
        Assert.True(CoveredLength(v, new(38, 0), new(38, 10), hidden: true) > 9.99);
        var noHidden = View(PlateWithHole(), ViewKind.Front, hidden: false);
        Assert.DoesNotContain(noHidden.Lines, s => s.Hidden);
    }

    [Fact]
    public void Plate_with_hole_top_view_shows_the_hole_as_visible_circle()
    {
        var v = View(PlateWithHole(), ViewKind.Top);
        var circle = v.Lines.Where(s => !s.Hidden && T.Eq(Geo.Dist(s.A, new Point(30, 20)), 8, 1e-3)).ToList();
        Assert.True(circle.Count >= 40, $"сегменти на окръжността: {circle.Count}");
    }

    [Fact]
    public void Section_through_hole_is_hatched_outside_the_hole_only()
    {
        var tris = ViewGenerator.CollectTriangles(new[] { PlateWithHole() });
        var sec = ViewGenerator.MakeSection(tris, 20, 2);
        Assert.NotEmpty(sec.Hatch);
        // отрязаното сечение: две части 0..22 и 38..60 (по X), 0..10 (по Z)
        foreach (var (a, b) in sec.Hatch)
        {
            var m = Geo.Mid(a, b);
            Assert.True(m.Y >= -1e-6 && m.Y <= 10 + 1e-6, "щриховката е в плочата");
            Assert.False(m.X > 22 + 1e-3 && m.X < 38 - 1e-3, $"щриховка в отвора при x = {m.X}");
            Assert.False(a.X < 22 - 1e-3 && b.X > 38 + 1e-3 || b.X < 22 - 1e-3 && a.X > 38 + 1e-3, "линията минава през отвора");
        }
        // контурът на разреза съдържа ръбовете на отвора
        Assert.True(CoveredLength(sec, new(22, 0), new(22, 10)) > 9.99);
        Assert.True(CoveredLength(sec, new(38, 0), new(38, 10)) > 9.99);
        Assert.DoesNotContain(sec.Lines, s => s.Hidden);
    }

    [Fact]
    public void Section_hatch_lines_are_at_45_degrees_with_given_step()
    {
        var box = new BoxSolid { Width = 40, Depth = 20, Height = 40 };
        var sec = ViewGenerator.MakeSection(ViewGenerator.CollectTriangles(new[] { box }), 10, 4);
        Assert.All(sec.Hatch, h => T.AssertEq(45, Geo.NormDeg(Geo.AngleDeg(h.A, h.B)) % 180, 1e-6));
        // разстоянието между съседни линии (по нормалата) е стъпката
        var n = new Vector(-Math.Sqrt(0.5), Math.Sqrt(0.5));
        var offs = sec.Hatch.Select(h => Math.Round((h.A.X * n.X + h.A.Y * n.Y) * 1e6) / 1e6).Distinct().OrderBy(x => x).ToList();
        Assert.True(offs.Count > 5);
        for (int i = 1; i < offs.Count; i++) T.AssertEq(4, offs[i] - offs[i - 1], 1e-4);
    }

    [Fact]
    public void Plate_generator_2D_and_3D_agree()
    {
        var spec = new PlateSpec { Width = 120, Height = 80, Thickness = 8, HoleDiameter = 10, HolesX = 3, HolesY = 2, EdgeX = 15, EdgeY = 15 };
        Assert.Null(Plate.Validate(spec, out var holes));
        Assert.Equal(6, holes.Count);
        var solid = Plate.To3D(spec, holes);
        double expected = (120 * 80 - holes.Count * Math.PI * 25) * 8;
        T.AssertEq(expected, T.Volume(solid), expected * 0.005);
        var ents = Plate.To2D(spec, holes, annotate: false);
        Assert.Equal(6, ents.OfType<CircleEntity>().Count());
    }
}
