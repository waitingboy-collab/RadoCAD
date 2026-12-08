using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.11: готови шаблони (кутия/корпус, Г-скоба, фланец, профил).</summary>
[Collection("FeatureCache")]
public class TemplateTests
{
    static double Poly(int n) => n / (2 * Math.PI) * Math.Sin(2 * Math.PI / n); // площ на n-ъгълник / площ на кръга
    static double Circle(double d, int n) => Math.PI * d * d / 4 * Poly(n);

    static FeaturePart Make(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var p = Templates.Part(t);
        p.Evaluate();
        Assert.True(t.Error == null, t.Error);
        return p;
    }

    static Rect3D Bounds(FeaturePart p) => PolyUtil.Bounds(p.Evaluate().Body);

    static void HasDims(List<Entity2D> d, int min)
    {
        Assert.True(d.OfType<DimensionEntity>().Count() >= min, $"размери: {d.OfType<DimensionEntity>().Count()}");
        Assert.Contains(d, e => e.Layer == "Контур" || e is CircleEntity);
    }

    [Fact]
    public void Box_Solid_And_Hollow()
    {
        var solid = Make(new BoxTemplate { Width = 120, Depth = 80, Height = 60, Hollow = false });
        T.AssertEq(120 * 80 * 60, T.Volume(solid), 0.5);

        var t = new BoxTemplate { Width = 200, Depth = 150, Height = 100, Hollow = true, Wall = 3, OpenTop = true };
        var p = Make(t);
        double inner = (200 - 6) * (150 - 6) * (100 - 3);
        T.AssertEq(200 * 150 * 100 - inner, T.Volume(p), 1);
        var b = Bounds(p);
        T.AssertEq(200, b.SizeX, 1e-6); T.AssertEq(150, b.SizeY, 1e-6); T.AssertEq(100, b.SizeZ, 1e-6);
        Assert.False(PolyUtil.Inside(p.Evaluate().Body, new Point3D(100, 75, 50)));  // вътре е празно
        Assert.True(PolyUtil.Inside(p.Evaluate().Body, new Point3D(1.5, 75, 50)));   // стената
        Assert.Equal("Корпус 200×150×100", p.Name);

        // затворена куха кутия
        t.OpenTop = false;
        T.AssertEq(200 * 150 * 100 - (194.0 * 144 * 94), T.Volume(p), 1);
        HasDims(t.Drawing(), 3);
    }

    [Fact]
    public void Box_EditedLater_Recomputes()
    {
        var t = new BoxTemplate { Width = 100, Depth = 100, Height = 50, Hollow = false };
        var p = Make(t);
        int before = FeatureCache.Evaluations;
        t.Height = 80;
        T.AssertEq(100 * 100 * 80, T.Volume(p), 0.5);
        Assert.Equal(1, FeatureCache.Evaluations - before);
        // грешни размери → грешка, без срив
        t.Width = -5;
        p.Evaluate();
        Assert.NotNull(t.Error);
    }

    [Fact]
    public void Box_Validation()
    {
        Assert.NotNull(new BoxTemplate { Width = 0 }.Validate());
        Assert.NotNull(new BoxTemplate { Width = 10, Depth = 10, Height = 10, Hollow = true, Wall = 5 }.Validate());
        Assert.NotNull(new BoxTemplate { Hollow = true, Wall = 0 }.Validate());
        Assert.Null(new BoxTemplate { Width = 10, Depth = 10, Height = 10, Hollow = false, Wall = 50 }.Validate());
    }

    [Fact]
    public void Box_Lid()
    {
        var box = new BoxTemplate { Width = 200, Depth = 150, Height = 100 };
        var lid = Templates.Lid(box, 4);
        lid.Evaluate();
        T.AssertEq(200 * 150 * 4, T.Volume(lid), 0.5);
        T.AssertEq(120, lid.Z, 1e-9);
        Assert.StartsWith("Капак", lid.Name);
        Assert.Equal(2, Templates.LidDrawing(box, 4).Count);
    }

    [Fact]
    public void Bracket_NoHoles_SharpCorner()
    {
        var t = new BracketTemplate { Leg1 = 80, Leg2 = 60, Width = 40, Thickness = 5, Radius = 0, Holes = 0 };
        var p = Make(t);
        double area = 80 * 5 + 5 * (60 - 5);
        T.AssertEq(area * 40, T.Volume(p), 0.5);
        var b = Bounds(p);
        T.AssertEq(80, b.SizeX, 1e-6); T.AssertEq(40, b.SizeY, 1e-6); T.AssertEq(60, b.SizeZ, 1e-6);
        T.AssertEq(0, b.X, 1e-6); T.AssertEq(0, b.Y, 1e-6); T.AssertEq(0, b.Z, 1e-6);
    }

    [Fact]
    public void Bracket_FilletAndHoles()
    {
        var t = new BracketTemplate { Leg1 = 80, Leg2 = 60, Width = 40, Thickness = 5, Radius = 5, Holes = 2, HoleD = 9 };
        var p = Make(t);
        // профил: Г + вътрешно закръгление (R² − πR²/4, 12 отсечки)
        double fillet = 25 - 12 * 0.5 * 25 * Math.Sin(Math.PI / 24); // квадрат R×R без сектора (12 хорди)
        double area = 80 * 5 + 5 * 55;
        double holes = 4 * Circle(9, 48) * 5;
        double v = T.Volume(p);
        T.AssertEq(area * 40 + fillet * 40 - holes, v, 3);
        var body = p.Evaluate().Body;
        var xs = t.HolePositions(80);
        Assert.Equal(2, xs.Length);
        Assert.False(PolyUtil.Inside(body, new Point3D(xs[0], 20, 2.5)));   // отвор в хоризонталното рамо
        Assert.True(PolyUtil.Inside(body, new Point3D(xs[0], 2, 2.5)));
        var zs = t.HolePositions(60);
        Assert.False(PolyUtil.Inside(body, new Point3D(2.5, 20, zs[1])));   // отвор във вертикалното рамо
        Assert.True(PolyUtil.Inside(body, new Point3D(6, 20, 6)));           // закръглението е материал
        HasDims(t.Drawing(), 3);
    }

    [Fact]
    public void Bracket_Validation()
    {
        Assert.NotNull(new BracketTemplate { Thickness = 100 }.Validate());
        Assert.NotNull(new BracketTemplate { HoleD = 50 }.Validate());
        Assert.NotNull(new BracketTemplate { Holes = 10, HoleD = 9 }.Validate());
        Assert.NotNull(new BracketTemplate { Radius = 70 }.Validate());
        Assert.Null(new BracketTemplate().Validate());
    }

    [Fact]
    public void Flange_VolumeAndHoles()
    {
        var t = new FlangeTemplate { OuterD = 160, CenterD = 60, Bolts = 6, BoltD = 14, BoltCircle = 120, Thickness = 16, Segments = 72 };
        var p = Make(t);
        double expected = (Circle(160, 72) - Circle(60, 72) - 6 * Circle(14, 36)) * 16;
        T.AssertEq(expected, T.Volume(p), 1);
        var body = p.Evaluate().Body;
        var c = t.BoltCenters();
        Assert.Equal(6, c.Count);
        T.AssertEq(60, Geo.Dist(c[0], new Point(0, 0)), 1e-9);
        T.AssertEq(60, Geo.Dist(c[0], c[1]), 1e-9);                           // 6 отвора на Ø120: хорда = R
        Assert.False(PolyUtil.Inside(body, new Point3D(c[2].X, c[2].Y, 8)));
        Assert.False(PolyUtil.Inside(body, new Point3D(0, 0, 8)));
        Assert.True(PolyUtil.Inside(body, new Point3D(45, 10, 8)));
        HasDims(t.Drawing(), 2);
        Assert.Equal(1 + 1 + 1 + 6, t.Drawing().OfType<CircleEntity>().Count()); // външен, централен, болтова окр., 6 отвора
    }

    [Fact]
    public void Flange_Validation()
    {
        Assert.NotNull(new FlangeTemplate { BoltCircle = 150 }.Validate());       // излизат навън
        Assert.NotNull(new FlangeTemplate { CenterD = 110 }.Validate());          // застъпване с централния
        Assert.NotNull(new FlangeTemplate { Bolts = 40 }.Validate());             // застъпване помежду им
        Assert.NotNull(new FlangeTemplate { CenterD = 200 }.Validate());
        Assert.Null(new FlangeTemplate { Bolts = 0, CenterD = 0 }.Validate());
    }

    [Theory]
    [InlineData(ProfileShape.L, 50 * 5 + 5 * 45)]
    [InlineData(ProfileShape.U, 50 * 5 + 2 * 5 * 45)]
    [InlineData(ProfileShape.T, 50 * 5 + 5 * 45)]
    public void Profile_Sections(ProfileShape shape, double area)
    {
        var t = new ProfileTemplate { Shape = shape, Width = 50, Height = 50, Thickness = 5, Length = 300 };
        T.AssertEq(area, t.Area(), 1e-9);
        var p = Make(t);
        T.AssertEq(area * 300, T.Volume(p), 0.5);
        var b = Bounds(p);
        T.AssertEq(300, b.SizeX, 1e-6); T.AssertEq(50, b.SizeY, 1e-6); T.AssertEq(50, b.SizeZ, 1e-6);
        HasDims(t.Drawing(), 3);
    }

    [Fact]
    public void Profile_LengthEdit_And_Validation()
    {
        var t = new ProfileTemplate { Shape = ProfileShape.U, Width = 60, Height = 40, Thickness = 4, Length = 200 };
        var p = Make(t);
        t.Length = 1000;
        T.AssertEq(t.Area() * 1000, T.Volume(p), 1);
        Assert.NotNull(new ProfileTemplate { Shape = ProfileShape.U, Width = 8, Thickness = 4 }.Validate());
        Assert.NotNull(new ProfileTemplate { Length = 0 }.Validate());
    }

    [Fact]
    public void Template_ThenPushPull_AndSaveLoad()
    {
        // след шаблона може да се добавят операции; всичко се записва и чете
        var t = new BoxTemplate { Width = 100, Depth = 60, Height = 40, Hollow = false };
        var p = Make(t);
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = new Vector3D(0, 0, 1), Distance = 10 });
        T.AssertEq(100 * 60 * 50, T.Volume(p), 0.5);

        var doc = new CadDocument();
        doc.Solids.Add(p);
        foreach (var x in Templates.All()) doc.Solids.Add(Templates.Part(x));
        var back = CadDocument.FromJson(doc.ToJson());
        Assert.Equal(doc.Solids.Count, back.Solids.Count);
        for (int i = 0; i < doc.Solids.Count; i++)
            T.AssertEq(T.Volume(doc.Solids[i]), T.Volume(back.Solids[i]), 1e-6);
        Assert.IsType<BoxTemplate>(((FeaturePart)back.Solids[0]).Features[0]);
    }

    [Fact]
    public void AllDefaults_AreValid_AndBuild()
    {
        foreach (var t in Templates.All())
        {
            var p = Make(t);
            Assert.True(T.Volume(p) > 0, t.Title());
            Assert.NotEmpty(t.Drawing());
        }
    }
}
