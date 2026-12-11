using System.Diagnostics;
using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Групиране на контурите за EXT и триангулация на плоча с много отвори (забиваше в 0.55.1).</summary>
public class ExtrudeContoursTests
{
    static CircleEntity Circle(double x, double y, double r, string layer = "Контур") => new() { Center = new Point(x, y), Radius = r, Layer = layer };

    /// <summary>Като „матрица.dxf“: Ø350, Ø90 в центъра, 382 отвора Ø6 с вход Ø9 в 6 реда, осеви окръжности на редовете.</summary>
    static (CadDocument Doc, int Holes) DiePlate()
    {
        var d = new CadDocument();
        d.Entities.Add(Circle(0, 0, 175));
        d.Entities.Add(Circle(0, 0, 45));
        int holes = 0;
        int[] counts = { 42, 51, 59, 68, 77, 85 };
        for (int row = 0; row < counts.Length; row++)
        {
            double r = 75 + 15 * row;
            d.Entities.Add(Circle(0, 0, r, "Оси"));
            for (int k = 0; k < counts[row]; k++)
            {
                double a = 2 * Math.PI * (k + (row % 2) * 0.5) / counts[row];
                double x = Math.Round(r * Math.Cos(a), 3), y = Math.Round(r * Math.Sin(a), 3);
                d.Entities.Add(Circle(x, y, 3));
                d.Entities.Add(Circle(x, y, 4.5));
                holes++;
            }
        }
        return (d, holes);
    }

    [Fact]
    public void Die_plate_axis_circles_are_skipped_and_stepped_holes_keep_the_small_diameter()
    {
        var (d, n) = DiePlate();
        Assert.Equal(382, n);
        var c = ExtrudeContours.Build(d.Entities, d.GetLayer);
        Assert.Single(c.Groups);
        Assert.Equal(6, c.Construction);
        Assert.Equal(382, c.Stepped);
        var (outer, holes) = c.Groups[0];
        Assert.Equal(1 + 382, holes.Count);
        T.AssertEq(175, Geo.BoundsOf(outer).Width / 2, 1e-6);
        // всички отвори освен централния са Ø6 (проходният диаметър)
        Assert.Equal(382, holes.Count(h => Math.Abs(Geo.BoundsOf(h).Width - 6) < 1e-6));
        Assert.Equal(1, holes.Count(h => Math.Abs(Geo.BoundsOf(h).Width - 90) < 1e-6));
    }

    [Fact]
    public void Die_plate_extrudes_quickly_with_exact_volume()
    {
        var (d, _) = DiePlate();
        var c = ExtrudeContours.Build(d.Entities, d.GetLayer);
        var (outer, holes) = c.Groups[0];
        var s = new ExtrudeSolid { Outline = outer, Holes = holes, Height = 40 };
        var sw = Stopwatch.StartNew();
        double vol = T.Volume(s);
        sw.Stop();
        double expected = (Math.Abs(Geo.SignedArea(outer)) - holes.Sum(h => Math.Abs(Geo.SignedArea(h)))) * 40;
        T.AssertEq(expected, vol, 1e-3);
        Assert.True(sw.Elapsed.TotalSeconds < 10, $"екструзията отне {sw.Elapsed.TotalSeconds:0.0} с");
    }

    [Fact]
    public void Even_odd_nesting_makes_islands_bodies_and_their_holes()
    {
        Point[] Sq(double x, double y, double s) => new[] { new Point(x, y), new Point(x + s, y), new Point(x + s, y + s), new Point(x, y + s) };
        var c = ExtrudeContours.FromOutlines(new[]
        {
            Sq(0, 0, 100).ToList(),   // тяло
            Sq(10, 10, 80).ToList(),  // отвор
            Sq(20, 20, 60).ToList(),  // остров → ново тяло
            Sq(40, 40, 20).ToList(),  // отвор в острова
            Sq(10, 10, 80).ToList(),  // двойно начертан
        });
        Assert.Equal(2, c.Groups.Count);
        Assert.Single(c.Groups[0].Holes);
        Assert.Single(c.Groups[1].Holes);
        T.AssertEq(60, Geo.BoundsOf(c.Groups[1].Outer).Width);
        Assert.Equal(1, c.Duplicates);
        Assert.Equal(0, c.Stepped);
    }

    [Fact]
    public void Washer_from_two_concentric_circles_is_a_ring()
    {
        var c = ExtrudeContours.FromOutlines(new[] { Geo.CirclePoints(new Point(5, 5), 20), Geo.CirclePoints(new Point(5, 5), 8) });
        Assert.Single(c.Groups);
        Assert.Single(c.Groups[0].Holes);
        Assert.Equal(0, c.Stepped);
    }

    static string LwPoly(IEnumerable<Point> pts, int flags)
        => "0\nLWPOLYLINE\n8\n0\n90\n" + pts.Count() + "\n70\n" + flags + "\n"
           + string.Concat(pts.Select(p => $"10\n{p.X.ToString(Geo.Inv)}\n20\n{p.Y.ToString(Geo.Inv)}\n"));

    [Fact]
    public void Dxf_polyline_ending_on_its_start_without_closed_flag_is_a_plate_contour()
    {
        // като „matrica 350.DXF“: контурът е LWPOLYLINE с флаг 128 (без „затворена“), последният връх = първия
        var ring = Geo.CirclePoints(new Point(0, 0), 174, 142);
        ring.Add(ring[0]);
        var dxf = "0\nSECTION\n2\nENTITIES\n" + LwPoly(ring, 128)
                + "0\nCIRCLE\n8\n0\n10\n100\n20\n0\n40\n3\n"
                + "0\nCIRCLE\n8\n0\n10\n-100\n20\n0\n40\n3\n"
                + LwPoly(new[] { new Point(-160, -80), new Point(-150, -100), new Point(-140, -110) }, 128)
                + "0\nLINE\n8\n0\n10\n0\n20\n0\n11\n10\n21\n10\n"
                + "0\nENDSEC\n0\nEOF\n";
        var d = IO.DxfImporter.ImportText(dxf).Doc;
        var poly = d.Entities.OfType<PolylineEntity>().First(p => p.Points.Count > 100);
        Assert.True(poly.Closed);
        Assert.Equal(142, poly.Points.Count);

        var c = ExtrudeContours.Build(d.Entities, d.GetLayer);
        Assert.Single(c.Groups);
        Assert.Equal(2, c.Groups[0].Holes.Count);
        Assert.Equal(2, c.Open);   // незатворената полилиния и линията
    }

    [Fact]
    public void Only_axis_circles_selected_are_still_extruded()
    {
        var d = new CadDocument();
        d.Entities.Add(Circle(0, 0, 50, "Оси"));
        var c = ExtrudeContours.Build(d.Entities, d.GetLayer);
        Assert.Single(c.Groups);
        Assert.Equal(0, c.Construction);
    }
}
