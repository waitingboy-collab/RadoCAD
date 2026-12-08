using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.10: издърпване/натискане на плоско лице (PUSH).</summary>
[Collection("FeatureCache")]
public class PushPullTests
{
    static readonly Vector3D Up = new(0, 0, 1);

    /// <summary>Кутия 100×60×40 като детайл с история.</summary>
    static FeaturePart Box() => FeaturePart.FromSolid(new BoxSolid { Width = 100, Depth = 60, Height = 40 });

    static void NoErrors(FeaturePart p)
    {
        p.Evaluate();
        var bad = p.Features.Where(f => f.Error != null).Select(f => f.Kind() + ": " + f.Error).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    static Rect3D Bounds(FeaturePart p) => PolyUtil.Bounds(p.Evaluate().Body);

    [Fact]
    public void PullTopFace_BoxBecomesTaller()
    {
        var p = Box();
        var pp = new PushPullFeature { P = new Point3D(30, 20, 40), N = Up, Distance = 25 };
        p.Features.Add(pp);
        NoErrors(p);
        T.AssertEq(100 * 60 * 65, T.Volume(p), 0.5);
        T.AssertEq(65, Bounds(p).SizeZ, 1e-6);
        Assert.False(pp.IsCut);
        Assert.Equal("Издърпване", pp.Kind());
    }

    [Fact]
    public void PushTopFace_Inward_MakesItLower()
    {
        var p = Box();
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = -15 });
        NoErrors(p);
        T.AssertEq(100 * 60 * 25, T.Volume(p), 0.5);
        T.AssertEq(25, Bounds(p).SizeZ, 0.02);
    }

    [Fact]
    public void PushPartOfFace_Pocket()
    {
        var p = Box();
        var pp = new PushPullFeature
        {
            P = new Point3D(50, 30, 40), N = Up, Distance = -12,
            Region = PushRegion.Rect, X1 = 30, Y1 = 20, X2 = 70, Y2 = 45,
        };
        p.Features.Add(pp);
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 - 40 * 25 * 12, T.Volume(p), 0.5);
        var body = p.Evaluate().Body;
        Assert.False(PolyUtil.Inside(body, new Point3D(50, 30, 35)));  // в джоба
        Assert.True(PolyUtil.Inside(body, new Point3D(50, 30, 25)));   // под дъното
        Assert.True(PolyUtil.Inside(body, new Point3D(10, 10, 39)));   // извън джоба
        Assert.Equal("Натискане", pp.Kind());
    }

    [Fact]
    public void PushRectPastTheEdge_Step()
    {
        // правоъгълникът излиза извън стената — изрязва се стъпало по левия край
        var p = Box();
        p.Features.Add(new PushPullFeature
        {
            P = new Point3D(10, 30, 40), N = Up, Distance = -10,
            Region = PushRegion.Rect, X1 = -20, Y1 = -20, X2 = 30, Y2 = 80,
        });
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 - 30 * 60 * 10, T.Volume(p), 0.5);
        var body = p.Evaluate().Body;
        Assert.False(PolyUtil.Inside(body, new Point3D(15, 30, 35)));
        Assert.True(PolyUtil.Inside(body, new Point3D(40, 30, 35)));
    }

    [Fact]
    public void PullPartOfFace_Boss()
    {
        var p = Box();
        p.Features.Add(new PushPullFeature
        {
            P = new Point3D(50, 30, 40), N = Up, Distance = 8,
            Region = PushRegion.Rect, X1 = 40, Y1 = 20, X2 = 60, Y2 = 40,
        });
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 + 20 * 20 * 8, T.Volume(p), 0.5);
    }

    [Fact]
    public void SideFace_PullOutward()
    {
        // предната стена (нормала −Y): 5 мм навън
        var p = Box();
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 0, 20), N = new Vector3D(0, -1, 0), Distance = 5 });
        NoErrors(p);
        T.AssertEq(100 * 65 * 40, T.Volume(p), 0.5);
        var b = Bounds(p);
        T.AssertEq(-5, b.Y, 1e-6);
    }

    [Fact]
    public void FaceWithHole_PullKeepsTheHole()
    {
        var p = Box();
        var hole = new HoleFeature { Type = HoleType.Simple, Size = MetricSize.M10, ThroughAll = true };
        hole.Spots.Add(new HoleSpot { P = new Point3D(50, 30, 40), N = Up });
        p.Features.Add(hole);
        p.Features.Add(new PushPullFeature { P = new Point3D(10, 10, 40), N = Up, Distance = 10 });
        NoErrors(p);
        var body = p.Evaluate().Body;
        Assert.False(PolyUtil.Inside(body, new Point3D(50, 30, 45)));  // отворът продължава нагоре
        Assert.True(PolyUtil.Inside(body, new Point3D(10, 10, 45)));
        double holeArea = Math.PI * 5.5 * 5.5 * (48 / (2 * Math.PI) * Math.Sin(2 * Math.PI / 48));
        T.AssertEq(100 * 60 * 50 - holeArea * 50, T.Volume(p), 1);
    }

    [Fact]
    public void EditDistance_RecomputesOnlyThisFeature()
    {
        var p = Box();
        var pp = new PushPullFeature { P = new Point3D(30, 20, 40), N = Up, Distance = 10 };
        p.Features.Add(pp);
        NoErrors(p);
        T.AssertEq(100 * 60 * 50, T.Volume(p), 0.5);

        int before = FeatureCache.Evaluations;
        pp.Distance = 30;
        T.AssertEq(100 * 60 * 70, T.Volume(p), 0.5);
        Assert.Equal(1, FeatureCache.Evaluations - before);

        pp.Distance = -10;
        T.AssertEq(100 * 60 * 30, T.Volume(p), 0.5);
        Assert.True(pp.IsCut);
    }

    [Fact]
    public void UpstreamChange_FaceIsFoundAgain()
    {
        // скица → екструзия 40; издърпване на горната стена +10; после екструзията става 50
        var p = new FeaturePart { Name = "Блок" };
        var sk = new SketchFeature { Plane = SketchPlaneKind.XY, Entities = { new RectEntity { P1 = new Point(0, 0), P2 = new Point(80, 50) } } };
        var ex = new ExtrudeFeature { SketchId = sk.Id, Depth = 40 };
        var pp = new PushPullFeature { P = new Point3D(40, 25, 40), N = Up, Distance = 10 };
        p.Features.AddRange(new Feature[] { sk, ex, pp });
        NoErrors(p);
        T.AssertEq(50, Bounds(p).SizeZ, 1e-6);
        ex.Depth = 50;
        NoErrors(p);
        T.AssertEq(60, Bounds(p).SizeZ, 1e-6);
    }

    [Fact]
    public void Errors_ZeroDistanceAndMissingFace()
    {
        var p = Box();
        var zero = new PushPullFeature { P = new Point3D(30, 20, 40), N = Up, Distance = 0 };
        p.Features.Add(zero);
        p.Evaluate();
        Assert.NotNull(zero.Error);

        var q = Box();
        var miss = new PushPullFeature { P = new Point3D(500, 500, 40), N = Up, Distance = 5 };
        q.Features.Add(miss);
        q.Evaluate();
        Assert.NotNull(miss.Error);
        T.AssertEq(100 * 60 * 40, T.Volume(q), 0.5); // грешката не чупи детайла
    }

    [Fact]
    public void FindFace_TopOfSteppedBlock()
    {
        // стъпало: горната стена на по-ниската част е 100×60 без частта под стъпалото
        var p = Box();
        p.Features.Add(new PushPullFeature
        {
            P = new Point3D(10, 30, 40), N = Up, Distance = 15,
            Region = PushRegion.Rect, X1 = 0, Y1 = 0, X2 = 30, Y2 = 60,
        });
        NoErrors(p);
        var body = p.Evaluate().Body;
        var low = PushPull.FindFace(body, new Point3D(70, 30, 40), Up);
        Assert.NotNull(low);
        T.AssertEq(70 * 60, low!.Area(), 1e-3);
        Assert.Empty(low.Holes);
        var high = PushPull.FindFace(body, new Point3D(10, 30, 55), Up);
        T.AssertEq(30 * 60, high!.Area(), 1e-3);
    }

    [Fact]
    public void BoundaryLoops_TJunctionsAndHole()
    {
        // квадрат 0..10, разделен на 3 изпъкнали части с Т-съединение, плюс квадрат с отвор
        var polys = new List<List<Point>>
        {
            new() { new(0, 0), new(10, 0), new(10, 5), new(0, 5) },
            new() { new(0, 5), new(5, 5), new(5, 10), new(0, 10) },
            new() { new(5, 5), new(10, 5), new(10, 10), new(5, 10) },
        };
        var loops = PushPull.BoundaryLoops(polys);
        Assert.Single(loops);
        T.AssertEq(100, Geo.SignedArea(loops[0]), 1e-9);
        Assert.Equal(4, loops[0].Count);

        // рамка 0..30 с отвор 10..20 от 4 трапеца
        var frame = new List<List<Point>>
        {
            new() { new(0, 0), new(30, 0), new(20, 10), new(10, 10) },
            new() { new(30, 0), new(30, 30), new(20, 20), new(20, 10) },
            new() { new(30, 30), new(0, 30), new(10, 20), new(20, 20) },
            new() { new(0, 30), new(0, 0), new(10, 10), new(10, 20) },
        };
        var fl = PushPull.BoundaryLoops(frame);
        Assert.Equal(2, fl.Count);
        var region = PushPull.Pick(fl, new Point(5, 15));
        Assert.NotNull(region);
        Assert.Single(region!.Value.Holes);
        Assert.Null(PushPull.Pick(fl, new Point(15, 15))); // в отвора
    }

    [Fact]
    public void Levels_AndSnap()
    {
        // стъпало: върховете са на 0, 40 и 55 по Z
        var p = Box();
        p.Features.Add(new PushPullFeature
        {
            P = new Point3D(10, 30, 40), N = Up, Distance = 15,
            Region = PushRegion.Rect, X1 = 0, Y1 = 0, X2 = 30, Y2 = 60,
        });
        var body = p.Evaluate().Body;
        var lv = PushPull.Levels(body, new Point3D(70, 30, 40), Up);
        Assert.Contains(lv, l => Math.Abs(l.T - 15) < 1e-6);   // до горния ръб на стъпалото
        Assert.Contains(lv, l => Math.Abs(l.T + 40) < 1e-6);   // дъното
        Assert.DoesNotContain(lv, l => Math.Abs(l.T) < 1e-6);

        var (d, i) = PushPull.Snap(14.2, lv, 1.0);
        T.AssertEq(15, d);
        Assert.True(i >= 0);
        (d, i) = PushPull.Snap(7.3, lv, 1.0);
        T.AssertEq(7.5, d);
        Assert.Equal(-1, i);
    }

    [Fact]
    public void AxisParam_ClosestPointToRay()
    {
        // права по Z през (0,0,0); лъч от (100, 0, 30) към −X → t = 30
        var t = PushPull.AxisParam(new Point3D(0, 0, 0), Up, new Point3D(100, 0, 30), new Vector3D(-1, 0, 0));
        T.AssertEq(30, t!.Value, 1e-9);
        // наклонен лъч, който минава през (0, 0, 12)
        var dir = new Vector3D(-1, -0.5, -0.2);
        var o = new Point3D(0, 0, 12) - dir * 50;
        T.AssertEq(12, PushPull.AxisParam(new Point3D(0, 0, 0), Up, o, dir)!.Value, 1e-9);
        // гледа се по нормалата → няма разстояние
        Assert.Null(PushPull.AxisParam(new Point3D(0, 0, 0), Up, new Point3D(0, 0, 100), new Vector3D(0, 0, -1)));
        // лъч → равнина
        var hit = PushPull.RayPlane(new Point3D(5, 5, 100), new Vector3D(0, 0, -1), new Point3D(0, 0, 40), Up);
        Assert.Equal(new Point3D(5, 5, 40), hit);
    }

    [Fact]
    public void IsPlanar_FlatFaceVsCylinder()
    {
        var g = PartGeometry.Build(new Solid3D[] { new CylinderSolid { Radius = 20, Height = 30 } });
        int top = Enumerable.Range(0, g.Count).First(t => g.N[t].Z > 0.999);
        int side = Enumerable.Range(0, g.Count).First(t => Math.Abs(g.N[t].Z) < 0.01);
        Assert.True(PushPull.IsPlanar(g, top));
        Assert.False(PushPull.IsPlanar(g, side));

        var gb = PartGeometry.Build(new Solid3D[] { new BoxSolid() });
        Assert.All(Enumerable.Range(0, gb.Count), t => Assert.True(PushPull.IsPlanar(gb, t)));
    }

    [Fact]
    public void SavedAndLoaded()
    {
        var p = Box();
        p.Features.Add(new PushPullFeature
        {
            P = new Point3D(50, 30, 40), N = Up, Distance = -12,
            Region = PushRegion.Rect, X1 = 30, Y1 = 20, X2 = 70, Y2 = 45,
        });
        var doc = new CadDocument();
        doc.Solids.Add(p);
        var back = CadDocument.FromJson(doc.ToJson());
        var bp = Assert.IsType<FeaturePart>(back.Solids[0]);
        var bf = Assert.IsType<PushPullFeature>(bp.Features[^1]);
        Assert.Equal(PushRegion.Rect, bf.Region);
        T.AssertEq(-12, bf.Distance);
        T.AssertEq(T.Volume(p), T.Volume(bp), 1e-6);
    }

    [Fact]
    public void ParseDistance_SignsCommaUnicodeMinusAndCommands()
    {
        T.AssertEq(25, PushPull.ParseDistance("25", 0)!.Value);
        T.AssertEq(-25, PushPull.ParseDistance("25", -3)!.Value);     // в посоката на мишката (навътре)
        T.AssertEq(-10, PushPull.ParseDistance("-10", 5)!.Value);
        T.AssertEq(-10, PushPull.ParseDistance("−10", 5)!.Value); // знакът „−“ от подсказките
        T.AssertEq(12.5, PushPull.ParseDistance("+12,5", -1)!.Value);   // запетая
        T.AssertEq(0, PushPull.ParseDistance("0", 0)!.Value);
        Assert.Null(PushPull.ParseDistance("HOLE", 0));                // команда, не число
        Assert.Null(PushPull.ParseDistance("U", 0));
        Assert.Null(PushPull.ParseDistance("", 0));
    }

    [Fact]
    public void Levels_RespectTheLimit()
    {
        // много отвори → много върхове на различни нива; ограничението трябва да важи
        var p = Box();
        var hole = new HoleFeature { Type = HoleType.Countersink, Size = MetricSize.M5, ThroughAll = true };
        hole.Spots.Add(new HoleSpot { P = new Point3D(10, 10, 40), N = Up });
        p.Features.Add(hole);
        var body = p.Evaluate().Body;
        var all = PushPull.Levels(body, new Point3D(50, 30, 40), Up, max: 100000);
        Assert.True(all.Count > 3);
        Assert.Equal(3, PushPull.Levels(body, new Point3D(50, 30, 40), Up, max: 3).Count);
    }

    // ───────────── 0.13: кръг, наклон, цилиндри ─────────────

    static double Poly(int n) => n / (2 * Math.PI) * Math.Sin(2 * Math.PI / n);

    /// <summary>Точка и нормала върху извита стена, избрана с условие за нормалата и центъра на триъгълника.</summary>
    static (Point3D P, Vector3D N) Curved(FeaturePart p, Func<Vector3D, Point3D, bool> ok)
    {
        var g = PartGeometry.Build(new Solid3D[] { p });
        for (int t = 0; t < g.Count; t++)
            if (!PushPull.IsPlanar(g, t) && ok(g.N[t], g.Centroid(t))) return (g.Centroid(t), g.N[t]);
        throw new Exception("няма такава стена");
    }

    /// <summary>Обем на призматоид: h/6 · (A1 + 4·Am + A2).</summary>
    static double Prismatoid(double h, double a1, double am, double a2) => h / 6 * (a1 + 4 * am + a2);

    [Fact]
    public void CircleBoss_AndCirclePocket()
    {
        var p = Box();
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = 8, Region = PushRegion.Circle, CX = 50, CY = 30, CR = 10 });
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 + Math.PI * 100 * Poly(64) * 8, T.Volume(p), 0.5);

        var q = Box();
        q.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = -15, Region = PushRegion.Circle, CX = 50, CY = 30, CR = 12 });
        NoErrors(q);
        T.AssertEq(100 * 60 * 40 - Math.PI * 144 * Poly(64) * 15, T.Volume(q), 0.5);
        Assert.False(PolyUtil.Inside(q.Evaluate().Body, new Point3D(50, 30, 30)));
    }

    [Fact]
    public void Draft_PocketAndBoss()
    {
        // джоб 40×20, дълбочина 10, наклон 10°: дъното е по-малко с k = 10·tan10° от всяка страна
        var p = Box();
        p.Features.Add(new PushPullFeature
        {
            P = new Point3D(50, 30, 40), N = Up, Distance = -10, Draft = 10,
            Region = PushRegion.Rect, X1 = 30, Y1 = 20, X2 = 70, Y2 = 40,
        });
        NoErrors(p);
        double k = 10 * Math.Tan(10 * Math.PI / 180);
        double pocket = Prismatoid(10, 40 * 20, (40 - k) * (20 - k), (40 - 2 * k) * (20 - 2 * k));
        T.AssertEq(100 * 60 * 40 - pocket, T.Volume(p), 0.5);

        // цялата горна стена нагоре +20 с наклон 5°: пресечена пирамида
        var q = Box();
        q.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = 20, Draft = 5 });
        NoErrors(q);
        double m = 20 * Math.Tan(5 * Math.PI / 180);
        T.AssertEq(100 * 60 * 40 + Prismatoid(20, 100 * 60, (100 - m) * (60 - m), (100 - 2 * m) * (60 - 2 * m)), T.Volume(q), 0.5);
        T.AssertEq(100 - 2 * m, PushPull.FindFace(q.Evaluate().Body, new Point3D(50, 30, 60), Up)!.Area() / (60 - 2 * m), 1e-6);

        // отрицателен наклон разширява; прекалено голям наклон → грешка
        var big = Box();
        var bad = new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = 100, Draft = 45 };
        big.Features.Add(bad);
        big.Evaluate();
        Assert.NotNull(bad.Error);
    }

    [Fact]
    public void Cylinder_ShaftThickerAndThinner()
    {
        var p = FeaturePart.FromSolid(new CylinderSolid { Radius = 20, Height = 40, Segments = 64 });
        var (pt, n) = Curved(p, (nn, c) => Math.Abs(nn.Z) < 0.01);
        var pp = new PushPullFeature { Surface = PushSurface.Cylinder, P = pt, N = n, Distance = 5 };
        p.Features.Add(pp);
        NoErrors(p);
        T.AssertEq(Math.PI * 625 * Poly(96) * 40, T.Volume(p), 1);
        T.AssertEq(40, Bounds(p).SizeZ, 1e-6);
        var (cyl, err) = PushPull.FindCylinder(p.Features.Take(1).Aggregate(new FeaturePart(), (a, f) => { a.Features.Add(f); return a; }).Evaluate().Body, pt, n);
        Assert.Null(err);
        T.AssertEq(20, cyl!.R, 0.05);
        Assert.False(cyl.IsHole);
        T.AssertEq(40, cyl.T1 - cyl.T0, 1e-6);

        pp.Distance = -5;
        NoErrors(p);
        T.AssertEq(Math.PI * 225 * Poly(96) * 40, T.Volume(p), 1);
        Assert.True(pp.IsCut);
    }

    [Fact]
    public void Cylinder_HoleWiderAndNarrower()
    {
        var p = Box();
        var hole = new HoleFeature { Type = HoleType.Simple, Size = MetricSize.M10, ThroughAll = true };   // Ø11
        hole.Spots.Add(new HoleSpot { P = new Point3D(50, 30, 40), N = Up });
        p.Features.Add(hole);
        NoErrors(p);
        var (pt, n) = Curved(p, (nn, c) => Math.Abs(nn.Z) < 0.01 && Math.Abs(c.X - 50) < 7 && Math.Abs(c.Y - 30) < 7);
        var pp = new PushPullFeature { Surface = PushSurface.Cylinder, P = pt, N = n, Distance = -2 };
        p.Features.Add(pp);
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 - Math.PI * 7.5 * 7.5 * Poly(96) * 40, T.Volume(p), 1);   // Ø15

        pp.Distance = 2;                                                                    // Ø7
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 - Math.PI * 3.5 * 3.5 * Poly(96) * 40, T.Volume(p), 1);
        Assert.False(PolyUtil.Inside(p.Evaluate().Body, new Point3D(50, 30, 20)));
        Assert.True(PolyUtil.Inside(p.Evaluate().Body, new Point3D(54.5, 30, 20)));

        pp.Distance = 6;                                                                    // би затворил отвора
        p.Evaluate();
        Assert.NotNull(pp.Error);
    }

    [Fact]
    public void Cylinder_PartialOrSphere_ClearError()
    {
        // жлеб с полукръгъл край: извитата стена е само 180° → не е цял цилиндър
        var slot = new List<Point> { new(0, -10), new(40, -10) };
        for (int i = 1; i < 32; i++) { double a = -Math.PI / 2 + Math.PI * i / 32; slot.Add(new Point(40 + 10 * Math.Cos(a), 10 * Math.Sin(a))); }
        slot.Add(new Point(40, 10)); slot.Add(new Point(0, 10));
        var p = FeaturePart.FromSolid(new ExtrudeSolid { Outline = slot, Height = 10 });
        var (pt, n) = Curved(p, (nn, c) => Math.Abs(nn.Z) < 0.01 && nn.X > 0.3);
        var (cyl, err) = PushPull.FindCylinder(p.Evaluate().Body, pt, n);
        Assert.Null(cyl);
        Assert.Contains("цял", err);

        var s = FeaturePart.FromSolid(new SphereSolid());
        var (sp, sn) = Curved(s, (nn, c) => true);
        var (c2, e2) = PushPull.FindCylinder(s.Evaluate().Body, sp, sn);
        Assert.Null(c2);
        Assert.Contains("цилиндър", e2);
    }

    [Fact]
    public void SavedAndLoaded_CircleDraftCylinder()
    {
        var p = Box();
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = -10, Draft = 7.5, Region = PushRegion.Circle, CX = 50, CY = 30, CR = 12 });
        var s = FeaturePart.FromSolid(new CylinderSolid { Radius = 20, Height = 40, Segments = 64 });
        var (pt, n) = Curved(s, (nn, c) => Math.Abs(nn.Z) < 0.01);
        s.Features.Add(new PushPullFeature { Surface = PushSurface.Cylinder, P = pt, N = n, Distance = 3 });
        var doc = new CadDocument();
        doc.Solids.Add(p);
        doc.Solids.Add(s);
        var back = CadDocument.FromJson(doc.ToJson());
        var bf = Assert.IsType<PushPullFeature>(Assert.IsType<FeaturePart>(back.Solids[0]).Features[^1]);
        Assert.Equal(PushRegion.Circle, bf.Region);
        T.AssertEq(7.5, bf.Draft); T.AssertEq(12, bf.CR); T.AssertEq(50, bf.CX);
        var bc = Assert.IsType<PushPullFeature>(Assert.IsType<FeaturePart>(back.Solids[1]).Features[^1]);
        Assert.Equal(PushSurface.Cylinder, bc.Surface);
        T.AssertEq(T.Volume(p), T.Volume(back.Solids[0]), 1e-6);
        T.AssertEq(T.Volume(s), T.Volume(back.Solids[1]), 1e-6);
        Assert.Contains("цилиндър", bc.Summary());
        Assert.Contains("наклон", bf.Summary());
    }

    // ───────────── 0.16: конус, многоъгълник ─────────────

    static double Frustum(double h, double r0, double r1) => Math.PI * h / 3 * (r0 * r0 + r0 * r1 + r1 * r1);

    [Fact]
    public void Cone_FoundOnFrustum()
    {
        var p = FeaturePart.FromSolid(new ConeSolid { BottomRadius = 20, TopRadius = 10, Height = 30, Segments = 64 });
        var (pt, n) = Curved(p, (nn, c) => nn.Z > 0.05 && nn.Z < 0.9);
        var (cone, err) = PushPull.FindCone(p.Evaluate().Body, pt, n);
        Assert.True(cone != null, err);
        Assert.False(cone!.IsHole);
        T.AssertEq(30, cone.T1 - cone.T0, 1e-3);
        T.AssertEq(1, Math.Abs(cone.Axis.Z), 1e-6);
        double lo = cone.Axis.Z > 0 ? cone.R0 : cone.R1, hi = cone.Axis.Z > 0 ? cone.R1 : cone.R0;
        T.AssertEq(20, lo, 0.2); T.AssertEq(10, hi, 0.2);
        T.AssertEq(Math.Atan2(10, 30) * 180 / Math.PI, cone.HalfAngle(), 0.3);
        // цилиндър — не е конус
        var c = FeaturePart.FromSolid(new CylinderSolid { Radius = 20, Height = 40, Segments = 64 });
        var (cp, cn) = Curved(c, (nn, _) => Math.Abs(nn.Z) < 0.01);
        Assert.Null(PushPull.FindCone(c.Evaluate().Body, cp, cn).Cone);
        // сфера — ясно съобщение
        var sp = FeaturePart.FromSolid(new SphereSolid());
        var (spt, sn) = Curved(sp, (nn, _) => true);
        var (sc, se) = PushPull.FindCone(sp.Evaluate().Body, spt, sn);
        Assert.Null(sc);
        Assert.Contains("конус", se);
    }

    [Fact]
    public void Cone_ShaftThickerAndThinner()
    {
        var p = FeaturePart.FromSolid(new ConeSolid { BottomRadius = 20, TopRadius = 10, Height = 30, Segments = 96 });
        var (pt, n) = Curved(p, (nn, c) => nn.Z > 0.05 && nn.Z < 0.9);
        var pp = new PushPullFeature { Surface = PushSurface.Cone, P = pt, N = n, Distance = 2 };
        p.Features.Add(pp);
        NoErrors(p);
        double s = 2 / (30 / Math.Sqrt(1000));                          // радиусът расте с d / cos
        double poly = Poly(96);
        T.AssertEq(Frustum(30, 20 + s, 10 + s) * poly, T.Volume(p), 15);
        T.AssertEq(30, Bounds(p).SizeZ, 1e-6);                          // височината остава
        pp.Distance = -2;
        NoErrors(p);
        T.AssertEq(Frustum(30, 20 - s, 10 - s) * poly, T.Volume(p), 15);
        pp.Distance = -15;                                               // горният край би изчезнал
        p.Evaluate();
        Assert.NotNull(pp.Error);
    }

    [Fact]
    public void Cone_CountersinkWider()
    {
        var p = Box();
        var hole = new HoleFeature { Type = HoleType.Countersink, Size = MetricSize.M10, ThroughAll = true, Segments = 64 };
        hole.Spots.Add(new HoleSpot { P = new Point3D(50, 30, 40), N = Up });
        p.Features.Add(hole);
        NoErrors(p);
        double v0 = T.Volume(p);
        // конусната стена на зенкера: нормалата е наклонена (не вертикална, не хоризонтална)
        var (pt, n) = Curved(p, (nn, c) => Math.Abs(nn.Z) > 0.3 && Math.Abs(nn.Z) < 0.95 && c.Z > 30);
        var (cone, err) = PushPull.FindCone(p.Evaluate().Body, pt, n);
        Assert.True(cone != null, err);
        Assert.True(cone!.IsHole);
        T.AssertEq(45, cone.HalfAngle(), 1);
        p.Features.Add(new PushPullFeature { Surface = PushSurface.Cone, P = pt, N = n, Distance = -1 });
        NoErrors(p);
        Assert.True(T.Volume(p) < v0 - 10);
        // горният ръб на зенкера е по-широк с ~1/cos45° от всяка страна
        double r = Math.Max(cone.R0, cone.R1);
        Assert.False(PolyUtil.Inside(p.Evaluate().Body, new Point3D(50 + r + 0.7, 30, 39.9)));
        Assert.True(PolyUtil.Inside(p.Evaluate().Body, new Point3D(50 + r + 2.5, 30, 39.9)));
    }

    [Fact]
    public void Polygon_PocketAndChecks()
    {
        var p = Box();
        var tri = new List<Point> { new(20, 10), new(80, 10), new(50, 50) };
        p.Features.Add(new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = -10, Region = PushRegion.Polygon, Pts = tri });
        NoErrors(p);
        T.AssertEq(100 * 60 * 40 - 0.5 * 60 * 40 * 10, T.Volume(p), 0.5);
        Assert.Contains("3 върха", ((PushPullFeature)p.Features[^1]).Summary());

        Assert.Null(PushPull.CheckPolygon(tri));
        Assert.NotNull(PushPull.CheckPolygon(new List<Point> { new(0, 0), new(1, 1) }));
        Assert.Contains("пресичат", PushPull.CheckPolygon(new List<Point> { new(0, 0), new(10, 10), new(10, 0), new(0, 10) }));
        var bad = Box();
        var f = new PushPullFeature { P = new Point3D(50, 30, 40), N = Up, Distance = -5, Region = PushRegion.Polygon, Pts = new() { new(0, 0), new(1, 0) } };
        bad.Features.Add(f);
        bad.Evaluate();
        Assert.NotNull(f.Error);

        // запис и четене (върховете и конусът)
        var doc = new CadDocument();
        doc.Solids.Add(p);
        var back = CadDocument.FromJson(doc.ToJson());
        var bf = (PushPullFeature)((FeaturePart)back.Solids[0]).Features[^1];
        Assert.Equal(PushRegion.Polygon, bf.Region);
        Assert.Equal(3, bf.Pts.Count);
        T.AssertEq(T.Volume(p), T.Volume(back.Solids[0]), 1e-6);
    }
}
