using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.26: завъртане на свързана предавка, водило, венец на планетарна предавка следва zs + 2·zp.</summary>
[Collection("FeatureCache")]
public class GearTurnTests
{
    static readonly Vector3D Z = new(0, 0, 1);

    static List<Csg.Poly> Body(FeaturePart p)
    {
        var b = p.Evaluate().Body;
        Assert.True(p.Features[0].Error == null, p.Features[0].Error);
        return b;
    }

    static List<Csg.Poly> World(FeaturePart p) => PolyUtil.Transform(Body(p), Frame3D.From(p.GetTransform()));

    static int Overlap(List<Csg.Poly> a, List<Csg.Poly> b, Point c, double half = 4, double z = 5)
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

    /// <summary>Завъртането на детайла около оста му спрямо началото (рад).</summary>
    static double Angle(Frame3D f0, FeaturePart p)
    {
        var x = f0.Inverse().Compose(Frame3D.From(p.GetTransform())).Rotate(new Vector3D(1, 0, 0));
        return Math.Atan2(x.Y, x.X);
    }

    static FeaturePart Add(CadDocument doc, TemplateFeature t, Frame3D pose)
    {
        var p = Templates.Part(t);
        p.SetPose(pose);
        doc.Solids.Add(p);
        return p;
    }

    [Fact]
    public void Carrier_Body_And_Checks()
    {
        var c = new CarrierTemplate { Module = 2, SunTeeth = 20, PlanetTeeth = 20, Planets = 4, PinD = 10, PinLength = 21, Thickness = 8, BoreD = 20 };
        Assert.Null(c.Validate());
        T.AssertEq(40, c.Radius);
        var p = Templates.Part(c);
        var b = Body(p);
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        double disc = Math.PI * (Math.Pow(c.Disc / 2, 2) - 100) * 8, pins = 4 * Math.PI * 25 * 21;
        Assert.InRange(PolyUtil.Volume(b), (disc + pins) * 0.98, (disc + pins) * 1.01);
        Assert.True(PolyUtil.Inside(b, new Point3D(40, 0, 10)));       // щифтът стърчи нагоре
        Assert.False(PolyUtil.Inside(b, new Point3D(0, 0, -5)));       // централният отвор
        Assert.True(PolyUtil.Inside(b, new Point3D(25, 25, -5)));      // дискът под колелата
        Assert.NotNull(new CarrierTemplate { Planets = 12, PinD = 30 }.Validate());
        Assert.NotNull(new CarrierTemplate { BoreD = 70 }.Validate());
        Assert.Contains("4 щифта Ø10", string.Join("|", c.Drawing().OfType<TextEntity>().Select(t => t.Text)));
    }

    [Fact]
    public void Turning_Moves_Chain_By_Ratio_And_Keeps_Mesh()
    {
        var doc = new CadDocument();
        var g1 = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        var p1 = Add(doc, g1, Frame3D.Translation(new Vector3D(10, 5, 0)));
        var g2 = GearPair.Mate(g1, 30); g2.BoreD = 0; g2.MateAngle = 30;
        var p2 = Add(doc, g2, GearPair.Pose(Frame3D.From(p1.GetTransform()), g1, g2));
        var rk = RackPair.For(g1); rk.MateAngle = 200; rk.Teeth = 8;
        var pr = Add(doc, rk, RackPair.Pose(Frame3D.From(p1.GetTransform()), g1, rk));
        var rg = InternalPair.For(g2, 50); rg.MateAngle = -60;
        var pg = Add(doc, rg, InternalPair.Pose(Frame3D.From(p2.GetTransform()), g2, rg));
        Assert.Same(p1, Templates.ChainRoot(doc, pg));
        Assert.Same(p1, Templates.ChainRoot(doc, pr));
        var f1 = Frame3D.From(p1.GetTransform()); var f2 = Frame3D.From(p2.GetTransform());
        var fr = Frame3D.From(pr.GetTransform()); var fg = Frame3D.From(pg.GetTransform());

        double d = 0.3;
        var moved = Templates.Turn(doc, p1, d);
        Assert.Equal(4, moved.Count);
        T.AssertEq(d, Angle(f1, p1), 1e-9);
        T.AssertEq(-d * 20 / 30, Angle(f2, p2), 1e-9);                         // външно — обратно, по z1/z2
        T.AssertEq(-d * 20 / 30 * 30 / 50, Angle(fg, pg), 1e-9);               // венецът — като второто, по z2/zr
        T.AssertEq(d * 20, (Frame3D.From(pr.GetTransform()).T - fr.T).Length, 1e-9);   // рейката: r·φ
        T.AssertEq((f2.T - f1.T).Length, (Frame3D.From(p2.GetTransform()).T - Frame3D.From(p1.GetTransform()).T).Length, 1e-9);

        // зацепването се пази: 1–2 в точката на допир
        var w1 = World(p1); var w2 = World(p2);
        var c1 = Frame3D.From(p1.GetTransform()).T; var c2 = Frame3D.From(p2.GetTransform()).T;
        var pitch = c1 + (c2 - c1) * (20.0 / 50);
        Assert.Equal(0, Overlap(w1, w2, new Point(pitch.X, pitch.Y)));
        // контрол: второто колело завъртяно още малко — застъпване
        p2.SetPose(Frame3D.From(p2.GetTransform()).Compose(Frame3D.AxisAngle(Z, 0.04)));
        Assert.True(Overlap(w1, World(p2), new Point(pitch.X, pitch.Y)) > 0);
        Templates.Turn(doc, p1, 0);   // връща второто на мястото му

        // обратно — всичко на началните места
        Templates.Turn(doc, p1, -d);
        T.AssertEq(0, g1.Turn, 1e-12);
        foreach (var (p, f) in new[] { (p1, f1), (p2, f2), (pr, fr), (pg, fg) })
        {
            T.AssertEq(0, (Frame3D.From(p.GetTransform()).T - f.T).Length, 1e-9);
            T.AssertEq(0, Angle(f, p), 1e-9);
        }
    }

    /// <summary>Планетарна предавка в документа, както я прави PLANET.</summary>
    static (FeaturePart Sun, List<FeaturePart> Planets, FeaturePart Ring, FeaturePart Carrier) Planetary(CadDocument doc, int zs, int zp, int n)
    {
        var sun = new GearTemplate { Module = 2, Teeth = zs, Width = 10, BoreD = 10, Keyway = false };
        var ps = Add(doc, sun, Frame3D.Identity);
        var planets = new List<FeaturePart>();
        foreach (int k in Enumerable.Range(0, n))
        {
            var pl = GearPair.Mate(sun, zp); pl.Keyway = false; pl.BoreD = 8; pl.MateAngle = 360.0 * k / n; pl.Planet = true;
            planets.Add(Add(doc, pl, GearPair.Pose(Frame3D.Identity, sun, pl)));
        }
        var first = (GearTemplate)planets[0].Features[0];
        var ring = InternalPair.For(first, zs + 2 * zp); ring.MateAngle = 180; ring.PlanetRing = true;
        var pr = Add(doc, ring, InternalPair.Pose(Frame3D.From(planets[0].GetTransform()), first, ring));
        var c = new CarrierTemplate { Module = 2, SunTeeth = zs, PlanetTeeth = zp, Planets = n, PinD = 8, PinLength = 11, BoreD = 0, MateLink = sun.Link };
        var pc = Add(doc, c, Frame3D.Identity);
        return (ps, planets, pr, pc);
    }

    [Fact]
    public void Planetary_Ring_And_Carrier_Follow_Sun()
    {
        var doc = new CadDocument();
        var (ps, planets, pr, pc) = Planetary(doc, 19, 20, 3);
        var sun = (GearTemplate)ps.Features[0];
        var ring = (InternalGearTemplate)pr.Features[0];
        var c = (CarrierTemplate)pc.Features[0];
        Assert.Equal(59, ring.Teeth);
        sun.Teeth = 22;
        var changed = Templates.Sync(doc, sun);
        Assert.Contains(pr, changed); Assert.Contains(pc, changed);
        Assert.Equal(62, ring.Teeth);
        Assert.Equal(22, c.SunTeeth);
        T.AssertEq(42, c.Radius, 1e-9);
        Assert.True(Frame3D.From(pr.GetTransform()).T.Length < 1e-9);   // венецът — пак около слънчевото
        Assert.True(Frame3D.From(pc.GetTransform()).T.Length < 1e-9);
        // щифтовете на водилото са в центровете на сателитите
        var fc = Frame3D.From(pc.GetTransform());
        var pins = c.PinCenters().Select(q => fc.Transform(new Point3D(q.X, q.Y, 0))).ToList();
        foreach (var pl in planets)
        {
            var t = Frame3D.From(pl.GetTransform()).T;
            Assert.Contains(pins, q => Math.Abs(q.X - t.X) < 1e-9 && Math.Abs(q.Y - t.Y) < 1e-9);
        }
        // третият сателит зацепва с новия венец
        var w = World(planets[2]);
        var dir = Frame3D.From(planets[2].GetTransform()).T; dir.Normalize();
        Assert.Equal(0, Overlap(w, World(pr), new Point(dir.X * 62, dir.Y * 62)));
    }

    [Fact]
    public void Planetary_Turn_With_Fixed_Carrier()
    {
        var doc = new CadDocument();
        var (ps, planets, pr, pc) = Planetary(doc, 20, 16, 4);   // zr = 52, (20 + 52)/4 = 18
        var fRing = Frame3D.From(pr.GetTransform());
        var fCar = Frame3D.From(pc.GetTransform());
        var fPl = Frame3D.From(planets[1].GetTransform());
        Assert.Same(ps, Templates.ChainRoot(doc, pc));
        double d = 0.5;
        Templates.Turn(doc, ps, d);
        T.AssertEq(0, Angle(fCar, pc), 1e-9);                       // водилото стои
        T.AssertEq(-d * 20 / 16, Angle(fPl, planets[1]), 1e-9);    // сателитът — около оста си
        T.AssertEq(0, (Frame3D.From(planets[1].GetTransform()).T - fPl.T).Length, 1e-9);
        T.AssertEq(-d * 20 / 52, Angle(fRing, pr), 1e-9);          // венецът — обратно, по zs/zr
        var w = World(planets[3]);
        var dir = Frame3D.From(planets[3].GetTransform()).T; dir.Normalize();
        Assert.Equal(0, Overlap(w, World(pr), new Point(dir.X * 52, dir.Y * 52)));
        Assert.Equal(0, Overlap(World(ps), w, new Point(dir.X * 20, dir.Y * 20)));
    }

    // ───────────── 0.27 ─────────────

    [Fact]
    public void Planetary_Reducer_Mode_Keeps_Ring_Still()
    {
        var doc = new CadDocument();
        var (ps, planets, pr, pc) = Planetary(doc, 20, 16, 4);   // zr = 52
        Assert.Equal((20, 52), Templates.PlanetSet(doc, ps));
        var fRing = Frame3D.From(pr.GetTransform());
        var fCar = Frame3D.From(pc.GetTransform());
        var fSun = Frame3D.From(ps.GetTransform());
        var fPl = Frame3D.From(planets[1].GetTransform());
        double d = 0.6, c = d * 20 / 72;
        Templates.Turn(doc, ps, d, c);
        T.AssertEq(d, Angle(fSun, ps), 1e-9);
        T.AssertEq(0, Angle(fRing, pr), 1e-9);                                    // венецът стои
        T.AssertEq(0, (Frame3D.From(pr.GetTransform()).T - fRing.T).Length, 1e-9);
        T.AssertEq(c, Angle(fCar, pc), 1e-9);                                     // водилото: i = 1 + zr/zs
        T.AssertEq(1 + 52.0 / 20, d / c, 1e-9);
        // сателитът обикаля с водилото: центърът му е завъртян на c около слънчевото
        var t0 = fPl.T; var t1 = Frame3D.From(planets[1].GetTransform()).T;
        T.AssertEq(t0.Length, t1.Length, 1e-9);
        T.AssertEq(c, Math.Atan2(t1.Y, t1.X) - Math.Atan2(t0.Y, t0.X), 1e-9);
        // и абсолютно се върти с c − (d − c)·zs/zp
        T.AssertEq(c - (d - c) * 20 / 16, Angle(fPl, planets[1]), 1e-9);
        foreach (var pl in planets)
        {
            var w = World(pl);
            var dir = Frame3D.From(pl.GetTransform()).T; dir.Normalize();
            Assert.Equal(0, Overlap(w, World(pr), new Point(dir.X * 52, dir.Y * 52)));
            Assert.Equal(0, Overlap(World(ps), w, new Point(dir.X * 20, dir.Y * 20)));
        }
        // връщане
        Templates.Turn(doc, ps, -d, -c);
        T.AssertEq(0, Angle(fCar, pc), 1e-9);
        T.AssertEq(0, (Frame3D.From(planets[1].GetTransform()).T - fPl.T).Length, 1e-9);
        // обикновена двойка не е планетарна
        var doc2 = new CadDocument();
        var g = new GearTemplate { Module = 2, Teeth = 20 };
        var p1 = Add(doc2, g, Frame3D.Identity);
        var g2 = GearPair.Mate(g, 30);
        Add(doc2, g2, GearPair.Pose(Frame3D.Identity, g, g2));
        Assert.Null(Templates.PlanetSet(doc2, p1));
    }

    [Fact]
    public void Changing_One_Planet_Changes_All()
    {
        var doc = new CadDocument();
        var (ps, planets, pr, pc) = Planetary(doc, 20, 16, 4);
        var third = (GearTemplate)planets[2].Features[0];
        third.Teeth = 22;
        third.Width = 12;
        var changed = Templates.Sync(doc, third);
        foreach (var p in planets)
        {
            Assert.Equal(22, ((GearTemplate)p.Features[0]).Teeth);
            Assert.Equal(12, ((GearTemplate)p.Features[0]).Width);
            T.AssertEq(42, Frame3D.From(p.GetTransform()).T.Length, 1e-9);   // (20 + 22)·2/2
            Assert.Contains(p, changed);
        }
        var ring = (InternalGearTemplate)pr.Features[0];
        var c = (CarrierTemplate)pc.Features[0];
        Assert.Equal(64, ring.Teeth);
        Assert.Equal(22, c.PlanetTeeth);
        T.AssertEq(13, c.PinLength, 1e-9);   // хлабина 1 + ширина 12
        Assert.True(Frame3D.From(pr.GetTransform()).T.Length < 1e-9);
        var w = World(planets[3]);
        var dir = Frame3D.From(planets[3].GetTransform()).T; dir.Normalize();
        Assert.Equal(0, Overlap(w, World(pr), new Point(dir.X * 64, dir.Y * 64), 4, 6));
    }

    // ───────────── 0.28 ─────────────

    [Fact]
    public void Moving_Driver_Moves_Linked_Set_And_Followers_Snap_Back()
    {
        var doc = new CadDocument();
        var g1 = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        var p1 = Add(doc, g1, Frame3D.Identity);
        var g2 = GearPair.Mate(g1, 30); g2.BoreD = 0; g2.MateAngle = 20;
        var p2 = Add(doc, g2, GearPair.Pose(Frame3D.Identity, g1, g2));
        var rk = RackPair.For(g1); rk.MateAngle = 180; rk.Teeth = 8;
        var pr = Add(doc, rk, RackPair.Pose(Frame3D.Identity, g1, rk));
        Assert.Empty(Templates.FollowAll(doc));   // всичко е на мястото си
        var rel2 = Frame3D.From(p1.GetTransform()).Inverse().Compose(Frame3D.From(p2.GetTransform()));
        var relR = Frame3D.From(p1.GetTransform()).Inverse().Compose(Frame3D.From(pr.GetTransform()));

        // ръчно: водещото колело — преместено и завъртяно около оста си
        p1.SetPose(Frame3D.Translation(new Vector3D(35, -12, 4)).Compose(Frame3D.AxisAngle(Z, 0.7)));
        var moved = Templates.FollowAll(doc);
        Assert.Contains(p2, moved); Assert.Contains(pr, moved);
        Assert.DoesNotContain(p1, moved);
        // цялата предавка е преместена като едно цяло
        var f1 = Frame3D.From(p1.GetTransform());
        foreach (var (p, rel) in new[] { (p2, rel2), (pr, relR) })
        {
            var now = f1.Inverse().Compose(Frame3D.From(p.GetTransform()));
            T.AssertEq(0, (now.T - rel.T).Length, 1e-9);
            var x0 = rel.Rotate(new Vector3D(1, 0, 0)); var x1 = now.Rotate(new Vector3D(1, 0, 0));
            T.AssertEq(0, (x1 - x0).Length, 1e-9);
        }
        var c1 = f1.T; var c2 = Frame3D.From(p2.GetTransform()).T;
        var pitch = c1 + (c2 - c1) * (20.0 / 50);
        Assert.Equal(0, Overlap(World(p1), World(p2), new Point(pitch.X, pitch.Y), 4, 8));

        // следващото колело, преместено на ръка, се връща на мястото си
        var place = Frame3D.From(p2.GetTransform()).T;
        p2.SetPose(Frame3D.Translation(new Vector3D(200, 0, 0)));
        Assert.Contains(p2, Templates.FollowAll(doc));
        T.AssertEq(0, (Frame3D.From(p2.GetTransform()).T - place).Length, 1e-9);

        // без свързани колела — нищо
        var plain = new CadDocument();
        Add(plain, new GearTemplate { Teeth = 20 }, Frame3D.Translation(new Vector3D(5, 0, 0)));
        Assert.Empty(Templates.FollowAll(plain));
    }

    [Fact]
    public void Planetary_Sun_Fixed_Mode()
    {
        var doc = new CadDocument();
        var (ps, planets, pr, pc) = Planetary(doc, 20, 16, 4);   // zr = 52
        var fRing = Frame3D.From(pr.GetTransform());
        var fCar = Frame3D.From(pc.GetTransform());
        var fSun = Frame3D.From(ps.GetTransform());
        double t = 0.5, c = t * 52 / 72;
        Templates.Turn(doc, ps, 0, c);
        T.AssertEq(0, Angle(fSun, ps), 1e-9);              // слънчевото стои
        T.AssertEq(t, Angle(fRing, pr), 1e-9);             // венецът — входът
        T.AssertEq(c, Angle(fCar, pc), 1e-9);              // водилото: i = 1 + zs/zr
        T.AssertEq(1 + 20.0 / 52, t / c, 1e-9);
        foreach (var pl in planets)
        {
            var w = World(pl);
            var dir = Frame3D.From(pl.GetTransform()).T; dir.Normalize();
            Assert.Equal(0, Overlap(w, World(pr), new Point(dir.X * 52, dir.Y * 52)));
            Assert.Equal(0, Overlap(World(ps), w, new Point(dir.X * 20, dir.Y * 20)));
        }
        // FollowAll не разваля завъртяното положение
        Assert.Empty(Templates.FollowAll(doc));
    }
}
