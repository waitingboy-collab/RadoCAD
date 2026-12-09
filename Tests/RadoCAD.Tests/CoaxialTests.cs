using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.37: колело на същия вал — многостепенна предавка.</summary>
[Collection("FeatureCache")]
public class CoaxialTests
{
    static FeaturePart Add(CadDocument doc, TemplateFeature t, Frame3D pose)
    {
        var p = Templates.Part(t);
        p.SetPose(pose);
        doc.Solids.Add(p);
        return p;
    }

    static Frame3D Pose(FeaturePart p) => Frame3D.From(p.GetTransform());

    /// <summary>A z20 → B z60; C z18 на вала на B; C → D z54: i = 3·3 = 9.</summary>
    static (CadDocument, FeaturePart A, FeaturePart B, FeaturePart C, FeaturePart D) Reducer()
    {
        var doc = new CadDocument();
        var a = new GearTemplate { Module = 2, Teeth = 20, Width = 16, BoreD = 0 };
        var pa = Add(doc, a, Frame3D.Identity);
        var b = GearPair.Mate(a, 60); b.BoreD = 0;
        var pb = Add(doc, b, GearPair.Pose(Pose(pa), a, b));
        var c = new GearTemplate { Module = 2.5, Teeth = 18, Width = 20, BoreD = 0, Coaxial = true, MateLink = b.Link, ShaftOffset = 20 };
        c.MateSpin = b.Spin;
        var pc = Add(doc, c, Pose(pb).Compose(Frame3D.Translation(new Vector3D(0, 0, 20))));
        var d = GearPair.Mate(c, 54); d.BoreD = 0; d.MateAngle = 90;
        var pd = Add(doc, d, GearPair.Pose(Pose(pc), c, d));
        Assert.Null(GearPair.Check(c, d));
        return (doc, pa, pb, pc, pd);
    }

    [Fact]
    public void Two_Stage_Reducer_Turns_By_Product()
    {
        var (doc, pa, pb, pc, pd) = Reducer();
        var r = GearLoads.Ratios(doc, pa, 1, 0);
        T.AssertEq(1.0 / 3, Math.Abs(r[pb]), 1e-6);
        T.AssertEq(r[pb], r[pc], 1e-9);                    // на същия вал — едни и същи обороти и посока
        T.AssertEq(1.0 / 9, Math.Abs(r[pd]), 1e-6);
        Assert.Equal(Math.Sign(r[pa]), Math.Sign(r[pd]));  // две външни зацепвания — същата посока
        // C е на оста на B, на 20 мм по нея
        var fb = Pose(pb); var fc = Pose(pc);
        var dv = fb.Inverse().Transform((Point3D)fc.T);
        T.AssertEq(0, dv.X, 1e-9); T.AssertEq(0, dv.Y, 1e-9); T.AssertEq(20, dv.Z, 1e-9);
        // след завъртане и преместване на входа всичко остава на мястото си
        Templates.Turn(doc, pa, 0.7);
        pa.X += 30; pa.RotZ += 15;
        Templates.FollowAll(doc);
        Assert.Empty(Templates.FollowAll(doc));
        dv = Pose(pb).Inverse().Transform((Point3D)Pose(pc).T);
        T.AssertEq(20, dv.Z, 1e-9); T.AssertEq(0, Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y), 1e-9);
        var c = (GearTemplate)pc.Features[0]; var d = (GearTemplate)pd.Features[0];
        T.AssertEq(GearPair.CenterDistance(c, d), (Pose(pd).T - Pose(pc).T).Length, 1e-9);
        // смяна на зъбите на B не мести C от вала му, а D пак е на междуосието от C
        ((GearTemplate)pb.Features[0]).Teeth = 50;
        Templates.Sync(doc, pb.Features[0] as TemplateFeature ?? throw new Exception());
        T.AssertEq(GearPair.CenterDistance(c, d), (Pose(pd).T - Pose(pc).T).Length, 1e-9);
        T.AssertEq(1.0 / 7.5, Math.Abs(GearLoads.Ratios(doc, pa, 1, 0)[pd]), 1e-6);
        // копие — свободно колело
        var copy = (FeaturePart)CadDocument.Clone<Solid3D>(pc);
        Templates.Relink(copy);
        Assert.False(((GearTemplate)copy.Features[0]).Coaxial);
    }

    [Fact]
    public void Loads_Through_Shaft_Without_Mesh()
    {
        var (doc, pa, pb, pc, pd) = Reducer();
        var rep = GearLoads.Compute(doc, pa, PlanetMode.CarrierFixed, 3, 1500, 0.98, 150);
        Assert.Equal(2, rep.Meshes.Count);                  // A–B и C–D, без B–C
        var lb = rep.Parts.Single(p => p.Part == pb); var lc = rep.Parts.Single(p => p.Part == pc); var ld = rep.Parts.Single(p => p.Part == pd);
        T.AssertEq(lb.Power, lc.Power, 1e-9);               // валът не губи мощност
        T.AssertEq(lb.Torque, lc.Torque, 1e-9);
        T.AssertEq(3000 * 0.98 * 0.98, ld.Power, 1e-6);
        T.AssertEq(3000 / (1500 * 2 * Math.PI / 60) * 9 * 0.98 * 0.98, ld.Torque, 1e-6);
        Assert.Contains("същия вал", lc.Role);
        var m2 = rep.Meshes.Single(m => m.A == pc);
        double v = 1500.0 / 3 * 2 * Math.PI / 60 * 2.5 * 18 / 2000;
        T.AssertEq(3000 * 0.98 / v, m2.Ft, 1e-4);
        Assert.DoesNotContain(rep.Notes, n => n.Contains("няколко детайла"));
    }

    [Fact]
    public void Bevel_Then_Spur_On_Its_Shaft()
    {
        var doc = new CadDocument();
        var a = new GearTemplate { Module = 2.5, Teeth = 16, Width = 14, BoreD = 0 };
        var pa = Add(doc, a, Frame3D.Identity);
        BevelPair.Adapt(a, 32);
        var b = BevelPair.Mate(a, 32); b.BoreD = 0;
        var pb = Add(doc, b, GearPair.Pose(Pose(pa), a, b));
        var c = new GearTemplate { Module = 2, Teeth = 20, Width = 15, BoreD = 0, Coaxial = true, MateLink = b.Link, ShaftOffset = -30 };
        c.MateSpin = b.Spin;
        var pc = Add(doc, c, Pose(pb).Compose(Frame3D.Translation(new Vector3D(0, 0, -30))));
        var d = GearPair.Mate(c, 60); d.BoreD = 0;
        var pd = Add(doc, d, GearPair.Pose(Pose(pc), c, d));
        Assert.Null(c.Validate());
        var r = GearLoads.Ratios(doc, pa, 1, 0);
        T.AssertEq(0.5, Math.Abs(r[pc]), 1e-6);
        T.AssertEq(0.5 / 3, Math.Abs(r[pd]), 1e-6);
        // оста на C е оста на B (под 90° спрямо A)
        var axC = Pose(pc).Rotate(new Vector3D(0, 0, 1));
        T.AssertEq(0, Vector3D.DotProduct(axC, new Vector3D(0, 0, 1)), 1e-9);
        // смяна на зъбите на конусното следващо → C остава на вала на B
        b.Teeth = 40;
        Templates.Sync(doc, b);
        Assert.Equal(40, a.BevelMate);
        var dv = Pose(pb).Inverse().Transform((Point3D)Pose(pc).T);
        T.AssertEq(-30, dv.Z, 1e-9);
        T.AssertEq(16.0 / 40, Math.Abs(GearLoads.Ratios(doc, pa, 1, 0)[pc]), 1e-6);
    }
}
