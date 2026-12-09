using System.Globalization;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.35: фланец (яка) на пръстеновидната матрица.</summary>
[Collection("FeatureCache")]
public class DieFlangeTests
{
    static List<Csg.Poly> Body(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var b = Templates.Part(t).Evaluate().Body;
        Assert.True(t.Error == null, t.Error);
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        return b;
    }

    static RingDieTemplate Ring(double flD, bool both, int faceHoles = 0, bool faceBoth = false, double ch = 0, double faceCircle = 0, double faceDepth = 8) => new()
    {
        InnerD = 200, OuterD = 260, Width = 60, RowCount = 3, RowPitch = 12, PerRow = 40, Staggered = true, HoleSegments = 8,
        FlangeD = flD, FlangeLength = 10, FlangeBoth = both, FaceHoles = faceHoles, FaceBoth = faceBoth, FaceCircleD = faceCircle,
        FaceHoleD = 8.5, FaceHoleDepth = faceDepth, InnerChamfer = ch,
    };

    [Theory]
    [InlineData(false, 0, false, 0.0, 0.0)]
    [InlineData(true, 0, false, 0.0, 0.0)]
    [InlineData(false, 8, true, 3.0, 0.0)]
    [InlineData(true, 8, true, 0.0, 272.0)]    // отворите — в самия фланец (Ø272, между Ø260 и Ø290)
    public void Flange_Closed_And_Shape(bool both, int faceHoles, bool faceBoth, double ch, double faceCircle)
    {
        var d = Ring(290, both, faceHoles, faceBoth, ch, faceCircle, faceCircle > 0 ? 6 : 8);
        var b = Body(d);
        double a = 0.21;
        Point3D P(double r, double z) => new(r * Math.Cos(a), r * Math.Sin(a), z);
        Assert.True(PolyUtil.Inside(b, P(143, 5)));        // във фланеца
        Assert.False(PolyUtil.Inside(b, P(143, 11)));      // над стъпалото
        Assert.Equal(both, PolyUtil.Inside(b, P(143, 55)));
        if (faceHoles == 0)
        {
            double plain = PolyUtil.Volume(Body(Ring(0, both, 0, false, ch)));
            double add = Math.PI * (145 * 145 - 130 * 130) * 10 * (both ? 2 : 1);
            T.AssertEq(add, PolyUtil.Volume(b) - plain, add * 0.005);
        }
        Assert.Contains(d.Drawing().OfType<TextEntity>(), t => t.Text.Contains("Фланец"));
    }

    [Fact]
    public void Flange_Validation()
    {
        Assert.NotNull(Ring(261, false).Validate());                      // под Ø260 + 2
        Assert.NotNull(Ring(500, false).Validate());                      // твърде голям
        var d = Ring(290, false); d.FlangeLength = 15;                    // FirstZ = 18, изходът Ø8 → до 13,5
        Assert.NotNull(d.Validate());
        Assert.NotNull(Ring(290, false, 8, false, 0, 272, 12).Validate());  // във фланеца, но по-дълбоко от него
        Assert.NotNull(Ring(290, false, 8, true, 0, 272, 6).Validate());    // отзад няма фланец
        Assert.Null(Ring(290, true, 8, true, 0, 272, 6).Validate());
    }

    /// <summary>Бързите ходове по оста на реда не минават през фланеца под безопасния радиус.</summary>
    static void NoCollision(RingDieTemplate d, CAxisOptions o)
    {
        string code = CAxisGcode.Generate(d, o);
        Assert.True(GcodeCheck.Check(d, o, code).Ok);
        Assert.Contains("NAD FLANECA", code);
        char da = o.DrillAxis.ToString()[0], pa = o.RowAxis.ToString()[0];
        double scale = o.Lathe && o.DrillAxis == MachineAxis.X ? 2 : 1;
        double drill = double.MaxValue, row = 1000;
        var zones = new List<(double, double)> { (-d.FlangeLength, 0) };
        if (d.FlangeBoth) zones.Add((-d.Width, -d.Width + d.FlangeLength));
        foreach (var raw in code.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("G0 ")) continue;
            double? nd = null, np = null;
            foreach (var w in line.Split(' ').Skip(1))
            {
                if (w.Length < 2) continue;
                if (!double.TryParse(w[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
                if (w[0] == da) nd = v / scale; else if (w[0] == pa) np = v;
            }
            if (nd != null) drill = nd.Value;
            if (np != null)
            {
                double lo = Math.Min(row, np.Value), hi = Math.Max(row, np.Value);
                foreach (var (z0, z1) in zones)
                    if (hi > z0 && lo < z1) Assert.True(drill >= d.SafeR, $"удар във фланеца: {line} при {da}{drill}");
                row = np.Value;
            }
        }
    }

    [Fact]
    public void Gcode_Goes_Over_The_Flange()
    {
        var d = Ring(290, true);
        NoCollision(d, CAxisOptions.For(d));
        var sub = CAxisOptions.For(d); sub.Subprograms = true;
        NoCollision(d, sub);
        var lathe = CAxisOptions.For(d); CAxisOptions.Presets(d)[0].Apply(lathe);
        NoCollision(d, lathe);
        // без фланец — както преди
        var plain = Ring(0, false);
        Assert.DoesNotContain("NAD FLANECA", CAxisGcode.Generate(plain, CAxisOptions.For(plain)));
    }
}
