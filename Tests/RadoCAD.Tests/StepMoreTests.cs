using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.60: STEP за въртене (конус, сфера, тор), зенкери, изрязвания и издатини от скица,
/// масиви и огледала, закръгления и фаски по ръбовете по височината.</summary>
[Collection("FeatureCache")]
public class StepMoreTests
{
    readonly string Dir = T.TempDir();

    static BrepSolid Brep(Solid3D s)
    {
        var b = StepModel.FromSolid(s);
        Assert.Null(b.CheckClosed());
        foreach (var f in b.Faces)
        {
            // външният контур — обратно на часовника около нормалата навън
            Assert.True(Vector3D.DotProduct(BrepSolid.AreaVector(f.Loops[0]), f.MeanN) > 0, $"{f.S.Kind}: контурът е обърнат");
            // нормалата навън съвпада с нормалата на повърхнината в пробната точка (със знак)
            if (f.Probe is { } p) T.AssertEq(1, Math.Abs(Vector3D.DotProduct(f.S.Natural(p), f.MeanN)), 1e-6);
        }
        return b;
    }

    static int Count(BrepSolid b, BSurfKind k) => b.Faces.Count(f => f.S.Kind == k);

    string Export(Solid3D s, string file)
    {
        var path = Path.Combine(Dir, file);
        StepExport.Export(new[] { s }, path);
        var txt = File.ReadAllText(path);
        var defs = Regex.Matches(txt, @"^#(\d+)=", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        foreach (Match m in Regex.Matches(txt[txt.IndexOf("DATA;", StringComparison.Ordinal)..], @"#(\d+)")) Assert.Contains(int.Parse(m.Groups[1].Value), defs);
        // ръчна проверка в друга CAD програма: RADOCAD_STEP=папка записва примерните файлове
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
        return txt;
    }

    static void NoErrors(FeaturePart fp)
    {
        fp.Evaluate();
        Assert.All(fp.Features, f => Assert.Null(f.Error));
    }

    // ───────────── Въртене ─────────────

    [Fact]
    public void Stepped_shaft_revolve_has_planes_cylinders_and_a_cone()
    {
        var shaft = new RevolveSolid { Name = "Вал", Profile = { new(0, 0), new(20, 0), new(20, 30), new(15, 35), new(15, 60), new(0, 60) } };
        var b = Brep(shaft);
        Assert.Equal(2, Count(b, BSurfKind.Plane));      // двете чела — по едно лице с окръжност
        Assert.Equal(4, Count(b, BSurfKind.Cylinder));   // Ø40 и Ø30, по две половини
        Assert.Equal(2, Count(b, BSurfKind.Cone));
        var cone = b.Faces.First(f => f.S.Kind == BSurfKind.Cone);
        T.AssertEq(Math.PI / 4, cone.S.Semi, 1e-9);
        T.AssertEq(20, cone.S.R, 1e-9);
        var txt = Export(shaft, "val.step");
        Assert.Equal(2, Regex.Matches(txt, @"CONICAL_SURFACE\('',#\d+,20\.0,0\.785398").Count);
    }

    [Fact]
    public void Sphere_cone_and_torus_are_exact()
    {
        var sph = Brep(new SphereSolid { Radius = 20, X = 5 });
        Assert.Equal(2, Count(sph, BSurfKind.Sphere));
        Assert.Equal(2, sph.Faces.Count);
        Assert.Contains("SPHERICAL_SURFACE('',", Export(new SphereSolid { Radius = 20, Name = "Топка" }, "sfera.step"));

        var pointed = Brep(new ConeSolid { BottomRadius = 20, TopRadius = 0, Height = 40 });
        Assert.Equal(1, Count(pointed, BSurfKind.Plane));
        Assert.Equal(2, Count(pointed, BSurfKind.Cone));
        var frustum = Brep(new ConeSolid { BottomRadius = 20, TopRadius = 8, Height = 30 });
        Assert.Equal(2, Count(frustum, BSurfKind.Plane));
        Assert.Equal(2, Count(frustum, BSurfKind.Cone));
        Export(new ConeSolid { BottomRadius = 20, TopRadius = 8, Height = 30 }, "konus.step");

        // пръстен: окръжност R5 на 30 от оста → тор (две половини на профила × две половини на завъртането)
        var ring = new RevolveSolid { Profile = Geo.CirclePoints(new Point(30, 0), 5, 64) };
        var tor = Brep(ring);
        Assert.Equal(4, Count(tor, BSurfKind.Torus));
        Assert.All(tor.Faces, f => { T.AssertEq(30, f.S.R, 1e-6); T.AssertEq(5, f.S.R2, 1e-6); });
        Assert.Matches(@"TOROIDAL_SURFACE\('',#\d+,30\.0+\d*,5\.0", Export(ring, "pryasten.step"));
    }

    [Fact]
    public void Partial_revolve_has_end_caps()
    {
        var quarter = Brep(new RevolveSolid { Profile = { new(10, 0), new(20, 0), new(20, 5), new(10, 5) }, Angle = 90 });
        Assert.Equal(2, Count(quarter, BSurfKind.Cylinder));
        Assert.Equal(4, Count(quarter, BSurfKind.Plane));   // горе, долу и двете чела
        var big = Brep(new RevolveSolid { Profile = { new(0, 0), new(20, 0), new(20, 5), new(0, 5) }, Angle = 270 });
        Assert.Equal(2, Count(big, BSurfKind.Cylinder));    // 270° — на две части
        Export(new RevolveSolid { Profile = { new(0, 0), new(20, 0), new(20, 5), new(0, 5) }, Angle = 270 }, "vartene-270.step");
    }

    [Fact]
    public void Revolve_feature_flange_with_center_hole_and_bolt_circle()
    {
        // фланец: профил в XZ около оста Z, после проходен отвор в центъра и 4 отвора M8 в кръгов масив
        var fp = new FeaturePart { Name = "Фланец" };
        var sk = new SketchFeature { Name = "Скица 1", Plane = SketchPlaneKind.XZ };
        sk.Entities.Add(new PolylineEntity { Closed = true, Points = { new(0, 0), new(50, 0), new(50, 10), new(20, 10), new(20, 30), new(0, 30) } });
        fp.Features.Add(sk);
        fp.Features.Add(new RevolveFeature { Name = "Завъртане 1", SketchId = sk.Id, Segments = 64 });
        fp.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M16, Spots = { new HoleSpot { P = new(0, 0, 30), N = new(0, 0, 1) } } });
        var bolt = new HoleFeature { Name = "Отвор 2", Size = MetricSize.M8, Spots = { new HoleSpot { P = new(35, 0, 10), N = new(0, 0, 1) } } };
        fp.Features.Add(bolt);
        fp.Features.Add(new CircularPatternFeature { Name = "Масив 1", TargetIds = { bolt.Id }, Count = 4 });
        NoErrors(fp);
        var b = Brep(fp);
        Assert.Equal(4 + 2 + 8, Count(b, BSurfKind.Cylinder));   // Ø100 и Ø40, централният и 4-те отвора
        var top = b.Faces.Single(f => f.S.Kind == BSurfKind.Plane && f.MeanN.Z > 0.99 && Math.Abs(f.S.O.Z - 10) < 1e-6);
        Assert.Equal(1 + 1 + 4, top.Loops.Count);   // рамото Ø100: външен, Ø40 и 4 отвора
        Export(fp, "flanec.step");
    }

    // ───────────── Зенкери ─────────────

    static FeaturePart Box(out FeaturePart fp)
    {
        fp = FeaturePart.FromSolid(new BoxSolid { Width = 100, Depth = 60, Height = 20 });
        fp.Name = "Плоча";
        return fp;
    }

    [Fact]
    public void Counterbore_and_countersink_holes()
    {
        Box(out var fp);
        fp.Features.Add(new HoleFeature { Name = "Отвор 1", Type = HoleType.Counterbore, Size = MetricSize.M8, Spots = { new HoleSpot { P = new(25, 30, 20), N = new(0, 0, 1) } } });
        fp.Features.Add(new HoleFeature { Name = "Отвор 2", Type = HoleType.Countersink, Size = MetricSize.M8, ThroughAll = false, Depth = 12, Spots = { new HoleSpot { P = new(75, 30, 20), N = new(0, 0, 1) } } });
        NoErrors(fp);
        var b = Brep(fp);
        Assert.Equal(6, Count(b, BSurfKind.Cylinder));   // зенкер Ø15 + отвор Ø9, и Ø9 на конусния — по две половини
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - 7.5) < 1e-9);
        // дъното на зенкера: плоско стъпало с два кръга, на 8.6 мм под горната стена
        var step = b.Faces.Single(f => f.S.Kind == BSurfKind.Plane && f.Loops.Count == 2 && Math.Abs(f.S.O.Z - (20 - 8.6)) < 1e-6);
        Assert.True(step.MeanN.Z > 0.99);
        // конусен зенкер 90° (2) + връх на свредлото (2)
        Assert.Equal(4, Count(b, BSurfKind.Cone));
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Cone && Math.Abs(f.S.Semi - Math.PI / 4) < 1e-9 && Math.Abs(f.S.R - 17.92 / 2) < 1e-9);
        Export(fp, "zenkeri.step");
    }

    // ───────────── Изрязване и издатина от скица ─────────────

    static SketchFeature TopSketch(FeaturePart fp, Point3D at, params Entity2D[] es)
    {
        var sk = SketchFeature.OnFace(at, new Vector3D(0, 0, 1));
        sk.Name = fp.NextName("Скица");
        foreach (var e in es) sk.Entities.Add(e);
        fp.Features.Add(sk);
        return sk;
    }

    static PolylineEntity Rect(double w, double h) => new() { Closed = true, Points = { new(-w / 2, -h / 2), new(w / 2, -h / 2), new(w / 2, h / 2), new(-w / 2, h / 2) } };

    [Fact]
    public void Blind_and_through_pockets()
    {
        Box(out var fp);
        var sk = TopSketch(fp, new(30, 30, 20), Rect(30, 20));
        fp.Features.Add(new ExtrudeFeature { Name = "Джоб", SketchId = sk.Id, Cut = true, Depth = 5 });
        var sk2 = TopSketch(fp, new(75, 30, 20), new CircleEntity { Center = new(0, 0), Radius = 8 });
        fp.Features.Add(new ExtrudeFeature { Name = "Прорез", SketchId = sk2.Id, Cut = true, End = ExtrudeEnd.ThroughAll });
        NoErrors(fp);
        var b = Brep(fp);
        // кутия 6 + джоб (дъно + 4 стени); кръглият прорез — 2 половини цилиндър
        Assert.Equal(6 + 5, Count(b, BSurfKind.Plane));
        Assert.Equal(2, Count(b, BSurfKind.Cylinder));
        var top = b.Faces.Single(f => f.S.Kind == BSurfKind.Plane && f.MeanN.Z > 0.99 && Math.Abs(f.S.O.Z - 20) < 1e-6);
        Assert.Equal(3, top.Loops.Count);
        var bottom = b.Faces.Single(f => f.S.Kind == BSurfKind.Plane && f.MeanN.Z < -0.99 && Math.Abs(f.S.O.Z) < 1e-6);
        Assert.Equal(2, bottom.Loops.Count);
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Plane && f.MeanN.Z > 0.99 && Math.Abs(f.S.O.Z - 15) < 1e-6);   // дъното на джоба
        Export(fp, "dzhob.step");

        // „до следващата стена“ — като „през всичко“ при плоча
        Box(out var nx);
        var sk3 = TopSketch(nx, new(50, 30, 20), Rect(20, 10));
        nx.Features.Add(new ExtrudeFeature { Name = "Прозорец", SketchId = sk3.Id, Cut = true, End = ExtrudeEnd.ToNext });
        NoErrors(nx);
        var bn = Brep(nx);
        Assert.Equal(6 + 4, Count(bn, BSurfKind.Plane));
        Assert.Equal(2, bn.Faces.Count(f => f.Loops.Count == 2));
    }

    [Fact]
    public void Boss_with_hole_in_its_top_and_pocket_with_island()
    {
        Box(out var fp);
        var sk = TopSketch(fp, new(25, 30, 20), new CircleEntity { Center = new(0, 0), Radius = 12 });
        fp.Features.Add(new ExtrudeFeature { Name = "Шийка", SketchId = sk.Id, Depth = 15 });
        fp.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, Type = HoleType.Tapped, ThroughAll = false, Depth = 12, Spots = { new HoleSpot { P = new(25, 30, 35), N = new(0, 0, 1) } } });
        // джоб-пръстен около остров
        var sk2 = TopSketch(fp, new(70, 30, 20), Rect(30, 30), Rect(10, 10));
        fp.Features.Add(new ExtrudeFeature { Name = "Канал", SketchId = sk2.Id, Cut = true, Depth = 4 });
        NoErrors(fp);
        var b = Brep(fp);
        Assert.Equal(2 + 2, Count(b, BSurfKind.Cylinder));   // шийката и отворът
        Assert.Equal(2, Count(b, BSurfKind.Cone));            // върхът на свредлото
        // островът: отделно лице на нивото на горната стена
        Assert.Equal(2, b.Faces.Count(f => f.S.Kind == BSurfKind.Plane && f.MeanN.Z > 0.99 && Math.Abs(f.S.O.Z - 20) < 1e-6));
        Export(fp, "shiyka-i-kanal.step");
    }

    [Fact]
    public void Patterns_and_mirror_of_holes_and_pockets()
    {
        Box(out var fp);
        var h = new HoleFeature { Name = "Отвор 1", Size = MetricSize.M6, Spots = { new HoleSpot { P = new(10, 10, 20), N = new(0, 0, 1) } } };
        fp.Features.Add(h);
        fp.Features.Add(new LinearPatternFeature { Name = "Масив 1", TargetIds = { h.Id }, Count1 = 4, Spacing1 = 25, Count2 = 2, Spacing2 = 40 });
        var sk = TopSketch(fp, new(30, 30, 20), Rect(10, 6));
        var pocket = new ExtrudeFeature { Name = "Джоб", SketchId = sk.Id, Cut = true, Depth = 3 };
        fp.Features.Add(pocket);
        fp.Features.Add(new MirrorFeature { Name = "Огледало 1", TargetIds = { pocket.Id }, Plane = MirrorPlane.YZ, Offset = 50 });
        NoErrors(fp);
        var b = Brep(fp);
        Assert.Equal(8 * 2, Count(b, BSurfKind.Cylinder));
        Assert.Equal(6 + 2 * 5, Count(b, BSurfKind.Plane));
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Plane && Math.Abs(f.S.O.Z - 17) < 1e-6 && f.Loops[0].Any(e => Math.Abs(e.A.X - 75) < 1e-6));
        Export(fp, "masiv.step");
    }

    // ───────────── Закръгление и фаска ─────────────

    static EdgeRef Vertical(double x, double y) => new() { A = new Point3D(x, y, 0), B = new Point3D(x, y, 20) };

    [Fact]
    public void Rounded_and_chamfered_corners_of_a_plate()
    {
        Box(out var fp);
        fp.Features.Add(new FilletFeature { Name = "Закръгление 1", Radius = 8, Edges = { Vertical(0, 0), Vertical(100, 0) } });
        fp.Features.Add(new ChamferFeature { Name = "Фаска 1", Distance = 5, Edges = { Vertical(100, 60), Vertical(0, 60) } });
        fp.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M10, Spots = { new HoleSpot { P = new(50, 30, 20), N = new(0, 0, 1) } } });
        NoErrors(fp);
        var b = Brep(fp);
        Assert.Equal(2 + 2, Count(b, BSurfKind.Cylinder));   // два ъгъла R8 и отворът
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - 8) < 1e-6 && Math.Abs(f.S.O.X - 8) < 1e-6 && Math.Abs(f.S.O.Y - 8) < 1e-6);
        Assert.Equal(6 + 2, Count(b, BSurfKind.Plane));       // + двете фаски
        Export(fp, "zakragleni-agli.step");
    }

    // ───────────── Какво още не става ─────────────

    [Fact]
    public void Unsupported_cases_still_give_a_clear_reason()
    {
        // два съседни горни ръба с различни закръгления (от 0.65 горните ръбове се изнасят, но в ъгъла — само еднакви)
        Box(out var a);
        a.Features.Add(new FilletFeature { Name = "Закръгление 1", Radius = 3, Edges = { new EdgeRef { A = new Point3D(0, 0, 20), B = new Point3D(100, 0, 20) } } });
        a.Features.Add(new FilletFeature { Name = "Закръгление 2", Radius = 5, Edges = { new EdgeRef { A = new Point3D(100, 0, 20), B = new Point3D(100, 60, 20) } } });
        NoErrors(a);
        Assert.Contains("различни", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(a)).Message);

        // джоб, който излиза извън стената
        Box(out var b);
        var sk = TopSketch(b, new(95, 30, 20), Rect(20, 10));
        b.Features.Add(new ExtrudeFeature { Name = "Джоб", SketchId = sk.Id, Cut = true, Depth = 5 });
        NoErrors(b);
        Assert.Contains("Джоб", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(b)).Message);

        // джоб, който пресича отвор
        Box(out var c);
        c.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, Spots = { new HoleSpot { P = new(50, 30, 20), N = new(0, 0, 1) } } });
        var sk2 = TopSketch(c, new(50, 30, 20), Rect(20, 20));
        c.Features.Add(new ExtrudeFeature { Name = "Джоб", SketchId = sk2.Id, Cut = true, Depth = 5 });
        NoErrors(c);
        Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(c));

        // изрязване със завъртане на част от оборота (0.66: пълното — да) и обединени тела — не
        var fp = new FeaturePart();
        var s = new SketchFeature { Plane = SketchPlaneKind.XZ };
        s.Entities.Add(new PolylineEntity { Closed = true, Points = { new(0, 0), new(10, 0), new(10, 50), new(0, 50) } });
        fp.Features.Add(s);
        fp.Features.Add(new RevolveFeature { Name = "Завъртане 1", SketchId = s.Id });
        var g = new SketchFeature { Plane = SketchPlaneKind.XZ };
        g.Entities.Add(new PolylineEntity { Closed = true, Points = { new(8, 0), new(12, 0), new(12, 2), new(8, 2) } });
        fp.Features.Add(g);
        fp.Features.Add(new RevolveFeature { Name = "Канал", SketchId = g.Id, Cut = true, Angle = 180 });
        NoErrors(fp);
        Assert.Contains("360°", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(fp)).Message);
        Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(new MeshSolid()));
    }
}
