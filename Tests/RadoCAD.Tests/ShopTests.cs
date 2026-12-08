using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.15: лесен режим за цеха — размери в 3D, технологична карта, водач.</summary>
[Collection("FeatureCache")]
public class ShopTests
{
    static readonly Vector3D Up = new(0, 0, 1);

    static FeaturePart BoxWithHole()
    {
        var p = FeaturePart.FromSolid(new BoxSolid { Width = 100, Depth = 60, Height = 40 });
        p.Name = "Плоча";
        var h = new HoleFeature { Type = HoleType.Simple, Size = MetricSize.M10, ThroughAll = true };   // Ø11
        h.Spots.Add(new HoleSpot { P = new Point3D(30, 30, 40), N = Up });
        h.Spots.Add(new HoleSpot { P = new Point3D(70, 30, 40), N = Up });
        p.Features.Add(h);
        p.Evaluate();
        return p;
    }

    [Fact]
    public void Overall_ThreeDims_WithTheSizes()
    {
        var b = new Rect3D(10, 20, 0, 100, 60, 40);
        var d = ShopDims.Overall(b);
        Assert.Equal(new[] { "100", "60", "40" }, d.Select(x => x.Text).ToArray());
        // размерната линия по X е с дължина 100 и е пред детайла (y < 20)
        var (a, c) = d[0].Lines[0];
        T.AssertEq(100, (c - a).Length);
        Assert.True(a.Y < 20 && c.Y < 20);
        // по Y — вдясно от детайла, по Z — вертикална с дължина 40
        Assert.True(d[1].Lines[0].A.X > 110);
        T.AssertEq(40, (d[2].Lines[0].B - d[2].Lines[0].A).Length);
        Assert.Empty(ShopDims.Overall(Rect3D.Empty));
    }

    [Fact]
    public void WorldBounds_FollowThePosition()
    {
        var s = new BoxSolid { Width = 100, Depth = 60, Height = 40, X = 50, Z = 10 };
        var b = ShopDims.WorldBounds(s);
        T.AssertEq(50, b.X); T.AssertEq(10, b.Z); T.AssertEq(100, b.SizeX); T.AssertEq(40, b.SizeZ);
        s.RotZ = 90;
        b = ShopDims.WorldBounds(s);
        T.AssertEq(60, b.SizeX, 1e-6); T.AssertEq(100, b.SizeY, 1e-6);
    }

    [Fact]
    public void Diameters_OneLabelPerHole()
    {
        var p = BoxWithHole();
        var d = ShopDims.Diameters(p);
        // два проходни отвора Ø11: по един надпис (горният и долният ръб са на една ос)
        Assert.Equal(2, d.Count);
        Assert.All(d, x => { Assert.Equal("Ø11", x.Text); Assert.True(x.IsDiameter); });
        Assert.All(d, x => T.AssertEq(40, x.TextAt.Z, 0.1));                       // горните — на горната стена
        T.AssertEq(11, (x(d[0]).B - x(d[0]).A).Length, 0.05);
        Assert.Equal(1, ShopDims.Diameters(p, max: 1).Count);

        // вал: Ø40 веднъж (двата края са на една ос)
        var shaft = FeaturePart.FromSolid(new CylinderSolid { Radius = 20, Height = 50, Segments = 64 });
        var ds = ShopDims.Diameters(shaft);
        Assert.Single(ds);
        Assert.Equal("Ø40", ds[0].Text);
        Assert.Equal(4, ShopDims.For(shaft).Count);                                 // 3 габаритни + Ø40
        // закръгление (част от цилиндър) — без надпис
        var slot = new List<Point> { new(0, -10), new(40, -10) };
        for (int i = 1; i < 32; i++) { double a = -Math.PI / 2 + Math.PI * i / 32; slot.Add(new Point(40 + 10 * Math.Cos(a), 10 * Math.Sin(a))); }
        slot.Add(new Point(40, 10)); slot.Add(new Point(0, 10));
        Assert.Empty(ShopDims.Diameters(FeaturePart.FromSolid(new ExtrudeSolid { Outline = slot, Height = 10 })));
        // преместен детайл: надписът е в света
        shaft.X = 100;
        T.AssertEq(100, ShopDims.Diameters(shaft)[0].Lines[0].A.X + 20, 0.5);
        static (Point3D A, Point3D B) x(Dim3D d) => d.Lines[0];
    }

    [Fact]
    public void TechCard_StepsFromHistory()
    {
        var p = BoxWithHole();
        p.Material = MaterialKind.Aluminium;
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = -5, Region = PushRegion.Rect, X1 = 40, Y1 = 10, X2 = 60, Y2 = 50 });
        var off = new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = 3, Suppressed = true };
        p.Features.Add(off);
        p.Evaluate();
        var card = TechCard.For(p, 4);
        Assert.Equal("Плоча", card.Part);
        Assert.Equal("Алуминий", card.Material);
        Assert.Equal("100 × 60 × 40 мм", card.Size);
        Assert.Equal(4, card.Quantity);
        T.AssertEq(card.MassKg * 4, card.TotalMassKg);
        T.AssertEq(MassCalc.Of(p).Mass, card.MassKg);
        var ops = card.Steps.Select(s => s.Operation).ToArray();
        Assert.Equal(new[] { "Заготовка", "Оформяне", "Пробиване", "Фрезоване", "Контрол" }, ops);   // изключената липсва
        Assert.Equal(Enumerable.Range(1, 5), card.Steps.Select(s => s.No));
        Assert.Contains("M10", card.Steps[2].Detail);
        Assert.Equal("Кутия 100 × 60 × 40 мм", card.Steps[1].Detail);
        Assert.Empty(card.Warnings);
        var text = card.Text();
        Assert.Contains("ТЕХНОЛОГИЧНА КАРТА — Плоча", text);
        Assert.Contains("брой: 4", text);
        Assert.Contains("4. Фрезоване", text);
    }

    [Fact]
    public void TechCard_ErrorsAreWarned_TemplatesAndCylinders()
    {
        var p = Templates.Part(new ShaftTemplate { Steps = "30×40; 40×60", Chamfer = 0 });
        var bad = new HoleFeature { Size = MetricSize.M8 };
        bad.Spots.Add(new HoleSpot { P = new Point3D(500, 500, 500), N = Up });   // далеч от детайла
        p.Features.Add(bad);
        p.Evaluate();
        var card = TechCard.For(p);
        Assert.Equal("Оформяне", card.Steps[1].Operation);
        Assert.Contains("стъпален вал", card.Steps[1].Detail);
        if (bad.Error != null)
        {
            Assert.Single(card.Warnings);
            Assert.DoesNotContain(card.Steps, s => s.Operation == "Пробиване");
        }
        Assert.Equal(("Струговане / разстъргване", new PushPullFeature { Surface = PushSurface.Cylinder, Distance = -1 }.Summary()),
            TechCard.Operation(new PushPullFeature { Surface = PushSurface.Cylinder, Distance = -1 }));
        Assert.Null(TechCard.Operation(new SketchFeature()));

        // обикновено тяло (без история)
        var plain = TechCard.For(new CylinderSolid { Radius = 10, Height = 20, Name = "Щифт" });
        Assert.Equal(new[] { "Заготовка", "Оформяне", "Контрол" }, plain.Steps.Select(s => s.Operation).ToArray());
    }

    [Fact]
    public void Guides_AdvanceWithTheDocument()
    {
        var g = Guides.All[0];
        var doc = new CadDocument();
        Assert.Equal(0, Guides.NextUndone(g, doc));
        doc.Solids.Add(Templates.Part(new BoxTemplate()));
        Assert.Equal(1, Guides.NextUndone(g, doc));            // „Проверете размерите“ — ръчна стъпка
        Assert.Equal(2, Guides.NextUndone(g, doc, 2));         // издърпване още няма
        var part = (FeaturePart)doc.Solids[0];
        part.Features.Add(new PushPullFeature { P = new Point3D(100, 75, 100), N = Up, Distance = 5 });
        Assert.Equal(3, Guides.NextUndone(g, doc, 2));
        var h = new HoleFeature();
        h.Spots.Add(new HoleSpot { P = new Point3D(50, 50, 105), N = Up });
        part.Features.Add(h);
        Assert.Equal(4, Guides.NextUndone(g, doc, 2));
        doc.Entities.Add(new LineEntity());
        Assert.Equal(5, Guides.NextUndone(g, doc, 2));         // картата — ръчна
        h.Suppressed = true;
        Assert.Equal(3, Guides.NextUndone(g, doc, 2));         // изключеният отвор не се брои

        // всички водачи: стъпки с текст; командите съществуват в програмата
        var code = string.Concat(Directory.GetFiles(T.RepoRoot(), "MainWindow*.cs").Select(File.ReadAllText));
        foreach (var gg in Guides.All)
        {
            Assert.NotEmpty(gg.Steps);
            foreach (var s in gg.Steps)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Title));
                Assert.False(string.IsNullOrWhiteSpace(s.Text));
                if (s.Command != null) Assert.Contains($"case \"{s.Command}\":", code);
            }
        }
        // кутия с капак: първата стъпка е готова, когато има капак
        var g2 = Guides.All[1];
        var d2 = new CadDocument();
        var box = new BoxTemplate();
        d2.Solids.Add(Templates.Part(box));
        Assert.Equal(0, Guides.NextUndone(g2, d2));
        d2.Solids.Add(Templates.Lid(box, 4));
        Assert.Equal(1, Guides.NextUndone(g2, d2));
    }

    [Fact]
    public void ShopCommands_WorkAlsoDuringSketch()
    {
        // командите за цеха се обработват преди проверката „първо завършете скицата“
        var code = File.ReadAllText(Path.Combine(T.RepoRoot(), "MainWindow.Features.cs"));
        int guard = code.IndexOf("if (sketch != null)", code.IndexOf("bool FeatureCommand(", StringComparison.Ordinal), StringComparison.Ordinal);
        foreach (var c in new[] { "DIMS3D", "CARD", "GUIDE" })
        {
            int at = code.IndexOf($"case \"{c}\":", StringComparison.Ordinal);
            Assert.True(at > 0 && at < guard, c);
        }
    }

    [Fact]
    public void HolePositions_FromTheEdges()
    {
        var p = BoxWithHole();                                   // отвори в (30, 30) и (70, 30) на 100×60×40
        var d = ShopDims.HolePositions(p);
        Assert.All(d, x => Assert.True(x.IsPosition));
        Assert.Equal(new[] { "30", "30", "70" }, d.Select(x => x.Text).OrderBy(x => x).ToArray());   // Y = 30 — веднъж
        Assert.All(d, x => T.AssertEq(40, x.Lines[0].B.Z, 0.01));                                 // на горната стена
        // преместен детайл: разстоянията са същите (от ръбовете му)
        p.X = 200; p.Y = -50;
        Assert.Equal(new[] { "30", "30", "70" }, ShopDims.HolePositions(p).Select(x => x.Text).OrderBy(x => x).ToArray());
        // вал: няма отвори
        Assert.Empty(ShopDims.HolePositions(FeaturePart.FromSolid(new CylinderSolid { Radius = 10, Height = 20 })));
        Assert.Equal(3 + 2 + 3, ShopDims.For(p).Count);                                           // габарит + Ø + позиции
    }
}
