using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.30: червяк и червячна предавка.</summary>
[Collection("FeatureCache")]
public class WormTests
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
    [InlineData(1, 0.0)]
    [InlineData(2, 12.0)]
    [InlineData(4, 0.0)]
    public void Worm_Body_Closed_And_Thread(int starts, double shaft)
    {
        var w = new WormTemplate { Module = 2, Starts = starts, Q = 10, Length = 30, ShaftD = shaft, ShaftLength = 15 };
        Assert.Null(w.Validate());
        var p = Templates.Part(w);
        var b = Body(p);
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        double v = PolyUtil.Volume(b), sh = shaft > 0 ? 2 * Math.PI * 36 * 15 : 0;
        Assert.InRange(v - sh, Math.PI * Math.Pow(w.RootD / 2, 2) * 30, Math.PI * Math.Pow(w.TipD / 2, 2) * 30);
        // при z = 0, ъгъл 0: резбата (връх) е при u = 0 → радиус ra; половин стъпка нататък — впадина
        Assert.True(PolyUtil.Inside(b, new Point3D(w.TipD / 2 - 0.3, 0, w.AxialPitch * 2 + 0.01)));
        Assert.False(PolyUtil.Inside(b, new Point3D(w.TipD / 2 - 0.3, 0, w.AxialPitch * 2.5)));
        // дясна резба: завъртане с φ мести резбата с +pz·φ/2π
        double phi = 0.5, z = w.AxialPitch * 2 + w.Lead * phi / (2 * Math.PI);
        Assert.True(PolyUtil.Inside(b, new Point3D((w.TipD / 2 - 0.3) * Math.Cos(phi), (w.TipD / 2 - 0.3) * Math.Sin(phi), z)));
        T.AssertEq(Math.Atan(starts / 10.0), w.LeadAngle, 1e-12);
    }

    static (CadDocument Doc, FeaturePart Wheel, FeaturePart Worm, GearTemplate G, WormTemplate W) Pair(int z2, int starts, double angle, bool left = false)
    {
        var doc = new CadDocument();
        var g = new GearTemplate { Module = 2, Teeth = z2, Width = 16, BoreD = 0 };
        var pg = Add(doc, g, Frame3D.Identity);
        var w = WormPair.For(g, starts, 10);
        w.LeftHand = left;
        WormPair.AdaptWheel(w, g);
        w.MateAngle = angle;
        Assert.Null(g.Validate());
        Assert.Null(WormPair.Check(g, w));
        var pw = Add(doc, w, WormPair.Pose(Frame3D.From(pg.GetTransform()), g, w));
        pg.Evaluate();
        return (doc, pg, pw, g, w);
    }

    static int Overlap(List<Csg.Poly> a, List<Csg.Poly> b, Point3D c, Vector3D e1, Vector3D e2, double half)
    {
        int n = 0;
        for (double s = -half; s <= half; s += 0.3)
            for (double t = -half; t <= half; t += 0.3)
            {
                var p = c + e1 * s + e2 * t;
                if (PolyUtil.Inside(a, p) && PolyUtil.Inside(b, p)) n++;
            }
        return n;
    }

    [Theory]
    [InlineData(30, 1, 0.0)]
    [InlineData(40, 2, 35.0)]
    [InlineData(30, 1, 0.0, true)]
    [InlineData(40, 2, -50.0, true)]
    public void Worm_Meshes_With_Wheel(int z2, int starts, double angle, bool left = false)
    {
        var (doc, pg, pw, g, w) = Pair(z2, starts, angle, left);
        Assert.Equal(left, g.HelixAngle < 0);
        T.AssertEq(2 * Math.Cos(w.LeadAngle), g.Module, 1e-9);
        T.AssertEq(2.0 * z2, g.PitchD, 1e-9);
        double a = WormPair.CenterDistance(g, w);
        T.AssertEq((2.0 * z2 + 20) / 2, a, 1e-9);
        var fw = Frame3D.From(pw.GetTransform());
        // оста на червяка: на разстояние a, по допирателната, по средата на ширината
        var axis = fw.Rotate(new Vector3D(0, 0, 1));
        double phi = angle * Math.PI / 180;
        T.AssertEq(0, Vector3D.DotProduct(axis, new Vector3D(Math.Cos(phi), Math.Sin(phi), 0)), 1e-9);
        var mid = fw.Transform(new Point3D(0, 0, w.Length / 2));
        T.AssertEq(a, Math.Sqrt(mid.X * mid.X + mid.Y * mid.Y), 1e-9);
        T.AssertEq(8, mid.Z, 1e-9);
        // в точката на допир — в средната равнина на колелото и в равнината през оста на червяка
        var gb = World(pg); var wb = World(pw);
        var u = new Vector3D(Math.Cos(phi), Math.Sin(phi), 0);
        var c = new Point3D(0, 0, 8) + u * (g.PitchD / 2);
        int ok = Overlap(gb, wb, c, axis, new Vector3D(0, 0, 1), 3);
        var turned = PolyUtil.Transform(Body(pw), fw.Compose(Frame3D.AxisAngle(new Vector3D(0, 0, 1), Math.PI / w.Starts)));
        int bad = Overlap(gb, turned, c, axis, new Vector3D(0, 0, 1), 3);
        Assert.True(ok == 0, $"застъпване {ok}");
        Assert.True(bad > 10 * Math.Max(1, ok), $"контрол {bad} / {ok}");
    }

    [Fact]
    public void Worm_Follows_Wheel_And_Turns_By_Ratio()
    {
        var (doc, pg, pw, g, w) = Pair(30, 2, 0);
        var r = GearLoads.Ratios(doc, pg, 1, 0);
        T.AssertEq(15, Math.Abs(r[pw]), 1e-6);          // i = z₂/z₁
        // смяна на заходите на червяка → колелото се нагажда (β = γ), червякът — на новото място
        w.Starts = 1;
        var changed = Templates.Sync(doc, w);
        Assert.Contains(pg, changed);
        T.AssertEq(Math.Atan(0.1) * 180 / Math.PI, g.HelixAngle, 1e-6);
        Assert.Null(WormPair.Check(g, w));
        T.AssertEq(30, Math.Abs(GearLoads.Ratios(doc, pg, 1, 0)[pw]), 1e-6);
        Assert.Same(pg, Templates.ChainRoot(doc, pw));
        Assert.Empty(Templates.FollowAll(doc));
        // к.п.д. и самоспиране
        Assert.True(WormPair.SelfLocking(new WormTemplate { Starts = 1, Q = 16 }, 0.08));
        Assert.False(WormPair.SelfLocking(new WormTemplate { Starts = 4, Q = 8 }, 0.05));
        double eta = WormPair.Efficiency(new WormTemplate { Starts = 1, Q = 10 }, 0.05);
        Assert.InRange(eta, 0.6, 0.7);
        var copy = CadDocument.Clone<Solid3D>(pw) as FeaturePart;
        Templates.Relink(copy!);
        Assert.Null(((WormTemplate)copy!.Features[0]).MateLink);
    }

    [Fact]
    public void Left_Hand_Worm_Thread_And_Turning()
    {
        var w = new WormTemplate { Module = 2, Starts = 2, Q = 10, Length = 30, ShaftD = 0, LeftHand = true };
        var b = Templates.Part(w).Evaluate().Body;
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        // лява резба: завъртане с φ мести резбата с −pz·φ/2π (дясната — с +)
        double phi = 0.5, r = w.TipD / 2 - 0.3, z = w.AxialPitch * 2 - w.Lead * phi / (2 * Math.PI);
        Assert.True(PolyUtil.Inside(b, new Point3D(r, 0, w.AxialPitch * 2 + 0.01)));
        Assert.True(PolyUtil.Inside(b, new Point3D(r * Math.Cos(phi), r * Math.Sin(phi), z)));
        Assert.False(PolyUtil.Inside(b, new Point3D(r * Math.Cos(phi), r * Math.Sin(phi), z + w.AxialPitch / 2)));
        Assert.Contains("лява", w.Summary());
        // предавката се върти пак по z₂/z₁, но червякът — в обратна посока спрямо дясната
        var (docL, pgL, pwL, _, _) = Pair(30, 2, 0, true);
        var (docR, pgR, pwR, _, _) = Pair(30, 2, 0, false);
        double rl = GearLoads.Ratios(docL, pgL, 1, 0)[pwL], rr = GearLoads.Ratios(docR, pgR, 1, 0)[pwR];
        T.AssertEq(15, Math.Abs(rl), 1e-6);
        T.AssertEq(-rr, rl, 1e-6);
        // смяна на ръката на червяка → колелото обръща наклона
        var (doc, pg, pw, g, ww) = Pair(30, 1, 0);
        ww.LeftHand = true;
        Templates.Sync(doc, ww);
        Assert.True(g.HelixAngle < 0);
        Assert.Null(WormPair.Check(g, ww));
    }

    [Fact]
    public void Worm_Is_Input_In_Load_Report()
    {
        var (doc, pg, pw, g, w) = Pair(40, 2, 0);   // i = 20
        var rep = GearLoads.Compute(doc, pg, PlanetMode.CarrierFixed, 1.1, 1400, 0.98, 150, 0.05);
        var lw = rep.Parts[0];
        Assert.Same(pw, lw.Part);
        Assert.Contains("червяк — вход", lw.Role);
        double w1 = 1400 * 2 * Math.PI / 60, tw = 1100 / w1, eta = WormPair.Efficiency(w, 0.05);
        T.AssertEq(tw, lw.Torque, 1e-6);
        T.AssertEq(1, Math.Abs(lw.Ratio), 1e-6);
        var lg = rep.Parts.Single(p => p.Part == pg);
        T.AssertEq(70, Math.Abs(lg.Rpm), 1e-3);                 // 1400 / 20
        T.AssertEq(1100 * eta, lg.Power, 1e-3);
        T.AssertEq(tw * 20 * eta, lg.Torque, 1e-3);             // T₂ = T₁·i·η
        var m = Assert.Single(rep.Meshes);
        T.AssertEq(2 * lg.Torque / 0.080, m.Ft, 1e-3);          // на колелото, d₂ = 80
        T.AssertEq(2 * tw / 0.020, m.Fa, 1e-3);                 // = Ft на червяка, d₁ = 20
        Assert.Contains("червячна предавка", rep.Text().ToLowerInvariant());
    }
}
