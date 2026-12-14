using System.IO;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.66: изрязване със завъртане (канал на вал) в STEP.</summary>
[Collection("FeatureCache")]
public class StepGrooveTests
{
    static SketchFeature Profile(FeaturePart p, params Point[] pts)
    {
        var sk = new SketchFeature { Name = p.NextName("Скица"), Plane = SketchPlaneKind.XZ };
        sk.Entities.Add(new PolylineEntity { Closed = true, Points = pts.ToList() });
        p.Features.Add(sk);
        return sk;
    }

    /// <summary>Вал R10 × 50 от завъртана скица (около Z).</summary>
    static FeaturePart Shaft()
    {
        var p = new FeaturePart { Name = "Вал" };
        var sk = Profile(p, new(0, 0), new(10, 0), new(10, 50), new(0, 50));
        p.Features.Add(new RevolveFeature { Name = "Завъртане 1", SketchId = sk.Id });
        return p;
    }

    static void Groove(FeaturePart p, params Point[] pts)
    {
        var sk = Profile(p, pts);
        p.Features.Add(new RevolveFeature { Name = p.NextName("Канал"), SketchId = sk.Id, Cut = true });
    }

    static BrepSolid Brep(FeaturePart p, double expectedVolume)
    {
        var b = SheetStepTests.Brep(p);
        T.AssertEq(expectedVolume, StepEdgeTests.Volume(b), 1e-6 * expectedVolume);
        return b;
    }

    static void Export(FeaturePart p, string file)
    {
        var path = Path.Combine(T.TempDir(), file);
        StepExport.Export(new[] { p }, path);
        Assert.Contains("ADVANCED_FACE", File.ReadAllText(path));
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
    }

    static int Cyl(BrepSolid b, double r) => b.Faces.Count(f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - r) < 1e-9);

    [Fact]
    public void Rectangular_groove_and_a_center_hole()
    {
        var p = Shaft();
        Groove(p, new(8, 20), new(12, 20), new(12, 23), new(8, 23));
        p.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new(0, 0, 50), N = new(0, 0, 1) } } });
        var b = Brep(p, Math.PI * 100 * 50 - Math.PI * (100 - 64) * 3 - Math.PI * 4.5 * 4.5 * 50);
        Assert.Equal(4, Cyl(b, 10));   // валът под и над канала, по две половини
        Assert.Equal(2, Cyl(b, 8));    // дъното на канала
        Assert.Equal(2, Cyl(b, 4.5));  // отворът
        // стените на канала: плоски пръстени R10/R8 при z = 20 и 23
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Plane && f.Loops.Count == 2 && f.S.O.Z > 19 && f.S.O.Z < 24));
        Export(p, "val-kanal.step");
    }

    [Fact]
    public void Round_groove_in_a_cylinder_with_an_end_chamfer()
    {
        var p = new FeaturePart { Name = "Ролка" };
        p.Features.Add(new BaseFeature { Solid = new CylinderSolid { Radius = 20, Height = 60 } });
        // полукръгъл канал R2 с център на повърхнината (z = 30)
        var pts = new List<Point> { new(22, 28) };
        for (int k = 0; k <= 24; k++)
        {
            double a = -Math.PI / 2 - Math.PI * k / 24;
            pts.Add(new Point(20 + 2 * Math.Cos(a), 30 + 2 * Math.Sin(a)));
        }
        pts.Add(new(22, 32));
        Groove(p, pts.ToArray());
        p.Features.Add(new ChamferFeature { Name = "Фаска 1", Distance = 1, Edges = { new EdgeRef { Circle = true, C = new(0, 0, 60), N = new(0, 0, 1), R = 20 } } });
        double v = Math.PI * 400 * 60
                   - Math.PI * 4 / 2 * 2 * Math.PI * (20 - 8 / (3 * Math.PI))
                   - 0.5 * 2 * Math.PI * (20 - 1.0 / 3);
        var b = Brep(p, v);
        var tor = b.Faces.Where(f => f.S.Kind == BSurfKind.Torus).ToList();
        Assert.Equal(2, tor.Count);
        Assert.All(tor, f => { T.AssertEq(20, f.S.R, 1e-6); T.AssertEq(2, f.S.R2, 1e-6); });
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Cone));
        Export(p, "rolka-kanal-R2.step");
    }

    [Fact]
    public void What_does_not_go_gives_a_reason()
    {
        string Why(FeaturePart p)
        {
            p.Evaluate();
            Assert.All(p.Features, f => Assert.Null(f.Error));
            return Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(p)).Message;
        }
        // канал вътре в материала — кухина
        var a = Shaft();
        Groove(a, new(2, 20), new(4, 20), new(4, 23), new(2, 23));
        Assert.Contains("кухина", Why(a));
        // през целия вал — две части
        var b = Shaft();
        Groove(b, new(0, 20), new(12, 20), new(12, 23), new(0, 23));
        Assert.Contains("части", Why(b));
        // канал през дъгата на сфера
        var c = new FeaturePart { Name = "Топка" };
        c.Features.Add(new BaseFeature { Solid = new SphereSolid { Radius = 20 } });
        Groove(c, new(18, -1), new(25, -1), new(25, 1), new(18, 1));
        Assert.Contains("дъга", Why(c));
        // върху кутия — не е тяло на въртене
        var d = new FeaturePart { Name = "Плоча" };
        d.Features.Add(new BaseFeature { Solid = new BoxSolid { Width = 20, Depth = 20, Height = 20 } });
        Groove(d, new(1, 5), new(3, 5), new(3, 8), new(1, 8));
        Assert.Contains("тяло на въртене", Why(d));
    }
}
