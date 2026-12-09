using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.29: сили и моменти в зъбна предавка.</summary>
[Collection("FeatureCache")]
public class GearLoadTests
{
    static FeaturePart Add(CadDocument doc, TemplateFeature t, Frame3D pose)
    {
        var p = Templates.Part(t);
        p.SetPose(pose);
        doc.Solids.Add(p);
        return p;
    }

    [Fact]
    public void Lewis_Form_Factor()
    {
        T.AssertEq(0.322, GearLoads.LewisY(20), 1e-12);
        T.AssertEq(0.3415, GearLoads.LewisY(25), 1e-12);
        T.AssertEq(0.245, GearLoads.LewisY(8), 1e-12);
        Assert.True(GearLoads.LewisY(1000) > 0.48 && GearLoads.LewisY(1000) < 0.485);
        T.AssertEq(0.485, GearLoads.LewisY(1e9), 1e-12);
    }

    [Fact]
    public void Simple_Pair_Torques_And_Forces()
    {
        var doc = new CadDocument();
        var g1 = new GearTemplate { Module = 2, Teeth = 20, Width = 20, BoreD = 0 };
        var p1 = Add(doc, g1, Frame3D.Identity);
        var g2 = GearPair.Mate(g1, 40); g2.BoreD = 0;
        var p2 = Add(doc, g2, GearPair.Pose(Frame3D.Identity, g1, g2));
        var rep = GearLoads.Compute(doc, p1, PlanetMode.CarrierFixed, 1, 1000, 1, 200);
        double w = 1000 * 2 * Math.PI / 60, t1 = 1000 / w;
        var l1 = rep.Parts.Single(p => p.Part == p1); var l2 = rep.Parts.Single(p => p.Part == p2);
        T.AssertEq(t1, l1.Torque, 1e-6);
        T.AssertEq(2 * t1, l2.Torque, 1e-4);
        T.AssertEq(-500, l2.Rpm, 1e-3);
        T.AssertEq(-0.5, l2.Ratio, 1e-6);
        var m = Assert.Single(rep.Meshes);
        double ft = 2 * t1 / 0.040;
        T.AssertEq(ft, m.Ft, 1e-3);
        T.AssertEq(ft * Math.Tan(20 * Math.PI / 180), m.Fr, 1e-3);
        T.AssertEq(0, m.Fa, 1e-9);
        T.AssertEq(w * 0.020, m.Speed, 1e-6);
        T.AssertEq(ft / (20 * 2 * 0.322), m.SigmaA, 1e-3);
        T.AssertEq(ft / (20 * 2 * GearLoads.LewisY(40)), m.SigmaB, 1e-3);
        Assert.True(rep.Ok);
        // с к.п.д.: второто колело получава η·P
        var lossy = GearLoads.Compute(doc, p1, PlanetMode.CarrierFixed, 1, 1000, 0.98, 200);
        T.AssertEq(2 * t1 * 0.98, lossy.Parts.Single(p => p.Part == p2).Torque, 1e-4);
        // голяма мощност — над допустимото
        var heavy = GearLoads.Compute(doc, p1, PlanetMode.CarrierFixed, 50, 100, 1, 200);
        Assert.False(heavy.Ok);
        Assert.Contains("✖", heavy.Text());
        // моделът не е мръднал от пробното завъртане
        T.AssertEq(0, g1.Turn, 1e-12);
    }

    [Fact]
    public void Helical_Axial_Force_And_Chain_With_Rack()
    {
        var doc = new CadDocument();
        var g1 = new GearTemplate { Module = 2, Teeth = 20, Width = 20, BoreD = 0, HelixAngle = 15 };
        var p1 = Add(doc, g1, Frame3D.Identity);
        var g2 = GearPair.Mate(g1, 30); g2.BoreD = 0;
        var p2 = Add(doc, g2, GearPair.Pose(Frame3D.Identity, g1, g2));
        var rep = GearLoads.Compute(doc, p1, PlanetMode.CarrierFixed, 2, 1500, 1, 300);
        var m = Assert.Single(rep.Meshes);
        T.AssertEq(m.Ft * Math.Tan(15 * Math.PI / 180), m.Fa, 1e-6);
        T.AssertEq(2 * (2000 / (1500 * 2 * Math.PI / 60)) / (g1.PitchD / 1000), m.Ft, 1e-3);

        // право колело с рейка: сила = P/v
        var doc2 = new CadDocument();
        var g = new GearTemplate { Module = 2, Teeth = 20, Width = 20, BoreD = 0 };
        var pg = Add(doc2, g, Frame3D.Identity);
        var r = RackPair.For(g);
        var pr = Add(doc2, r, RackPair.Pose(Frame3D.Identity, g, r));
        var rr = GearLoads.Compute(doc2, pg, PlanetMode.CarrierFixed, 1, 60, 1, 200);
        double v = 1 * 2 * Math.PI * 20;   // мм/с при 1 об/с, r = 20
        T.AssertEq(1000 / (v / 1000), Assert.Single(rr.Meshes).Ft, 1e-3);
        T.AssertEq(Math.Abs(v * 60), Math.Abs(rr.Parts.Single(p => p.Part == pr).Rpm), 1e-3);   // мм/мин
    }

    static (FeaturePart Sun, FeaturePart Ring, FeaturePart Carrier) Planetary(CadDocument doc)
    {
        var sun = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 10, Keyway = false };
        var ps = Add(doc, sun, Frame3D.Identity);
        GearTemplate? first = null; FeaturePart? fp = null;
        for (int k = 0; k < 4; k++)
        {
            var pl = GearPair.Mate(sun, 16); pl.Keyway = false; pl.BoreD = 8; pl.MateAngle = 90 * k; pl.Planet = true;
            var p = Add(doc, pl, GearPair.Pose(Frame3D.Identity, sun, pl));
            if (k == 0) { first = pl; fp = p; }
        }
        var ring = InternalPair.For(first!, 52); ring.MateAngle = 180; ring.PlanetRing = true;
        var pr = Add(doc, ring, InternalPair.Pose(Frame3D.From(fp!.GetTransform()), first!, ring));
        var c = new CarrierTemplate { Module = 2, SunTeeth = 20, PlanetTeeth = 16, Planets = 4, PinD = 8, PinLength = 11, BoreD = 0, MateLink = sun.Link };
        var pc = Add(doc, c, Frame3D.Identity);
        return (ps, pr, pc);
    }

    [Theory]
    [InlineData(PlanetMode.RingFixed)]
    [InlineData(PlanetMode.CarrierFixed)]
    [InlineData(PlanetMode.SunFixed)]
    public void Planetary_Torques_By_Mode(PlanetMode mode)
    {
        var doc = new CadDocument();
        var (ps, pr, pc) = Planetary(doc);
        var rep = GearLoads.Compute(doc, ps, mode, 3, 1450, 1, 300);
        double w = 1450 * 2 * Math.PI / 60;
        var s = rep.Parts.Single(p => p.Part == ps); var r = rep.Parts.Single(p => p.Part == pr); var c = rep.Parts.Single(p => p.Part == pc);
        double ts = mode == PlanetMode.SunFixed ? 3000 / w * 20 / 52 : 3000 / w;
        T.AssertEq(ts, s.Torque, 1e-6);
        T.AssertEq(ts * 52 / 20, r.Torque, 1e-6);
        T.AssertEq(ts * 72 / 20, c.Torque, 1e-6);   // равновесие: Tc = Ts + Tr
        switch (mode)
        {
            case PlanetMode.RingFixed:
                T.AssertEq(1450 * 20 / 72.0, c.Rpm, 1e-3); T.AssertEq(0, r.Rpm, 1e-6); Assert.Contains("изход", c.Role); break;
            case PlanetMode.CarrierFixed:
                T.AssertEq(-1450 * 20 / 52.0, r.Rpm, 1e-3); T.AssertEq(0, c.Rpm, 1e-6); Assert.Contains("изход", r.Role); break;
            case PlanetMode.SunFixed:
                T.AssertEq(1450 * 52 / 72.0, c.Rpm, 1e-3); T.AssertEq(0, s.Rpm, 1e-6); Assert.Contains("вход", r.Role); break;
        }
        // мощността на изхода = входа (η = 1)
        var outP = rep.Parts.Where(p => p.Role.Contains("изход")).Sum(p => p.Power);
        T.AssertEq(3000, outP, 1e-3);
        // зацепванията: два вида по 4 сателита, Ft = 2·Ts/(ds·n)
        Assert.Equal(2, rep.Meshes.Count);
        Assert.All(rep.Meshes, m => { Assert.Equal(4, m.Count); T.AssertEq(2 * ts / 0.040 / 4, m.Ft, 1e-6); });
        Assert.All(rep.Parts.Where(p => p.Role.StartsWith("сателит")), p => T.AssertEq(0, p.Torque, 1e-12));
    }
}
