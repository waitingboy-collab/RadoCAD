using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.25: вътрешно зъбно колело (венец), вътрешна двойка и планетарна предавка.</summary>
[Collection("FeatureCache")]
public class InternalGearTests
{
    static List<Csg.Poly> Body(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var p = Templates.Part(t);
        var body = p.Evaluate().Body;
        Assert.True(t.Error == null, t.Error);
        return body;
    }

    static void Closed(List<Csg.Poly> body) => Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));

    static int OverlapCount(List<Csg.Poly> a, List<Csg.Poly> b, Point c, double half, double z)
    {
        int n = 0;
        for (double x = c.X - half; x <= c.X + half; x += 0.35)
            for (double y = c.Y - half; y <= c.Y + half; y += 0.35)
            {
                var p = new Point3D(x, y, z);
                if (PolyUtil.Inside(a, p) && PolyUtil.Inside(b, p)) n++;
            }
        return n;
    }

    [Fact]
    public void Ring_Body_Closed_And_Dimensions()
    {
        var r = new InternalGearTemplate { Module = 2, Teeth = 60, Width = 20 };
        T.AssertEq(120, r.PitchD);
        T.AssertEq(116, r.TipD);
        T.AssertEq(125, r.RootD);
        Assert.False(r.TipCut);
        var b = Body(r);
        Closed(b);
        var bb = PolyUtil.Bounds(b);
        T.AssertEq(r.RimD, bb.SizeX, 1e-3);
        T.AssertEq(20, bb.SizeZ, 1e-6);
        // зъб по +X: материал между върха и петата; впадина при π/z — празно
        Assert.True(PolyUtil.Inside(b, new Point3D(59.5, 0, 10)));
        double a = Math.PI / 60;
        Assert.False(PolyUtil.Inside(b, new Point3D(59.5 * Math.Cos(a), 59.5 * Math.Sin(a), 10)));
        Assert.False(PolyUtil.Inside(b, new Point3D(0, 0, 10)));
        // с отвори и косозъбо — пак затворено
        var h = new InternalGearTemplate { Module = 2.5, Teeth = 72, Width = 25, HelixAngle = 12, Holes = 8, HoleD = 9 };
        var hb = Body(h);
        Closed(hb);
        double hc = h.HoleCircle / 2, ha = Math.PI / 8;
        Assert.False(PolyUtil.Inside(hb, new Point3D(hc * Math.Cos(ha), hc * Math.Sin(ha), 12)));   // отвор
        Assert.True(PolyUtil.Inside(hb, new Point3D(hc, 0, 12)));                                 // между отворите
        Assert.Contains("отвора Ø9", string.Join("|", h.Drawing().OfType<TextEntity>().Select(t => t.Text)));
        // малко зъби: върхът се реже на основната окръжност
        Assert.True(new InternalGearTemplate { Teeth = 24 }.TipCut);
        Assert.NotNull(new InternalGearTemplate { Teeth = 60, OuterD = 126 }.Validate());
        Assert.NotNull(new InternalGearTemplate { Teeth = 60, Holes = 6, HoleD = 30, OuterD = 150 }.Validate());
    }

    static double DistToPolyline(Point c, List<Point> l)
    {
        double best = double.MaxValue;
        for (int i = 0; i < l.Count; i++)
        {
            Point a = l[i], b = l[(i + 1) % l.Count];
            double abx = b.X - a.X, aby = b.Y - a.Y, l2 = abx * abx + aby * aby;
            double t = l2 < 1e-18 ? 0 : Math.Clamp(((c.X - a.X) * abx + (c.Y - a.Y) * aby) / l2, 0, 1);
            best = Math.Min(best, Math.Sqrt(Math.Pow(c.X - a.X - t * abx, 2) + Math.Pow(c.Y - a.Y - t * aby, 2)));
        }
        return best;
    }

    [Theory]
    [InlineData(2.0, 60)]
    [InlineData(3.0, 84)]
    [InlineData(1.5, 100)]
    public void Between_Pins_Touches_Both_Flanks(double m, int z)
    {
        var r = new InternalGearTemplate { Module = m, Teeth = z };
        var (dp, M) = r.BetweenPins();
        Assert.True(dp > 0);
        double rk = (M + dp) / 2;
        var c = new Point(rk * Math.Cos(Math.PI / z), rk * Math.Sin(Math.PI / z));   // впадината след зъб 0
        Assert.InRange(DistToPolyline(c, r.Outline()), dp / 2 - 0.004 * m, dp / 2 + 0.01 * m);
        Assert.True(rk + dp / 2 < r.RootD / 2);   // не стига петата
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(37.0, 0.0)]
    [InlineData(-110.0, 0.0)]
    [InlineData(25.0, 15.0)]
    public void Pinion_Meshes_In_Ring(double angle, double beta)
    {
        var g = new GearTemplate { Module = 2, Teeth = 19, Width = 10, BoreD = 0, HelixAngle = beta };
        Templates.Part(g);
        var r = InternalPair.For(g, 47);
        r.MateAngle = angle;
        Assert.Null(InternalPair.Check(g, r));
        double mt = g.TransverseModule;
        T.AssertEq((47 - 19) * mt / 2, InternalPair.CenterDistance(g, r), 1e-9);
        Assert.InRange(InternalPair.ContactRatio(g, r), 1.4, 2.2);
        var pose = InternalPair.Pose(Frame3D.Identity, g, r);
        T.AssertEq((47 - 19) * mt / 2, pose.T.Length, 1e-9);
        var gb = Body(g);
        var rb = PolyUtil.Transform(Body(r), pose);
        double phi = angle * Math.PI / 180, r1 = g.PitchD / 2;
        var pitch = new Point(-r1 * Math.Cos(phi), -r1 * Math.Sin(phi));   // от другата страна на колелото
        foreach (double z in beta == 0 ? new[] { 5.0 } : new[] { 1.0, 9.0 })
            Assert.Equal(0, OverlapCount(gb, rb, pitch, 4, z));
        var turned = PolyUtil.Transform(Body(r), pose.Compose(Frame3D.AxisAngle(new Vector3D(0, 0, 1), 0.025)));
        Assert.True(OverlapCount(gb, turned, pitch, 4, 5) > 0);
    }

    [Fact]
    public void Internal_Pair_Checks()
    {
        var g = new GearTemplate { Module = 2, Teeth = 20 };
        Assert.Equal(10, InternalPair.MinDiff(20));
        Assert.True(InternalPair.MinDiff(25) < 10);
        Assert.NotNull(InternalPair.Check(g, new InternalGearTemplate { Module = 2, Teeth = 25 }));            // засичане
        Assert.NotNull(InternalPair.Check(g, new InternalGearTemplate { Module = 2, Teeth = 60, HelixAngle = 10 }));
        Assert.NotNull(InternalPair.Check(new GearTemplate { Module = 2, HelixAngle = 10 }, new InternalGearTemplate { Module = 2, Teeth = 60, HelixAngle = -10 }));
        Assert.Null(InternalPair.Check(new GearTemplate { Module = 2, HelixAngle = 10 }, new InternalGearTemplate { Module = 2, Teeth = 60, HelixAngle = 10 }));
        // положително изместване на колелото → по-малко междуосие
        var s = new GearTemplate { Module = 2, Teeth = 20, ProfileShift = 0.3 };
        Assert.True(InternalPair.CenterDistance(s, new InternalGearTemplate { Module = 2, Teeth = 60 }) < 40);
    }

    [Fact]
    public void Planetary_Set_Meshes_Everywhere()
    {
        var sun = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        Templates.Part(sun);
        Assert.Null(Planetary.Check(sun, 20, 4));
        Assert.Equal(60, Planetary.RingTeeth(20, 20));
        T.AssertEq(4, Planetary.Ratio(20, 20), 1e-12);
        Assert.Contains("zp =", Planetary.Check(sun, 20, 3));        // 80 не се дели на 3
        Assert.NotNull(Planetary.Check(sun, 20, 7));                    // не се побират

        var sb = Body(sun);
        var planets = new List<(GearTemplate G, Frame3D F)>();
        for (int k = 0; k < 4; k++)
        {
            var p = GearPair.Mate(sun, 20);
            p.BoreD = 0;
            p.MateAngle = 90 * k;
            Templates.Part(p);
            planets.Add((p, GearPair.Pose(Frame3D.Identity, sun, p)));
        }
        var ring = InternalPair.For(planets[0].G, 60);
        ring.MateAngle = 180;
        var rf = InternalPair.Pose(planets[0].F, planets[0].G, ring);
        Assert.True(rf.T.Length < 1e-9, $"венецът е изместен: {rf.T}");   // концентричен със слънчевото
        var rb = PolyUtil.Transform(Body(ring), rf);
        foreach (var (g, f) in planets)
        {
            var pb = PolyUtil.Transform(Body(g), f);
            var dir = f.T; dir.Normalize();
            var inner = new Point(dir.X * 20, dir.Y * 20);   // слънце–сателит
            var outer = new Point(dir.X * 60, dir.Y * 60);   // сателит–венец
            Assert.Equal(0, OverlapCount(sb, pb, inner, 4, 5));
            Assert.Equal(0, OverlapCount(pb, rb, outer, 4, 5));
        }
    }

    [Fact]
    public void Ring_Follows_Linked_Pinion()
    {
        var doc = new CadDocument();
        var g = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        var pg = Templates.Part(g);
        doc.Solids.Add(pg);
        var r = InternalPair.For(g, 50);
        var pr = Templates.Part(r);
        pr.SetPose(InternalPair.Pose(Frame3D.From(pg.GetTransform()), g, r));
        doc.Solids.Add(pr);
        g.Module = 3;
        var changed = Templates.Sync(doc, g);
        Assert.Contains(pr, changed);
        Assert.Equal(3, r.Module);
        T.AssertEq(45, pr.GetTransform().Offset.X, 1e-6);   // (50 − 20)·3/2
        var copy = CadDocument.Clone<Solid3D>(pr) as FeaturePart;
        Templates.Relink(copy!);
        Assert.Null(((InternalGearTemplate)copy!.Features[0]).MateLink);
        // записва се и се чете
        var back = CadDocument.Clone<Solid3D>(pr) as FeaturePart;
        Assert.IsType<InternalGearTemplate>(back!.Features[0]);
    }
}
