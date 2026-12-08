using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.9: детайли с история на операциите, отвори, фаски, SWEEP/LOFT/SHELL, маса.</summary>
[Collection("FeatureCache")]
public class FeatureTests
{
    static double Area(int n) => n / (2 * Math.PI) * Math.Sin(2 * Math.PI / n); // площ на n-ъгълник / площ на кръга

    static SketchFeature Sk(SketchPlaneKind pl, double off, params Entity2D[] es)
        => new() { Plane = pl, Offset = off, Entities = es.ToList() };

    static RectEntity R(double x0, double y0, double x1, double y1) => new() { P1 = new Point(x0, y0), P2 = new Point(x1, y1) };
    static CircleEntity C(double x, double y, double r) => new() { Center = new Point(x, y), Radius = r };

    /// <summary>Скица → екструзия: правоъгълник 120×80, височина 40.</summary>
    static FeaturePart Block(out SketchFeature sk, out ExtrudeFeature ex)
    {
        var p = new FeaturePart { Name = "Корпус" };
        sk = Sk(SketchPlaneKind.XY, 0, R(0, 0, 120, 80));
        ex = new ExtrudeFeature { SketchId = sk.Id, Depth = 40 };
        p.Features.Add(sk);
        p.Features.Add(ex);
        return p;
    }

    static void NoErrors(FeaturePart p)
    {
        p.Evaluate();
        var bad = p.Features.Where(f => f.Error != null).Select(f => f.Kind() + ": " + f.Error).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Housing_PocketCounterboredHolesAndChamfers()
    {
        // корпус 120×80×40, джоб 80×40×25 отгоре, 4 отвора M8 със зенкер, фаски 2 мм по горните ръбове,
        // M10 отвор отпред с фаска 1 мм по ръба
        var p = Block(out _, out _);
        var top = Sk(SketchPlaneKind.XY, 40, R(20, 20, 100, 60));
        var pocket = new ExtrudeFeature { SketchId = top.Id, Cut = true, Depth = 25 };
        var holes = new HoleFeature { Type = HoleType.Counterbore, Size = MetricSize.M8, ThroughAll = true };
        foreach (var (x, y) in new[] { (10.0, 10.0), (110.0, 10.0), (10.0, 70.0), (110.0, 70.0) })
            holes.Spots.Add(new HoleSpot { P = new Point3D(x, y, 40), N = new Vector3D(0, 0, 1) });
        var ch = new ChamferFeature { Distance = 2 };
        ch.Edges.Add(new EdgeRef { A = new(0, 0, 40), B = new(120, 0, 40) });
        ch.Edges.Add(new EdgeRef { A = new(120, 0, 40), B = new(120, 80, 40) });
        ch.Edges.Add(new EdgeRef { A = new(120, 80, 40), B = new(0, 80, 40) });
        ch.Edges.Add(new EdgeRef { A = new(0, 80, 40), B = new(0, 0, 40) });
        var front = new HoleFeature { Type = HoleType.Simple, Size = MetricSize.M10, ThroughAll = true };
        front.Spots.Add(new HoleSpot { P = new Point3D(60, 0, 8), N = new Vector3D(0, -1, 0) });
        var hch = new ChamferFeature { Distance = 1 };
        hch.Edges.Add(new EdgeRef { Circle = true, C = new(60, 0, 8), N = new(0, -1, 0), R = 5.5 });
        p.Features.AddRange(new Feature[] { top, pocket, holes, ch, front, hch });
        NoErrors(p);

        double box = 120 * 80 * 40, pk = 80 * 40 * 25;
        double cb = Math.PI * (4.5 * 4.5 * (40 - 8.6) + 7.5 * 7.5 * 8.6) * Area(48);
        double cham = 2 * 2 / 2.0 * 400 - 4 * 8 / 3.0;
        double m10 = Math.PI * 5.5 * 5.5 * 80 * Area(48);
        double expected = box - pk - 4 * cb - cham - m10;
        double v = T.Volume(p);
        Assert.True(Math.Abs(v - expected) < 40, $"обем {v:0.0}, очакван ≈ {expected:0.0}");
        // фаската на отвора маха пръстен ≈ ½·1·1·2π(R + ⅓)
        double ringV = 0.5 * 2 * Math.PI * (5.5 + 1 / 3.0);
        Assert.InRange(expected - v, ringV * 0.6, ringV * 1.6);

        // точка в джоба е празна, точка в стената е материал
        var body = p.Evaluate().Body;
        Assert.False(PolyUtil.Inside(body, new Point3D(60, 40, 30)));
        Assert.True(PolyUtil.Inside(body, new Point3D(30, 40, 10)));
        Assert.False(PolyUtil.Inside(body, new Point3D(10, 10, 20)));   // отвор
        Assert.False(PolyUtil.Inside(body, new Point3D(15, 10, 37)));   // зенкер Ø15
        Assert.True(PolyUtil.Inside(body, new Point3D(15, 10, 25)));    // под зенкера — материал
        Assert.False(PolyUtil.Inside(body, new Point3D(0.5, 40, 39.5))); // фаска
    }

    [Fact]
    public void EditingDepth_RecomputesOnlyFromChangedFeature()
    {
        var p = Block(out _, out _);
        var top = Sk(SketchPlaneKind.XY, 40, R(20, 20, 100, 60));
        var pocket = new ExtrudeFeature { SketchId = top.Id, Cut = true, Depth = 10 };
        p.Features.Add(top); p.Features.Add(pocket);
        double v1 = T.Volume(p);
        T.AssertEq(120 * 80 * 40 - 80 * 40 * 10, v1, 1);

        int before = FeatureCache.Evaluations;
        pocket.Depth = 20;
        double v2 = T.Volume(p);
        T.AssertEq(120 * 80 * 40 - 80 * 40 * 20, v2, 1);
        Assert.Equal(1, FeatureCache.Evaluations - before); // само изрязването

        // изключване → без джоба
        pocket.Suppressed = true;
        T.AssertEq(120 * 80 * 40, T.Volume(p), 1);
        pocket.Suppressed = false;
        T.AssertEq(v2, T.Volume(p), 1);
    }

    [Fact]
    public void ErrorInOneFeature_DoesNotBreakTheRest()
    {
        var p = Block(out var sk, out var ex);
        var top = Sk(SketchPlaneKind.XY, 40, C(60, 40, 10));
        var cut = new ExtrudeFeature { SketchId = "липсва", Cut = true, Depth = 10 };
        var hole = new HoleFeature { Size = MetricSize.M10, ThroughAll = true };
        hole.Spots.Add(new HoleSpot { P = new Point3D(20, 20, 40), N = new Vector3D(0, 0, 1) });
        var badFillet = new FilletFeature { Radius = 50 };
        badFillet.Edges.Add(new EdgeRef { A = new(0, 0, 40), B = new(120, 0, 40) });
        p.Features.AddRange(new Feature[] { top, cut, hole, badFillet });
        p.Evaluate();
        Assert.NotNull(cut.Error);
        Assert.Contains("Скицата", cut.Error);
        Assert.Null(hole.Error);
        Assert.NotNull(badFillet.Error);
        Assert.Contains("твърде голям", badFillet.Error);
        double hv = Math.PI * 5.5 * 5.5 * 40 * Area(48);
        T.AssertEq(120 * 80 * 40 - hv, T.Volume(p), 5);

        // изтриване на скицата на основата → грешка в екструзията, тялото е празно, но няма изключение
        p.Features.Remove(sk);
        p.Evaluate();
        Assert.NotNull(ex.Error);
        Assert.Equal(0, T.Volume(p), 6);
    }

    [Fact]
    public void ExtrudeVariants_ThroughAll_ToNext_BothSides()
    {
        var p = Block(out _, out _);
        var s2 = Sk(SketchPlaneKind.XY, 40, C(30, 40, 5));
        var thr = new ExtrudeFeature { SketchId = s2.Id, Cut = true, End = ExtrudeEnd.ThroughAll };
        p.Features.Add(s2); p.Features.Add(thr);
        double circ = Math.PI * 25 * Area(72);
        T.AssertEq(120 * 80 * 40 - circ * 40, T.Volume(p), 2);

        // „до следващата стена“: от равнина под тялото нагоре до долната стена
        var q = Block(out _, out _);
        var below = Sk(SketchPlaneKind.XY, -30, R(0, 0, 20, 20));
        var up = new ExtrudeFeature { SketchId = below.Id, End = ExtrudeEnd.ToNext };
        q.Features.Add(below); q.Features.Add(up);
        NoErrors(q);
        T.AssertEq(120 * 80 * 40 + 20 * 20 * 30, T.Volume(q), 1);

        // в двете посоки: 10 напред + 5 обратно
        var w = new FeaturePart();
        var s = Sk(SketchPlaneKind.XZ, 0, R(0, 0, 10, 10));
        w.Features.Add(s);
        w.Features.Add(new ExtrudeFeature { SketchId = s.Id, Side = ExtrudeSide.Both, Depth = 10, Depth2 = 5 });
        T.AssertEq(10 * 10 * 15, T.Volume(w), 1e-6);
        var b = PolyUtil.Bounds(w.Evaluate().Body);
        T.AssertEq(-10, b.Y, 1e-9); // XZ: нормалата е −Y (към гледащия отпред)
        T.AssertEq(15, b.SizeY, 1e-9);
    }

    [Fact]
    public void SketchOnFace_FrameIsNatural()
    {
        var f = SketchFeature.OnFace(new Point3D(0, 0, 5), new Vector3D(0, -1, 0)).Frame();
        var x = f.Rotate(new Vector3D(1, 0, 0)); var y = f.Rotate(new Vector3D(0, 1, 0));
        T.AssertEq(1, x.X); T.AssertEq(1, y.Z); // отпред: X надясно, Z нагоре
        var g = SketchFeature.OnFace(new Point3D(), new Vector3D(-1, 0, 0)).Frame();
        T.AssertEq(1, g.Rotate(new Vector3D(0, 1, 0)).Z);
        T.AssertEq(-1, g.Rotate(new Vector3D(1, 0, 0)).Y); // отляво: надясно е −Y
    }

    [Fact]
    public void Revolve_And_CutRevolve()
    {
        // вал Ø20×50 със завъртане на правоъгълник около оста Y на скицата (XZ), после канал 2×2
        var p = new FeaturePart();
        var s = Sk(SketchPlaneKind.XZ, 0, R(0, 0, 10, 50));
        p.Features.Add(s);
        p.Features.Add(new RevolveFeature { SketchId = s.Id, Segments = 64 });
        double v = Math.PI * 100 * 50 * Area(64);
        T.AssertEq(v, T.Volume(p), 1);
        var g = Sk(SketchPlaneKind.XZ, 0, R(8, 20, 12, 22));
        p.Features.Add(g);
        p.Features.Add(new RevolveFeature { SketchId = g.Id, Cut = true, Segments = 64 });
        NoErrors(p);
        double groove = Math.PI * (100 - 64) * 2 * Area(64);
        T.AssertEq(v - groove, T.Volume(p), 2);
    }

    [Fact]
    public void Holes_IsoTable_AndTypes()
    {
        Assert.Equal(9, HoleTable.Get(MetricSize.M8).Clearance);
        Assert.Equal(15, HoleTable.Get(MetricSize.M8).CbD);
        Assert.Equal(6.8, HoleTable.TapDrill(MetricSize.M8));
        Assert.Equal(10.2, HoleTable.TapDrill(MetricSize.M12));
        Assert.Equal(2.5, HoleTable.TapDrill(MetricSize.M3));
        Assert.Equal(21, HoleTable.TapDrill(MetricSize.M24));
        foreach (MetricSize s in Enum.GetValues<MetricSize>())
        {
            var r = HoleTable.Get(s);
            Assert.True(r.Clearance > r.D && r.CbD > r.Clearance && r.CsD > r.Clearance, s.ToString());
        }

        foreach (HoleType t in Enum.GetValues<HoleType>())
        {
            var p = Block(out _, out _);
            var h = new HoleFeature { Type = t, Size = MetricSize.M10, ThroughAll = false, Depth = 20 };
            h.Spots.Add(new HoleSpot { P = new Point3D(60, 40, 40), N = new Vector3D(0, 0, 1) });
            p.Features.Add(h);
            NoErrors(p);
            double removed = 120 * 80 * 40 - T.Volume(p);
            double r = h.DrillD() / 2;
            double cyl = Math.PI * r * r * 20 * Area(48);
            Assert.True(removed > cyl, $"{t}: {removed} > {cyl}");
            if (t == HoleType.Tapped)
            {
                var th = Assert.Single(p.Threads());
                Assert.Equal(10, th.Major);
                Assert.Equal(8.5, th.Minor);
                T.AssertEq(20, th.Length);
            }
            else Assert.Empty(p.Threads());
        }
    }

    [Fact]
    public void Patterns_And_Mirror()
    {
        var p = Block(out _, out _);
        var h = new HoleFeature { Size = MetricSize.M6, ThroughAll = true };
        h.Spots.Add(new HoleSpot { P = new Point3D(10, 10, 40), N = new Vector3D(0, 0, 1) });
        var lin = new LinearPatternFeature { TargetIds = { h.Id }, Dir1 = Axis3.X, Count1 = 4, Spacing1 = 30, Dir2 = Axis3.Y, Count2 = 2, Spacing2 = 60 };
        p.Features.Add(h); p.Features.Add(lin);
        NoErrors(p);
        double one = Math.PI * 3.3 * 3.3 * 40 * Area(48);
        T.AssertEq(120 * 80 * 40 - 8 * one, T.Volume(p), 3);

        var q = Block(out _, out _);
        var s = Sk(SketchPlaneKind.XY, 40, C(100, 40, 5));
        var boss = new ExtrudeFeature { SketchId = s.Id, Depth = 10 };
        var circ = new CircularPatternFeature { TargetIds = { boss.Id }, Axis = Axis3.Z, CX = 60, CY = 40, Count = 6 };
        q.Features.AddRange(new Feature[] { s, boss, circ });
        NoErrors(q);
        double bv = Math.PI * 25 * Area(72) * 10;
        T.AssertEq(120 * 80 * 40 + 6 * bv, T.Volume(q), 3);
        Assert.Equal(6, q.Threads().Count + 6); // няма резби

        var m = Block(out _, out _);
        var s3 = Sk(SketchPlaneKind.XY, 40, R(5, 5, 25, 25));
        var b3 = new ExtrudeFeature { SketchId = s3.Id, Depth = 5 };
        var mir = new MirrorFeature { TargetIds = { b3.Id }, Plane = MirrorPlane.YZ, Offset = 60 };
        m.Features.AddRange(new Feature[] { s3, b3, mir });
        NoErrors(m);
        T.AssertEq(120 * 80 * 40 + 2 * 20 * 20 * 5, T.Volume(m), 1e-3);
        var body = m.Evaluate().Body;
        Assert.True(PolyUtil.Inside(body, new Point3D(105, 15, 42)));   // огледалото: x ∈ [95, 115]
        Assert.False(PolyUtil.Inside(body, new Point3D(60, 15, 42)));

        // масив на скица не е позволен → ясна грешка
        var bad = new LinearPatternFeature { TargetIds = { s3.Id } };
        m.Features.Add(bad);
        m.Evaluate();
        Assert.Contains("не може да се повтаря", bad.Error);
    }

    [Fact]
    public void Fillet_And_Chamfer_Volumes()
    {
        // изпъкнал ръб: закръгление маха r²(1 − π/4) на единица дължина
        var p = Block(out _, out _);
        var f = new FilletFeature { Radius = 5 };
        f.Edges.Add(new EdgeRef { A = new(0, 0, 40), B = new(120, 0, 40) });
        p.Features.Add(f);
        NoErrors(p);
        double removed = 120 * 80 * 40 - T.Volume(p);
        // дъгата е от 12 хорди: площта е r² − 6 r² sin 7.5°
        static double Corner(double r) => r * r - 6 * r * r * Math.Sin(Math.PI / 24);
        T.AssertEq(Corner(5) * 120, removed, 0.05);

        // вдлъбнат ръб (вътрешен ъгъл на стъпало): закръглението добавя материал
        var q = Block(out _, out _);
        var s = Sk(SketchPlaneKind.XY, 40, R(0, 0, 60, 80));
        var step = new ExtrudeFeature { SketchId = s.Id, Depth = 20 };
        var cf = new FilletFeature { Radius = 4 };
        cf.Edges.Add(new EdgeRef { A = new(60, 0, 40), B = new(60, 80, 40) });
        q.Features.AddRange(new Feature[] { s, step, cf });
        NoErrors(q);
        double added = T.Volume(q) - (120 * 80 * 40 + 60 * 80 * 20);
        T.AssertEq(Corner(4) * 80, added, 0.05);

        // фаска на кръгов ръб на цилиндрична издатина (изпъкнал)
        var c = new FeaturePart();
        var cs = Sk(SketchPlaneKind.XY, 0, C(0, 0, 10));
        c.Features.Add(cs);
        c.Features.Add(new ExtrudeFeature { SketchId = cs.Id, Depth = 20 });
        var cc = new ChamferFeature { Distance = 2 };
        cc.Edges.Add(new EdgeRef { Circle = true, C = new(0, 0, 20), N = new(0, 0, 1), R = 10 });
        c.Features.Add(cc);
        NoErrors(c);
        double ring = 0.5 * 2 * 2 * 2 * Math.PI * (10 - 2 / 3.0);
        double cyl = Math.PI * 100 * 20 * Area(72);
        T.AssertEq(ring, cyl - T.Volume(c), ring * 0.1);

        // неподдържан ръб (по сфера) → ясно съобщение
        var sp = FeaturePart.FromSolid(new SphereSolid { Radius = 10 });
        var bad = new FilletFeature { Radius = 1 };
        bad.Edges.Add(new EdgeRef { A = new(-10, 0, 0), B = new(10, 0, 0) });
        sp.Features.Add(bad);
        sp.Evaluate();
        Assert.NotNull(bad.Error);
    }

    [Fact]
    public void EdgeFeature_WithUnsupportedEdge_IsAtomic()
    {
        var p = Block(out _, out _);
        var ch = new ChamferFeature { Distance = 1 };
        ch.Edges.Add(new EdgeRef { A = new(0, 0, 40), B = new(120, 0, 40) });
        ch.Edges.Add(new EdgeRef { A = new(1000, 0, 0), B = new(1100, 0, 0) });
        p.Features.Add(ch);

        p.Evaluate();

        Assert.NotNull(ch.Error);
        Assert.Contains("не е приложена", ch.Error);
        Assert.DoesNotContain("са направени", ch.Error);
        T.AssertEq(120 * 80 * 40, T.Volume(p), 1e-6);
    }

    [Fact]
    public void EdgePick_FindsFullEdgeAndCircles()
    {
        var p = Block(out _, out _);
        var h = new HoleFeature { Size = MetricSize.M10, ThroughAll = true };
        h.Spots.Add(new HoleSpot { P = new Point3D(60, 40, 40), N = new Vector3D(0, 0, 1) });
        p.Features.Add(h);
        var (tris, flat) = EdgeTools.Analyze(p.BuildMesh());
        var e = EdgeTools.Pick(tris, flat, new Point3D(30, 0.2, 39.9), 2);
        Assert.NotNull(e);
        Assert.False(e!.Circle);
        T.AssertEq(120, (e.B - e.A).Length, 1e-6);
        var c = EdgeTools.Pick(tris, flat, new Point3D(65.6, 40, 40), 2);
        Assert.NotNull(c);
        Assert.True(c!.Circle);
        T.AssertEq(5.5, c.R, 0.05);
    }

    [Fact]
    public void Sweep_Tube_And_BentRod()
    {
        // права тръба Ø20×Ø16, дължина 100
        var p = new FeaturePart();
        var path = Sk(SketchPlaneKind.XY, 0, new LineEntity { P1 = new Point(0, 0), P2 = new Point(100, 0) });
        p.Features.Add(path);
        p.Features.Add(new SweepFeature { PathSketchId = path.Id, Diameter = 20, InnerDiameter = 16, Segments = 32 });
        NoErrors(p);
        T.AssertEq(Math.PI * (100 - 64) * 100 * Area(32), T.Volume(p), 1);

        // Г-образен прът Ø10 по полилиния 100 + 50 (фугата под 45° запазва обема ≈ π r² L)
        var q = new FeaturePart();
        var l = Sk(SketchPlaneKind.XY, 0, new PolylineEntity { Points = { new(0, 0), new(100, 0), new(100, 50) } });
        q.Features.Add(l);
        q.Features.Add(new SweepFeature { PathSketchId = l.Id, Diameter = 10, Segments = 32 });
        NoErrors(q);
        T.AssertEq(Math.PI * 25 * 150 * Area(32), T.Volume(q), 1);

        // дъга: огънат прът (четвърт окръжност R50)
        var a = new FeaturePart();
        var arc = Sk(SketchPlaneKind.XY, 0, new ArcEntity { Center = new Point(0, 0), Radius = 50, StartAngle = 0, EndAngle = 90 });
        a.Features.Add(arc);
        a.Features.Add(new SweepFeature { PathSketchId = arc.Id, Diameter = 10, Segments = 32 });
        NoErrors(a);
        T.AssertEq(Math.PI * 25 * (Math.PI * 50 / 2) * Area(32), T.Volume(a), 15);
    }

    [Fact]
    public void Loft_BetweenTwoSquares_IsFrustum()
    {
        var p = new FeaturePart();
        var s1 = Sk(SketchPlaneKind.XY, 0, R(-20, -20, 20, 20));
        var s2 = Sk(SketchPlaneKind.XY, 30, R(-10, -10, 10, 10));
        p.Features.AddRange(new Feature[] { s1, s2, new LoftFeature { SketchId1 = s1.Id, SketchId2 = s2.Id } });
        NoErrors(p);
        // пресечена пирамида: h/3 (A1 + A2 + √(A1A2))
        T.AssertEq(30 / 3.0 * (1600 + 400 + 800), T.Volume(p), 1e-6);

        // кръг → квадрат (с пренасочване на точките)
        var q = new FeaturePart();
        var c1 = Sk(SketchPlaneKind.XY, 0, C(0, 0, 10));
        var c2 = Sk(SketchPlaneKind.XY, 20, R(-5, -5, 5, 5));
        q.Features.AddRange(new Feature[] { c1, c2, new LoftFeature { SketchId1 = c1.Id, SketchId2 = c2.Id } });
        NoErrors(q);
        double v = T.Volume(q);
        Assert.InRange(v, 20 * 100, 20 * Math.PI * 100);
    }

    [Fact]
    public void Shell_ExtrudeBoxAndCylinder()
    {
        var p = Block(out _, out _);
        p.Features.Add(new ShellFeature { Thickness = 3, Open = ShellOpen.Top });
        NoErrors(p);
        T.AssertEq(120 * 80 * 40 - 114 * 74 * 37, T.Volume(p), 1e-3);

        var b = FeaturePart.FromSolid(new BoxSolid { Width = 50, Depth = 30, Height = 20, X = 5 });
        b.Features.Add(new ShellFeature { Thickness = 2, Open = ShellOpen.None });
        NoErrors(b);
        T.AssertEq(50 * 30 * 20 - 46 * 26 * 16, T.Volume(b), 1e-3);
        Assert.True(PolyUtil.Bounds(b.Evaluate().Body).X == 0); // мястото на тялото е в X на детайла

        var c = FeaturePart.FromSolid(new CylinderSolid { Radius = 20, Height = 50, Segments = 64 });
        c.Features.Add(new ShellFeature { Thickness = 2, Open = ShellOpen.Both });
        NoErrors(c);
        T.AssertEq(Math.PI * (400 - 324) * 50 * Area(64), T.Volume(c), 1);

        var bad = FeaturePart.FromSolid(new BoxSolid { Width = 10, Depth = 10, Height = 10 });
        var sh = new ShellFeature { Thickness = 6 };
        bad.Features.Add(sh);
        bad.Evaluate();
        Assert.Contains("твърде голяма", sh.Error);
    }

    [Fact]
    public void MassAndCenterOfGravity()
    {
        var box = new BoxSolid { Width = 100, Depth = 50, Height = 20, X = 10, Material = MaterialKind.Steel };
        var m = MassCalc.Of(box);
        T.AssertEq(100000, m.Volume, 1e-6);
        T.AssertEq(0.785, m.Mass, 1e-9);
        T.AssertEq(60, m.Center.X, 1e-9); T.AssertEq(25, m.Center.Y, 1e-9); T.AssertEq(10, m.Center.Z, 1e-9);
        T.AssertEq(2 * (100 * 50 + 100 * 20 + 50 * 20), m.Area, 1e-6);

        box.Material = MaterialKind.Aluminium; T.AssertEq(0.27, MassCalc.Of(box).Mass, 1e-9);
        box.Material = MaterialKind.Brass; T.AssertEq(0.85, MassCalc.Of(box).Mass, 1e-9);
        box.Material = MaterialKind.Stainless; T.AssertEq(0.79, MassCalc.Of(box).Mass, 1e-9);
        box.Material = MaterialKind.Custom; box.Density = 1000; T.AssertEq(0.1, MassCalc.Of(box).Mass, 1e-9);

        // Г-образно тяло: центърът се мести към по-голямата част
        var p = Block(out _, out _);
        var s = Sk(SketchPlaneKind.XY, 40, R(0, 0, 40, 80));
        p.Features.Add(s);
        p.Features.Add(new ExtrudeFeature { SketchId = s.Id, Depth = 40 });
        var mp = MassCalc.Of(p);
        double v1 = 120 * 80 * 40, v2 = 40 * 80 * 40;
        T.AssertEq((v1 * 60 + v2 * 20) / (v1 + v2), mp.Center.X, 1e-6);
        T.AssertEq((v1 * 20 + v2 * 60) / (v1 + v2), mp.Center.Z, 1e-6);
        T.AssertEq((v1 + v2) * 7850e-9, mp.Mass, 1e-9);
    }

    [Fact]
    public void Bom_GetsMassFromParts()
    {
        var doc = new CadDocument();
        var plate = new BoxSolid { Name = "Плоча", Width = 100, Depth = 100, Height = 10, Material = MaterialKind.Aluminium };
        doc.Solids.Add(plate);
        var asm = doc.Assembly;
        var pd = Assembly.FromBodies(new[] { plate }, "Плоча");
        asm.Parts.Add(pd);
        asm.AddInstance(pd, Frame3D.Identity);
        asm.AddInstance(pd, Frame3D.Translation(new Vector3D(200, 0, 0)));
        var bom = AssemblyOps.MergeBom(asm, new List<BomItem>());
        var row = Assert.Single(bom);
        Assert.Equal(2, row.Qty);
        T.AssertEq(0.27, row.Mass, 1e-9);
        Assert.Equal("Алуминий", row.Material);
        T.AssertEq(0.54, MassCalc.Of(asm).Mass, 1e-9);
    }

    [Fact]
    public void Json_RoundTrip_And_OldFiles()
    {
        var p = Block(out _, out _);
        var h = new HoleFeature { Type = HoleType.Tapped, Size = MetricSize.M12, ThroughAll = false, Depth = 25 };
        h.Spots.Add(new HoleSpot { P = new Point3D(60, 40, 40), N = new Vector3D(0, 0, 1) });
        var ch = new ChamferFeature { Distance = 1 };
        ch.Edges.Add(new EdgeRef { A = new(0, 0, 40), B = new(120, 0, 40) });
        p.Features.Add(h); p.Features.Add(ch);
        p.Material = MaterialKind.Stainless;
        var doc = new CadDocument();
        doc.Solids.Add(p);
        double v = T.Volume(p);

        FeatureCache.Clear(); MeshCache.Clear();
        var back = CadDocument.FromJson(doc.ToJson());
        var q = Assert.IsType<FeaturePart>(Assert.Single(back.Solids));
        Assert.Equal(4, q.Features.Count);
        Assert.IsType<HoleFeature>(q.Features[2]);
        Assert.Equal(MaterialKind.Stainless, q.Material);
        T.AssertEq(v, T.Volume(q), 1e-6);
        Assert.Single(q.Threads());

        // стар файл (0.8): без материал → стомана
        var old = "{\"Version\":1,\"Solids\":[{\"type\":\"box\",\"Name\":\"Б\",\"Width\":10,\"Depth\":10,\"Height\":10}]}";
        var od = CadDocument.FromJson(old);
        Assert.Equal(MaterialKind.Steel, od.Solids[0].Material);
        T.AssertEq(7.85e-3, MassCalc.Of(od.Solids[0]).Mass, 1e-12);
    }

    [Fact]
    public void ConvertSolid_KeepsPlacementAndShape()
    {
        var b = new BoxSolid { Name = "Кутия", Width = 40, Depth = 20, Height = 10, X = 5, Y = 6, Z = 7, RotZ = 30, Color = "#FF0000" };
        var p = FeaturePart.FromSolid(b);
        Assert.Equal((5.0, 6.0, 7.0, 30.0, "#FF0000", "Кутия"), (p.X, p.Y, p.Z, p.RotZ, p.Color, p.Name));
        T.AssertEq(T.Volume(b), T.Volume(p), 1e-6);
        var mb = MassCalc.Of(b); var mp = MassCalc.Of(p);
        T.AssertEq(mb.Center.X, mp.Center.X, 1e-6);
        T.AssertEq(mb.Center.Y, mp.Center.Y, 1e-6);
    }

    [Fact]
    public void TwentyOperations_StayFast()
    {
        var p = Block(out _, out _);
        p.Features[1] = new ExtrudeFeature { SketchId = p.Features[0].Id, Depth = 40 };
        for (int i = 0; i < 20; i++)
        {
            var h = new HoleFeature { Size = MetricSize.M6, ThroughAll = i % 2 == 0, Depth = 15 };
            h.Spots.Add(new HoleSpot { P = new Point3D(8 + (i % 10) * 11.5, i < 10 ? 15 : 65, 40), N = new Vector3D(0, 0, 1) });
            p.Features.Add(h);
        }
        var sw = Stopwatch.StartNew();
        NoErrors(p);
        var first = sw.Elapsed;
        Assert.True(first.TotalSeconds < 30, $"първото изчисление: {first.TotalSeconds:0.0} s");

        // промяна на последната операция: само тя се преизчислява
        sw.Restart();
        int ev = FeatureCache.Evaluations;
        ((HoleFeature)p.Features[^1]).Size = MetricSize.M5;
        p.BuildMesh();
        Assert.Equal(1, FeatureCache.Evaluations - ev);
        Assert.True(sw.Elapsed.TotalSeconds < 5, $"редакция: {sw.Elapsed.TotalSeconds:0.00} s");

        // повторно изрисуване без промяна: от кеша
        sw.Restart();
        for (int i = 0; i < 20; i++) p.BuildMesh();
        Assert.True(sw.Elapsed.TotalSeconds < 2, $"20 изрисувания: {sw.Elapsed.TotalSeconds:0.00} s");
    }
}
