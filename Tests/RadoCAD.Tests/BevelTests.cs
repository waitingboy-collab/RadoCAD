using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.31: конично колело и конична двойка.</summary>
[Collection("FeatureCache")]
public class BevelTests
{
    static FeaturePart Add(CadDocument doc, TemplateFeature t, Frame3D pose)
    {
        var p = Templates.Part(t);
        p.SetPose(pose);
        doc.Solids.Add(p);
        return p;
    }

    static List<Csg.Poly> Body(FeaturePart p)
    {
        var b = p.Evaluate().Body;
        Assert.True(p.Features[0].Error == null, p.Features[0].Error);
        return b;
    }

    static List<Csg.Poly> World(FeaturePart p) => PolyUtil.Transform(Body(p), Frame3D.From(p.GetTransform()));

    [Theory]
    [InlineData(20, 40, 0.0, false, 0.0)]
    [InlineData(20, 40, 12.0, true, 0.0)]
    [InlineData(40, 20, 20.0, true, 40.0)]
    [InlineData(17, 17, 0.0, false, 0.0)]
    public void Bevel_Body_Closed_Teeth_Taper(int z, int mate, double bore, bool key, double hub)
    {
        var g = new GearTemplate { Module = 3, Teeth = z, BevelMate = mate, Width = 18, BoreD = bore, Keyway = key, HubD = hub, HubLength = 15 };
        g.Width = Math.Min(18, Math.Floor(g.ConeDistance / 3));
        Assert.Null(g.Validate());
        var b = Body(Templates.Part(g));
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        Assert.True(PolyUtil.Volume(b) > 0);
        double zv = g.VirtualTeeth, rv = 3 * zv / 2, d = g.BevelAngle;
        T.AssertEq(z / Math.Cos(d), zv, 1e-12);
        // зъбът 0 е по +X: на делителния конус малко навътре от голямата страна — материал, във впадината — не
        foreach (double s in new[] { 0.97, 0.5 * (1 + (g.ConeDistance - g.Width) / g.ConeDistance) })
        {
            var tooth = Scale(g, g.BackCone(rv, 0), s);
            var space = Scale(g, g.BackCone(rv + 0.5, Math.PI / zv), s);
            Assert.True(PolyUtil.Inside(b, tooth), $"зъб при {s}");
            Assert.False(PolyUtil.Inside(b, space), $"впадина при {s}");
        }
        // извън зъбите към върха — празно
        Assert.False(PolyUtil.Inside(b, Scale(g, g.BackCone(rv, 0), 0.5)));
        T.AssertEq(3.0 * z + 6 * Math.Cos(d), g.TipD, 1e-9);
        Assert.True(g.Drawing().Count > 10);
        Assert.StartsWith("Конично колело", g.PartName());
    }

    static Point3D Scale(GearTemplate g, Point3D p, double k) => new(p.X * k, p.Y * k, g.ApexZ + (p.Z - g.ApexZ) * k);

    static (CadDocument Doc, FeaturePart P1, FeaturePart P2, GearTemplate G1, GearTemplate G2) Pair(int z1, int z2, double angle, double spin = 0)
    {
        var doc = new CadDocument();
        var g1 = new GearTemplate { Module = 2.5, Teeth = z1, Width = 14, BoreD = 0 };
        var p1 = Add(doc, g1, Frame3D.Identity);
        BevelPair.Adapt(g1, z2);
        g1.Turn = spin;
        p1.SetPose(Frame3D.AxisAngle(new Vector3D(0, 0, 1), spin));
        var g2 = BevelPair.Mate(g1, z2);
        g2.BoreD = 0;
        g2.MateAngle = angle;
        Assert.Null(g1.Validate());
        Assert.Null(g2.Validate());
        Assert.Null(GearPair.Check(g1, g2));
        var p2 = Add(doc, g2, GearPair.Pose(Frame3D.From(p1.GetTransform()), g1, g2));
        p1.Evaluate();
        return (doc, p1, p2, g1, g2);
    }

    static int Overlap(List<Csg.Poly> a, List<Csg.Poly> b, Point3D c, Vector3D e1, Vector3D e2, double half, double step)
    {
        int n = 0;
        for (double s = -half; s <= half + 1e-9; s += step)
            for (double t = -half; t <= half + 1e-9; t += step)
            {
                var p = c + e1 * s + e2 * t;
                if (PolyUtil.Inside(a, p) && PolyUtil.Inside(b, p)) n++;
            }
        return n;
    }

    [Theory]
    [InlineData(18, 36, 0.0, 0.0)]
    [InlineData(20, 30, 70.0, 0.3)]
    [InlineData(25, 25, -40.0, 0.0)]
    public void Bevel_Pair_Meshes(int z1, int z2, double angle, double spin)
    {
        var (doc, p1, p2, g1, g2) = Pair(z1, z2, angle, spin);
        T.AssertEq(Math.PI / 2, g1.BevelAngle + g2.BevelAngle, 1e-12);
        T.AssertEq(g1.ConeDistance, g2.ConeDistance, 1e-9);
        var f2 = Frame3D.From(p2.GetTransform());
        var ax1 = new Vector3D(0, 0, 1); var ax2 = f2.Rotate(new Vector3D(0, 0, 1));
        T.AssertEq(0, Vector3D.DotProduct(ax1, ax2), 1e-9);                       // оси под 90°
        var apex1 = new Point3D(0, 0, g1.ApexZ); var apex2 = f2.Transform(new Point3D(0, 0, g2.ApexZ));
        T.AssertEq(0, (apex1 - apex2).Length, 1e-9);                               // общ връх
        // допирната образуваща: от върха към делителната точка в посоката angle
        double phi = angle * Math.PI / 180;
        var u = new Vector3D(Math.Cos(phi), Math.Sin(phi), 0);
        var pitch = new Point3D(0, 0, 0) + u * (g1.PitchD / 2);
        var gen = pitch - apex1; gen.Normalize();
        var tang = Vector3D.CrossProduct(ax1, u);
        var nrm = Vector3D.CrossProduct(gen, tang); nrm.Normalize();
        var b1 = World(p1); var b2 = World(p2);
        int ok = 0, bad = 0;
        var turned = PolyUtil.Transform(Body(p2), f2.Compose(Frame3D.AxisAngle(new Vector3D(0, 0, 1), Math.PI / g2.Teeth)));
        foreach (double s in new[] { 1.5, 7.0, 12.5 })   // от голямата страна навътре по образуващата
        {
            var c = pitch - gen * s;
            ok += Overlap(b1, b2, c, tang, nrm, 3.2, 0.25);
            bad += Overlap(b1, turned, c, tang, nrm, 3.2, 0.25);
        }
        Assert.True(ok == 0, $"застъпване {ok}");
        Assert.True(bad > 30, $"контрол {bad}");
    }

    [Fact]
    public void Bevel_Turns_By_Ratio_And_Stays_Linked()
    {
        var (doc, p1, p2, g1, g2) = Pair(16, 40, 0);
        var r = GearLoads.Ratios(doc, p1, 1, 0);
        T.AssertEq(16.0 / 40, Math.Abs(r[p2]), 1e-6);
        // смяна на зъбите на следващото → водещото взема новото „насрещно“, двойката пак зацепва
        g2.Teeth = 32;
        var changed = Templates.Sync(doc, g2);
        Assert.Contains(p1, changed);
        Assert.Equal(32, g1.BevelMate);
        Assert.Null(GearPair.Check(g1, g2));
        T.AssertEq(0.5, Math.Abs(GearLoads.Ratios(doc, p1, 1, 0)[p2]), 1e-6);
        // смяна на насрещното на водещото → следващото сменя зъбите си
        g1.BevelMate = 24;
        Templates.Sync(doc, g1);
        Assert.Equal(24, g2.Teeth);
        Assert.Equal(16, g2.BevelMate);
        Assert.Null(GearPair.Check(g1, g2));
        // смяна на модула → и двете, общ връх
        g1.Module = 3;
        Templates.Sync(doc, g1);
        T.AssertEq(3, g2.Module, 1e-12);
        var f2 = Frame3D.From(p2.GetTransform());
        T.AssertEq(0, (new Point3D(0, 0, g1.ApexZ) - f2.Transform(new Point3D(0, 0, g2.ApexZ))).Length, 1e-9);
        Assert.Empty(Templates.FollowAll(doc));
        // смесено с цилиндрично — не се зацепва
        Assert.NotNull(GearPair.Check(g1, new GearTemplate { Module = 3, Teeth = 24 }));
    }

    [Fact]
    public void Bevel_Load_Uses_Mean_Diameter()
    {
        var (doc, p1, p2, g1, g2) = Pair(20, 40, 0);
        var rep = GearLoads.Compute(doc, p1, PlanetMode.CarrierFixed, 2, 1000, 0.98, 150);
        var m = Assert.Single(rep.Meshes);
        double w1 = 1000 * 2 * Math.PI / 60, v = w1 * g1.MeanD / 2000, ft = 2000 / v;
        T.AssertEq(ft, m.Ft, 1e-6);
        double a = 20 * Math.PI / 180;
        T.AssertEq(ft * Math.Tan(a) * Math.Cos(g1.BevelAngle), m.Fr, 1e-6);
        T.AssertEq(ft * Math.Tan(a) * Math.Sin(g1.BevelAngle), m.Fa, 1e-6);
        T.AssertEq(ft / (g1.Width * g1.MeanModule * GearLoads.LewisY(g1.VirtualTeeth)), m.SigmaA, 1e-6);
        T.AssertEq(500, Math.Abs(rep.Parts.Single(p => p.Part == p2).Rpm), 1e-3);
    }
}
