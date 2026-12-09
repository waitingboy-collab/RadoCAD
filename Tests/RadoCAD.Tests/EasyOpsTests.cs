using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.45: отвор с един бутон (диалог + подредба), резба върху отвор/вал, ребро във вътрешен ъгъл.</summary>
[Collection("FeatureCache")]
public class EasyOpsTests
{
    static FeaturePart Box(double w = 100, double d = 60, double h = 20) => FeaturePart.FromSolid(new BoxSolid { Width = w, Depth = d, Height = h });
    static bool In(FeaturePart p, double x, double y, double z) => PolyUtil.Inside(p.Evaluate().Body, new Point3D(x, y, z));
    static HoleSpot Top(double x, double y, double z = 20) => new() { P = new Point3D(x, y, z), N = new Vector3D(0, 0, 1) };

    static void NoErrors(FeaturePart p)
    {
        p.Evaluate();
        foreach (var f in p.Features) Assert.True(f.Error == null, $"{f.Name}: {f.Error}");
    }

    [Fact]
    public void HoleSpec_Types_And_Validation()
    {
        Assert.Equal(HoleType.Simple, new HoleSpec().Type);
        Assert.Equal(HoleType.Tapped, new HoleSpec { Thread = true }.Type);
        Assert.Equal(HoleType.Counterbore, new HoleSpec { Head = HoleHead.Counterbore }.Type);
        Assert.Equal(HoleType.Countersink, new HoleSpec { Head = HoleHead.Countersink }.Type);
        Assert.NotNull(new HoleSpec { Thread = true, Head = HoleHead.Counterbore }.Validate());
        Assert.NotNull(new HoleSpec { Through = false, Depth = 0 }.Validate());
        Assert.Null(new HoleSpec { Through = false, Depth = 8 }.Validate());

        var h = new HoleFeature { Size = MetricSize.M8, Diameter = 9.5 };
        var s = HoleSpec.From(h);
        s.Size = MetricSize.M10; s.Thread = true; s.Through = false; s.Depth = 15;
        s.ApplyTo(h);
        Assert.Equal(HoleType.Tapped, h.Type);
        Assert.Equal(MetricSize.M10, h.Size);
        Assert.False(h.ThroughAll);
        T.AssertEq(0, h.Diameter);                                  // собственият диаметър отпада при смяна
        T.AssertEq(15, h.Depth);
    }

    /// <summary>Проверката от заданието: 4×M5 с резба на една стена — едно щракване + „4 в ъглите“.</summary>
    [Fact]
    public void FourM5_Threaded_InCorners()
    {
        var p = Box();
        var spec = new HoleSpec { Size = MetricSize.M5, Thread = true, Layout = HoleLayout.Corners, Inset = 10 };
        var spots = HoleWizard.Spots(p.Evaluate().Body, new() { Top(40, 30) }, spec, out var err);
        Assert.Null(err);
        Assert.Equal(4, spots!.Count);
        foreach (var (x, y) in new[] { (10.0, 10.0), (90.0, 10.0), (90.0, 50.0), (10.0, 50.0) })
            Assert.Contains(spots, s => (s.P - new Point3D(x, y, 20)).Length < 1e-6 && s.N.Z > 0.999);
        var h = HoleWizard.Make(spec, spots);
        h.Name = "Отвор 1";
        p.Features.Add(h);
        NoErrors(p);
        Assert.Equal(4, p.Threads().Count);
        Assert.All(p.Threads(), t => { T.AssertEq(5, t.Major); T.AssertEq(4.2, t.Minor); Assert.False(t.External); });
        Assert.False(In(p, 10 + 2.0, 10, 10));                     // свредло Ø4.2
        Assert.True(In(p, 10 + 2.4, 10, 10));
        Assert.False(In(p, 90, 50 - 2.0, 1));                      // през цялата стена

        // редакция с двоен клик: всички 4 стават M6
        var d = DriveDims.Dims(p).Single(x => x.IsHole);
        Assert.Equal("4× M5", d.Dim.Text);
        Assert.Null(DriveDims.Apply(p, d, "M6"));
        Assert.Equal(MetricSize.M6, h.Size);
        Assert.All(p.Threads(), t => T.AssertEq(6, t.Major));
    }

    [Fact]
    public void Layout_Center_And_Errors()
    {
        var p = Box(100, 60, 20);
        var body = p.Evaluate().Body;
        var c = HoleWizard.Spots(body, new() { Top(5, 5) }, new HoleSpec { Layout = HoleLayout.Center }, out var err);
        Assert.Null(err);
        T.AssertEq(0, (c!.Single().P - new Point3D(50, 30, 20)).Length, 1e-6);

        Assert.Null(HoleWizard.Spots(body, new() { Top(5, 5) }, new HoleSpec { Size = MetricSize.M10, Head = HoleHead.Counterbore, Layout = HoleLayout.Corners, Inset = 5 }, out err));
        Assert.Contains("твърде малко", err);
        var small = Box(20, 20, 10).Evaluate().Body;
        Assert.Null(HoleWizard.Spots(small, new() { Top(10, 10, 10) }, new HoleSpec { Size = MetricSize.M5, Layout = HoleLayout.Corners, Inset = 8 }, out err));
        Assert.Contains("твърде малка", err);

        // „Където щракнах“ — точно щракнатите
        var two = HoleWizard.Spots(body, new() { Top(20, 20), Top(70, 40) }, new HoleSpec(), out err);
        Assert.Equal(2, two!.Count);
    }

    [Fact]
    public void Thread_OnShaft_External()
    {
        var p = FeaturePart.FromSolid(new CylinderSolid { Radius = 5, Height = 30 });
        var c = ThreadTool.Pick(p, new Point3D(5, 0, 15), 1);
        Assert.NotNull(c);
        Assert.False(c!.IsHole);
        var th = ThreadTool.Make(p.Evaluate().Body, c);
        Assert.Equal(ThreadKind.External, th.Type);
        Assert.Equal(MetricSize.M10, th.Size);
        T.AssertEq(30, th.FullLength, 1e-3);
        Assert.True(Math.Abs(th.P.Z - 30) < 1e-3 || Math.Abs(th.P.Z) < 1e-3);
        T.AssertEq(15, (th.P + th.N * 15).Z, 1e-3);                // посоката е навътре по оста
        th.Name = "Резба 1"; th.Length = 20;
        p.Features.Add(th);
        NoErrors(p);
        var t = Assert.Single(p.Threads());
        Assert.True(t.External);
        T.AssertEq(10, t.Major);
        T.AssertEq(10 - 1.22687 * 1.5, t.Minor, 1e-3);
        T.AssertEq(20, t.Length);
        // Ø10 вал не става M12
        th.Size = MetricSize.M12;
        p.Evaluate();
        Assert.NotNull(th.Error);
        // двоен клик върху размера на резбата
        th.Size = MetricSize.M10;
        var d = DriveDims.Dims(p).Single(x => x.IsSize);
        Assert.Equal("M10", d.EditText);
        Assert.NotNull(DriveDims.Apply(p, d, "M16"));               // не пасва → връща
        Assert.Equal(MetricSize.M10, th.Size);
        Assert.NotNull(DriveDims.Apply(p, d, "M7"));
        Assert.Null(DriveDims.Apply(p, DriveDims.Dims(p).Single(x => x.Prop == nameof(ThreadFeature.Length)), "25"));
        T.AssertEq(25, p.Threads()[0].Length);
    }

    [Fact]
    public void Thread_InPlainHole_Internal()
    {
        var mesh = Csg.SubtractSolids(new BoxSolid { Width = 40, Depth = 40, Height = 20 }, new List<Solid3D> { new CylinderSolid { Radius = 3.4, Height = 30, X = 20, Y = 20, Z = -5 } });
        var p = FeaturePart.FromSolid(mesh);
        var c = ThreadTool.Pick(p, new Point3D(20 + 3.4, 20, 10), 0.5);
        Assert.NotNull(c);
        Assert.True(c!.IsHole);
        Assert.Null(ThreadTool.HoleOf(p, c));                       // не е от операция „Отвор“
        var th = ThreadTool.Make(p.Evaluate().Body, c);
        Assert.Equal(ThreadKind.Internal, th.Type);
        Assert.Equal(MetricSize.M8, th.Size);                       // Ø6.8 = свредло за M8
        Assert.Null(th.Check());
        th.Name = "Резба 1";
        p.Features.Add(th);
        NoErrors(p);
        var t = Assert.Single(p.Threads());
        T.AssertEq(8, t.Major);
        T.AssertEq(20, t.Length, 1e-3);
        th.Size = MetricSize.M6;                                    // Ø6.8 е по-голям от M6
        p.Evaluate();
        Assert.NotNull(th.Error);
    }

    [Fact]
    public void Thread_OnHoleFeature_ReusesHole()
    {
        var p = Box();
        var h = new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, Spots = { Top(50, 30) } };
        p.Features.Add(h);
        NoErrors(p);
        var c = ThreadTool.Pick(p, new Point3D(50 + 4.5, 30, 10), 0.5);
        Assert.NotNull(c);
        Assert.Same(h, ThreadTool.HoleOf(p, c!));
    }

    static FeaturePart LBracket() => FeaturePart.FromSolid(Csg.UnionSolids(new List<Solid3D>
    {
        new BoxSolid { Width = 100, Depth = 60, Height = 10 },
        new BoxSolid { Width = 10, Depth = 60, Height = 70 },
    }));

    [Fact]
    public void Rib_InInnerCorner()
    {
        var p = LBracket();
        double v0 = T.Volume(p);
        var rib = RibFeature.FromEdge(p.Evaluate().Body, new EdgeRef { A = new Point3D(10, 0, 10), B = new Point3D(10, 60, 10) }, out var err);
        Assert.Null(err);
        T.AssertEq(1, rib!.U1.X, 1e-9);                             // първото рамо — по дъното
        T.AssertEq(1, rib.U2.Z, 1e-9);
        T.AssertEq(30, rib.Leg1);
        rib.Name = "Ребро 1"; rib.Count = 2; rib.Thickness = 4;
        p.Features.Add(rib);
        NoErrors(p);
        T.AssertEq(v0 + 2 * 0.5 * 30 * 30 * 4, T.Volume(p), 5);
        Assert.True(In(p, 15, 15, 15));                             // в първото ребро (y = 15)
        Assert.True(In(p, 15, 45, 15));                             // във второто (y = 45)
        Assert.False(In(p, 15, 30, 15));                            // между тях
        Assert.False(In(p, 35, 15, 15));                            // извън триъгълника

        // двоен клик: рамото по дъното 30 → 40
        var d = DriveDims.Dims(p).Single(x => x.Prop == nameof(RibFeature.Leg1));
        Assert.Null(DriveDims.Apply(p, d, "40"));
        Assert.True(In(p, 40, 15, 12));
        // твърде много ребра → грешка, старото остава
        var cnt = new DriveDim { Feature = rib, Target = rib, Prop = nameof(RibFeature.Thickness), Label = "t", Dim = d.Dim };
        Assert.NotNull(DriveDims.Apply(p, cnt, "40"));
        T.AssertEq(4, rib.Thickness);
    }

    [Fact]
    public void Rib_OuterEdge_Rejected()
    {
        var p = LBracket();
        var body = p.Evaluate().Body;
        Assert.Null(RibFeature.FromEdge(body, new EdgeRef { A = new Point3D(0, 0, 70), B = new Point3D(0, 60, 70) }, out var err));
        Assert.Contains("външен", err);
        Assert.Null(RibFeature.FromEdge(body, new EdgeRef { Circle = true, C = new Point3D(), R = 3 }, out err));
        Assert.NotNull(err);
    }

    [Fact]
    public void NewFeatures_SaveLoad()
    {
        var p = LBracket();
        p.Features.Add(RibFeature.FromEdge(p.Evaluate().Body, new EdgeRef { A = new Point3D(10, 0, 10), B = new Point3D(10, 60, 10) }, out _)!);
        p.Features[^1].Name = "Ребро 1";
        p.Features.Add(new HoleFeature { Name = "Отвор 1", Type = HoleType.Tapped, Size = MetricSize.M5, Spots = { Top(50, 30, 10) } });
        var doc = new CadDocument();
        doc.Solids.Add(p);
        double v = T.Volume(p);
        var back = (FeaturePart)CadDocument.FromJson(doc.ToJson()).Solids[0];
        Assert.IsType<RibFeature>(back.Features[1]);
        T.AssertEq(v, T.Volume(back), 1e-6);

        var s = FeaturePart.FromSolid(new CylinderSolid { Radius = 5, Height = 30 });
        var th = ThreadTool.Make(s.Evaluate().Body, ThreadTool.Pick(s, new Point3D(5, 0, 10), 1)!);
        th.Name = "Резба 1";
        s.Features.Add(th);
        var d2 = new CadDocument(); d2.Solids.Add(s);
        var s2 = (FeaturePart)CadDocument.FromJson(d2.ToJson()).Solids[0];
        var t2 = Assert.IsType<ThreadFeature>(s2.Features[1]);
        Assert.Equal(ThreadKind.External, t2.Type);
        Assert.True(Assert.Single(s2.Threads()).External);
    }

    [Fact]
    public void ThreadMarks_External_ThinAtMinor()
    {
        var t = new CosmeticThread(new Point3D(0, 0, 30), new Vector3D(0, 0, -1), 10, 8.16, 20, true);
        var marks = ViewGenerator.ThreadMarks(new[] { t }, ViewKind.Top, new System.Windows.Vector(), "thin", "hidden");
        var arc = Assert.IsType<ArcEntity>(Assert.Single(marks));
        T.AssertEq(4.08, arc.Radius);
        var side = ViewGenerator.ThreadMarks(new[] { t }, ViewKind.Front, new System.Windows.Vector(), "thin", "hidden");
        Assert.All(side, e => Assert.Equal("thin", e.Layer));
    }
}
