using System.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.71: простите шаблони в STEP — точните тела и обемите им по формулите.</summary>
[Collection("FeatureCache")]
public class StepTemplateTests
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

    /// <summary>Мрежата на тяло на въртене с n сегмента е вписан многоъгълник — обемът е по-малък точно с толкова.</summary>
    static double Inscribed(int n) => n * Math.Sin(2 * Math.PI / n) / (2 * Math.PI);

    [Fact]
    public void Boxes_solid_open_and_closed()
    {
        Check(new BoxTemplate { Hollow = false }, 200 * 150 * 100, "kutia-plytna.step");
        double cav = 194 * 144;
        Assert.Equal(11, Check(new BoxTemplate(), 200 * 150 * 100 - cav * 97, "kutia-otvorena.step").Faces.Count);
        Check(new BoxTemplate { OpenTop = false }, 200 * 150 * 100 - cav * 94, "kutia-zatvorena.step");
    }

    [Fact]
    public void Lid_with_lip()
    {
        var lid = Templates.LidFor(new BoxTemplate(), 4, true, 5);
        double a = 3 + 0.2, c = a + 2;
        double ring = (200 - 2 * a) * (150 - 2 * a) - (200 - 2 * c) * (150 - 2 * c);
        Check(lid, 200 * 150 * 4 + ring * 5, "kapak-falc.step");
        Check(Templates.LidFor(new BoxTemplate(), 4), 200 * 150 * 4, "kapak.step");
    }

    [Fact]
    public void Flange_has_exact_holes()
    {
        var f = new FlangeTemplate();
        var b = Check(f, Math.PI * (80 * 80 - 30 * 30 - 6 * 7 * 7) * 16, "flanec.step");
        Assert.Equal(16, b.Faces.Count(x => x.S.Kind == BSurfKind.Cylinder));   // по две половини: външна, централен, 6 болтови
        Check(new FlangeTemplate { CenterD = 0, Bolts = 0 }, Math.PI * 80 * 80 * 16, "flanec-plytan.step");
    }

    [Theory]
    [InlineData(ProfileShape.L)]
    [InlineData(ProfileShape.U)]
    [InlineData(ProfileShape.T)]
    public void Profiles(ProfileShape shape)
    {
        var p = new ProfileTemplate { Shape = shape, Length = 300 };
        Check(p, p.Area() * 300, $"profil-{shape}.step");
    }

    [Fact]
    public void Rib_and_bracket()
    {
        var r = new RibTemplate();
        Check(r, r.Area() * r.Thickness, "rebro.step");
        // скоба: Г от две рамена + ъгълчето на закръглението (r² − πr²/4), без 1 + 1 отвора Ø9 през дебелината
        var br = new BracketTemplate();
        double t = 5, rr = 5;
        double area = 80 * t + (60 - t) * t + rr * rr - Math.PI * rr * rr / 4;
        var b = Check(br, area * 40 - 2 * Math.PI * 4.5 * 4.5 * t, "skoba.step");
        Assert.Contains(b.Faces, x => x.S.Kind == BSurfKind.Cylinder && Math.Abs(x.S.R - 5) < 1e-9);
        Assert.Equal(2, b.Faces.Count(x => x.S.Kind == BSurfKind.Cylinder && Math.Abs(x.S.R - 4.5) < 1e-9) / 2);
        Check(new BracketTemplate { Radius = 0, Holes = 3, HoleD = 6 }, (80 * t + 55 * t) * 40 - 6 * Math.PI * 9 * t, "skoba-ostra.step");
    }

    [Fact]
    public void Bushing_with_and_without_collar()
    {
        Check(new BushingTemplate(), Math.PI * (400 - 156.25) * 40, "vtulka.step");
        var c = new BushingTemplate { CollarD = 60, CollarT = 5 };
        Check(c, Math.PI * (400 - 156.25) * 40 + Math.PI * (900 - 400) * 5, "vtulka-yaka.step");
        T.AssertEq(MeshVolume(c) / Inscribed(c.Segments), StepEdgeTests.Volume(SheetStepTests.Brep(Templates.Part(c))), 1e-6 * 50000);
    }

    [Fact]
    public void Stepped_shaft_with_chamfers()
    {
        var s = new ShaftTemplate();   // 30×40; 40×60; 30×40, фаска 1
        // фаската маха пръстен с триъгълно сечение c²/2 на радиус (r − c/3) от центъра му
        double cut = 2 * Math.PI * (15 - 1 / 3.0) * 0.5;
        double v = Math.PI * (225 * 40 + 400 * 60 + 225 * 40) - 2 * cut;
        var b = Check(s, v, "val.step");
        Assert.Equal(2, b.Faces.Count(x => x.S.Kind == BSurfKind.Cone) / 2);
        T.AssertEq(MeshVolume(s) / Inscribed(s.Segments), v, 1e-6 * v);
    }

    [Theory]
    [InlineData("40; 80")]
    [InlineData("10; 110")]   // каналите са в резбите (както в ShaftTests)
    public void Shaft_threads_and_snap_grooves_match_the_mesh(string grooves)
    {
        var s = new ShaftTemplate
        {
            Steps = "20×30; 30×60; 20×30", ThreadLeft = "M10", ThreadLengthLeft = 15, ThreadRight = "M10", ThreadLengthRight = 15,
            SnapGrooves = grooves, Chamfer = 1,
        };
        double mesh = MeshVolume(s) / Inscribed(s.Segments);
        var b = Check(s, mesh, $"val-rezba-zegeri-{grooves.Split(';')[0]}.step");
        // сърцевината на резбата не излиза извън краищата на вала (поправено в 0.71)
        var box = SheetStepTests.Bounds(b);
        T.AssertEq(0, box.X, 1e-9); T.AssertEq(120, box.SizeX, 1e-9);
    }

    [Fact]
    public void Keyway_and_gears_are_explained()
    {
        var s = new ShaftTemplate { Keyways = "50-90" };
        var ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(Templates.Part(s)));
        Assert.Contains("Шпонковият канал", ex.Message);
        ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(Templates.Part(new GearTemplate())));
        Assert.Contains("еволвента", ex.Message);
    }
}
