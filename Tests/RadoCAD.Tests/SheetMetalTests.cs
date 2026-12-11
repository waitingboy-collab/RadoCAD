using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.58: огъване на ламарина (SHEET), развивка.</summary>
public class SheetMetalTests
{
    static void Closed(List<Csg.Poly> body) => Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));

    static Rect3D Box(SheetFeature f)
    {
        var body = f.Build();
        Closed(body);
        return PolyUtil.Bounds(body);
    }

    [Fact]
    public void DinK()
    {
        T.AssertEq(0.325, SheetMetal.DinK(2, 2), 1e-9);              // R/t = 1
        T.AssertEq(0.5, SheetMetal.DinK(10, 2), 1e-9);               // R/t ≥ 5
        Assert.True(SheetMetal.DinK(1, 2) < SheetMetal.DinK(2, 2));
        T.AssertEq(Math.PI / 2 * 3, SheetMetal.Allowance(2, 2, 0.5, 90), 1e-12);
        T.AssertEq(4, SheetMetal.Setback(2, 2, 90), 1e-12);
    }

    [Fact]
    public void LProfileFromOuterSizes()
    {
        var f = new SheetFeature { LegsText = "50; 30", AnglesText = "90", Width = 40, Thickness = 2, Radius = 2, K = 0.5 };
        var (loops, bends) = f.Flat();
        var flat = Geo.BoundsOf(loops[0]);
        // развивка = 50 + 30 − (2·4 − 3π/2)
        T.AssertEq(80 - (8 - 1.5 * Math.PI), flat.Width, 1e-9);
        T.AssertEq(40, flat.Height, 1e-9);
        var bl = Assert.Single(bends);
        T.AssertEq(46 + 0.75 * Math.PI, bl.A.X, 1e-9);                // 50 − OSSB + BA/2
        var bb = Box(f);
        T.AssertEq(50, bb.SizeX, 1e-6);
        T.AssertEq(30, bb.SizeZ, 1e-6);
        T.AssertEq(40, bb.SizeY, 1e-9);
        T.AssertEq(flat.Width * 40 * 2, PolyUtil.Volume(f.Build()), 0.5);   // K = 0,5 → обемът се запазва
    }

    [Fact]
    public void UAndZProfiles()
    {
        var u = new SheetFeature { LegsText = "30; 100; 30", AnglesText = "90; 90", Thickness = 2, Radius = 2 };
        Assert.Equal(0.325, u.KValue, 9);
        var ub = Box(u);
        T.AssertEq(100, ub.SizeX, 1e-6);
        T.AssertEq(30, ub.SizeZ, 1e-6);
        T.AssertEq(0, ub.Z, 1e-6);

        var z = new SheetFeature { LegsText = "30; 50; 30", AnglesText = "90; -90", Thickness = 2, Radius = 2 };
        var zb = Box(z);
        T.AssertEq(50, zb.SizeX, 1e-6);
        T.AssertEq(30 + 30 - 2, zb.SizeZ, 1e-6);

        // шапка: 4 огъвки, вложени фланци
        var hat = new SheetFeature { LegsText = "20; 30; 60; 30; 20", AnglesText = "-90; 90; 90; -90", Thickness = 1.5, Radius = 1.5 };
        var hb = Box(hat);
        T.AssertEq(20 + 60 + 20 - 2 * 1.5, hb.SizeX, 1e-6);
        T.AssertEq(30, hb.SizeZ, 1e-6);
    }

    [Fact]
    public void ProfileErrors()
    {
        Assert.Throws<InvalidOperationException>(() => new SheetFeature { LegsText = "50" }.Flat());
        var shortLeg = Assert.Throws<InvalidOperationException>(() => new SheetFeature { LegsText = "50; 3", Thickness = 2, Radius = 2 }.Flat());
        Assert.Contains("твърде късо", shortLeg.Message);
        Assert.Throws<InvalidOperationException>(() => new SheetFeature { LegsText = "50; 30", AnglesText = "175" }.Flat());
        Assert.Throws<InvalidOperationException>(() => new SheetFeature { AnglesText = "90; x" });
        var p = new FeaturePart();
        var bad = new SheetFeature { LegsText = "50; 30", Thickness = 0 };
        p.Features.Add(bad);
        p.Evaluate();
        Assert.NotNull(bad.Error);
    }

    static CadDocument FlatDrawing()
    {
        var d = new CadDocument();
        d.Layers.Add(SheetMetal.NewBendLayer());
        d.Entities.Add(new PolylineEntity { Points = { new(10, 5), new(110, 5), new(110, 45), new(10, 45) }, Closed = true, Layer = "Контур" });
        d.Entities.Add(new CircleEntity { Center = new Point(40, 25), Radius = 5, Layer = "Контур" });
        d.Entities.Add(new LineEntity { P1 = new Point(80, 5), P2 = new Point(80, 45), Layer = SheetMetal.BendLayer });
        return d;
    }

    [Fact]
    public void FromDrawnFlat()
    {
        var d = FlatDrawing();
        var f = SheetFeature.FromDrawing(d.Entities, n => d.Layers.First(l => l.Name == n), out var origin);
        Assert.Equal(new Point(10, 5), origin);
        Assert.Equal(2, f.Loops.Count);
        Assert.Single(f.Lines);
        Assert.Equal("90", f.AnglesText);
        f.K = 0.5;
        var body = f.Build();
        Closed(body);
        double holeArea = PolyUtil.Volume(new SheetFeature { Loops = { f.Loops[1] } }.Build()) / 2;
        T.AssertEq((100 * 40 - holeArea) * 2, PolyUtil.Volume(body), 0.5);
        // огъва се по-късата страна (вдясно от x = 70 в развивката, 30 мм) нагоре
        var bb = PolyUtil.Bounds(body);
        Assert.True(bb.SizeZ > 25, $"височина {bb.SizeZ}");
        T.AssertEq(0, bb.X, 1e-6);
        // отворът остава в основата
        Assert.False(PolyUtil.Inside(body, new Point3D(30, 20, 1)));
        Assert.True(PolyUtil.Inside(body, new Point3D(10, 20, 1)));
    }

    [Fact]
    public void DrawnFlatErrors()
    {
        var d = new CadDocument();
        Assert.Throws<InvalidOperationException>(() => SheetFeature.FromDrawing(d.Entities, n => d.Layers.First(l => l.Name == n), out _));
        var f = new SheetFeature
        {
            Loops = { new List<Point> { new(0, 0), new(50, 0), new(50, 20), new(0, 20) } },
            Lines = { new SheetBendLine { A = new Point(60, 0), B = new Point(60, 20) } },
            Angles = { 90 },
        };
        Assert.Contains("не пресича", Assert.Throws<InvalidOperationException>(() => f.Build()).Message);
    }

    [Fact]
    public void FlatEntitiesForLaser()
    {
        var f = new SheetFeature { LegsText = "30; 100; 30", AnglesText = "90; -45", Thickness = 2, Radius = 2 };
        var ents = f.FlatEntities(new Point(200, 0));
        var poly = Assert.Single(ents.OfType<PolylineEntity>());
        Assert.True(poly.Closed);
        Assert.Equal(200, poly.Points.Min(p => p.X), 9);
        var lines = ents.OfType<LineEntity>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(SheetMetal.BendLayer, l.Layer));
        var texts = ents.OfType<TextEntity>().ToList();
        Assert.Contains(texts, t => t.Text == "нагоре 90° R2");
        Assert.Contains(texts, t => t.Text == "надолу 45° R2");
        // при DXF за лазер огъвките не се режат и не се гравират
        Assert.All(ents.Where(e => e.Layer == SheetMetal.BendLayer), e => Assert.Null(DxfExporter.LaserLayer(e)));
        Assert.Equal(DxfExportOptions.CutLayer, DxfExporter.LaserLayer(poly));
    }

    [Fact]
    public void BendLabelStaysOnThePart()
    {
        var f = new SheetFeature { LegsText = "50; 30", AnglesText = "90", Width = 40, Thickness = 2, Radius = 2 };
        var ents = f.FlatEntities(new Point(0, 0));
        var line = Assert.Single(ents.OfType<LineEntity>());
        var text = Assert.Single(ents.OfType<TextEntity>());
        T.AssertEq(90, text.Angle, 1e-9);
        Assert.InRange(text.Position.Y, 0, 40 * 0.2);                 // от началото на линията
        Assert.True(text.Height * 9 < 40, $"височина {text.Height}"); // целият надпис се побира по ширината
        Assert.True(Math.Abs(text.Position.X - line.P1.X) < 3);
    }

    [Fact]
    public void LockMessagePointsToHistory()
    {
        var p = new FeaturePart();
        p.Features.Add(new SheetFeature { LegsText = "50; 30", AnglesText = "90" });
        Assert.Contains("История", DriveDims.NotEditable(p));
        var b = FeaturePart.FromSolid(new BoxSolid());
        b.Features.Add(new BendFeature { At = 25 });
        Assert.Contains("История", DriveDims.NotEditable(b) ?? "История");   // кутията може да има водещи размери
    }

    [Fact]
    public void SavedAndReloaded()
    {
        var p = new FeaturePart { Name = "Г-профил" };
        p.Features.Add(new SheetFeature { Name = "Ламарина 1", LegsText = "50; 30", AnglesText = "90", Thickness = 3, Radius = 4 });
        double v = PolyUtil.Volume(p.Evaluate().Body);
        var doc = new CadDocument();
        doc.Solids.Add(p);
        var back = CadDocument.FromJson(doc.ToJson());
        var bp = Assert.IsType<FeaturePart>(Assert.Single(back.Solids));
        var sf = Assert.IsType<SheetFeature>(Assert.Single(bp.Features));
        Assert.Equal("50; 30", sf.LegsText);
        Assert.Equal(new List<double> { 90 }, sf.Angles);
        T.AssertEq(v, PolyUtil.Volume(bp.Evaluate().Body), 1e-9);
    }

    [Fact]
    public void HoleAfterSheetWorks()
    {
        var p = new FeaturePart();
        p.Features.Add(new SheetFeature { LegsText = "50; 30", AnglesText = "90", Thickness = 2, Radius = 2, Width = 40 });
        double v0 = PolyUtil.Volume(p.Evaluate().Body);
        var hole = new HoleFeature { Size = MetricSize.M6, ThroughAll = true, Spots = { new HoleSpot { P = new Point3D(20, 20, 2), N = new Vector3D(0, 0, 1) } } };
        p.Features.Add(hole);
        double v1 = PolyUtil.Volume(p.Evaluate().Body);
        Assert.Null(hole.Error);
        Assert.True(v0 - v1 > 30);
    }
}
