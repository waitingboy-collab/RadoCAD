using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.63: огънатата ламарина в STEP — плоските части са равнини, огъвките са точни цилиндри.</summary>
[Collection("FeatureCache")]
public class SheetStepTests
{
    readonly string Dir = T.TempDir();

    static FeaturePart Part(SheetFeature f, string name = "Скоба")
    {
        var p = new FeaturePart { Name = name };
        p.Features.Add(f);
        return p;
    }

    static SheetFeature Profile(string legs, string angles, double width = 40)
        => new() { Name = "Ламарина 1", LegsText = legs, AnglesText = angles, Width = width, Thickness = 2, Radius = 2, K = 0.5 };

    /// <summary>Затворено, ориентирано тяло; габаритът — като на огънатото тяло от мрежата.</summary>
    internal static BrepSolid Brep(FeaturePart p)
    {
        p.Evaluate();
        Assert.All(p.Features, f => Assert.Null(f.Error));
        var b = StepModel.FromSolid(p);
        Assert.Null(b.CheckClosed());
        foreach (var f in b.Faces)
        {
            Assert.True(Vector3D.DotProduct(BrepSolid.AreaVector(f.Loops[0]), f.MeanN) > 0, $"{f.S.Kind}: контурът е обърнат");
            if (f.Probe is { } pr) T.AssertEq(1, Math.Abs(Vector3D.DotProduct(f.S.Natural(pr), f.MeanN)), 1e-6);
        }
        var mesh = PolyUtil.Bounds(p.Evaluate().Body);
        var box = Bounds(b);
        T.AssertEq(mesh.X, box.X, 0.01); T.AssertEq(mesh.Y, box.Y, 0.01); T.AssertEq(mesh.Z, box.Z, 0.01);
        T.AssertEq(mesh.SizeX, box.SizeX, 0.01); T.AssertEq(mesh.SizeY, box.SizeY, 0.01); T.AssertEq(mesh.SizeZ, box.SizeZ, 0.01);
        return b;
    }

    internal static Rect3D Bounds(BrepSolid b)
    {
        var pts = b.Faces.SelectMany(f => f.Loops.SelectMany(l => l.SelectMany(e => Enumerable.Range(0, 17).Select(i => e.At(i / 16.0))))).ToList();
        double x0 = pts.Min(p => p.X), y0 = pts.Min(p => p.Y), z0 = pts.Min(p => p.Z);
        return new Rect3D(x0, y0, z0, pts.Max(p => p.X) - x0, pts.Max(p => p.Y) - y0, pts.Max(p => p.Z) - z0);
    }

    static List<BFace> Cyl(BrepSolid b) => b.Faces.Where(f => f.S.Kind == BSurfKind.Cylinder).ToList();

    /// <summary>Обемът на точното тяло по Гаус: V = ⅓ Σ ∫ x·n dA (равнините — от площта на контурите, цилиндрите — по ъгъла).</summary>
    internal static double Volume(BrepSolid b)
    {
        double sum = 0;
        foreach (var f in b.Faces)
        {
            var n = f.MeanN; n.Normalize();
            if (f.S.Kind == BSurfKind.Plane)
            {
                double area = 0;
                foreach (var l in f.Loops)
                {
                    var pts = l.SelectMany(e => Enumerable.Range(0, e.Arc ? 4000 : 1).Select(i => e.At(i / (e.Arc ? 4000.0 : 1)))).ToList();
                    var a = new Vector3D();
                    for (int i = 0; i < pts.Count; i++) a += Vector3D.CrossProduct((Vector3D)pts[i], (Vector3D)pts[(i + 1) % pts.Count]);
                    area += Vector3D.DotProduct(a / 2, n);
                }
                sum += Vector3D.DotProduct((Vector3D)f.S.O, n) * area;
            }
            else
            {
                Assert.Equal(BSurfKind.Cylinder, f.S.Kind);
                var z = f.S.Z; z.Normalize();
                var arc = f.Loops[0].First(e => e.Arc);
                var verts = f.Loops[0].Select(e => Vector3D.DotProduct((Vector3D)e.A, z)).ToList();
                double len = verts.Max() - verts.Min();
                var radial = (f.Probe ?? arc.At(0.5)) - f.S.O; radial -= z * Vector3D.DotProduct(radial, z); radial.Normalize();
                double sign = Math.Sign(Vector3D.DotProduct(radial, n));
                const int m = 4000;
                double sw = arc.Sweep(), acc = 0;
                for (int i = 0; i < m; i++)
                {
                    var p = arc.At((i + 0.5) / m);
                    var rr = p - arc.C; rr -= z * Vector3D.DotProduct(rr, z); rr.Normalize();
                    acc += Vector3D.DotProduct((Vector3D)p, rr * sign) * f.S.R * sw / m;
                }
                sum += acc * len;
            }
        }
        return sum / 3;
    }

    string Export(Solid3D s, string file)
    {
        var path = Path.Combine(Dir, file);
        StepExport.Export(new[] { s }, path);
        var txt = File.ReadAllText(path);
        var defs = Regex.Matches(txt, @"^#(\d+)=", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        foreach (Match m in Regex.Matches(txt[txt.IndexOf("DATA;", StringComparison.Ordinal)..], @"#(\d+)")) Assert.Contains(int.Parse(m.Groups[1].Value), defs);
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
        return txt;
    }

    [Fact]
    public void L_profile_bend_is_two_exact_cylinders()
    {
        var b = Brep(Part(Profile("50; 30", "90")));
        T.AssertEq(80 * (72 + 1.5 * Math.PI), Volume(b), 1e-3);   // при K 0,5 огъвката запазва обема на ивицата си
        var cyl = Cyl(b);
        Assert.Equal(2, cyl.Count);
        Assert.Equal(new[] { 2.0, 4.0 }, cyl.Select(c => Math.Round(c.S.R, 9)).OrderBy(x => x));
        foreach (var c in cyl)
        {
            // оста е по Y, на 4 от вътрешните стени: x = 50 − 2 − 2, z = 2 + 2
            T.AssertEq(1, Math.Abs(c.S.Z.Y), 1e-12);
            T.AssertEq(46, c.S.O.X, 1e-9);
            T.AssertEq(4, c.S.O.Z, 1e-9);
        }
        // 2 плоски части × 2 + 6 стени по контура + 2 странични стени на огъвката
        Assert.Equal(12, b.Faces.Count(f => f.S.Kind == BSurfKind.Plane));
        var box = Bounds(b);
        T.AssertEq(50, box.SizeX, 1e-9); T.AssertEq(40, box.SizeY, 1e-9); T.AssertEq(30, box.SizeZ, 1e-9);
        // външната стена на фланеца е точно на x = 50, върхът му — на z = 30
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Plane && Math.Abs(f.MeanN.X - 1) < 1e-12 && Math.Abs(f.S.O.X - 50) < 1e-9);
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Plane && Math.Abs(f.MeanN.Z - 1) < 1e-12 && Math.Abs(f.S.O.Z - 30) < 1e-9);

        var txt = Export(Part(Profile("50; 30", "90")), "lamarina-g.step");
        Assert.Matches(@"CYLINDRICAL_SURFACE\('',#\d+,2\.0\)", txt);
        Assert.Matches(@"CYLINDRICAL_SURFACE\('',#\d+,4\.0\)", txt);
    }

    [Fact]
    public void U_Z_and_hem_profiles_close()
    {
        var u = Brep(Part(Profile("30; 100; 30", "90; 90")));
        T.AssertEq(80 * (144 + 3 * Math.PI), Volume(u), 1e-3);
        Assert.Equal(4, Cyl(u).Count);
        var z = Brep(Part(Profile("40; 30; 40", "90; -90")));
        T.AssertEq(80 * (94 + 3 * Math.PI), Volume(z), 1e-3);
        Assert.Equal(4, Cyl(z).Count);
        var hem = Brep(Part(Profile("40; 25", "150")));
        T.AssertEq(80 * (65 - 8 * Math.Tan(75 * Math.PI / 180) + 2.5 * Math.PI), Volume(hem), 1e-3);
        Assert.Equal(2, Cyl(hem).Count);
        Export(Part(Profile("30; 100; 30", "90; 90")), "lamarina-u.step");
        Export(Part(Profile("40; 30; 40", "90; -90")), "lamarina-z.step");
    }

    [Fact]
    public void Din_k_factor_bend_has_the_volume_of_a_quarter_ring()
    {
        var f = Profile("50; 30", "90");
        f.K = 0;   // по DIN 6935
        var b = Brep(Part(f));
        // плоските части 46 + 26 и четвърт пръстен R2…R4, ширина 40
        T.AssertEq(2 * 40 * 72 + Math.PI / 4 * (16 - 4) * 40, Volume(b), 1e-3);
    }

    [Fact]
    public void Two_bends_without_a_flat_between_them_share_an_edge()
    {
        // средното рамо 8 = 2 × (R + t): между двете огъвки няма плоска част
        var b = Brep(Part(Profile("50; 8; 30", "90; 90")));
        T.AssertEq(80 * (72 + 3 * Math.PI), Volume(b), 1e-3);
        Assert.Equal(4, Cyl(b).Count);
        Assert.Equal(2 * 2 + 4 + 2 + 4, b.Faces.Count(f => f.S.Kind == BSurfKind.Plane));
    }

    [Fact]
    public void Drawn_flat_with_holes_notch_and_two_bends()
    {
        var hole1 = Geo.CirclePoints(new Point(40, 25), 5, 72);
        var hole2 = Geo.CirclePoints(new Point(88, 30), 3.5, 72);
        var f = new SheetFeature
        {
            Name = "Ламарина 1", Thickness = 2, Radius = 2, K = 0.5,
            Loops =
            {
                new List<Point> { new(0, 0), new(100, 0), new(100, 60), new(60, 60), new(60, 50), new(30, 50), new(30, 60), new(0, 60) },
                hole1, hole2,
            },
            Lines =
            {
                new SheetBendLine { A = new Point(75, 0), B = new Point(75, 60) },
                new SheetBendLine { A = new Point(12, 0), B = new Point(12, 60) },
            },
            Angles = { 90, -90 },
        };
        var b = Brep(Part(f, "Капак"));
        T.AssertEq(2 * (5700 - Math.PI * (25 + 12.25)), Volume(b), 1e-3);
        // 2 огъвки × 2 цилиндъра + 2 отвора × 2 половини
        Assert.Equal(8, Cyl(b).Count);
        Assert.Equal(4, Cyl(b).Count(c => Math.Abs(c.S.R - 5) < 1e-6 || Math.Abs(c.S.R - 3.5) < 1e-6));
        Export(Part(f, "Капак"), "lamarina-kapak.step");
    }

    [Fact]
    public void Holes_after_bending_go_into_the_flange()
    {
        var p = Part(Profile("50; 30", "90"));
        p.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new(50, 20, 20), N = new(1, 0, 0) } } });
        p.Features.Add(new HoleFeature { Name = "Отвор 2", Size = MetricSize.M6, ThroughAll = true, Spots = { new HoleSpot { P = new(20, 20, 2), N = new(0, 0, 1) } } });
        var b = Brep(p);
        T.AssertEq(80 * (72 + 1.5 * Math.PI) - 2 * Math.PI * (4.5 * 4.5 + 3.3 * 3.3), Volume(b), 1e-3);
        Assert.Contains(Cyl(b), c => Math.Abs(c.S.R - 4.5) < 1e-9 && Math.Abs(c.S.Z.X) > 0.999);
        Assert.Contains(Cyl(b), c => Math.Abs(c.S.R - 3.3) < 1e-9 && Math.Abs(c.S.Z.Z) > 0.999);
        Export(p, "lamarina-otvori.step");
    }

    [Fact]
    public void Slanted_edge_through_a_bend_is_explained()
    {
        var f = new SheetFeature
        {
            Name = "Ламарина 1", Thickness = 2, Radius = 2, K = 0.5,
            Loops = { new List<Point> { new(0, 0), new(100, 0), new(90, 60), new(0, 60) } },
            Lines = { new SheetBendLine { A = new Point(0, 30), B = new Point(100, 30) } },
            Angles = { 90 },
        };
        var p = Part(f);
        p.Evaluate();
        var ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(p));
        Assert.Contains("под ъгъл", ex.Message);
        // а 0.57 BEND върху произволно тяло — още не
        var bent = new FeaturePart { Name = "Огънат" };
        bent.Features.Add(new BaseFeature { Solid = new BoxSolid { Width = 60, Depth = 20, Height = 2 } });
        bent.Features.Add(new BendFeature { At = 30, Radius = 2 });
        bent.Evaluate();
        Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(bent));
    }
}
