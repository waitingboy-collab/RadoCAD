using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.24: фрезоване на зъбите с делителна ос (колело и рейка), проверка на програмата, размер през ролки.</summary>
[Collection("FeatureCache")]
public class GearCutTests
{
    static GearCutOptions Opt(TemplateFeature t, int preset = 0)
    {
        var o = GearCutOptions.For(t);
        GearCutOptions.Presets(t)[preset].Apply(o);
        return o;
    }

    [Fact]
    public void Spur_Program_Matches_Model()
    {
        var g = new GearTemplate { Module = 2, Teeth = 30 };
        var o = Opt(g);
        string code = GearCut.Generate(g, o);
        var rep = GearCut.Check(g, o, code);
        Assert.True(rep.Ok, rep.Text());
        Assert.Equal(30, rep.Expected);
        Assert.Equal(30 * GearCut.Passes(g, o).Count, rep.Hits.Count);
        Assert.Contains("NO 5 ZA Z 26-34", code);           // z 30 → фреза № 5
        Assert.Contains("G1 X", code);
        // пълната дълбочина h = 2,25m = 4,5 → последното минаване на радиус ra − h = 32 − 4,5
        Assert.Contains("G0 Z27.5", code);
    }

    [Fact]
    public void Helical_And_Lathe_Programs_Match_Model()
    {
        var g = new GearTemplate { Module = 2.5, Teeth = 23, HelixAngle = 15, Width = 30 };
        foreach (int p in new[] { 0, 1 })
        {
            var o = Opt(g, p);
            string code = GearCut.Generate(g, o);
            var rep = GearCut.Check(g, o, code);
            Assert.True(rep.Ok, $"preset {p}: " + rep.Text());
            Assert.Contains("NAKLONETE FREZATA NA 15", code);
            // ходът върти делителната ос
            Assert.Contains(code.Split('\n'), l => l.StartsWith("G1 ") && l.Contains(p == 0 ? " A" : " C"));
        }
        // на струг дълбочината е в диаметър
        var ol = Opt(g, 1);
        Assert.Contains($"G0 X{Math.Round(g.TipD - 2 * GearCut.Depth(g), 3).ToString(System.Globalization.CultureInfo.InvariantCulture)}", GearCut.Generate(g, ol));
    }

    [Fact]
    public void Helical_Wrong_Twist_Is_Reported()
    {
        var g = new GearTemplate { Module = 2, Teeth = 20, HelixAngle = 20, Width = 20 };
        var o = Opt(g);
        var straight = new GearTemplate { Module = 2, Teeth = 20, HelixAngle = 20, Width = 20 };
        // програма без въртене по време на хода: махаме думата A от редовете G1
        var lines = GearCut.Generate(g, o).Split('\n').Select(l => l.StartsWith("G1 ") ? string.Join(' ', l.Split(' ').Where(w => !w.StartsWith('A'))) : l);
        var rep = GearCut.Check(straight, o, string.Join("\n", lines));
        Assert.False(rep.Ok);
        Assert.Equal(0, rep.Matched);   // без завъртане ходът не минава по впадината
    }

    [Fact]
    public void Rack_Program_Matches_Model()
    {
        var r = new RackTemplate { Module = 3, Teeth = 12, Height = 30, Width = 25 };
        var o = Opt(r);
        string code = GearCut.Generate(r, o);
        var rep = GearCut.Check(r, o, code);
        Assert.True(rep.Ok, rep.Text());
        Assert.Equal(13, rep.Expected);
        Assert.True(rep.LinearIndex);
        Assert.Contains("NO 8", code);
        Assert.Contains($"G0 X{Math.Round(12 * r.Pitch, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)}", code);
        Assert.Contains("G1 Y-", code);
    }

    [Fact]
    public void Check_Finds_Missing_And_Shallow_Spaces()
    {
        var g = new GearTemplate { Module = 2, Teeth = 30 };
        var o = Opt(g);
        string code = GearCut.Generate(g, o);
        // без делене на 12° — тези ходове падат на предишната впадина
        var rep = GearCut.Check(g, o, string.Join("\n", code.Split('\n').Where(l => l.Trim() != "G0 A12.0")));
        Assert.False(rep.Ok);
        Assert.Equal(1, rep.Missing);
        Assert.Single(rep.MissingHoles);
        // без последното минаване — всички впадини са плитки
        var lines = code.Split('\n').ToList();
        int last = lines.FindIndex(l => l.StartsWith($"(MINAVANE {GearCut.Passes(g, o).Count}:"));
        int m5 = lines.IndexOf("M5");
        lines.RemoveRange(last, m5 - last);
        var shallow = GearCut.Check(g, o, string.Join("\n", lines));
        Assert.Equal(30, shallow.WrongDepth);
        Assert.Equal(0, shallow.Matched);
    }

    [Fact]
    public void Cutter_Number_And_Validation()
    {
        Assert.Equal(1, GearCut.CutterNo(12).No);
        Assert.Equal(4, GearCut.CutterNo(25).No);
        Assert.Equal(5, GearCut.CutterNo(30).No);
        Assert.Equal(8, GearCut.CutterNo(500).No);
        var h = new GearTemplate { Module = 2, Teeth = 30, HelixAngle = 20 };
        Assert.Equal(6, GearCut.CutterNo(GearCut.VirtualTeeth(h)).No);   // zv ≈ 36
        var o = GearCutOptions.For(h);
        o.CutterD = 15;
        Assert.NotNull(GearCut.Validate(h, o));
        o.CutterD = 63;
        Assert.Null(GearCut.Validate(h, o));
        o.DepthAxis = o.FeedAxis;
        Assert.NotNull(GearCut.Validate(h, o));
    }

    static double DistToPolyline(Point c, List<Point> l)
    {
        double best = double.MaxValue;
        for (int i = 0; i < l.Count; i++)
        {
            Point a = l[i], b = l[(i + 1) % l.Count];
            double abx = b.X - a.X, aby = b.Y - a.Y, l2 = abx * abx + aby * aby;
            double t = l2 < 1e-18 ? 0 : Math.Clamp(((c.X - a.X) * abx + (c.Y - a.Y) * aby) / l2, 0, 1);
            best = Math.Min(best, Math.Sqrt(Math.Pow(c.X - a.X - t * abx, 2) + Math.Pow(c.Y - a.Y - t * aby, 2)));
        }
        return best;
    }

    [Theory]
    [InlineData(2.0, 30, 0.0)]
    [InlineData(3.0, 24, 0.3)]
    [InlineData(1.5, 40, -0.2)]
    public void Over_Pins_Touches_Both_Flanks(double m, int z, double x)
    {
        var g = new GearTemplate { Module = m, Teeth = z, ProfileShift = x, BoreD = 0 };
        var (dp, M) = g.OverPins();
        Assert.True(dp > 0);
        double rk = (M - dp) / 2;   // четен z: ролките са в противоположни впадини
        var outline = g.Outline();
        double a = -Math.PI / z;    // средата на впадината преди зъб 0
        var c = new Point(rk * Math.Cos(a), rk * Math.Sin(a));
        Assert.InRange(DistToPolyline(c, outline), dp / 2 - 0.004 * m, dp / 2 + 0.01 * m);
        // и ролката не стига петата: допира е по фланковете
        Assert.True(rk - dp / 2 > g.RootD / 2);
    }

    [Fact]
    public void Over_Pins_Known_Value_And_Table()
    {
        // m2 z30 α20 x0, ролки Ø3,25 → M ≈ 64,62 (inv αM по DIN 3960)
        var g = new GearTemplate { Module = 2, Teeth = 30 };
        var (dp, M) = g.OverPins();
        Assert.Equal(3.25, dp);
        Assert.InRange(M, 64.0, 65.5);
        // нечетен z: M = dK·cos(90°/z) + Dp — по-малко от четния съсед
        var odd = new GearTemplate { Module = 2, Teeth = 31 };
        Assert.InRange(odd.OverPins().M, M, M + 2 * 2);
        Assert.Contains(g.Drawing().OfType<TextEntity>(), t => t.Text.Contains("Размер през ролки"));
    }
}
