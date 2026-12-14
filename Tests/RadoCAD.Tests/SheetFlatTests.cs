using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.61: отворите и изрязванията след огъването — в развивката.</summary>
[Collection("FeatureCache")]
public class SheetFlatTests
{
    // Г-профил 50 × 30 (външни), t2, R2, K 0,5, ширина 40: основата по X от 0, фланецът нагоре при x = 50 (външна стена)
    const double L = 80 - (8 - 1.5 * Math.PI);   // дължина на развивката

    static (FeaturePart Part, SheetFeature Sheet) LProfile()
    {
        var f = new SheetFeature { Name = "Ламарина 1", LegsText = "50; 30", AnglesText = "90", Width = 40, Thickness = 2, Radius = 2, K = 0.5 };
        var p = new FeaturePart { Name = "Скоба" };
        p.Features.Add(f);
        return (p, f);
    }

    static HoleFeature Hole(string name, Point3D p, Vector3D n, MetricSize size = MetricSize.M6, bool through = true, double depth = 10)
        => new() { Name = name, Size = size, ThroughAll = through, Depth = depth, Spots = { new HoleSpot { P = p, N = n } } };

    static void NoErrors(FeaturePart fp)
    {
        fp.Evaluate();
        Assert.All(fp.Features, f => Assert.Null(f.Error));
    }

    [Fact]
    public void Holes_in_the_base_and_the_flange_land_in_the_flat_pattern()
    {
        var (p, f) = LProfile();
        p.Features.Add(Hole("Отвор 1", new(20, 20, 2), new(0, 0, 1)));                    // в основата, отгоре
        p.Features.Add(Hole("Отвор 2", new(50, 20, 20), new(1, 0, 0), MetricSize.M8));    // във фланеца, на 10 под горния му ръб
        NoErrors(p);
        var (cuts, skipped) = f.FlatCuts(p);
        Assert.Empty(skipped);
        Assert.Equal(2, cuts.Count);
        Assert.All(cuts, c => Assert.True(c.IsCircle));
        T.AssertNear(new Point(20, 20), cuts[0].Center, 1e-6);
        T.AssertEq(3.3, cuts[0].R, 1e-9);                       // M6 — Ø6,6
        T.AssertNear(new Point(L - 10, 20), cuts[1].Center, 1e-6);   // по права част на фланеца: 10 мм от края му
        T.AssertEq(4.5, cuts[1].R, 1e-9);

        // в 2D: окръжности на слой „Контур“ (режат се от лазера), отместени заедно с контура
        var ents = f.FlatEntities(new Point(100, 0), p, out var sk2);
        Assert.Empty(sk2);
        var circles = ents.OfType<CircleEntity>().ToList();
        Assert.Equal(2, circles.Count);
        Assert.All(circles, c => Assert.Equal("Контур", c.Layer));
        Assert.Contains(circles, c => T.Near(c.Center, new Point(100 + L - 10, 20), 1e-6));
        // без детайла — както досега, без отворите
        Assert.Empty(f.FlatEntities(new Point(100, 0)).OfType<CircleEntity>());
    }

    [Fact]
    public void Forward_map_matches_the_folded_body()
    {
        var (_, f) = LProfile();
        // краят на развивката отива на върха на фланеца (външният размер 30), долната стена — на външната стена x = 50
        var top = f.Forward(new Point3D(L, 20, 0));
        T.AssertEq(50, top.X, 1e-9);
        T.AssertEq(30, top.Z, 1e-9);
        T.AssertEq(20, top.Y, 1e-9);
        var inner = f.Forward(new Point3D(L, 20, 2));
        T.AssertEq(48, inner.X, 1e-9);
        // основата не мърда
        Assert.Equal(new Point3D(10, 5, 1), f.Forward(new Point3D(10, 5, 1)));
    }

    [Fact]
    public void Pattern_and_window_cut_in_the_flange()
    {
        var (p, f) = LProfile();
        var h = Hole("Отвор 1", new(50, 8, 25), new(1, 0, 0), MetricSize.M4);
        p.Features.Add(h);
        p.Features.Add(new LinearPatternFeature { Name = "Масив 1", TargetIds = { h.Id }, Dir1 = Axis3.Y, Count1 = 4, Spacing1 = 8 });
        // прозорец 10 × 6 във фланеца: скица върху външната му стена (x на скицата = Y, y = Z)
        var sk = SketchFeature.OnFace(new Point3D(50, 20, 13), new Vector3D(1, 0, 0));
        sk.Name = "Скица 1";
        sk.Entities.Add(new PolylineEntity { Closed = true, Points = { new(-5, -3), new(5, -3), new(5, 3), new(-5, 3) } });
        p.Features.Add(sk);
        p.Features.Add(new ExtrudeFeature { Name = "Прозорец", SketchId = sk.Id, Cut = true, End = ExtrudeEnd.ThroughAll });
        NoErrors(p);
        var (cuts, skipped) = f.FlatCuts(p);
        Assert.Empty(skipped);
        Assert.Equal(5, cuts.Count);
        var holes = cuts.Where(c => c.IsCircle).OrderBy(c => c.Center.Y).ToList();
        Assert.Equal(new[] { 8.0, 16, 24, 32 }, holes.Select(c => Math.Round(c.Center.Y, 6)));
        Assert.All(holes, c => T.AssertEq(L - 5, c.Center.X, 1e-6));
        var win = Assert.Single(cuts, c => !c.IsCircle);
        var b = Geo.BoundsOf(win.Loops[0]);
        T.AssertEq(L - 20, b.Left, 1e-6);   // от z 10 до 16 → 20…14 мм под върха
        T.AssertEq(L - 14, b.Right, 1e-6);
        T.AssertEq(15, b.Top, 1e-6);
        T.AssertEq(25, b.Bottom, 1e-6);
    }

    [Fact]
    public void Holes_in_the_bend_blind_or_slanted_are_reported()
    {
        var (p, f) = LProfile();
        p.Features.Add(Hole("Отвор 1", new(50, 10, 5), new(1, 0, 0)));                      // твърде ниско — стига огъвката
        p.Features.Add(Hole("Отвор 2", new(20, 30, 2), new(0, 0, 1), through: false, depth: 1));   // глух, 1 мм < t2
        NoErrors(p);
        var (cuts, skipped) = f.FlatCuts(p);
        Assert.Empty(cuts);
        Assert.Equal(2, skipped.Count);
        Assert.Contains(skipped, s => s.Contains("Отвор 1") && s.Contains("огъвка"));
        Assert.Contains(skipped, s => s.Contains("Отвор 2") && s.Contains("глух"));
    }

    [Fact]
    public void Drawn_pattern_with_two_bends_keeps_holes_of_both_flanges()
    {
        // П-профил 30/100/30 от размери: отвор в двата фланеца и в средата
        var f = new SheetFeature { Name = "Ламарина 1", LegsText = "30; 100; 30", AnglesText = "90; 90", Width = 40, Thickness = 2, Radius = 2, K = 0.5 };
        var p = new FeaturePart { Name = "Канал" };
        p.Features.Add(f);
        double total = Geo.BoundsOf(f.Flat().Loops[0]).Width;
        // външните стени на фланците: краищата на развивката; между тях — точно 100 (външният размер)
        double xl = f.Forward(new Point3D(0, 20, 0)).X, xr = f.Forward(new Point3D(total, 20, 0)).X;
        T.AssertEq(100, xr - xl, 1e-9);
        T.AssertEq(30, f.Forward(new Point3D(0, 20, 0)).Z, 1e-9);
        p.Features.Add(Hole("Ляв", new(xl, 20, 20), new(-1, 0, 0)));
        p.Features.Add(Hole("Десен", new(xr, 20, 20), new(1, 0, 0)));
        p.Features.Add(Hole("Среда", new((xl + xr) / 2, 20, 0), new(0, 0, -1)));
        NoErrors(p);
        var (cuts, skipped) = f.FlatCuts(p);
        Assert.Empty(skipped);
        var xs = cuts.Select(c => c.Center.X).OrderBy(x => x).ToList();
        T.AssertEq(10, xs[0], 1e-6);              // 30 − 20 от края на левия фланец
        T.AssertEq(total / 2, xs[1], 1e-6);       // по средата
        T.AssertEq(total - 10, xs[2], 1e-6);
    }
}
