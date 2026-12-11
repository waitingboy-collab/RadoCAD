using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.55: STEP AP214 с точни равнини и цилиндри; истински окръжности в 2D изгледите.</summary>
[Collection("FeatureCache")]
public class StepTests
{
    readonly string Dir = T.TempDir();

    static BrepSolid Brep(Solid3D s)
    {
        var b = StepModel.FromSolid(s);
        Assert.Null(b.CheckClosed());
        // контурите: външният — обратно на часовника около нормалата навън
        foreach (var f in b.Faces)
            Assert.True(Vector3D.DotProduct(BrepSolid.AreaVector(f.Loops[0]), f.MeanN) > 0);
        return b;
    }

    static int Count(BrepSolid b, BSurfKind k) => b.Faces.Count(f => f.S.Kind == k);

    /// <summary>Проверка на файла: заглавие AP214, всички препратки #n съществуват, числата са с точка.</summary>
    static string CheckFile(string path)
    {
        var txt = File.ReadAllText(path);
        Assert.StartsWith("ISO-10303-21;", txt);
        Assert.Contains("AUTOMOTIVE_DESIGN", txt);
        Assert.EndsWith("END-ISO-10303-21;\n", txt);
        var defs = Regex.Matches(txt, @"^#(\d+)=", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        var data = txt[txt.IndexOf("DATA;", StringComparison.Ordinal)..];
        foreach (Match m in Regex.Matches(data, @"#(\d+)")) Assert.Contains(int.Parse(m.Groups[1].Value), defs);
        Assert.DoesNotMatch(@"[,(]-?\d+E", data);   // реалните числа са с точка
        return txt;
    }

    [Fact]
    public void Box_is_six_planes()
    {
        var b = Brep(new BoxSolid { Width = 50, Depth = 30, Height = 20, X = 5, RotZ = 30 });
        Assert.Equal(6, b.Faces.Count);
        Assert.Equal(6, Count(b, BSurfKind.Plane));
    }

    [Fact]
    public void Cylinder_has_exact_cylindrical_faces()
    {
        var b = Brep(new CylinderSolid { Radius = 15, Height = 40, Segments = 24 });
        Assert.Equal(2, Count(b, BSurfKind.Cylinder));
        Assert.All(b.Faces.Where(f => f.S.Kind == BSurfKind.Cylinder), f => T.AssertEq(15, f.S.R, 1e-9));
        var path = Path.Combine(Dir, "cyl.step");
        StepExport.Export(new[] { new CylinderSolid { Radius = 15, Height = 40 } }, path);
        var txt = CheckFile(path);
        Assert.Equal(2, Regex.Matches(txt, @"CYLINDRICAL_SURFACE\('',#\d+,15\.0\)").Count);
        Assert.Equal(4, Regex.Matches(txt, "ADVANCED_FACE").Count);
    }

    [Fact]
    public void Extruded_plate_with_round_hole_from_2D()
    {
        var hole = new CircleEntity { Center = new(40, 30), Radius = 10 }.Outline()!;
        var e = new ExtrudeSolid { Outline = new() { new(0, 0), new(100, 0), new(100, 60), new(0, 60) }, Holes = { hole }, Height = 12 };
        var b = Brep(e);
        Assert.Equal(6, Count(b, BSurfKind.Plane));
        Assert.Equal(2, Count(b, BSurfKind.Cylinder));
        var c = b.Faces.First(f => f.S.Kind == BSurfKind.Cylinder);
        T.AssertEq(10, c.S.R, 1e-9);
        T.AssertNear(new Point(40, 30), new Point(c.S.O.X, c.S.O.Y), 1e-9);
        // отворът: нормалата на стената е към оста (навън от материала)
        var probe = c.Loops[0].First(x => x.Arc).At(0.5);
        Assert.True(Vector3D.DotProduct(c.MeanN, new Point3D(40, 30, probe.Z) - probe) > 0);
    }

    [Fact]
    public void Slot_outline_gives_lines_and_arcs()
    {
        // жлеб 40×10 от 2D: две отсечки и две полуокръжности R5 (дъгите — по 36 хорди)
        var pts = new List<Point> { new(0, 0), new(40, 0) };
        pts.AddRange(new ArcEntity { Center = new(40, 5), Radius = 5, StartAngle = 270, EndAngle = 90 }.ToPoints().Skip(1));
        pts.Add(new(0, 10));
        pts.AddRange(new ArcEntity { Center = new(0, 5), Radius = 5, StartAngle = 90, EndAngle = 270 }.ToPoints().Skip(1).SkipLast(1));
        var segs = StepModel.Segments(pts);
        Assert.Equal(4, segs.Count);
        Assert.Equal(2, segs.Count(s => s.Arc));
        Assert.All(segs.Where(s => s.Arc), s => T.AssertEq(5, Geo.Dist(s.A, s.C), 1e-9));
        var b = Brep(new ExtrudeSolid { Outline = pts, Height = 5 });
        Assert.Equal(2, Count(b, BSurfKind.Cylinder));
        Assert.Equal(4, Count(b, BSurfKind.Plane));
        // шестоъгълник остава с отсечки (не е окръжност)
        Assert.DoesNotContain(StepModel.Segments(Geo.CirclePoints(new(0, 0), 10, 6)), s => s.Arc);
    }

    static FeaturePart BoxWithHole(bool through, Vector3D n, Point3D p, HoleType type = HoleType.Simple)
    {
        var fp = FeaturePart.FromSolid(new BoxSolid { Width = 50, Depth = 30, Height = 20, Name = "Кутия" });
        fp.Name = "Кутия с отвор";
        fp.Features.Add(new HoleFeature { Name = "Отвор 1", Type = type, Size = MetricSize.M8, ThroughAll = through, Depth = 10, Spots = { new HoleSpot { P = p, N = n } } });
        Assert.Null(fp.Features.FirstOrDefault(f => f.Error != null)?.Error);
        return fp;
    }

    [Fact]
    public void Box_with_through_hole_is_exact_and_opens()
    {
        var fp = BoxWithHole(true, new(0, 0, 1), new(25, 15, 20));
        fp.Evaluate();
        var b = Brep(fp);
        Assert.Equal(6, Count(b, BSurfKind.Plane));
        Assert.Equal(2, Count(b, BSurfKind.Cylinder));
        Assert.All(b.Faces.Where(f => f.S.Kind == BSurfKind.Cylinder), f => T.AssertEq(4.5, f.S.R, 1e-9));   // M8 — Ø9
        Assert.Equal(2, b.Faces.Count(f => f.Loops.Count == 2));   // горната и долната стена — с кръг
        var path = Path.Combine(Dir, "kutia.step");
        StepExport.Export(new[] { fp }, path);
        var txt = CheckFile(path);
        Assert.Single(Regex.Matches(txt, "MANIFOLD_SOLID_BREP"));
        Assert.Equal(2, Regex.Matches(txt, @"CYLINDRICAL_SURFACE\('',#\d+,4\.5\)").Count);
        Assert.Contains(@"\X2\041A\X0\", txt);   // „К“ в името
        // ръчна проверка в друга CAD програма: RADOCAD_STEP=папка записва примерния файл
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, "kutia-s-otvor-M8.step"), true);
    }

    [Fact]
    public void Blind_hole_has_drill_cone_and_side_hole_works()
    {
        var blind = Brep(BoxWithHole(false, new(0, 0, 1), new(25, 15, 20)));
        Assert.Equal(2, Count(blind, BSurfKind.Cone));
        var cone = blind.Faces.First(f => f.S.Kind == BSurfKind.Cone);
        T.AssertEq(59 * Math.PI / 180, cone.S.Semi, 1e-9);
        Assert.Equal(1, blind.Faces.Count(f => f.Loops.Count == 2));   // само горната стена

        var side = Brep(BoxWithHole(true, new(1, 0, 0), new(50, 15, 10)));
        Assert.Equal(2, Count(side, BSurfKind.Cylinder));
        Assert.Equal(2, side.Faces.Count(f => f.Loops.Count == 2));

        var tapped = Brep(BoxWithHole(true, new(0, 0, 1), new(25, 15, 20), HoleType.Tapped));
        Assert.All(tapped.Faces.Where(f => f.S.Kind == BSurfKind.Cylinder), f => T.AssertEq(HoleTable.TapDrill(MetricSize.M8) / 2, f.S.R, 1e-9));
    }

    [Fact]
    public void Sketch_extrusion_with_hole_is_exact()
    {
        var fp = new FeaturePart { Name = "Фланец" };
        var sk = new SketchFeature { Name = "Скица 1", Plane = SketchPlaneKind.XY };
        sk.Entities.Add(new CircleEntity { Center = new(0, 0), Radius = 40 });
        sk.Entities.Add(new CircleEntity { Center = new(0, 0), Radius = 15 });
        fp.Features.Add(sk);
        fp.Features.Add(new ExtrudeFeature { Name = "Екструзия 1", SketchId = sk.Id, Depth = 8 });
        fp.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M6, Spots = { new HoleSpot { P = new(28, 0, 8), N = new(0, 0, 1) } } });
        fp.Evaluate();
        Assert.All(fp.Features, f => Assert.Null(f.Error));
        var b = Brep(fp);
        Assert.Equal(6, Count(b, BSurfKind.Cylinder));   // външен, централен, отвор — по две половини
        T.AssertEq(8, PolyUtil.Bounds(fp.Evaluate().Body).SizeZ, 1e-6);
    }

    [Fact]
    public void Unsupported_shapes_give_a_clear_message()
    {
        Assert.Contains("Сфера", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(new SphereSolid())).Message);
        Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(new RevolveSolid()));
        var cb = BoxWithHole(true, new(0, 0, 1), new(25, 15, 20), HoleType.Counterbore);
        Assert.Contains("зенкер", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(cb)).Message);
        var fillet = BoxWithHole(true, new(0, 0, 1), new(25, 15, 20));
        fillet.Features.Add(new FilletFeature { Name = "Закръгление 1" });
        Assert.Contains("Закръгление 1", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(fillet)).Message);
        // отвор до ръба — излиза от стената
        var edge = FeaturePart.FromSolid(new BoxSolid { Width = 50, Depth = 30, Height = 20 });
        edge.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, Spots = { new HoleSpot { P = new(2, 15, 20), N = new(0, 0, 1) } } });
        Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(edge));
        // смес: изнася се само ако всички се поддържат
        var (ok, bad) = StepExport.Build(new Solid3D[] { new BoxSolid(), new SphereSolid { Name = "Топка" } });
        Assert.Single(ok);
        Assert.Equal("Топка", Assert.Single(bad).Name);
        Assert.Throws<StepUnsupportedException>(() => StepExport.Export(new Solid3D[] { new BoxSolid(), new SphereSolid() }, Path.Combine(Dir, "x.step")));
    }

    // ───────────── 2D изгледи: истински окръжности ─────────────

    static ViewResult View(Solid3D s, ViewKind k)
    {
        var tris = ViewGenerator.CollectTriangles(new[] { s });
        return ViewGenerator.MakeView(tris, k, true, ViewGenerator.Circles3D(tris));
    }

    [Fact]
    public void Hole_in_top_view_is_a_true_circle()
    {
        var fp = BoxWithHole(true, new(0, 0, 1), new(25, 15, 20));
        var top = View(fp, ViewKind.Top);
        var a = Assert.Single(top.Arcs);
        Assert.True(a.Full);
        Assert.False(a.Hidden);
        T.AssertEq(4.5, a.R, 1e-6);
        T.AssertNear(new Point(25, 15), a.C, 1e-6);
        // няма останали къси хорди около отвора
        Assert.DoesNotContain(top.Lines, s => Geo.Dist(Geo.Mid(s.A, s.B), new Point(25, 15)) < 5);
        // отпред отворът е със скрити линии, без окръжности
        var front = View(fp, ViewKind.Front);
        Assert.Empty(front.Arcs);
        Assert.Contains(front.Lines, s => s.Hidden);
    }

    [Fact]
    public void Cylinder_end_view_is_one_circle_and_hidden_hole_is_a_hidden_circle()
    {
        var cyl = new CylinderSolid { Radius = 15, Height = 40, Segments = 48 };
        var top = View(cyl, ViewKind.Top);
        var a = Assert.Single(top.Arcs);
        Assert.True(a.Full); T.AssertEq(15, a.R, 1e-6);
        Assert.Empty(top.Lines);

        // глух отвор отдолу: отгоре се вижда като скрита окръжност
        var fp = BoxWithHole(false, new(0, 0, -1), new(25, 15, 0));
        var t2 = View(fp, ViewKind.Top);
        var h = Assert.Single(t2.Arcs);
        Assert.True(h.Hidden && h.Full);
        T.AssertEq(4.5, h.R, 1e-6);
    }

    [Fact]
    public void Old_overload_without_circles_is_unchanged()
    {
        var fp = BoxWithHole(true, new(0, 0, 1), new(25, 15, 20));
        var v = ViewGenerator.MakeView(ViewGenerator.CollectTriangles(new[] { fp }), ViewKind.Top, true);
        Assert.Empty(v.Arcs);
        Assert.True(v.Lines.Count > 20);
    }
}
