using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.32: отвори за олекотяване на зъбно колело.</summary>
[Collection("FeatureCache")]
public class GearLightTests
{
    static List<Csg.Poly> Body(GearTemplate g)
    {
        var p = Templates.Part(g);
        var b = p.Evaluate().Body;
        Assert.True(g.Error == null, g.Error);
        return b;
    }

    static double Area(List<Point> pts)
    {
        double a = 0;
        for (int i = 0; i < pts.Count; i++) { var p = pts[i]; var q = pts[(i + 1) % pts.Count]; a += p.X * q.Y - q.X * p.Y; }
        return Math.Abs(a) / 2;
    }

    static GearTemplate Make(double helix, double bore, bool key, double hub, bool both, int n, double d = 0, double circle = 0) => new()
    {
        Module = 2, Teeth = 60, Width = 16, HelixAngle = helix, BoreD = bore, Keyway = key, HubD = hub, HubLength = 10, HubBoth = both,
        LightHoles = n, LightHoleD = d, LightCircleD = circle,
    };

    [Theory]
    [InlineData(0.0, 0.0, false, 0.0, false, 4)]
    [InlineData(0.0, 20.0, true, 0.0, false, 6)]
    [InlineData(15.0, 20.0, true, 40.0, false, 5)]
    [InlineData(0.0, 25.0, false, 45.0, true, 8, 12.0)]
    public void Light_Holes_Closed_And_Volume(double helix, double bore, bool key, double hub, bool both, int n, double d = 0)
    {
        var g = Make(helix, bore, key, hub, both, n, d);
        Assert.Null(g.Validate());
        Assert.True(g.LightD >= 3);
        var b = Body(g);
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(b)));
        var plain = Make(helix, bore, key, hub, both, 0);
        double v0 = PolyUtil.Volume(Body(plain)), v1 = PolyUtil.Volume(b);
        double holes = g.LightPoints().Sum(Area) * g.Width;
        T.AssertEq(v0 - holes, v1, v0 * 1e-6);
        // в центъра на отвор — празно, между два отвора на същия радиус — материал
        double r = g.LightR;
        Assert.False(PolyUtil.Inside(b, new Point3D(r, 0, g.Width / 2)));
        double mid = Math.PI / n;
        Assert.True(PolyUtil.Inside(b, new Point3D(r * Math.Cos(mid), r * Math.Sin(mid), g.Width / 2)));
        // отворите са в зоната: венец под петите и стена до главината/отвора
        var (lo, hi) = g.LightZone();
        Assert.True(r - g.LightD / 2 >= lo - 1e-9 && r + g.LightD / 2 <= hi + 1e-9);
        Assert.Contains("олекотяване", g.Summary());
        Assert.Contains(g.Drawing().OfType<TextEntity>(), t => t.Text.Contains("олекотяване"));
    }

    [Fact]
    public void Light_Holes_Validation()
    {
        Assert.NotNull(Make(0, 20, true, 0, false, 2).Validate());                  // под 3
        Assert.NotNull(Make(0, 20, true, 0, false, 24, 10).Validate());             // застъпват се
        Assert.NotNull(Make(0, 20, true, 0, false, 4, 40).Validate());              // не се побират
        Assert.NotNull(Make(0, 20, true, 0, false, 4, 8, 104).Validate());          // изтъняват венеца (df = 115)
        Assert.NotNull(Make(0, 20, true, 0, false, 4, 8, 30).Validate());           // стигат до отвора
        Assert.NotNull(Make(0, 20, true, 0, false, -1).Validate());
        var small = new GearTemplate { Module = 2, Teeth = 14, BoreD = 10, LightHoles = 4 };
        Assert.NotNull(small.Validate());                                          // няма място
        var bevel = new GearTemplate { Module = 3, Teeth = 20, BevelMate = 40, Width = 18, BoreD = 0, LightHoles = 4 };
        Assert.NotNull(bevel.Validate());
        // автоматичният Ø се побира за 3…12 отвора
        for (int n = 3; n <= 12; n++) Assert.Null(Make(0, 20, true, 0, false, n).Validate());
        // по-лекото колело
        var g = Make(0, 20, true, 0, false, 6);
        Assert.True(PolyUtil.Volume(Body(g)) < PolyUtil.Volume(Body(Make(0, 20, true, 0, false, 0))) * 0.9);
        // стари файлове — без олекотяване
        var old = System.Text.Json.JsonSerializer.Deserialize<GearTemplate>("{\"Module\":2,\"Teeth\":30}")!;
        Assert.Equal(0, old.LightHoles);
        Assert.False(old.HasLight);
    }
}
