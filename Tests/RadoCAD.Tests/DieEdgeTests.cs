using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.33: фаски по вътрешните ръбове на пръстеновидната матрица и конус от свредлото под разширението.</summary>
[Collection("FeatureCache")]
public class DieEdgeTests
{
    static List<Csg.Poly> Body(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var b = Templates.Part(t).Evaluate().Body;
        Assert.True(t.Error == null, t.Error);
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        return b;
    }

    static RingDieTemplate Ring(double ch, int faceHoles = 0, bool both = false, double tip = 0) => new()
    {
        InnerD = 200, OuterD = 260, Width = 60, RowCount = 3, RowPitch = 12, PerRow = 40, Staggered = true, HoleSegments = 8,
        InnerChamfer = ch, FaceHoles = faceHoles, FaceBoth = both, FaceHoleDepth = 8, ReliefTip = tip,
    };

    [Theory]
    [InlineData(0, false)]
    [InlineData(6, false)]
    [InlineData(6, true)]
    public void Ring_Chamfer_Closed_And_Volume(int faceHoles, bool both)
    {
        double ch = 4;
        var plain = Body(Ring(0, faceHoles, both));
        var cut = Body(Ring(ch, faceHoles, both));
        // две фаски: триъгълно сечение ch²/2 по окръжност с радиус ri + ch/3 (многоъгълникът — до 0,1%)
        double removed = 2 * 2 * Math.PI * (100 + ch / 3) * ch * ch / 2;
        T.AssertEq(removed, PolyUtil.Volume(plain) - PolyUtil.Volume(cut), removed * 0.01);
        // в отнетия ъгъл — празно, отвъд фаската — материал (ъгъл между отворите на челото)
        double a = 0.37;
        Point3D P(double dr, double z) => new((100 + dr) * Math.Cos(a), (100 + dr) * Math.Sin(a), z);
        Assert.False(PolyUtil.Inside(cut, P(1, 1)));
        Assert.False(PolyUtil.Inside(cut, P(1, 59)));
        Assert.True(PolyUtil.Inside(cut, P(3, 3)));
        Assert.True(PolyUtil.Inside(cut, P(3, 57)));
        Assert.True(PolyUtil.Inside(plain, P(1, 1)));
        var d = Ring(ch, faceHoles, both);
        Assert.Contains(d.Drawing().OfType<TextEntity>(), t => t.Text.Contains("Фаска"));
    }

    [Fact]
    public void Ring_Chamfer_Validation()
    {
        Assert.NotNull(Ring(-1).Validate());
        Assert.NotNull(Ring(16).Validate());                     // стига до входа на първия ред (FirstZ = 18)
        var d = Ring(4, 6); d.FaceCircleD = 212;                   // отворите на челото — във фаската
        Assert.NotNull(d.Validate());
        Assert.Null(Ring(10).Validate());
    }

    [Fact]
    public void Relief_Drill_Tip_Cone()
    {
        var flat = Ring(0);
        var tipped = Ring(0, tip: 118);
        double cone = (8 - 6) / 2.0 / Math.Tan(59 * Math.PI / 180);
        T.AssertEq(PelletDie.ReliefCone(tipped), cone, 1e-12);
        T.AssertEq(PelletDie.WorkLength(flat) - cone, PelletDie.WorkLength(tipped), 1e-12);
        Assert.Contains("118°", PelletDie.Describe(tipped));
        var b0 = Body(flat); var b1 = Body(tipped);
        Assert.True(PolyUtil.Volume(b1) < PolyUtil.Volume(b0));
        // по оста на отвор 0 от първия ред: малко под стъпалото на разширението — в конуса (празно),
        // а встрани от отвора Ø6, но в Ø8 — материал при плоско дъно и празно при конус близо до стъпалото
        var row = tipped.Rows()[0];
        double rStep = 130 - 12;                                   // стъпалото (ro − дълбочината)
        Assert.False(PolyUtil.Inside(b1, new Point3D(rStep - cone * 0.5, 0, row.Pos)));
        Assert.True(PolyUtil.Inside(b0, new Point3D(rStep - 0.2, 0, row.Pos + 3.6)));
        Assert.False(PolyUtil.Inside(b1, new Point3D(rStep - 0.05, 0, row.Pos + 3.6)));
        // G-кодът: разширението — до върха на свредлото
        var o = new CAxisOptions();
        var e0 = CAxisGcode.Ops(flat, o).Single(x => x.Name == "RAZSHIRENIE").End;
        var e1 = CAxisGcode.Ops(tipped, o).Single(x => x.Name == "RAZSHIRENIE").End;
        T.AssertEq(e0 - cone, e1, 1e-9);
        // плоската матрица — също
        var fd = new FlatDieTemplate { OuterD = 200, CenterD = 40, Thickness = 30, FirstRowD = 80, RowCount = 3, RowPitch = 11, HolePitch = 11, HoleSegments = 8, ReliefTip = 118 };
        Body(fd);
        Assert.NotNull(new FlatDieTemplate { ReliefTip = 30 }.Validate());
        Assert.True(GcodeCheck.Check(tipped, o, CAxisGcode.Generate(tipped, o)).Ok);
    }
}
