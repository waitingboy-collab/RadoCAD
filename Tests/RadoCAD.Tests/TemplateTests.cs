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

    // ───────────── 0.14: капак с фалц, обновяване на 2D, вал, втулка, ребро ─────────────

    static (CadDocument Doc, FeaturePart Box, BoxTemplate T, FeaturePart Lid, LidTemplate L) BoxWithLid(bool lip)
    {
        var doc = new CadDocument();
        var t = new BoxTemplate { Width = 200, Depth = 150, Height = 100, Hollow = true, Wall = 3, OpenTop = true };
        var box = Templates.Part(t);
        var lt = Templates.LidFor(t, 4, lip, 5);
        var lid = Templates.LidPart(t, lt);
        doc.Solids.Add(box); doc.Solids.Add(lid);
        Templates.Place(doc, t, t.Drawing(), new Vector(500, 0));
        Templates.Place(doc, lt, lt.Drawing(), new Vector(500, 0));
        box.Evaluate(); lid.Evaluate();
        return (doc, box, t, lid, lt);
    }

    [Fact]
    public void Lid_WithLip_FitsTheOpening()
    {
        var (_, _, _, lid, lt) = BoxWithLid(true);
        Assert.Null(lt.Error);
        // плоча + пръстен (фалц): отвън 200 − 2·(3 + 0.2), дебелина 2, височина 5
        double a = 200 - 6.4, b = 150 - 6.4;
        double ring = (a * b - (a - 4) * (b - 4)) * 5;
        T.AssertEq(200 * 150 * 4 + ring, T.Volume(lid), 1);
        var bb = Bounds(lid);
        T.AssertEq(-5, bb.Z, 1e-6);
        T.AssertEq(120, lid.Z, 1e-9);                                      // 100 + 20 над кутията
        Assert.True(PolyUtil.Inside(lid.Evaluate().Body, new Point3D(3.2 + 1, 75, -2.5)));   // в стената на фалца
        Assert.False(PolyUtil.Inside(lid.Evaluate().Body, new Point3D(2, 75, -2.5)));        // хлабината
        Assert.False(PolyUtil.Inside(lid.Evaluate().Body, new Point3D(100, 75, -2.5)));      // вътре е празно
    }

    [Fact]
    public void Lid_Lip_Validation()
    {
        var closed = new BoxTemplate { Hollow = true, OpenTop = false };
        Assert.Contains("отворена", Templates.LidFor(closed, 4, true).Validate());
        var solid = new BoxTemplate { Hollow = false };
        Assert.NotNull(Templates.LidFor(solid, 4, true).Validate());
        Assert.Null(Templates.LidFor(solid, 4, false).Validate());
        var small = new BoxTemplate { Width = 12, Depth = 12, Height = 50, Wall = 3 };
        var l = Templates.LidFor(small, 2, true); l.LipWidth = 3;
        Assert.Contains("не се побира", l.Validate());
        var tall = Templates.LidFor(new BoxTemplate { Height = 20, Wall = 3 }, 2, true, 30);
        Assert.Contains("по-висок", tall.Validate());
    }

    [Fact]
    public void Lid_FollowsTheBox()
    {
        var (doc, box, t, lid, lt) = BoxWithLid(true);
        lid.Z += 7;                                    // потребителят е вдигнал капака още малко
        t.Width = 240; t.Height = 130;
        box.Evaluate();
        var changed = Templates.Sync(doc, t);
        Assert.Equal(new[] { lid }, changed);
        T.AssertEq(240, lt.Width); T.AssertEq(130, lt.BoxHeight);
        T.AssertEq(120 + 7 + 30, lid.Z, 1e-9);         // следва височината, отместването на потребителя остава
        T.AssertEq(240, Bounds(lid).SizeX, 1e-6);
        Assert.Contains("240", lid.Name);
        // стената на кутията се сменя → фалцът се отмества
        t.Wall = 5;
        Templates.Sync(doc, t);
        T.AssertEq(5, lt.Wall);
        Assert.False(PolyUtil.Inside(lid.Evaluate().Body, new Point3D(4.5, 75, -2.5)));
        Assert.True(PolyUtil.Inside(lid.Evaluate().Body, new Point3D(6, 75, -2.5)));
    }

    [Fact]
    public void Drawing_UpdatesWithSizes_AtTheSamePlace()
    {
        var (doc, box, t, _, lt) = BoxWithLid(false);
        var other = new LineEntity { P1 = new Point(0, 0), P2 = new Point(10, 0) };
        doc.Entities.Insert(0, other);
        int n = Templates.DrawingOf(doc, t).Count;
        Assert.True(n > 3);
        var before = Templates.DrawingOf(doc, t).OfType<RectEntity>().First();
        T.AssertEq(500, before.P1.X);
        T.AssertEq(700, before.P2.X);

        t.Width = 260;
        Templates.Sync(doc, t);
        var front = Templates.DrawingOf(doc, t).OfType<RectEntity>().First();
        T.AssertEq(500, front.P1.X);                    // същото място
        T.AssertEq(760, front.P2.X);                    // новата ширина
        Assert.Equal(n, Templates.DrawingOf(doc, t).Count);
        Assert.Contains(other, doc.Entities);           // чуждите обекти остават
        // размерите показват новата ширина
        Assert.Contains(Templates.DrawingOf(doc, t).OfType<DimensionEntity>(), d => Math.Abs(Geo.Dist(d.P1, d.P2) - 260) < 1e-9);
        // капакът (свързан) също е начертан наново с новата ширина
        Assert.Contains(Templates.DrawingOf(doc, lt).OfType<RectEntity>(), r => Math.Abs(Math.Abs(r.P2.X - r.P1.X) - 260) < 1e-9);
    }

    [Fact]
    public void Drawing_MovedByUser_StaysMoved_CopiesSurvive()
    {
        var (doc, _, t, _, _) = BoxWithLid(false);
        foreach (var e in Templates.DrawingOf(doc, t)) e.Translate(new Vector(0, 300));
        var copy = CadDocument.Clone(Templates.DrawingOf(doc, t).OfType<RectEntity>().First());
        Assert.Null(copy.Source);                        // копието не е част от шаблона
        doc.Entities.Add(copy);
        t.Height = 120;
        Templates.Sync(doc, t);
        var front = Templates.DrawingOf(doc, t).OfType<RectEntity>().First();
        T.AssertEq(300, Math.Min(front.P1.Y, front.P2.Y), 1e-9);
        T.AssertEq(420, Math.Max(front.P1.Y, front.P2.Y), 1e-9);
        Assert.Contains(copy, doc.Entities);

        // изтрит чертеж не се появява отново; грешни размери → старият чертеж остава
        int n = Templates.DrawingOf(doc, t).Count;
        t.Wall = 500;
        Assert.Equal(0, Templates.Redraw(doc, t));
        Assert.Equal(n, Templates.DrawingOf(doc, t).Count);
        t.Wall = 3;
        doc.Entities.RemoveAll(e => e.Source == Templates.Tag(t));
        Assert.Equal(0, Templates.Redraw(doc, t));
    }

    [Fact]
    public void Link_SavedAndLoaded_RelinkOnCopy()
    {
        var (doc, _, t, _, _) = BoxWithLid(true);
        var back = CadDocument.FromJson(doc.ToJson());
        var bt = (BoxTemplate)((FeaturePart)back.Solids[0]).Features[0];
        var bl = (LidTemplate)((FeaturePart)back.Solids[1]).Features[0];
        Assert.Equal(t.Link, bt.Link);
        Assert.Equal(bt.Link, bl.BoxLink);
        Assert.True(bl.Lip);
        Assert.Equal(Templates.DrawingOf(doc, t).Count, Templates.DrawingOf(back, bt).Count);
        bt.Depth = 170;
        Assert.Single(Templates.Sync(back, bt));
        T.AssertEq(170, bl.Depth);

        var copy = CadDocument.Clone<Solid3D>(back.Solids[0]) as FeaturePart;
        Templates.Relink(copy!);
        Assert.Null(((TemplateFeature)copy!.Features[0]).Link);
        // старите файлове (без връзка) — синхронизацията не прави нищо
        var old = new BoxTemplate();
        Assert.Empty(Templates.Sync(back, old));
    }

    [Fact]
    public void Shaft_StepsVolumeAndDrawing()
    {
        var t = new ShaftTemplate { Steps = "30×40; 40×60; Ø30x40", Chamfer = 0, Segments = 64 };
        var p = Make(t);
        T.AssertEq(Circle(30, 64) * 80 + Circle(40, 64) * 60, T.Volume(p), 1);
        var b = Bounds(p);
        T.AssertEq(140, b.SizeX, 1e-6);
        T.AssertEq(0, b.X, 1e-6);
        T.AssertEq(40, b.SizeY, 0.1);
        Assert.Equal("Вал Ø40 L=140", t.PartName());
        var d = t.Drawing();
        HasDims(d, 7);
        Assert.Equal(3, d.OfType<DimensionEntity>().Count(x => x.Prefix == "Ø"));

        // фаска на краищата: по-малък обем
        double v0 = T.Volume(p);
        t.Chamfer = 2;
        p.Evaluate();
        Assert.True(T.Volume(p) < v0 - 100);
        Assert.Null(t.Error);
    }

    [Fact]
    public void Shaft_ParseAndValidation()
    {
        Assert.Equal(2, new ShaftTemplate { Steps = "20,5 x 10\n25*30" }.Parse()!.Count);
        T.AssertEq(20.5, new ShaftTemplate { Steps = "20,5 x 10; 25*30" }.Parse()![0].D);
        Assert.Null(new ShaftTemplate { Steps = "abc" }.Parse());
        Assert.Contains("Ø×дължина", new ShaftTemplate { Steps = "" }.Validate());
        Assert.Contains("Фаската", new ShaftTemplate { Steps = "10×20", Chamfer = 5 }.Validate());
        Assert.NotNull(new ShaftTemplate { Steps = "10×0" }.Validate());
    }

    [Fact]
    public void Bushing_PlainAndWithCollar()
    {
        var t = new BushingTemplate { OuterD = 40, InnerD = 25, Length = 40, Segments = 64 };
        var p = Make(t);
        T.AssertEq((Circle(40, 64) - Circle(25, 64)) * 40, T.Volume(p), 1);
        Assert.False(PolyUtil.Inside(p.Evaluate().Body, new Point3D(0, 0, 20)));
        t.CollarD = 60; t.CollarT = 5;
        p.Evaluate();
        Assert.Null(t.Error);
        T.AssertEq((Circle(40, 64) - Circle(25, 64)) * 35 + (Circle(60, 64) - Circle(25, 64)) * 5, T.Volume(p), 1);
        HasDims(t.Drawing(), 5);
        Assert.Contains("яка", t.PartName());
        Assert.NotNull(new BushingTemplate { OuterD = 20, InnerD = 25 }.Validate());
        Assert.NotNull(new BushingTemplate { CollarD = 30, OuterD = 40 }.Validate());
        Assert.NotNull(new BushingTemplate { CollarD = 60, CollarT = 50, Length = 40 }.Validate());
    }

    [Fact]
    public void Rib_AreaVolumeAndValidation()
    {
        var t = new RibTemplate { Leg1 = 80, Leg2 = 60, Thickness = 6, EndFlat = 10, Notch = 8 };
        var p = Make(t);
        // трапец без триъгълника в ъгъла
        double area = 80 * 60 - 0.5 * (80 - 10) * (60 - 10) - 0.5 * 8 * 8;
        T.AssertEq(area, t.Area(), 1e-6);
        T.AssertEq(area * 6, T.Volume(p), 0.5);
        var b = Bounds(p);
        T.AssertEq(80, b.SizeX, 1e-6); T.AssertEq(6, b.SizeY, 1e-6); T.AssertEq(60, b.SizeZ, 1e-6);
        HasDims(t.Drawing(), 4);
        var sharp = new RibTemplate { Leg1 = 50, Leg2 = 50, EndFlat = 0, Notch = 0 };
        T.AssertEq(1250, sharp.Area(), 1e-6);
        Assert.NotNull(new RibTemplate { EndFlat = 60, Leg1 = 80, Leg2 = 80 }.Validate());
        Assert.NotNull(new RibTemplate { Notch = 40, Leg1 = 80, Leg2 = 80 }.Validate());
    }

    [Fact]
    public void NewTemplates_SavedAndLoaded()
    {
        var doc = new CadDocument();
        foreach (var t in new TemplateFeature[] { new ShaftTemplate(), new BushingTemplate { CollarD = 55 }, new RibTemplate() })
            doc.Solids.Add(Templates.Part(t));
        var back = CadDocument.FromJson(doc.ToJson());
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(doc.Solids[i].GetType(), back.Solids[i].GetType());
            Assert.Equal(((FeaturePart)doc.Solids[i]).Features[0].GetType(), ((FeaturePart)back.Solids[i]).Features[0].GetType());
            T.AssertEq(T.Volume(doc.Solids[i]), T.Volume(back.Solids[i]), 1e-6);
        }
    }

    [Fact]
    public void Sync_DoesNotRecomputeTwice()
    {
        var (doc, box, t, lid, _) = BoxWithLid(true);
        t.Width = 230;
        box.Evaluate();
        Templates.Sync(doc, t);               // чертежът се мести/обновява — тялото не се пипа
        int n = FeatureCache.Evaluations;
        box.Evaluate(); lid.Evaluate();
        _ = box.GeometryKey();
        Assert.Equal(n, FeatureCache.Evaluations);
        // смяна само на мястото на чертежа (потребителят го е преместил) — също без преизчисляване
        foreach (var e in Templates.DrawingOf(doc, t)) e.Translate(new Vector(5, 5));
        Templates.Redraw(doc, t);
        box.Evaluate();
        Assert.Equal(n, FeatureCache.Evaluations);
    }
}
