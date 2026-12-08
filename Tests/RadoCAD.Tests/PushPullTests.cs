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
}
