using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.65: закръгление и фаска в STEP по горни/долни ръбове на основа-призма и по кръгови ръбове.</summary>
[Collection("FeatureCache")]
public class StepEdgeTests
{
    const double W = 60, D = 40, H = 20;

    static FeaturePart Box(double w = W, double d = D, double h = H)
    {
        var p = new FeaturePart { Name = "Плоча" };
        p.Features.Add(new BaseFeature { Solid = new BoxSolid { Width = w, Depth = d, Height = h } });
        return p;
    }

    static EdgeRef Line(double x0, double y0, double z0, double x1, double y1, double z1) => new() { A = new(x0, y0, z0), B = new(x1, y1, z1) };

    /// <summary>Четирите горни ръба на кутията.</summary>
    static IEnumerable<EdgeRef> TopEdges(double z = H) => new[]
    {
        Line(0, 0, z, W, 0, z), Line(W, 0, z, W, D, z), Line(W, D, z, 0, D, z), Line(0, D, z, 0, 0, z),
    };

    static FilletFeature Fillet(double r, IEnumerable<EdgeRef> edges) { var f = new FilletFeature { Name = "Закръгление 1", Radius = r }; f.Edges.AddRange(edges); return f; }
    static ChamferFeature Chamfer(double c, IEnumerable<EdgeRef> edges) { var f = new ChamferFeature { Name = "Фаска 1", Distance = c }; f.Edges.AddRange(edges); return f; }

    // площта и центърът на изрязаното сечение (между ъгъла и дъгата R / между ъгъла и фаската c), от ъгъла
    static double FilletArea(double r) => (1 - Math.PI / 4) * r * r;
    static double FilletCentroid(double r) => r * (10 - 3 * Math.PI) / (3 * (4 - Math.PI));

    static BrepSolid Brep(FeaturePart p, double expectedVolume)
    {
        var b = SheetStepTests.Brep(p);
        T.AssertEq(expectedVolume, Volume(b), 1e-4 * expectedVolume);
        return b;
    }

    static void Export(FeaturePart p, string file)
    {
        var path = Path.Combine(T.TempDir(), file);
        StepExport.Export(new[] { p }, path);
        Assert.Contains("ADVANCED_FACE", File.ReadAllText(path));
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
    }

    [Fact]
    public void One_top_edge_fillet_is_a_quarter_cylinder()
    {
        var p = Box();
        p.Features.Add(Fillet(4, new[] { Line(0, 0, H, W, 0, H) }));
        var b = Brep(p, W * D * H - FilletArea(4) * W);
        var cyl = b.Faces.Single(f => f.S.Kind == BSurfKind.Cylinder);
        T.AssertEq(4, cyl.S.R, 1e-12);
        T.AssertEq(1, Math.Abs(cyl.S.Z.X), 1e-12);
        T.AssertEq(4, cyl.S.O.Y, 1e-9); T.AssertEq(H - 4, cyl.S.O.Z, 1e-9);
        Export(p, "rab-R4.step");
    }

    [Fact]
    public void All_top_edges_filleted_meet_in_elliptic_miters()
    {
        var p = Box();
        p.Features.Add(Fillet(4, TopEdges()));
        double path = 2 * (W - 2 * FilletCentroid(4)) + 2 * (D - 2 * FilletCentroid(4));   // Папус: сечението по линията на центъра му
        var b = Brep(p, W * D * H - FilletArea(4) * path);
        Assert.Equal(4, b.Faces.Count(f => f.S.Kind == BSurfKind.Cylinder));
        // в ъглите — четвърт елипса с полуоси R√2 и R
        var ell = b.Faces.SelectMany(f => f.Loops.SelectMany(l => l)).Where(e => e.IsEllipse).ToList();
        Assert.NotEmpty(ell);
        Assert.All(ell, e => { T.AssertEq(4 * Math.Sqrt(2), e.R, 1e-9); T.AssertEq(4, e.R2, 1e-9); });
        Export(p, "plocha-R4-naokolo.step");
        // всяка елипса в ъгъла носи 2D кривите си върху двата цилиндъра
        var step = StepWriter.Write(new[] { b }, "p", "p.step", "RadoCAD");
        Assert.Equal(4, Regex.Matches(step, @"=SURFACE_CURVE\(").Count);
        Assert.Equal(8, Regex.Matches(step, @"=PCURVE\(").Count);
        Assert.Equal(8, Regex.Matches(step, @"=B_SPLINE_CURVE_WITH_KNOTS\('',3,").Count);
    }

    [Fact]
    public void Chamfers_top_and_bottom()
    {
        var p = Box();
        p.Features.Add(Chamfer(3, TopEdges()));
        p.Features.Add(Chamfer(2, new[] { Line(0, 0, 0, W, 0, 0) }));
        double path = 2 * (W - 2) + 2 * (D - 2);   // центърът на триъгълника 3×3 е на 1 от ъгъла
        var b = Brep(p, W * D * H - 4.5 * path - 2 * W);
        Assert.Equal(0, b.Faces.Count(f => f.S.Kind != BSurfKind.Plane));
        Export(p, "fask-naokolo.step");
    }

    [Fact]
    public void Acute_corner_end_is_an_ellipse_and_obtuse_is_explained()
    {
        // равнобедрен трапец: основа 60, ъгли при основата 60° (остри), горе 120° (тъпи)
        double th = 15 * Math.Sqrt(3);
        var poly = new List<Point> { new(0, 0), new(60, 0), new(45, th), new(15, th) };
        double area = (60 + 30) / 2.0 * th;
        // горната страна свършва в тъпи ъгли до необработени ръбове
        var p = new FeaturePart { Name = "Трапец" };
        p.Features.Add(new BaseFeature { Solid = new ExtrudeSolid { Outline = poly, Height = 10 } });
        p.Features.Add(Fillet(2, new[] { Line(45, th, 10, 15, th, 10) }));
        p.Evaluate();
        Assert.Contains("тъп ъгъл", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(p)).Message);
        // основата: и двата края в остри ъгли (60°) → краищата са елипси с полуоси R/sin 60° и R
        var q = new FeaturePart { Name = "Трапец" };
        q.Features.Add(new BaseFeature { Solid = new ExtrudeSolid { Outline = poly, Height = 10 } });
        q.Features.Add(Fillet(2, new[] { Line(0, 0, 10, 60, 0, 10) }));
        double len = 60 - 2 * FilletCentroid(2) / Math.Tan(Math.PI / 3);   // линията на центъра между наклонените стени
        var b = Brep(q, area * 10 - FilletArea(2) * len);
        var ell = b.Faces.SelectMany(f => f.Loops.SelectMany(l => l)).Where(e => e.IsEllipse).ToList();
        Assert.NotEmpty(ell);
        Assert.All(ell, e => T.AssertEq(2 / Math.Sin(Math.PI / 3), e.R, 1e-9));
        Export(q, "trapec-R2.step");
    }

    [Fact]
    public void Shaft_end_fillet_and_chamfer_are_torus_and_cone()
    {
        var p = new FeaturePart { Name = "Вал" };
        p.Features.Add(new BaseFeature { Solid = new CylinderSolid { Radius = 20, Height = 30 } });
        p.Features.Add(new FilletFeature { Name = "Закръгление 1", Radius = 5, Edges = { new EdgeRef { Circle = true, C = new(0, 0, 30), N = new(0, 0, 1), R = 20 } } });
        p.Features.Add(new ChamferFeature { Name = "Фаска 1", Distance = 3, Edges = { new EdgeRef { Circle = true, C = new(0, 0, 0), N = new(0, 0, 1), R = 20 } } });
        double v = Math.PI * 400 * 30
                   - FilletArea(5) * 2 * Math.PI * (20 - FilletCentroid(5))
                   - 4.5 * 2 * Math.PI * (20 - 1);
        var b = Brep(p, v);
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Torus));
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Cone));
        Export(p, "val-R5-fask3.step");
    }

    [Fact]
    public void Hole_edges_get_a_chamfer_and_a_fillet()
    {
        var p = Box();
        p.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new(20, 20, H), N = new(0, 0, 1) } } });
        p.Features.Add(new HoleFeature { Name = "Отвор 2", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new(42, 20, H), N = new(0, 0, 1) } } });
        p.Features.Add(new ChamferFeature { Name = "Фаска 1", Distance = 1, Edges = { new EdgeRef { Circle = true, C = new(20, 20, H), N = new(0, 0, 1), R = 4.5 } } });
        p.Features.Add(new FilletFeature { Name = "Закръгление 1", Radius = 1.5, Edges = { new EdgeRef { Circle = true, C = new(42, 20, 0), N = new(0, 0, 1), R = 4.5 } } });
        double v = W * D * H - 2 * Math.PI * 4.5 * 4.5 * H
                   - 0.5 * 2 * Math.PI * (4.5 + 1.0 / 3)
                   - FilletArea(1.5) * 2 * Math.PI * (4.5 + FilletCentroid(1.5));
        var b = Brep(p, v);
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Cone));
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Torus));
        Export(p, "otvori-fask-R.step");
    }

    [Fact]
    public void What_still_does_not_go_gives_a_reason()
    {
        // съседни ръбове с различни радиуси (0.68: фаска до закръгление — да, вижте StepCornerTests)
        var a = Box();
        a.Features.Add(Fillet(3, new[] { Line(0, 0, H, W, 0, H) }));
        a.Features.Add(new FilletFeature { Name = "Закръгление 2", Radius = 5, Edges = { Line(W, 0, H, W, D, H) } });
        a.Evaluate();
        Assert.Contains("различни", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(a)).Message);
        // закръгление, по-голямо от отвора на вала
        var s = new FeaturePart { Name = "Вал" };
        s.Features.Add(new BaseFeature { Solid = new CylinderSolid { Radius = 4, Height = 30 } });
        s.Features.Add(new FilletFeature { Name = "Закръгление 1", Radius = 2.5, Edges = { new EdgeRef { Circle = true, C = new(0, 0, 30), N = new(0, 0, 1), R = 4 } } });
        s.Evaluate();
        if (s.Features.All(f => f.Error == null))
            Assert.Contains("твърде голямо", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(s)).Message);
    }

    // ───────────── Обем по Гаус за равнини, цилиндри, конуси и торове ─────────────

    /// <summary>V = ⅓ Σ ∫ x·n dA: равнините — по площта на контурите; извитите лица — по Грийн в параметрите (u около оста, v),
    /// ∫∫ g du dv = ∮ −G(u, v) du, G = ∫₀ᵛ g dt.</summary>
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
                    var pts = l.SelectMany(e => Enumerable.Range(0, e.Arc ? 2000 : 1).Select(i => e.At(i / (e.Arc ? 2000.0 : 1)))).ToList();
                    var a = new Vector3D();
                    for (int i = 0; i < pts.Count; i++) a += Vector3D.CrossProduct((Vector3D)pts[i], (Vector3D)pts[(i + 1) % pts.Count]);
                    area += Vector3D.DotProduct(a / 2, n);
                }
                sum += Vector3D.DotProduct((Vector3D)f.S.O, n) * area;
                continue;
            }
            sum += Curved(f);
        }
        return sum / 3;
    }

    static double Curved(BFace f)
    {
        var s = f.S;
        var z = s.Z; z.Normalize();
        var x = Frame3D.AnyPerpendicular(z); x.Normalize();
        var y = Vector3D.CrossProduct(z, x);
        var O = (Vector3D)s.O;
        Vector3D Rho(double u) => x * Math.Cos(u) + y * Math.Sin(u);
        (double U, double V) UV(Point3D p)
        {
            var d = p - s.O;
            double u = Math.Atan2(Vector3D.DotProduct(d, y), Vector3D.DotProduct(d, x));
            double h = Vector3D.DotProduct(d, z);
            if (s.Kind != BSurfKind.Torus) return (u, h);
            double rl = (d - z * h).Length;
            return (u, Math.Atan2(h, rl - s.R));
        }
        double G(double u, double v)
        {
            // Гаус–Льожандър с 8 точки на [0, v]
            double[] xs = { -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498, 0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363 };
            double[] ws = { 0.1012285362903763, 0.2223810344533745, 0.3137066503314870, 0.3626837833783620, 0.3626837833783620, 0.3137066503314870, 0.2223810344533745, 0.1012285362903763 };
            double acc = 0;
            for (int i = 0; i < 8; i++)
            {
                double t = v / 2 * (xs[i] + 1);
                acc += ws[i] * g(u, t);
            }
            return acc * v / 2;
        }
        double g(double u, double v)
        {
            var rho = Rho(u);
            switch (s.Kind)
            {
                case BSurfKind.Cylinder:
                    return s.R * (Vector3D.DotProduct(O, rho) + s.R);
                case BSurfKind.Cone:
                {
                    double rr = s.R + v * Math.Tan(s.Semi);
                    var nn = rho * Math.Cos(s.Semi) - z * Math.Sin(s.Semi);
                    return (Vector3D.DotProduct(O, nn) - v * Math.Sin(s.Semi) + rr * Math.Cos(s.Semi)) * rr / Math.Cos(s.Semi);
                }
                case BSurfKind.Torus:
                {
                    var nn = rho * Math.Cos(v) + z * Math.Sin(v);
                    return s.R2 * (s.R + s.R2 * Math.Cos(v)) * (Vector3D.DotProduct(O, nn) + s.R * Math.Cos(v) + s.R2);
                }
                default: throw new InvalidOperationException(s.Kind.ToString());
            }
        }
        double total = 0;
        foreach (var l in f.Loops)
        {
            var pts = l.SelectMany(e => Enumerable.Range(0, 400).Select(i => e.At(i / 400.0))).ToList();
            pts.Add(pts[0]);
            var uv = new List<(double U, double V)>();
            foreach (var p in pts)
            {
                var (u, v) = UV(p);
                if (uv.Count > 0)
                {
                    while (u - uv[^1].U > Math.PI) u -= 2 * Math.PI;
                    while (u - uv[^1].U < -Math.PI) u += 2 * Math.PI;
                    if (s.Kind == BSurfKind.Torus)
                    {
                        while (v - uv[^1].V > Math.PI) v -= 2 * Math.PI;
                        while (v - uv[^1].V < -Math.PI) v += 2 * Math.PI;
                    }
                }
                uv.Add((u, v));
            }
            for (int i = 0; i + 1 < uv.Count; i++)
            {
                double du = uv[i + 1].U - uv[i].U;
                if (Math.Abs(du) < 1e-15) continue;
                total += -(G(uv[i].U, uv[i].V) + G(uv[i + 1].U, uv[i + 1].V)) / 2 * du;
            }
        }
        return total;
    }
}
