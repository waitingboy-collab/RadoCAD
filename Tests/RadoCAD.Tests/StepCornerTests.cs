using System.IO;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.68: в ъгъла се срещат различни обработки — две различни фаски (отсечки) или закръгление и фаска (елипси).</summary>
[Collection("FeatureCache")]
public class StepCornerTests
{
    const double W = 60, D = 40, H = 20;

    static FeaturePart Box()
    {
        var p = new FeaturePart { Name = "Плоча" };
        p.Features.Add(new BaseFeature { Solid = new BoxSolid { Width = W, Depth = D, Height = H } });
        return p;
    }

    static EdgeRef Line(double x0, double y0, double z0, double x1, double y1, double z1) => new() { A = new(x0, y0, z0), B = new(x1, y1, z1) };
    static EdgeRef Front => Line(0, 0, H, W, 0, H);
    static EdgeRef Right => Line(W, 0, H, W, D, H);
    static EdgeRef Back => Line(W, D, H, 0, D, H);
    static EdgeRef LeftE => Line(0, D, H, 0, 0, H);

    static FilletFeature Fillet(double r, params EdgeRef[] e) { var f = new FilletFeature { Name = "Закръгление 1", Radius = r }; f.Edges.AddRange(e); return f; }
    static ChamferFeature Chamfer(double c, params EdgeRef[] e) { var f = new ChamferFeature { Name = "Фаска 1", Distance = c }; f.Edges.AddRange(e); return f; }

    /// <summary>Обемът на 3D тялото от мрежата.</summary>
    static double MeshVolume(FeaturePart p)
    {
        double v = 0;
        foreach (var poly in p.Evaluate().Body)
            for (int i = 1; i + 1 < poly.V.Count; i++)
            {
                var a = (Vector3D)poly.V[0].P; var b = (Vector3D)poly.V[i].P; var c = (Vector3D)poly.V[i + 1].P;
                v += Vector3D.DotProduct(a, Vector3D.CrossProduct(b, c)) / 6;
            }
        return v;
    }

    /// <summary>Мрежата реже закръглението по 12 хорди (по 7,5°) — с толкова повече отнема на мм дължина.</summary>
    static double Chords(double r, double len) => r * r / 2 * (Math.PI / 2 - 12 * Math.Sin(Math.PI / 24)) * len;

    static BrepSolid Check(FeaturePart p, double relTol, string? file = null, double chords = 0)
    {
        var b = SheetStepTests.Brep(p);
        T.AssertEq(MeshVolume(p) + chords, StepEdgeTests.Volume(b), relTol * W * D * H);
        if (file != null)
        {
            var path = Path.Combine(T.TempDir(), file);
            StepExport.Export(new[] { p }, path);
            if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
        }
        return b;
    }

    [Fact]
    public void Two_different_chamfers_meet_in_straight_lines()
    {
        var p = Box();
        p.Features.Add(Chamfer(3, Front, Back));
        p.Features.Add(new ChamferFeature { Name = "Фаска 2", Distance = 5, Edges = { Right, LeftE } });
        var b = Check(p, 1e-9, "faski-3-i-5.step");
        Assert.Equal(6 + 4, b.Faces.Count(f => f.S.Kind == BSurfKind.Plane));
        Assert.DoesNotContain(b.Faces.SelectMany(f => f.Loops.SelectMany(l => l)), e => e.Arc);
    }

    [Fact]
    public void Fillet_next_to_a_chamfer_meets_in_ellipses()
    {
        foreach (var (r, c) in new[] { (4.0, 2.0), (3.0, 3.0), (2.0, 4.0) })
        {
            var p = Box();
            p.Features.Add(Fillet(r, Front, Back));
            p.Features.Add(Chamfer(c, Right, LeftE));
            var b = Check(p, 5e-6, r == 4 ? "R4-faska2.step" : null, Chords(r, 2 * W));
            Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Cylinder));
            Assert.Contains(b.Faces.SelectMany(f => f.Loops.SelectMany(l => l)), e => e.IsEllipse);
        }
    }

    [Fact]
    public void Chamfer_and_fillet_on_one_edge_each_at_a_corner()
    {
        var p = Box();
        p.Features.Add(Fillet(3, Front));
        p.Features.Add(Chamfer(3, Right));
        Check(p, 5e-6, null, Chords(3, W));
    }

    [Fact]
    public void What_still_does_not_go_gives_a_reason()
    {
        // два различни радиуса
        var a = Box();
        a.Features.Add(Fillet(3, Front));
        a.Features.Add(new FilletFeature { Name = "Закръгление 2", Radius = 5, Edges = { Right } });
        a.Evaluate();
        Assert.Contains("радиуси", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(a)).Message);
    }
}
