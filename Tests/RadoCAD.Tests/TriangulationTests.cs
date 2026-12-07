using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

public class TriangulationTests
{
    static double Area(IEnumerable<Point[]> tris) => tris.Sum(t => Geo.SignedArea(t));

    static List<Point> Square(double x, double y, double s, bool cw = false)
    {
        var l = new List<Point> { new(x, y), new(x + s, y), new(x + s, y + s), new(x, y + s) };
        if (cw) l.Reverse();
        return l;
    }

    [Fact]
    public void Square_without_holes_gives_two_ccw_triangles()
    {
        var tris = Triangulator.Triangulate(Square(0, 0, 10), null);
        Assert.Equal(2, tris.Count);
        T.AssertEq(100, Area(tris));
        Assert.All(tris, t => Assert.True(Geo.SignedArea(t) > 0));
    }

    [Fact]
    public void Clockwise_outline_is_accepted()
    {
        var tris = Triangulator.Triangulate(Square(0, 0, 10, cw: true), null);
        T.AssertEq(100, Area(tris));
    }

    [Fact]
    public void Concave_L_shape()
    {
        var l = new List<Point> { new(0, 0), new(30, 0), new(30, 10), new(10, 10), new(10, 30), new(0, 30) };
        var tris = Triangulator.Triangulate(l, null);
        Assert.Equal(4, tris.Count);
        T.AssertEq(500, Area(tris));
        Assert.All(tris, t => Assert.True(Geo.SignedArea(t) > 0));
    }

    [Fact]
    public void Plate_with_two_holes_has_holes_left_empty()
    {
        var outer = Square(0, 0, 100);
        var h1 = Geo.CirclePoints(new Point(25, 50), 10, 32);
        var h2 = Square(60, 40, 20, cw: true);
        var tris = Triangulator.Triangulate(outer, new() { h1, h2 });
        double holes = Math.Abs(Geo.SignedArea(h1)) + 400;
        T.AssertEq(10000 - holes, Area(tris), 1e-6);
        Assert.All(tris, t => Assert.True(Geo.SignedArea(t) > -1e-9));
        foreach (var t in tris)
        {
            var c = new Point((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3);
            Assert.False(Geo.PointInPolygon(c, h1), "триъгълник в първия отвор");
            Assert.False(Geo.PointInPolygon(c, h2), "триъгълник във втория отвор");
        }
    }

    [Fact]
    public void Many_holes_in_a_grid()
    {
        var holes = new List<List<Point>>();
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 3; j++)
                holes.Add(Geo.CirclePoints(new Point(15 + i * 25, 15 + j * 20), 4, 16));
        var tris = Triangulator.Triangulate(Square(0, 0, 100).Select(p => new Point(p.X, p.Y * 0.7)).ToList(), holes);
        double expect = 7000 - holes.Sum(h => Math.Abs(Geo.SignedArea(h)));
        T.AssertEq(expect, Area(tris), 1e-6);
    }

    [Fact]
    public void Extruded_plate_with_hole_has_expected_volume()
    {
        var hole = Geo.CirclePoints(new Point(20, 15), 5, 48);
        var s = new ExtrudeSolid { Outline = Square(0, 0, 40).Select(p => new Point(p.X, p.Y * 0.75)).ToList(), Holes = new() { hole }, Height = 10 };
        double expected = (40 * 30 - Math.Abs(Geo.SignedArea(hole))) * 10;
        T.AssertEq(expected, T.Volume(s), 1e-6);
    }
}
