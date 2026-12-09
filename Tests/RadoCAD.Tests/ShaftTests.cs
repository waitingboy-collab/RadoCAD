using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.38: вал с шпонкови канали, вал за предавката, „Отстояние по оста“ в „Свойства“.</summary>
[Collection("FeatureCache")]
public class ShaftTests
{
    static FeaturePart Add(CadDocument doc, TemplateFeature t, Frame3D pose)
    {
        var p = Templates.Part(t);
        p.SetPose(pose);
        doc.Solids.Add(p);
        return p;
    }

    static Frame3D Pose(FeaturePart p) => Frame3D.From(p.GetTransform());

    static List<Csg.Poly> Body(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var b = Templates.Part(t).Evaluate().Body;
        Assert.True(t.Error == null, t.Error);
        Assert.NotEmpty(b);   // каналът е изрязан с CSG (Т-възли) — затвореността се проверява с обема и точките
        return b;
    }

    [Fact]
    public void Keyway_Cut_On_Top_With_Din_Depth()
    {
        // Ø30 → шпонка 8, t1 = 4 (DIN 6885)
        var s = new ShaftTemplate { Steps = "25×30; 30×60; 25×30", Chamfer = 1, Keyways = "40-80" };
        var b = Body(s);
        var plain = Body(new ShaftTemplate { Steps = s.Steps, Chamfer = 1 });
        Assert.True(PolyUtil.Inside(plain, new Point3D(60, 14, 0)));
        Assert.False(PolyUtil.Inside(b, new Point3D(60, 14, 0)));         // в канала (отгоре, +Y)
        Assert.False(PolyUtil.Inside(b, new Point3D(60, 11.2, 3.5)));     // до дъното, до стената
        Assert.True(PolyUtil.Inside(b, new Point3D(60, 10.8, 0)));        // под дъното (R − t1 = 11)
        Assert.True(PolyUtil.Inside(b, new Point3D(60, 13, 4.3)));        // встрани от канала (b/2 = 4)
        Assert.True(PolyUtil.Inside(b, new Point3D(60, -14, 0)));         // отдолу — цял
        Assert.True(PolyUtil.Inside(b, new Point3D(40.5, 14, 3.5)));      // закръгленият край
        Assert.False(PolyUtil.Inside(b, new Point3D(40.5, 14, 0)));
        Assert.True(PolyUtil.Inside(b, new Point3D(39.5, 14, 0)));        // преди канала
        // обемът на канала ≈ (L − b)·b·t1 + π·b²/4·t1 без шапката над окръжността (малка)
        double v0 = MassCalc.Of(Templates.Part(new ShaftTemplate { Steps = s.Steps, Chamfer = 1 })).Volume;
        double v1 = MassCalc.Of(Templates.Part(s)).Volume;
        double slot = (40 - 8) * 8 * 4 + Math.PI * 16 * 4;
        Assert.InRange(v0 - v1, slot * 0.95, slot * 1.15);
        Assert.Contains(s.Drawing(), e => e is TextEntity t && t.Text.Contains("Шпонков канал 8 N9 × 40, t1 = 4"));
    }

    [Theory]
    [InlineData("25-70", "едно стъпало")]
    [InlineData("40-45", "по-къс")]
    [InlineData("0.5-20", "фаската")]
    [InlineData("40-60; 55-80", "застъпва")]
    [InlineData("40:60", "от-до")]
    public void Keyway_Validation(string keys, string msg)
    {
        var s = new ShaftTemplate { Steps = "25×30; 30×60; 25×30", Chamfer = 1, Keyways = keys };
        var e = s.Validate();
        Assert.NotNull(e);
        Assert.Contains(msg, e);
    }

    [Fact]
    public void Shaft_For_Coaxial_Gears_Follows_And_Turns()
    {
        // B z60 Ø30 (шпонка 8) с C z18 на вала му (Ø30, отстояние 24); A z20 води B
        var doc = new CadDocument();
        var a = new GearTemplate { Module = 2, Teeth = 20, Width = 16, BoreD = 0 };
        var pa = Add(doc, a, Frame3D.Identity);
        var b = GearPair.Mate(a, 60); b.BoreD = 30; b.Keyway = true; b.Width = 16; b.HubD = 0; b.HubLength = 0;
        var pb = Add(doc, b, GearPair.Pose(Pose(pa), a, b));
        var c = new GearTemplate { Module = 3, Teeth = 20, Width = 20, BoreD = 30, Keyway = true, Coaxial = true, MateLink = b.Link, ShaftOffset = 24 };
        c.MateSpin = b.Spin;
        var pc = Add(doc, c, Pose(pb).Compose(Frame3D.Translation(new Vector3D(0, 0, 24))));
        Assert.Null(b.Validate()); Assert.Null(c.Validate());

        var (sh, bp, err) = ShaftMaker.For(doc, pc);      // от колелото на същия вал — пак основното
        Assert.Null(err);
        Assert.Same(pb, bp);
        Assert.Equal(b.Link, sh!.MateLink);
        Assert.Null(sh.Validate());
        var st = sh.Parse()!;
        Assert.Equal(3, st.Count);
        Assert.Equal(25, st[0].D); Assert.Equal(30, st[1].D);         // шийка за лагер 25 под седалката Ø30
        T.AssertEq(44, st[1].L, 1e-6);                                // от z 0 до 24 + 20
        T.AssertEq(-st[0].L, sh.Start, 1e-6);
        sh.ParseKeys(out var keys);
        Assert.Equal(2, keys.Count);
        T.AssertEq(st[0].L + 3, keys[0].A, 1e-6); T.AssertEq(st[0].L + 13, keys[0].B, 1e-6);
        T.AssertEq(st[0].L + 27, keys[1].A, 1e-6); T.AssertEq(st[0].L + 41, keys[1].B, 1e-6);

        var ps = Add(doc, sh, ShaftTemplate.OnGear(Pose(pb), sh.Start));
        Assert.Equal(b.Link, Templates.MateLinkOf(sh));
        // каналът на вала е в канала на колелото: точка над вала (+Y на колелото) в средата на B е в канала на вала
        Point3D InGear(FeaturePart gear, Point3D q) => Pose(gear).Transform(q);
        bool InShaft(Point3D w) => PolyUtil.Inside(ps.Evaluate().Body, Pose(ps).Inverse().Transform(w));
        Assert.False(InShaft(InGear(pb, new Point3D(0, 14.5, 8))));     // канал
        Assert.True(InShaft(InGear(pb, new Point3D(0, -14.5, 8))));     // отсреща — вал
        Assert.True(InShaft(InGear(pb, new Point3D(14.5, 0, 8))));
        Assert.False(InShaft(InGear(pb, new Point3D(0, 0, -st[0].L - 1)))); // извън левия край
        Assert.True(InShaft(InGear(pb, new Point3D(0, 0, -st[0].L + 2))));

        // завъртане и преместване на входа: валът остава в колелото, със същата фаза
        Templates.Turn(doc, pa, 0.9);
        pa.X += 25; pa.RotZ += 30;
        Templates.FollowAll(doc);
        Assert.Empty(Templates.FollowAll(doc));
        Assert.False(InShaft(InGear(pb, new Point3D(0, 14.5, 8))));
        Assert.False(InShaft(InGear(pc, new Point3D(0, 14.5, 10))));    // и под C
        Assert.True(InShaft(InGear(pb, new Point3D(0, -14.5, 8))));

        // валът не е предавка: в съотношенията и в силите го няма
        var r = GearLoads.Ratios(doc, pa, 1, 0);
        Assert.False(r.ContainsKey(ps));
        T.AssertEq(r[pb], r[pc], 1e-9);
        // втори вал за същото колело — не; копие на вала — свободно
        var copy = (FeaturePart)CadDocument.Clone<Solid3D>(ps);
        Templates.Relink(copy);
        Assert.Null(((ShaftTemplate)copy.Features[0]).MateLink);
    }

    [Fact]
    public void Shaft_Needs_Bore()
    {
        var doc = new CadDocument();
        var g = new GearTemplate { Module = 2, Teeth = 30, Width = 16, BoreD = 0 };
        var p = Add(doc, g, Frame3D.Identity);
        Assert.Contains("отвор", ShaftMaker.For(doc, p).Error);
    }

    [Fact]
    public void Shaft_Offset_Shown_Only_On_Coaxial_Gear()
    {
        Assert.False(new GearTemplate().Shows(nameof(GearTemplate.ShaftOffset)));
        Assert.True(new GearTemplate { Coaxial = true }.Shows(nameof(GearTemplate.ShaftOffset)));
        Assert.True(new GearTemplate().Shows(nameof(GearTemplate.Teeth)));
    }

    [Fact]
    public void Old_Shaft_Json_Still_Loads()
    {
        var doc = new CadDocument();
        doc.Solids.Add(Templates.Part(new ShaftTemplate { Steps = "30×40; 40×60", Keyways = "50-90" }));
        var back = CadDocument.Clone(doc);
        var s = (ShaftTemplate)((FeaturePart)back.Solids[0]).Features[0];
        Assert.Equal("50-90", s.Keyways);
        Assert.Null(s.Validate());
    }

    [Fact]
    public void Shaft_BearingsThreadsAndSnapGrooves()
    {
        var s = new ShaftTemplate
        {
            Steps = "20×30; 30×60; 20×30",
            BearingLeft = "6204",
            BearingRight = "6204",
            ThreadLeft = "M10",
            ThreadLengthLeft = 15,
            ThreadRight = "M10",
            ThreadLengthRight = 15,
            SnapGrooves = "10; 110",
            Chamfer = 1
        };
        Assert.Null(s.Validate());
        var body = Templates.Part(s).Evaluate().Body;
        Assert.NotEmpty(body);
        Assert.Contains(s.Drawing(), e => e is TextEntity t &&
            t.Text.Contains("Лагер 6204"));
        Assert.Contains(s.Drawing(), e => e is TextEntity t &&
            t.Text.Contains("Резба M10"));
        Assert.Contains(s.Drawing(), e => e is TextEntity t &&
            t.Text.Contains("Зегерков канал"));
    }

    [Theory]
    [InlineData("62099")]
    [InlineData("abc")]
    public void Shaft_BearingValidation(string bearing)
    {
        var s = new ShaftTemplate
        {
            Steps = "30×40; 40×60",
            BearingLeft = bearing
        };
        Assert.Contains("Лагер", s.Validate());
    }

    [Fact]
    public void Shaft_BearingMustFit_EndStep()
    {
        var s = new ShaftTemplate
        {
            Steps = "15×20",
            BearingLeft = "6204"
        };
        Assert.Contains("не се побира", s.Validate());
    }
}
