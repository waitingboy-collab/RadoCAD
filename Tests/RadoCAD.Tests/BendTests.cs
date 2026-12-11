using System.Text;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.57: огъване на тяло (BEND).</summary>
public class BendTests
{
    // пластина 100 (X) × 20 (Y) × 2 (Z), линия на огъване при X = 50
    static FeaturePart Plate() => FeaturePart.FromSolid(new BoxSolid { Width = 100, Depth = 20, Height = 2 });

    static (FeaturePart P, BendFeature B, List<Csg.Poly> Body) Bend(double angle, BendSide side = BendSide.After, double r = 2, double k = 0.5)
    {
        var p = Plate();
        var b = new BendFeature { Along = Axis3.X, Toward = Axis3.Z, At = 50, Angle = angle, Radius = r, K = k, Side = side };
        p.Features.Add(b);
        var body = p.Evaluate().Body;
        Assert.Null(b.Error);
        return (p, b, body);
    }

    static void Closed(List<Csg.Poly> body) => Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));

    [Fact]
    public void Bend90_GeometryMatchesNeutralLayer()
    {
        var (_, _, body) = Bend(90);
        Closed(body);
        // rn = R + K·t = 3, дъга = 3·π/2; опашката = 50 − дъгата, по Z от оста (z = 4) нагоре
        double arc = Bender.ArcLength(2, 0.5, 2, 90);
        T.AssertEq(3 * Math.PI / 2, arc, 1e-12);
        var bb = PolyUtil.Bounds(body);
        T.AssertEq(0, bb.X, 1e-6);
        T.AssertEq(54, bb.X + bb.SizeX, 1e-6);          // външната страна: 50 + R + t
        T.AssertEq(0, bb.Z, 1e-6);
        T.AssertEq(4 + (50 - arc), bb.Z + bb.SizeZ, 1e-6);
        T.AssertEq(20, bb.SizeY, 1e-9);
        // при K = 0,5 обемът се запазва (до хордите на филийките)
        T.AssertEq(4000, PolyUtil.Volume(body), 0.5);
    }

    [Fact]
    public void NegativeAngleAndBeforeSideBendTheOtherWay()
    {
        var down = PolyUtil.Bounds(Bend(-90).Body);
        T.AssertEq(2, down.Z + down.SizeZ, 1e-6);        // горната стена остава
        Assert.True(down.Z < -40);                       // опашката е надолу

        var (_, _, before) = Bend(90, BendSide.Before);
        Closed(before);
        var bb = PolyUtil.Bounds(before);
        T.AssertEq(46, bb.X, 1e-6);                      // огъната е лявата половина
        T.AssertEq(100, bb.X + bb.SizeX, 1e-6);
        Assert.True(bb.Z + bb.SizeZ > 40);
    }

    [Fact]
    public void Bend180_MakesU()
    {
        var (_, _, body) = Bend(180);
        Closed(body);
        var bb = PolyUtil.Bounds(body);
        T.AssertEq(0, bb.Z, 1e-6);
        T.AssertEq(8, bb.Z + bb.SizeZ, 1e-6);            // 2 + 2R + 2
        // между двете рамена има хлабина 2R = 4: точката (20, 10, 4) е извън, (20, 10, 1) и (20, 10, 7) — вътре
        Assert.False(PolyUtil.Inside(body, new Point3D(20, 10, 4)));
        Assert.True(PolyUtil.Inside(body, new Point3D(20, 10, 1)));
        Assert.True(PolyUtil.Inside(body, new Point3D(20, 10, 7)));
    }

    [Fact]
    public void ArcIsSmoothEnough()
    {
        var (_, _, body) = Bend(90);
        // всички върхове от огъвката са между R и R + t от оста (x = 50, z = 4)
        foreach (var v in body.SelectMany(p => p.V).Where(v => v.P.X > 50 + 1e-6 && v.P.Z < 4 - 1e-6))
        {
            double d = Math.Sqrt((v.P.X - 50) * (v.P.X - 50) + (v.P.Z - 4) * (v.P.Z - 4));
            Assert.InRange(d, 2 - 1e-6, 4 + 1e-6);
        }
        int slices = body.SelectMany(p => p.V).Where(v => v.P.X > 50 + 1e-6 && v.P.Z < 4 - 1e-6).Select(v => Math.Round(v.P.X, 4)).Distinct().Count();
        Assert.True(slices >= 30 / 2, $"филийки: {slices}");
    }

    [Fact]
    public void Errors()
    {
        var p = Plate();
        var outside = new BendFeature { Along = Axis3.X, Toward = Axis3.Z, At = 150 };
        p.Features.Add(outside);
        p.Evaluate();
        Assert.Contains("извън тялото", outside.Error);

        var body = PolyUtil.FromSolid(new BoxSolid { Width = 100, Depth = 20, Height = 2 }, Frame3D.Identity);
        Assert.Throws<InvalidOperationException>(() => Bender.Apply(body, Axis3.X, Axis3.X, 50, 2, 90, 0.5, BendSide.After));
        Assert.Throws<InvalidOperationException>(() => Bender.Apply(body, Axis3.X, Axis3.Z, 50, 0, 90, 0.5, BendSide.After));
        Assert.Throws<InvalidOperationException>(() => Bender.Apply(body, Axis3.X, Axis3.Z, 50, 2, 0, 0.5, BendSide.After));
        Assert.Throws<InvalidOperationException>(() => Bender.Apply(body, Axis3.X, Axis3.Z, 50, 2, 90, 1.5, BendSide.After));
    }

    [Fact]
    public void SuggestPicksLongestAndThinnest()
    {
        var body = PolyUtil.FromSolid(new BoxSolid { Width = 20, Depth = 120, Height = 3 }, Frame3D.Identity);
        var f = BendFeature.Suggest(body);
        Assert.Equal(Axis3.Y, f.Along);
        Assert.Equal(Axis3.Z, f.Toward);
        T.AssertEq(60, f.At, 1e-9);
        T.AssertEq(3, f.Radius, 1e-9);
    }

    [Fact]
    public void SavedAndReloaded()
    {
        var (p, _, body) = Bend(45, r: 5, k: 0.4);
        var doc = new CadDocument();
        doc.Solids.Add(p);
        var back = CadDocument.FromJson(doc.ToJson());
        var bp = Assert.IsType<FeaturePart>(Assert.Single(back.Solids));
        var bf = Assert.IsType<BendFeature>(bp.Features[^1]);
        Assert.Equal(45, bf.Angle); Assert.Equal(5, bf.Radius); Assert.Equal(0.4, bf.K);
        T.AssertEq(PolyUtil.Volume(body), PolyUtil.Volume(bp.Evaluate().Body), 1e-9);
    }

    [Fact]
    public void HoleAfterBendCutsTheBentFlange()
    {
        var (p, _, body) = Bend(90);
        double v0 = PolyUtil.Volume(body);
        // външната стена на опашката е при x = 54, нормала +X
        var hole = new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new Point3D(54, 10, 30), N = new Vector3D(1, 0, 0) } } };
        p.Features.Add(hole);
        var after = p.Evaluate().Body;
        Assert.Null(hole.Error);
        Assert.True(v0 - PolyUtil.Volume(after) > 50, $"обем {v0} → {PolyUtil.Volume(after)}");
        Assert.False(PolyUtil.Inside(after, new Point3D(53, 10, 30)));
    }

    [Fact]
    public void StlBodyCanBeBent()
    {
        // внесен STL: пластина 80×10×2 от 12 триъгълника
        var sb = new StringBuilder("solid p\n");
        void Tri(double[] a, double[] b, double[] c)
        {
            sb.Append("facet normal 0 0 0\nouter loop\n");
            foreach (var q in new[] { a, b, c }) sb.Append($"vertex {q[0]} {q[1]} {q[2]}\n");
            sb.Append("endloop\nendfacet\n");
        }
        double[] P(int x, int y, int z) => new double[] { x * 80, y * 10, z * 2 };
        void Quad(double[] a, double[] b, double[] c, double[] d) { Tri(a, b, c); Tri(a, c, d); }
        Quad(P(0,0,0), P(0,1,0), P(1,1,0), P(1,0,0));
        Quad(P(0,0,1), P(1,0,1), P(1,1,1), P(0,1,1));
        Quad(P(0,0,0), P(1,0,0), P(1,0,1), P(0,0,1));
        Quad(P(0,1,0), P(0,1,1), P(1,1,1), P(1,1,0));
        Quad(P(0,0,0), P(0,0,1), P(0,1,1), P(0,1,0));
        Quad(P(1,0,0), P(1,1,0), P(1,1,1), P(1,0,1));
        sb.Append("endsolid p\n");
        var stl = StlReader.Read(new MemoryStream(Encoding.ASCII.GetBytes(sb.ToString())));

        var p = FeaturePart.FromSolid(stl);
        var bf = BendFeature.Suggest(p.Evaluate().Body);
        Assert.Equal(Axis3.X, bf.Along); Assert.Equal(Axis3.Z, bf.Toward);
        bf.Angle = 90;
        p.Features.Add(bf);
        var body = p.Evaluate().Body;
        Assert.Null(bf.Error);
        Closed(body);
        var bb = PolyUtil.Bounds(body);
        Assert.True(bb.SizeZ > 30, $"височина {bb.SizeZ}");
        T.AssertEq(1600, PolyUtil.Volume(body), 0.5);
    }
}
