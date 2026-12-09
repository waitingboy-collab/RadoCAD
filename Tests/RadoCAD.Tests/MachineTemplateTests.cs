using System.Diagnostics;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.20: зъбно колело (право/косозъбо), матрици за пелети (пръстеновидна/плоска) и G-код за C ос.</summary>
[Collection("FeatureCache")]
public class MachineTemplateTests
{
    static List<Csg.Poly> Body(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var p = Templates.Part(t);
        var body = p.Evaluate().Body;
        Assert.True(t.Error == null, t.Error);
        return body;
    }

    static void Closed(List<Csg.Poly> body)
        => Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));

    [Fact]
    public void Gear_Spur_Dimensions_And_Volume()
    {
        var g = new GearTemplate { Module = 2, Teeth = 30, Width = 20, BoreD = 20, Keyway = true };
        T.AssertEq(60, g.PitchD);
        T.AssertEq(64, g.TipD);
        T.AssertEq(55, g.RootD);
        var body = Body(g);
        Closed(body);
        var b = PolyUtil.Bounds(body);
        T.AssertEq(20, b.SizeZ, 1e-6);
        Assert.InRange(b.SizeX, 63, 64.01);
        // обемът — между кръга на петите и върховете, без отвора
        double vol = PolyUtil.Volume(body);
        double bore = Math.PI * 100 + 6 * 2.8;
        Assert.InRange(vol, (Math.PI * 27.5 * 27.5 - bore) * 20, (Math.PI * 32 * 32 - bore) * 20);
        // приблизително: площта на зъбния венец ≈ π·r² на делителната окръжност
        T.AssertEq(Math.PI * 30 * 30 * 20 - bore * 20, vol, Math.PI * 30 * 30 * 20 * 0.03);
        Assert.False(PolyUtil.Inside(body, new Point3D(0, 0, 10)));          // отворът
        Assert.True(PolyUtil.Inside(body, new Point3D(20, 0.3, 10)));         // венецът
        Assert.Contains(g.Drawing(), e => e is TextEntity t && t.Text.Contains("z = 30"));
    }

    [Fact]
    public void Gear_Helical_Twists()
    {
        var g = new GearTemplate { Module = 3, Teeth = 20, HelixAngle = 15, Width = 30, BoreD = 0 };
        T.AssertEq(3 / Math.Cos(15 * Math.PI / 180) * 20, g.PitchD, 1e-9);
        var body = Body(g);
        Closed(body);
        Assert.True(g.Twist > 0);
        Assert.True(PolyUtil.Volume(body) > 0);
        Assert.Contains("Косозъбо", g.PartName());
    }

    [Fact]
    public void Gear_Validation_And_Keys()
    {
        Assert.NotNull(new GearTemplate { Teeth = 3 }.Validate());
        Assert.NotNull(new GearTemplate { Module = 1, Teeth = 20, BoreD = 18 }.Validate());   // венецът е твърде тънък
        Assert.NotNull(new GearTemplate { ProfileShift = 1.5, Teeth = 8 }.Validate());         // заострени зъби
        Assert.Equal((8.0, 3.3), GearTemplate.KeyFor(25));
        Assert.Equal((14.0, 3.8), GearTemplate.KeyFor(50));
        Assert.Null(GearTemplate.KeyFor(5));
    }

    [Fact]
    public void RingDie_Is_Closed_With_All_Holes()
    {
        var d = new RingDieTemplate { InnerD = 200, OuterD = 260, Width = 60, RowCount = 3, RowPitch = 12, PerRow = 40, Staggered = true, HoleSegments = 8 };
        var sw = Stopwatch.StartNew();
        var body = Body(d);
        Closed(body);
        Assert.Equal(120, PelletDie.HoleCount(d));
        var b = PolyUtil.Bounds(body);
        T.AssertEq(260, b.SizeX, 0.5);
        T.AssertEq(60, b.SizeZ, 1e-6);
        // плътният пръстен минус отворите (приблизително: сегментите на отворите са 8-ъгълници)
        double ring = Math.PI * (130 * 130 - 100 * 100) * 60;
        double vol = PolyUtil.Volume(body);
        Assert.InRange(vol, ring * 0.9, ring * 0.999);
        // отвор от първия ред лежи на ъгъл 0 при Z на реда; вторият ред — с половин стъпка
        var rows = d.Rows();
        Assert.False(PolyUtil.Inside(body, new Point3D(115, 0, rows[0].Pos)));
        Assert.True(PolyUtil.Inside(body, new Point3D(115, 0, rows[1].Pos)));
        Assert.Equal(4.5, rows[1].StartDeg, 6);
        Assert.True(sw.ElapsedMilliseconds < 20000, $"твърде бавно: {sw.ElapsedMilliseconds} мс");
    }

    [Fact]
    public void RingDie_Default_Builds_Fast()
    {
        var d = new RingDieTemplate();
        var sw = Stopwatch.StartNew();
        var body = Body(d);
        Assert.Equal(576, PelletDie.HoleCount(d));
        Closed(body);
        Assert.True(sw.ElapsedMilliseconds < 20000, $"твърде бавно: {sw.ElapsedMilliseconds} мс");
        T.AssertEq(25.4, PelletDie.WorkLength(d), 0.05);
        Assert.Contains("компресия", d.Summary());
    }

    [Fact]
    public void RingDie_Without_Cone_And_Relief()
    {
        var d = new RingDieTemplate { InletD = 0, ReliefD = 0, RowCount = 2, PerRow = 30, HoleSegments = 8 };
        Closed(Body(d));
        T.AssertEq(40, PelletDie.WorkLength(d), 1e-9);
    }

    [Fact]
    public void RingDie_Validation()
    {
        Assert.NotNull(new RingDieTemplate { PerRow = 200 }.Validate());          // не се побират отвътре
        Assert.NotNull(new RingDieTemplate { RowPitch = 7 }.Validate());          // редовете се застъпват
        Assert.NotNull(new RingDieTemplate { RowCount = 20 }.Validate());         // не се побират в ширината
        Assert.NotNull(new RingDieTemplate { ReliefDepth = 40 }.Validate());      // няма работна дължина
    }

    [Fact]
    public void FlatDie_Is_Closed()
    {
        var d = new FlatDieTemplate { OuterD = 200, CenterD = 40, Thickness = 30, FirstRowD = 80, RowCount = 4, RowPitch = 11, HolePitch = 11, HoleSegments = 8 };
        var body = Body(d);
        Closed(body);
        var rows = d.Rows();
        Assert.Equal((int)Math.Floor(Math.PI * 80 / 11), rows[0].Count);
        Assert.True(rows[1].Count > rows[0].Count);
        var b = PolyUtil.Bounds(body);
        T.AssertEq(30, b.SizeZ, 1e-6);
        Assert.False(PolyUtil.Inside(body, new Point3D(40, 0, 15)));   // отвор от първия ред
        Assert.False(PolyUtil.Inside(body, new Point3D(0, 0, 15)));    // централният отвор
        Assert.True(PolyUtil.Inside(body, new Point3D(95, 0.5, 15)));   // ръбът
        Assert.NotEmpty(d.Drawing());
    }

    [Fact]
    public void FlatDie_Default_Builds()
    {
        var d = new FlatDieTemplate();
        Closed(Body(d));
        Assert.True(PelletDie.HoleCount(d) > 300);
    }

    [Fact]
    public void Gcode_Ring_Has_Every_Hole()
    {
        var d = new RingDieTemplate { RowCount = 2, PerRow = 36 };
        var o = CAxisOptions.For(d);
        Assert.Equal(MachineAxis.X, o.DrillAxis);
        var g = CAxisGcode.Generate(d, o);
        var lines = g.Split('\n');
        // три операции × 72 отвора
        Assert.Equal(3 * 72, lines.Count(l => l.StartsWith("G83 ")));
        Assert.Equal(3 * 72, lines.Count(l => l.StartsWith("G0 C")));
        Assert.Contains("G0 C10.0", lines);
        Assert.Contains("G0 C5.0", lines);           // вторият ред е изместен с половин стъпка
        Assert.Contains("G83 X122.2 R167.0 Q3.0 F80.0", lines);   // Ø6 от R165+2 до R125−1,8−1
        Assert.All(g, ch => Assert.True(ch < 128, $"не-ASCII знак: {ch}"));
        Assert.StartsWith("%", g);
        Assert.Contains("M30", g);
    }

    [Fact]
    public void Gcode_Flat_Explicit_Lathe()
    {
        var d = new FlatDieTemplate { RowCount = 1 };
        var o = CAxisOptions.For(d);
        o.Cycle = DrillCycle.Explicit;
        o.Lathe = true;
        o.ToolRelief = 0; o.ToolCone = 0;
        var g = CAxisGcode.Generate(d, o);
        var lines = g.Split('\n');
        int n = d.Rows()[0].Count;
        Assert.Contains("G0 X120.0", lines);                       // Ø на реда (X в диаметър)
        Assert.Contains("T0101", lines);
        Assert.Equal(n, lines.Count(l => l.StartsWith("G1 Z-42.8")));   // до −(40 + 1,8 + 1)
        Assert.DoesNotContain(lines, l => l.StartsWith("G8"));
    }

    [Fact]
    public void Templates_RoundTrip_Through_Json()
    {
        var doc = new CadDocument();
        foreach (var t in new TemplateFeature[] { new GearTemplate { Teeth = 41 }, new RingDieTemplate { PerRow = 50 }, new FlatDieTemplate { RowCount = 3 } })
            doc.Solids.Add(Templates.Part(t));
        var back = CadDocument.Clone(doc);
        var kinds = back.Solids.OfType<FeaturePart>().Select(p => p.Features[0]).ToList();
        Assert.Equal(41, Assert.IsType<GearTemplate>(kinds[0]).Teeth);
        Assert.Equal(50, Assert.IsType<RingDieTemplate>(kinds[1]).PerRow);
        Assert.Equal(3, Assert.IsType<FlatDieTemplate>(kinds[2]).RowCount);
    }
}

