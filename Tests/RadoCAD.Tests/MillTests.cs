using System.Globalization;
using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.59 — 2.5D фрезоване: джоб, контур отвън/отвътре, мостчета, наклон, G-код и проверката.</summary>
public class MillTests
{
    static List<Point> Rect(double x0, double y0, double x1, double y1)
        => new() { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) };

    static List<(List<Point> Outer, List<List<Point>> Holes)> One(List<Point> outer, params List<Point>[] holes)
        => new() { (outer, holes.ToList()) };

    static MillOptions Opt(MillOperation op, Action<MillOptions>? f = null)
    {
        var o = new MillOptions { Operation = op, ToolDiameter = 6, Depth = 5, StepDown = 1 };
        f?.Invoke(o);
        return o;
    }

    static IEnumerable<MillMove> Bottom(MillResult r, double depth)
        => r.Moves.Where(m => m.Kind != MillMoveKind.Rapid && m.Z <= -depth + 1e-6);

    static double Signed(IList<MillMove> loop)
    {
        double a = 0;
        for (int i = 0; i < loop.Count; i++)
        {
            var p = loop[i]; var q = loop[(i + 1) % loop.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a / 2;
    }

    [Fact]
    public void Levels_StepDownToFullDepth()
    {
        Assert.Equal(new[] { -2.0, -4.0, -5.0 }, Mill25D.Levels(new MillOptions { Depth = 5, StepDown = 2 }));
        Assert.Equal(new[] { -1.0, -2.0, -3.0 }, Mill25D.Levels(new MillOptions { Depth = 3, StepDown = 1 }));
        Assert.Equal(new[] { -0.5 }, Mill25D.Levels(new MillOptions { Depth = 0.5, StepDown = 1 }));
    }

    [Fact]
    public void Result_LevelZ_AreTheStepDowns_NotRampOrTabHeights()
    {
        // наклонено влизане и мостчета дават междинни Z — прегледът по нива трябва да вижда само стъпките
        var r = Mill25D.Generate(One(Rect(0, 0, 60, 40)), Opt(MillOperation.CutOut, o => { o.Depth = 6; o.RampAngle = 3; o.Tabs = 3; }));
        Assert.Equal(new[] { -1.0, -2.0, -3.0, -4.0, -5.0, -6.0 }, r.LevelZ);
        Assert.Equal(r.Levels, r.LevelZ.Count);
        Assert.Contains(r.Moves, m => m.Kind != MillMoveKind.Rapid && m.Z < 0 && !r.LevelZ.Any(z => Math.Abs(z - m.Z) < 1e-6));
    }

    [Fact]
    public void Validate_RejectsBadSettings()
    {
        Assert.Null(new MillOptions().Validate());
        Assert.NotNull(new MillOptions { ToolDiameter = 0 }.Validate());
        Assert.NotNull(new MillOptions { Operation = MillOperation.Pocket, StepOverPercent = 60 }.Validate());
        Assert.Null(new MillOptions { Operation = MillOperation.CutOut, StepOverPercent = 60 }.Validate());
        Assert.NotNull(new MillOptions { FinishAllowance = 3 }.Validate());
        Assert.NotNull(new MillOptions { Tabs = 2, TabHeight = 5, Depth = 5 }.Validate());
        Assert.NotNull(new MillOptions { RampAngle = 60 }.Validate());
        Assert.Throws<InvalidOperationException>(() => Mill25D.Generate(One(Rect(0, 0, 10, 10)), new MillOptions { StepDown = 0 }));
    }

    [Fact]
    public void CutOut_Rectangle_PathIsRadiusAwayAndNoGouge()
    {
        var g = One(Rect(0, 0, 100, 60));
        var o = Opt(MillOperation.CutOut);
        var r = Mill25D.Generate(g, o);
        var bottom = Bottom(r, 5).ToList();
        Assert.NotEmpty(bottom);
        // довършващият ход е на R = 3 от детайла, грубият — на R + 0,2
        Assert.Equal(-3.2, bottom.Min(m => m.X), 3);
        Assert.Equal(103.2, bottom.Max(m => m.X), 3);
        Assert.Contains(bottom, m => Math.Abs(m.X + 3) < 1e-3);
        Assert.Equal(5, r.Levels);
        Assert.Equal(10, r.Loops);   // груб + довършващ на всяко от 5-те нива
        var c = Mill25D.Check(g, o, r);
        Assert.True(c.Checked);
        Assert.True(c.GougeArea < MillCheck.MillCheckTolerance, $"врязване {c.GougeArea}");
        Assert.True(c.Ok);
    }

    [Fact]
    public void CutOut_HolesFirstThenOutside_SmallHoleSkippedWithWarning()
    {
        var g = One(Rect(0, 0, 80, 50), Mill25D.Circle(new Point(20, 25), 10), Mill25D.Circle(new Point(60, 25), 2));
        var o = Opt(MillOperation.CutOut, x => x.FinishAllowance = 0);
        var r = Mill25D.Generate(g, o);
        Assert.Contains(r.Warnings, w => w.Contains("по-тесен от фрезата"));
        var bottom = Bottom(r, 5).ToList();
        // отворът Ø20: центърът на фрезата е на 10 − 3 = 7 от центъра
        var inHole = bottom.Where(m => Geo.Dist(new Point(m.X, m.Y), new Point(20, 25)) < 9).ToList();
        Assert.NotEmpty(inHole);
        Assert.All(inHole, m => Assert.Equal(7, Geo.Dist(new Point(m.X, m.Y), new Point(20, 25)), 2));
        // отворът е преди външния контур
        int firstHole = r.Moves.FindIndex(m => m.Z < 0 && Geo.Dist(new Point(m.X, m.Y), new Point(20, 25)) < 9);
        int firstOuter = r.Moves.FindIndex(m => m.Z < 0 && m.X < -1);
        Assert.True(firstHole >= 0 && firstOuter > firstHole);
        // малкият отвор не е докоснат
        Assert.DoesNotContain(r.Moves, m => m.Z < 0 && Geo.Dist(new Point(m.X, m.Y), new Point(60, 25)) < 5);
        Assert.True(Mill25D.Check(g, o, r).Ok);
    }

    [Fact]
    public void Pocket_WithIsland_FullyClearedNoGouge()
    {
        var g = One(Rect(0, 0, 50, 30), Mill25D.Circle(new Point(25, 15), 5));
        var o = Opt(MillOperation.Pocket, x => { x.Depth = 3; x.StepDown = 1.5; });
        var r = Mill25D.Generate(g, o);
        var c = Mill25D.Check(g, o, r);
        Assert.True(c.GougeArea < MillCheck.MillCheckTolerance, $"врязване {c.GougeArea}");
        Assert.True(c.UncutArea < MillCheck.MillCheckTolerance, $"неизчистено {c.UncutArea}");
        // островът остава: центърът на фрезата е поне на R от него
        Assert.All(r.Moves.Where(m => m.Z < 0), m => Assert.True(Geo.Dist(new Point(m.X, m.Y), new Point(25, 15)) >= 5 + 3 - 0.01));
        // и не излиза от джоба
        Assert.All(r.Moves.Where(m => m.Z < 0), m => Assert.InRange(m.X, 3 - 0.01, 47 + 0.01));
        Assert.Contains(r.Warnings, w => w.Contains("закръглени"));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(35)]
    public void Pocket_StepOver_NoMaterialLeft(double stepOver)
    {
        var g = One(new List<Point> { new(0, 0), new(70, 0), new(70, 20), new(40, 20), new(40, 45), new(0, 45) });
        var o = Opt(MillOperation.Pocket, x => { x.Depth = 2; x.StepDown = 2; x.StepOverPercent = stepOver; x.FinishAllowance = 0; });
        var r = Mill25D.Generate(g, o);
        var c = Mill25D.Check(g, o, r);
        Assert.True(c.Ok, $"врязване {c.GougeArea}, неизчистено {c.UncutArea}");
    }

    [Fact]
    public void Check_DetectsGougeAndUncut()
    {
        var g = One(Rect(0, 0, 40, 40));
        var o = Opt(MillOperation.Pocket, x => { x.Depth = 1; x.StepDown = 1; });
        var r = Mill25D.Generate(g, o);
        // ход извън джоба → врязване
        var bad = new MillResult();
        bad.Moves.AddRange(r.Moves);
        bad.Moves.Add(new MillMove(20, 20, -1, MillMoveKind.Feed));
        bad.Moves.Add(new MillMove(45, 20, -1, MillMoveKind.Feed));
        Assert.True(Mill25D.Check(g, o, bad).GougeArea > 1);
        // само първата половина от ходовете → остава материал
        var half = new MillResult();
        half.Moves.AddRange(r.Moves.Take(r.Moves.Count / 3));
        Assert.True(Mill25D.Check(g, o, half).UncutArea > 1);
    }

    [Fact]
    public void Direction_ClimbAndConventional()
    {
        foreach (var dir in new[] { MillDirection.Climb, MillDirection.Conventional })
        {
            var r = Mill25D.Generate(One(Rect(0, 0, 30, 20)), Opt(MillOperation.ProfileOutside, x => { x.Depth = 1; x.FinishAllowance = 0; x.Direction = dir; }));
            var loop = Bottom(r, 1).ToList();
            double a = Signed(loop);
            // climb с M3: около детайла по часовника (отрицателна площ)
            Assert.True(dir == MillDirection.Climb ? a < 0 : a > 0, $"{dir}: {a}");

            var p = Mill25D.Generate(One(Rect(0, 0, 30, 20)), Opt(MillOperation.ProfileInside, x => { x.Depth = 1; x.FinishAllowance = 0; x.Direction = dir; }));
            double b = Signed(Bottom(p, 1).ToList());
            Assert.True(dir == MillDirection.Climb ? b > 0 : b < 0, $"{dir} отвътре: {b}");
        }
    }

    [Fact]
    public void Tabs_StayAtTabHeightOnDeepLevels()
    {
        var g = One(Rect(0, 0, 100, 60));
        var o = Opt(MillOperation.CutOut, x => { x.Tabs = 4; x.TabWidth = 5; x.TabHeight = 1.5; x.FinishAllowance = 0; });
        var r = Mill25D.Generate(g, o);
        double tabTop = -5 + 1.5;
        // на последното ниво има ходове на височината на мостчето
        var lastLevelStart = r.Moves.FindIndex(m => m.Z <= -5 + 1e-6);
        var after = r.Moves.Skip(lastLevelStart).TakeWhile(m => m.Kind != MillMoveKind.Rapid).ToList();
        var onTab = after.Where(m => Math.Abs(m.Z - tabTop) < 1e-6 && m.Kind == MillMoveKind.Feed).ToList();
        Assert.True(onTab.Count >= 4, $"ходове над мостчетата: {onTab.Count}");
        // общата дължина над мостчетата ≈ 4 × (5 + 6)
        double len = 0;
        for (int i = lastLevelStart + 1; i < lastLevelStart + after.Count; i++)
        {
            var a = r.Moves[i - 1]; var b = r.Moves[i];
            if (Math.Abs(a.Z - tabTop) < 1e-6 && Math.Abs(b.Z - tabTop) < 1e-6) len += Geo.Dist(new Point(a.X, a.Y), new Point(b.X, b.Y));
        }
        Assert.Equal(4 * 11, len, 1);
        // на нивата над мостчетата няма вдигане
        Assert.DoesNotContain(r.Moves.Where(m => m.Z > tabTop + 1e-6 && m.Z < 0), m => Math.Abs(m.Z - tabTop) < 1e-6);
        Assert.True(Mill25D.Check(g, o, r).GougeArea < MillCheck.MillCheckTolerance);
    }

    [Fact]
    public void Tabs_ShortContourWarns()
    {
        var r = Mill25D.Generate(One(Rect(0, 0, 10, 10)), Opt(MillOperation.ProfileOutside, x => { x.Tabs = 6; x.FinishAllowance = 0; }));
        Assert.Contains(r.Warnings, w => w.Contains("мостчета"));
    }

    [Fact]
    public void Ramp_NoDeepVerticalPlunges_AndSlopeWithinAngle()
    {
        var g = One(Rect(0, 0, 60, 40));
        var o = Opt(MillOperation.Pocket, x => { x.RampAngle = 5; x.Depth = 3; x.StepDown = 1; });
        var r = Mill25D.Generate(g, o);
        AssertRampsOk(r, 5);
        var c = Mill25D.Check(g, o, r);
        Assert.True(c.Ok, $"врязване {c.GougeArea}, неизчистено {c.UncutArea}");
    }

    /// <summary>
    /// Право надолу под горната страна само там, където фрезата вече е минала на тази дълбочина (в празното);
    /// в материала — само с наклон, не по-стръмен от angle. Връща броя на наклоните.
    /// </summary>
    static int AssertRampsOk(MillResult r, double angle)
    {
        double tan = Math.Tan(angle * Math.PI / 180);
        var feeds = new List<(Point A, Point B, double Z)>();
        int ramps = 0;
        bool inRamp = false;
        for (int i = 1; i < r.Moves.Count; i++)
        {
            var a = r.Moves[i - 1]; var b = r.Moves[i];
            var pa = new Point(a.X, a.Y); var pb = new Point(b.X, b.Y);
            if (b.Kind != MillMoveKind.Rapid && b.Z < a.Z - 1e-9 && b.Z < -1e-6 && Geo.Dist(pa, pb) < 1e-9)
                Assert.True(feeds.Any(f => f.Z <= b.Z + 1e-6 && SegDist(pb, f.A, f.B) < 1e-3),
                    $"право врязване в материала при X{b.X:0.###} Y{b.Y:0.###}: {a.Z} → {b.Z}");
            bool ramp = b.Kind == MillMoveKind.Feed && b.Z < a.Z - 1e-9;
            if (ramp)
            {
                double xy = Geo.Dist(pa, pb);
                Assert.True((a.Z - b.Z) <= xy * tan + 1e-6, $"наклонът е по-стръмен: {a.Z - b.Z} на {xy}");
                if (!inRamp) ramps++;
            }
            inRamp = ramp;
            if (b.Kind == MillMoveKind.Feed && Math.Abs(a.Z - b.Z) < 1e-9) feeds.Add((pa, pb, b.Z));
        }
        return ramps;
    }

    static double SegDist(Point p, Point a, Point b)
    {
        var ab = b - a;
        double t = ab.LengthSquared < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / ab.LengthSquared, 0, 1);
        return Geo.Dist(p, a + ab * t);
    }

    static List<Point> Circle(double cx, double cy, double r, int n = 72)
        => Enumerable.Range(0, n).Select(i => new Point(cx + r * Math.Cos(2 * Math.PI * i / n), cy + r * Math.Sin(2 * Math.PI * i / n))).ToList();

    [Fact]
    public void Ramp_Pocket_OnlyOnLongLoops_ShortCornersEnteredThroughCutSlot()
    {
        // джоб с два острова: ъглите около тях се разпадат на малки пръстени
        var g = One(Rect(0, 0, 120, 80), Circle(30, 40, 10), Rect(70, 25, 100, 55));
        var o = Opt(MillOperation.Pocket, x => { x.RampAngle = 3; x.Depth = 3; x.StepDown = 1; });
        var r = Mill25D.Generate(g, o);
        int ramps = AssertRampsOk(r, 3);
        Assert.DoesNotContain(r.Warnings, w => w.Contains("наклонено влизане"));
        Assert.True(Mill25D.Check(g, o, r).Ok);

        // всеки наклон е по ход с обиколка поне π·D/2: наклонът се връща в началото си едва след толкова мм (или изобщо не)
        double min = Mill25D.MinRampLoop(o);
        Assert.True(min > 9 && min < 10);
        var pts = new List<Point>();
        for (int i = 1; i <= r.Moves.Count; i++)
        {
            bool ramp = i < r.Moves.Count && r.Moves[i].Kind == MillMoveKind.Feed && r.Moves[i].Z < r.Moves[i - 1].Z - 1e-9;
            if (ramp) { if (pts.Count == 0) pts.Add(new Point(r.Moves[i - 1].X, r.Moves[i - 1].Y)); pts.Add(new Point(r.Moves[i].X, r.Moves[i].Y)); continue; }
            if (pts.Count == 0) continue;
            double run = 0;
            for (int k = 1; k < pts.Count; k++)
            {
                run += Geo.Dist(pts[k - 1], pts[k]);
                if (Geo.Dist(pts[k], pts[0]) < 1e-3) { Assert.True(run >= min - 1e-6, $"наклон в тесен пръстен: обиколка {run:0.##} мм"); break; }
            }
            pts.Clear();
        }

        // без наклон: всеки къс пръстен е отделно влизане; с наклон — по-малко влизания
        var flat = Mill25D.Generate(g, Opt(MillOperation.Pocket, x => { x.Depth = 3; x.StepDown = 1; }));
        int Entries(MillResult m) => m.Moves.Where((mv, i) => i > 0 && mv.Kind == MillMoveKind.Rapid && mv.Z < m.Moves[i - 1].Z - 1e-9 && mv.Z < o.SafeZ - 1e-9).Count();
        Assert.True(Entries(r) < Entries(flat), $"влизания с наклон {Entries(r)}, без {Entries(flat)}");
        Assert.True(ramps <= Entries(r));
    }

    [Fact]
    public void Ramp_TinyPocket_WarnsAboutCenterCutting()
    {
        // 7 × 7 мм с фреза Ø6: центърът обикаля 1 × 1 мм — няма достатъчно дълъг пръстен
        var r = Mill25D.Generate(One(Rect(0, 0, 7, 7)), Opt(MillOperation.Pocket, x => { x.RampAngle = 3; x.Depth = 2; x.FinishAllowance = 0; }));
        Assert.Contains(r.Warnings, w => w.Contains("тесен участък за наклонено влизане"));
        // без наклон — без предупреждение
        var flat = Mill25D.Generate(One(Rect(0, 0, 7, 7)), Opt(MillOperation.Pocket, x => { x.Depth = 2; x.FinishAllowance = 0; }));
        Assert.DoesNotContain(flat.Warnings, w => w.Contains("наклонено влизане"));
    }

    [Fact]
    public void ZeroAtCorner_ShiftsProgram()
    {
        var g = One(Rect(50, 20, 150, 80));
        var o = Opt(MillOperation.ProfileOutside, x => { x.ZeroAtCorner = true; x.FinishAllowance = 0; x.Depth = 1; });
        var r = Mill25D.Generate(g, o);
        var b = Bottom(r, 1).ToList();
        Assert.Equal(-3, b.Min(m => m.X), 3);
        Assert.Equal(-3, b.Min(m => m.Y), 3);
        Assert.Equal(103, b.Max(m => m.X), 3);
        Assert.Equal(new Vector(-50, -20), r.Shift);
        Assert.True(Mill25D.Check(g, o, r).Ok);
    }

    [Fact]
    public void Profile_SkipsHolesWithWarning()
    {
        foreach (var op in new[] { MillOperation.ProfileInside, MillOperation.ProfileOutside })
        {
            var r = Mill25D.Generate(One(Rect(0, 0, 60, 40), Rect(10, 10, 20, 20), Rect(30, 10, 40, 20)), Opt(op, x => x.Depth = 1));
            Assert.Contains(r.Warnings, w => w.StartsWith("2 вътрешни контура не са обработени"));
            // фрезата не стига до отворите: няма ход в квадратите 10..20 и 30..40
            Assert.DoesNotContain(r.Moves, m => m.Kind != MillMoveKind.Rapid && m.Y > 11 && m.Y < 19 && (m.X > 11 && m.X < 19 || m.X > 31 && m.X < 39));
        }
        var one = Mill25D.Generate(One(Rect(0, 0, 60, 40), Rect(10, 10, 20, 20)), Opt(MillOperation.ProfileOutside, x => x.Depth = 1));
        Assert.Contains(one.Warnings, w => w.StartsWith("1 вътрешен контур не е обработен"));
        Assert.DoesNotContain(Mill25D.Generate(One(Rect(0, 0, 60, 40)), Opt(MillOperation.ProfileInside, x => x.Depth = 1)).Warnings, w => w.Contains("вътрешн"));
    }

    [Fact]
    public void OnLine_FollowsTheContour()
    {
        var g = One(Rect(0, 0, 20, 10));
        var r = Mill25D.Generate(g, Opt(MillOperation.OnLine, x => { x.Depth = 0.5; x.StepDown = 1; }));
        var b = Bottom(r, 0.5).ToList();
        Assert.Equal(0, b.Min(m => m.X), 6);
        Assert.Equal(20, b.Max(m => m.X), 6);
        Assert.Equal(1, r.Levels);
    }

    [Fact]
    public void Gcode_AsciiInvariantAndComplete()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("bg-BG");
            var r = Mill25D.Generate(One(Rect(0, 0, 33.3, 21.7), Mill25D.Circle(new Point(10, 10), 4)), Opt(MillOperation.Pocket, x => x.Coolant = true));
            var code = r.Code;
            Assert.StartsWith("%", code);
            Assert.Contains("O2000", code);
            Assert.Contains("T1 M6", code);
            Assert.Contains("S8000 M3", code);
            Assert.Contains("M8", code);
            Assert.Contains("M30", code);
            Assert.All(code, ch => Assert.True(ch < 128, $"не-ASCII знак: {ch}"));
            // числата са с точка
            Assert.DoesNotMatch(@"[XYZF]-?\d+,\d", code);
            var lines = code.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            Assert.Equal("G0 Z5", lines.First(l => l.StartsWith("G0")));
            // всеки G1 има подаване преди първото си ползване
            int firstG1 = lines.FindIndex(l => l.StartsWith("G1 "));
            Assert.Contains("F", lines[firstG1]);
            Assert.True(r.Minutes > 0 && r.FeedLength > 0);
            // GRBL: без M6
            var grbl = Mill25D.Generate(One(Rect(0, 0, 20, 20)), Opt(MillOperation.CutOut, x => x.ToolChange = false));
            Assert.DoesNotContain("M6", grbl.Code);
            Assert.Contains("(FREZA T1", grbl.Code);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void Contours_FromSelection_CircleIsFineAndBecomesHole()
    {
        var ents = new List<Entity2D>
        {
            new RectEntity { P1 = new Point(0, 0), P2 = new Point(100, 50) },
            new CircleEntity { Center = new Point(50, 25), Radius = 10 },
            new LineEntity { P1 = new Point(0, 0), P2 = new Point(10, 10), Layer = "Оси" },
        };
        var c = Mill25D.Contours(ents, n => new Layer { Name = n, LineType = n == "Оси" ? "center" : "solid" });
        var grp = Assert.Single(c.Groups);
        var hole = Assert.Single(grp.Holes);
        Assert.True(hole.Count > 72);
        Assert.All(hole, p => Assert.Equal(10, Geo.Dist(p, new Point(50, 25)), 9));
    }

    /// <summary>Прочита G-кода (G0/G1/G2/G3, абсолютни координати, I/J спрямо началото; дъгите може и винтови) и връща крайната точка; проверява радиусите на дъгите.</summary>
    static (double X, double Y, double Z, int Arcs) Simulate(string code)
    {
        double x = double.NaN, y = double.NaN, z = double.NaN;
        int arcs = 0, g = 0;
        foreach (var raw in code.Split('\n'))
        {
            var l = System.Text.RegularExpressions.Regex.Replace(raw, @"\(.*?\)", "").Trim();
            if (l.Length == 0 || l.StartsWith("%") || l.StartsWith("O")) continue;
            var w = System.Text.RegularExpressions.Regex.Matches(l, @"([A-Z])(-?[\d.]+)").ToDictionary(m => m.Groups[1].Value + (m.Groups[1].Value == "G" ? m.Groups[2].Value : ""), m => double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            foreach (var gg in new[] { 0, 1, 2, 3 }) if (w.ContainsKey("G" + gg)) g = gg;
            double nx = w.TryGetValue("X", out var vx) ? vx : x, ny = w.TryGetValue("Y", out var vy) ? vy : y, nz = w.TryGetValue("Z", out var vz) ? vz : z;
            if (!w.ContainsKey("X") && !w.ContainsKey("Y") && !w.ContainsKey("Z")) continue;
            if (g is 2 or 3)
            {
                arcs++;
                double cx = x + w["I"], cy = y + w["J"];
                double r0 = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)), r1 = Math.Sqrt((nx - cx) * (nx - cx) + (ny - cy) * (ny - cy));
                Assert.True(Math.Abs(r0 - r1) < 0.002, $"дъга с различни радиуси {r0} / {r1}: {l}");
            }
            x = nx; y = ny; z = nz;
        }
        return (x, y, z, arcs);
    }

    [Fact]
    public void Arcs_G2G3_ShorterProgramSameEndpoints()
    {
        var g = One(Rect(0, 0, 120, 80), Mill25D.Circle(new Point(30, 40), 12), Mill25D.Circle(new Point(90, 40), 6));
        var withArcs = Mill25D.Generate(g, Opt(MillOperation.CutOut, x => { x.Tabs = 4; x.RampAngle = 3; }));
        var lines = Mill25D.Generate(g, Opt(MillOperation.CutOut, x => { x.Tabs = 4; x.RampAngle = 3; x.Arcs = false; }));
        Assert.Equal(lines.Moves.Count, withArcs.Moves.Count);
        Assert.True(withArcs.Code.Length < lines.Code.Length / 3, $"{withArcs.Code.Length} / {lines.Code.Length}");
        var a = Simulate(withArcs.Code);
        var b = Simulate(lines.Code);
        Assert.True(a.Arcs > 0);
        Assert.Equal(0, b.Arcs);
        Assert.Equal(b.X, a.X, 3); Assert.Equal(b.Y, a.Y, 3); Assert.Equal(b.Z, a.Z, 3);
        Assert.Contains("G2", withArcs.Code);   // climb: около детайла по часовника
        Assert.Contains("G3", withArcs.Code);   // и в отворите обратно

        // джоб: дъгите около острова
        var p = Mill25D.Generate(One(Rect(0, 0, 50, 30), Mill25D.Circle(new Point(25, 15), 5)), Opt(MillOperation.Pocket, x => x.Depth = 2));
        Assert.True(Simulate(p.Code).Arcs > 0);
    }

    [Fact]
    public void FitArc_RejectsPolygonsAndAcceptsCircles()
    {
        // шестоъгълник — не е дъга
        var hex = Enumerable.Range(0, 7).Select(i => new MillMove(10 * Math.Cos(i * Math.PI / 3), 10 * Math.Sin(i * Math.PI / 3), -1, MillMoveKind.Feed)).ToList();
        Assert.Null(Mill25D.FitArc(hex, 0));
        // гъста окръжност — дъга, CCW
        var circ = Enumerable.Range(0, 100).Select(i => new MillMove(10 * Math.Cos(i * Math.PI / 100), 10 * Math.Sin(i * Math.PI / 100), -1, MillMoveKind.Feed)).ToList();
        var arc = Mill25D.FitArc(circ, 0);
        Assert.NotNull(arc);
        Assert.False(arc!.Value.Cw);
        Assert.Equal(99, arc.Value.End);
        Assert.Equal(0, arc.Value.C.X, 6); Assert.Equal(0, arc.Value.C.Y, 6);
        // права — не е дъга
        var line = Enumerable.Range(0, 10).Select(i => new MillMove(i, 0, -1, MillMoveKind.Feed)).ToList();
        Assert.Null(Mill25D.FitArc(line, 0));
    }
}
