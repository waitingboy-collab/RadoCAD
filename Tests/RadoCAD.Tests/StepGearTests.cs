using System.IO;
using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.73: зъбните колела в STEP — право колело (фланкове от бидъги), вътрешен венец, рейка и водило.</summary>
[Collection("FeatureCache")]
public class StepGearTests
{
    static BrepSolid Check(TemplateFeature t, double expected, string file, double tol = 1e-6)
    {
        var p = Templates.Part(t);
        var b = SheetStepTests.Brep(p);
        T.AssertEq(expected, StepEdgeTests.Volume(b), tol * Math.Max(1, expected));
        var path = Path.Combine(T.TempDir(), file);
        StepExport.Export(new[] { p }, path);
        Assert.Contains("MANIFOLD_SOLID_BREP", File.ReadAllText(path));
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
        return b;
    }

    static double MeshVolume(TemplateFeature t) => PolyUtil.Volume(Templates.Part(t).Evaluate().Body);

    /// <summary>Лицето на отвора за вала: кръгът без сегмента над канала плюс правоъгълника на канала.</summary>
    static double BoreArea(GearTemplate g)
    {
        double r = g.BoreD / 2;
        if (!g.Keyway || g.Key() is not { } k) return Math.PI * r * r;
        double hb = k.B / 2, y0 = Math.Sqrt(r * r - hb * hb), th = 2 * Math.Asin(hb / r);
        return Math.PI * r * r - r * r / 2 * (th - Math.Sin(th)) + k.B * (r + k.T2 - y0);
    }

    /// <summary>Бидъгите минават през точките на мрежата: лицето на зъбите е почти това на вписания многоъгълник
    /// (дъгите са малко извън хордите — при малко зъби преходната крива е силно извита).</summary>
    static double TeethArea(GearTemplate g)
    {
        double exact = ExactRegion.Area(StepModel.GearRegion(g)), mesh = Geo.SignedArea(g.Outline());
        T.AssertEq(mesh, exact, 5e-4 * mesh);
        return exact;
    }

    [Fact]
    public void Spur_gear_with_bore_and_keyway()
    {
        var g = new GearTemplate();
        double v = (TeethArea(g) - BoreArea(g)) * g.Width;
        var b = Check(g, v, "zabno-kolelo.step", 1e-5);
        T.AssertEq(MeshVolume(g), v, 3e-3 * v);
        Assert.True(b.Faces.Count(f => f.S.Kind == BSurfKind.Cylinder) > 4 * g.Teeth, "фланковете са от дъги");
    }

    [Fact]
    public void Spur_gear_with_hubs_and_lightening()
    {
        var g = new GearTemplate { Teeth = 60, BoreD = 25, Keyway = false, HubD = 45, HubLength = 12, HubBoth = true, LightHoles = 5 };
        double hole = Math.PI * 12.5 * 12.5, hub = Math.PI * 22.5 * 22.5 - hole, light = 5 * Math.PI * Math.Pow(g.LightD / 2, 2);
        Assert.True(g.LightD > 5);
        double v = (TeethArea(g) - hole - light) * g.Width + 2 * hub * g.HubLength;
        Check(g, v, "zabno-kolelo-glavina.step", 1e-5);
        T.AssertEq(MeshVolume(g), v, 3e-3 * v);
    }

    [Theory]
    [InlineData(8, 0.0)]
    [InlineData(10, 0.3)]
    [InlineData(13, 0.0)]
    [InlineData(17, -0.2)]
    [InlineData(24, 0.5)]
    [InlineData(101, 0.0)]
    public void Spur_gears_close_for_any_teeth(int z, double x)
    {
        var g = new GearTemplate { Teeth = z, ProfileShift = x, BoreD = 0, Module = 1.5 };
        double v = TeethArea(g) * g.Width;
        Check(g, v, $"zabno-kolelo-z{z}.step", 1e-5);
    }

    [Fact]
    public void Internal_gear_with_bolt_holes()
    {
        var g = new InternalGearTemplate { Holes = 6 };
        double space = ExactRegion.Area(StepModel.InternalGearRegion(g)), poly = Geo.SignedArea(g.Outline());
        T.AssertEq(poly, space, 2e-4 * poly);
        double v = (Math.PI * Math.Pow(g.RimD / 2, 2) - space - 6 * Math.PI * Math.Pow(g.HoleD / 2, 2)) * g.Width;
        Check(g, v, "venec.step", 1e-5);
        T.AssertEq(MeshVolume(g), v, 3e-3 * v);
        var g2 = new InternalGearTemplate { Teeth = 24, Module = 3 };   // върхът — на основната окръжност
        Assert.True(g2.TipCut);
        Check(g2, (Math.PI * Math.Pow(g2.RimD / 2, 2) - ExactRegion.Area(StepModel.InternalGearRegion(g2))) * g2.Width, "venec-z24.step", 1e-5);
        var g3 = new InternalGearTemplate { ProfileShift = 0.4 };   // 0.75: с изместване на профила
        double s3 = ExactRegion.Area(StepModel.InternalGearRegion(g3)), p3 = Geo.SignedArea(g3.Outline());
        T.AssertEq(p3, s3, 2e-4 * p3);
        Check(g3, (Math.PI * Math.Pow(g3.RimD / 2, 2) - s3) * g3.Width, "venec-x04.step", 1e-5);
    }

    [Fact]
    public void Rack_and_carrier()
    {
        var r = new RackTemplate();
        Check(r, Math.Abs(Geo.SignedArea(r.Profile())) * r.Width, "reika.step");
        var c = new CarrierTemplate();
        double disc = Math.PI * (Math.Pow(c.Disc / 2, 2) - Math.Pow(c.BoreD / 2, 2)) * c.Thickness;
        double pins = c.Planets * Math.PI * Math.Pow(c.PinD / 2, 2) * c.PinLength;
        Check(c, disc + pins, "vodilo.step", 1e-5);
    }

    [Fact]
    public void Twisted_teeth_are_explained()
    {
        string Msg(TemplateFeature t) => Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(Templates.Part(t))).Message;
        Assert.Contains("Косозъбото", Msg(new GearTemplate { HelixAngle = 15 }));
        Assert.Contains("Коничното", Msg(new GearTemplate { BevelMate = 30, BoreD = 0, Width = 10 }));
        Assert.Contains("Косозъбият", Msg(new InternalGearTemplate { HelixAngle = 10 }));
        Assert.Contains("Червякът", Msg(new WormTemplate()));
    }
}
