using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Сглобка: положение с 3 завъртания, лица и оси от мрежата, ограничения, застъпване, разглобяване, спецификация.</summary>
public class AssemblyTests
{
    const double Tol = 1e-6;

    static void Near(Point3D e, Point3D a, double tol = 1e-6)
        => Assert.True((e - a).Length < tol, $"очаквано ({e.X}; {e.Y}; {e.Z}), получено ({a.X}; {a.Y}; {a.Z})");

    static void Parallel(Vector3D e, Vector3D a, double tol = 1e-6)
    {
        e /= e.Length; a /= a.Length;
        Assert.True((e - a).Length < tol, $"очаквана посока ({e.X}; {e.Y}; {e.Z}), получена ({a.X}; {a.Y}; {a.Z})");
    }

    // ───────────── Frame3D ─────────────

    [Fact]
    public void Euler_roundtrip_with_rotation_about_all_three_axes()
    {
        var f = Frame3D.FromEuler(10, 20, 30, 15, -40, 70);
        var (rx, ry, rz) = f.ToEuler();
        T.AssertEq(15, rx, 1e-7); T.AssertEq(-40, ry, 1e-7); T.AssertEq(70, rz, 1e-7);
        // първо X: (0,1,0) около X на 90° → (0,0,1); после Z на 90° не го мести
        var g = Frame3D.FromEuler(0, 0, 0, 90, 0, 90);
        Near(new Point3D(0, 0, 1), g.Transform(new Point3D(0, 1, 0)));
        Near(new Point3D(0, 1, 0), g.Transform(new Point3D(1, 0, 0)));
    }

    [Fact]
    public void Inverse_and_compose()
    {
        var f = Frame3D.FromEuler(5, -7, 3, 33, 21, -80);
        var p = new Point3D(1.5, -2, 4);
        Near(p, f.Inverse().Transform(f.Transform(p)));
        var g = Frame3D.FromEuler(1, 2, 3, 0, 90, 0);
        Near(f.Transform(g.Transform(p)), f.Compose(g).Transform(p));
    }

    [Fact]
    public void Rotation_between_opposite_vectors()
    {
        var r = Frame3D.RotationBetween(new Vector3D(0, 0, 1), new Vector3D(0, 0, -1));
        Parallel(new Vector3D(0, 0, -1), r.Rotate(new Vector3D(0, 0, 1)));
    }

    [Fact]
    public void Component_pose_roundtrip_through_set_pose()
    {
        var c = new AsmComponent();
        var f = Frame3D.FromEuler(1, 2, 3, 10, 20, 30);
        c.SetPose(f);
        var p = new Point3D(3, 4, 5);
        Near(f.Transform(p), c.Pose().Transform(p), 1e-7);
    }

    // ───────────── Лица и оси ─────────────

    static PartDef PlatePart(double holeD = 11)
    {
        var spec = new PlateSpec { Width = 120, Height = 80, HoleDiameter = holeD, HolesX = 2, HolesY = 2, EdgeX = 15, EdgeY = 15, Thickness = 10 };
        Assert.Null(Plate.Validate(spec, out var holes));
        var solid = Plate.To3D(spec, holes);
        solid.Name = "Плоча";
        return Assembly.FromBodies(new Solid3D[] { solid }, "Плоча");
    }

    static int TriWhere(PartGeometry g, Func<int, bool> ok)
    {
        for (int t = 0; t < g.Count; t++) if (ok(t)) return t;
        throw new InvalidOperationException("няма такъв триъгълник");
    }

    [Fact]
    public void Planar_face_from_clicked_triangle()
    {
        var g = PartGeometry.Of(PlatePart());
        int top = TriWhere(g, t => g.N[t].Z > 0.999);
        var f = g.PlanarFace(top);
        Parallel(new Vector3D(0, 0, 1), f.N);
        T.AssertEq(10, f.P.Z, 1e-9);
        // лицето е цялата горна страна: 120×80 минус 4 отвора
        T.AssertEq(120 * 80 - 4 * Math.PI * 5.5 * 5.5, g.PlaneArea(top), 120 * 80 * 0.01);
    }

    [Fact]
    public void Axis_of_a_hole_from_its_wall_triangles_and_from_the_flat_face()
    {
        var p = PlatePart();
        var g = PartGeometry.Of(p);
        // стена на отвор: нормала хоризонтална, близо до отвора при (−45, −25) от центъра
        int wall = TriWhere(g, t => Math.Abs(g.N[t].Z) < 1e-6 && (g.Centroid(t) - new Point3D(-45, -25, 5)).Length < 7);
        var ax = g.Axis(wall)!;
        Assert.True(ax.IsAxis);
        Parallel(new Vector3D(0, 0, 1), new Vector3D(0, 0, Math.Abs(ax.N.Z)));
        T.AssertEq(-45, ax.P.X, 1e-6); T.AssertEq(-25, ax.P.Y, 1e-6);
        T.AssertEq(5.5, ax.Radius, 0.01);
        // щракване по горното лице до отвора → кръговият му ръб
        int top = TriWhere(g, t => g.N[t].Z > 0.999);
        var ax2 = g.Axis(top, new Point3D(45, 25, 10))!;
        T.AssertEq(45, ax2.P.X, 1e-6); T.AssertEq(25, ax2.P.Y, 1e-6);
        Assert.Equal(4 * 2, g.Circles().Count); // 4 отвора × горно и долно лице
    }

    [Fact]
    public void Axis_of_a_cylinder_and_of_a_csg_bolt()
    {
        var cyl = PartGeometry.Build(new Solid3D[] { new CylinderSolid { Radius = 8, Height = 30, X = 3, Y = 4 } });
        int side = TriWhere(cyl, t => Math.Abs(cyl.N[t].Z) < 0.01);
        var a = cyl.Axis(side)!;
        T.AssertEq(3, a.P.X, 1e-6); T.AssertEq(4, a.P.Y, 1e-6); T.AssertEq(8, a.Radius, 0.01);

        var bolt = StdParts.BuildSolid("bolt|M10|40|1", "Болт")!;
        var bg = PartGeometry.Build(new[] { bolt });
        int shank = TriWhere(bg, t => Math.Abs(bg.N[t].Z) < 0.01 && bg.Centroid(t).Z > 20 && (new Vector3D(bg.Centroid(t).X, bg.Centroid(t).Y, 0)).Length < 6);
        var ba = bg.Axis(shank)!;
        T.AssertEq(0, ba.P.X, 1e-6); T.AssertEq(0, ba.P.Y, 1e-6); T.AssertEq(5, ba.Radius, 0.05);
    }

    // ───────────── Плоча с 4 отвора + 4 болта M10 ─────────────

    static (Assembly Asm, AsmComponent Plate, List<AsmComponent> Bolts) PlateWithBolts(double holeD = 11)
    {
        var asm = new Assembly();
        var platePart = PlatePart(holeD);
        var plate = asm.AddInstance(platePart, Frame3D.Identity);
        Assert.True(plate.Fixed); // първият компонент е фиксиран

        var boltPart = asm.StandardPart("bolt|M10|30|1", "Болт M10×30 ISO 4017")!;
        var pg = PartGeometry.Of(platePart);
        var bg = PartGeometry.Of(boltPart);
        int top = TriWhere(pg, t => pg.N[t].Z > 0.999);
        var plateTop = pg.PlanarFace(top);
        // долната страна на главата на болта: z = k, нормала +Z, извън стеблото
        int under = TriWhere(bg, t => bg.N[t].Z > 0.999 && Math.Abs(bg.Centroid(t).Z - 6.4) < 1e-6);
        var headUnder = bg.PlanarFace(under);
        int shank = TriWhere(bg, t => Math.Abs(bg.N[t].Z) < 0.01 && bg.Centroid(t).Z > 15 && new Vector3D(bg.Centroid(t).X, bg.Centroid(t).Y, 0).Length < 6);
        var boltAxis = bg.Axis(shank)!;

        var bolts = new List<AsmComponent>();
        var centers = pg.Circles().Where(c => c.P.Z > 5).Select(c => c.P).OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        Assert.Equal(4, centers.Count);
        int i = 0;
        foreach (var hc in centers)
        {
            // болтовете са хвърлени „на около“ — ограниченията ги поставят
            var b = asm.AddInstance(boltPart, Frame3D.FromEuler(hc.X + 7 + i, hc.Y - 3, 40 + 5 * i, 20 * i, 10, 0));
            bolts.Add(b);
            int hole = TriWhere(pg, t => Math.Abs(pg.N[t].Z) < 1e-6 && (new Point3D(pg.Centroid(t).X, pg.Centroid(t).Y, 0) - new Point3D(hc.X, hc.Y, 0)).Length < holeD / 2 + 0.5);
            asm.Mates.Add(new Mate { Name = $"Съосност {i + 1}", Type = MateType.Concentric, CompA = plate.Id, RefA = pg.Axis(hole)!, CompB = b.Id, RefB = boltAxis });
            asm.Mates.Add(new Mate { Name = $"Лице към лице {i + 1}", Type = MateType.Mate, CompA = plate.Id, RefA = plateTop, CompB = b.Id, RefB = headUnder });
            i++;
        }
        return (asm, plate, bolts);
    }

    [Fact]
    public void Plate_with_four_bolts_M10_is_solved_by_concentric_and_mate()
    {
        var (asm, plate, bolts) = PlateWithBolts();
        var r = MateSolver.Solve(asm);
        Assert.True(r.Ok, r.Summary());
        Assert.Equal(4, r.Moved);
        Assert.Equal(0, plate.X); Assert.Equal(0, plate.Z); // фиксираната плоча не се мести

        var pg = PartGeometry.Of(asm.PartOf(plate)!);
        var centers = pg.Circles().Where(c => c.P.Z > 5).Select(c => c.P).OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        for (int i = 0; i < 4; i++)
        {
            var f = bolts[i].Pose();
            // оста на болта (локално Z през 0,0) минава през центъра на отвора
            var axisPt = f.Transform(new Point3D(0, 0, 0));
            var dir = f.Rotate(new Vector3D(0, 0, 1));
            Parallel(new Vector3D(0, 0, -1), dir, 1e-6); // главата отгоре, стеблото надолу през плочата
            T.AssertEq(centers[i].X, axisPt.X, 1e-5);
            T.AssertEq(centers[i].Y, axisPt.Y, 1e-5);
            // долната страна на главата (локално z = k) лежи на горното лице на плочата (z = 10)
            T.AssertEq(10, f.Transform(new Point3D(0, 0, 6.4)).Z, 1e-5);
        }
    }

    [Fact]
    public void Plate_with_bolts_has_no_interference_but_too_small_holes_do()
    {
        var (asm, _, _) = PlateWithBolts(11);
        Assert.True(MateSolver.Solve(asm).Ok);
        Assert.Empty(AssemblyOps.Interferences(asm));

        var (bad, plate, bolts) = PlateWithBolts(8);
        Assert.True(MateSolver.Solve(bad).Ok);
        var inter = AssemblyOps.Interferences(bad);
        Assert.Equal(4, inter.Count);
        Assert.All(inter, x => Assert.True(x.A == plate || x.B == plate));
        // застъпване на стебло Ø10 в отвор Ø8 по дебелина 10 мм: π(5² − 4²)·10 ≈ 283 мм³ (многоъгълници)
        Assert.All(inter, x => T.AssertEq(Math.PI * (25 - 16) * 10, x.Volume, 15));
    }

    [Fact]
    public void Bom_counts_copies_of_each_part()
    {
        var (asm, _, _) = PlateWithBolts();
        var bom = AssemblyOps.MergeBom(asm, new List<BomItem> { new() { Pos = 1, Name = "Плоча", Qty = 1, Material = "S235" }, new() { Pos = 2, Name = "Ръчен ред", Qty = 2 } });
        Assert.Equal(3, bom.Count);
        Assert.Equal(("Плоча", 1, "S235", 1), (bom[0].Name, bom[0].Qty, bom[0].Material, bom[0].Pos));
        Assert.Equal(("Болт M10×30 ISO 4017", 4, 2), (bom[1].Name, bom[1].Qty, bom[1].Pos));
        Assert.Equal(("Ръчен ред", 3), (bom[2].Name, bom[2].Pos));
    }

    [Fact]
    public void Explode_moves_bolts_up_along_the_mate_normal_without_changing_the_assembly()
    {
        var (asm, plate, bolts) = PlateWithBolts();
        MateSolver.Solve(asm);
        var before = bolts.Select(b => (b.X, b.Y, b.Z)).ToList();
        var off = AssemblyOps.Explode(asm, 1);
        Assert.Equal(new Vector3D(), off[plate.Id]);
        foreach (var b in bolts)
        {
            var d = off[b.Id];
            Assert.True(d.Z > 10, $"болтът трябва да се вдигне, dz = {d.Z}");
            T.AssertEq(0, d.X, 1e-9); T.AssertEq(0, d.Y, 1e-9);
        }
        Assert.Equal(before, bolts.Select(b => (b.X, b.Y, b.Z)).ToList());
        Assert.All(AssemblyOps.Explode(asm, 0).Values, v => Assert.Equal(new Vector3D(), v));
    }

    [Fact]
    public void Changing_the_part_changes_all_copies()
    {
        var (asm, _, bolts) = PlateWithBolts();
        var part = asm.PartOf(bolts[0])!;
        Assert.All(bolts, b => Assert.Same(part, asm.PartOf(b)));
        part.Spec = "bolt|M10|60|1";
        Assert.Null(Assembly.RebuildStandard(part));
        double h = PartGeometry.Of(part).Bounds.SizeZ;
        T.AssertEq(6.4 + 60, h, 0.01);
        part.Spec = "bolt|M99|60|1";
        Assert.NotNull(Assembly.RebuildStandard(part));
        Assert.Equal("bolt|M10|60|1", part.Spec);
    }

    // ───────────── Други ограничения и противоречия ─────────────

    static (Assembly, AsmComponent, AsmComponent, GeomRef Top, GeomRef Bottom, GeomRef Side) TwoBoxes()
    {
        var asm = new Assembly();
        var part = new PartDef { Name = "Кутия", Solids = new() { new BoxSolid { Width = 20, Depth = 20, Height = 10 } } };
        var a = asm.AddInstance(part, Frame3D.Identity);
        var b = asm.AddInstance(part, Frame3D.FromEuler(50, 10, 3, 5, 7, 30));
        var top = new GeomRef { P = new Point3D(10, 10, 10), N = new Vector3D(0, 0, 1) };
        var bottom = new GeomRef { P = new Point3D(10, 10, 0), N = new Vector3D(0, 0, -1) };
        var side = new GeomRef { P = new Point3D(20, 10, 5), N = new Vector3D(1, 0, 0) };
        return (asm, a, b, top, bottom, side);
    }

    [Fact]
    public void Flush_distance_and_angle()
    {
        var (asm, a, b, top, _, side) = TwoBoxes();
        asm.Mates.Add(new Mate { Name = "Подравни 1", Type = MateType.Flush, CompA = a.Id, RefA = top, CompB = b.Id, RefB = top });
        Assert.True(MateSolver.Solve(asm).Ok);
        T.AssertEq(10, b.Pose().Transform(new Point3D(0, 0, 10)).Z, 1e-6);

        asm.Mates.Clear();
        asm.Mates.Add(new Mate { Name = "Разстояние 1", Type = MateType.Distance, Value = 25, CompA = a.Id, RefA = side, CompB = b.Id, RefB = side });
        Assert.True(MateSolver.Solve(asm).Ok);
        var (lin, ang) = MateSolver.Residual(asm, asm.Mates[0]);
        Assert.True(lin < 1e-6 && ang < 1e-6);

        asm.Mates.Clear();
        asm.Mates.Add(new Mate { Name = "Ъгъл 1", Type = MateType.Angle, Value = 30, CompA = a.Id, RefA = top, CompB = b.Id, RefB = top });
        Assert.True(MateSolver.Solve(asm).Ok);
        T.AssertEq(30, Vector3D.AngleBetween(new Vector3D(0, 0, 1), b.Pose().Rotate(new Vector3D(0, 0, 1))), 1e-5);
    }

    [Fact]
    public void Contradicting_mates_are_reported_with_the_culprit()
    {
        var (asm, a, b, top, bottom, _) = TwoBoxes();
        asm.Mates.Add(new Mate { Name = "Лице към лице 1", Type = MateType.Mate, CompA = a.Id, RefA = top, CompB = b.Id, RefB = bottom });
        asm.Mates.Add(new Mate { Name = "Разстояние 1", Type = MateType.Distance, Value = 5, CompA = a.Id, RefA = top, CompB = b.Id, RefB = bottom });
        var r = MateSolver.Solve(asm);
        Assert.False(r.Ok);
        Assert.Contains(r.Issues, i => i.Message.Contains("Противоречи на"));
        Assert.Contains("„Лице към лице 1“", r.Summary() + string.Join("", asm.Mates.Select(m => m.Error)));

        // изключеното ограничение не пречи
        asm.Mates[1].Enabled = false;
        Assert.True(MateSolver.Solve(asm).Ok);
        Assert.All(asm.Mates, m => Assert.Equal("", m.Error));
    }

    [Fact]
    public void Mate_between_two_fixed_components_is_reported()
    {
        var (asm, a, b, top, bottom, _) = TwoBoxes();
        b.Fixed = true;
        asm.Mates.Add(new Mate { Name = "Лице към лице 1", Type = MateType.Mate, CompA = a.Id, RefA = top, CompB = b.Id, RefB = bottom });
        var r = MateSolver.Solve(asm);
        Assert.False(r.Ok);
        Assert.Contains("фиксирани", r.Issues[0].Message);
    }

    [Fact]
    public void Twenty_components_solve_quickly()
    {
        var asm = new Assembly();
        var part = new PartDef { Name = "Шайба", Solids = new() { StdParts.BuildSolid("washer|M10", "Шайба")! } };
        var up = new GeomRef { P = new Point3D(0, 0, 2), N = new Vector3D(0, 0, 1) };
        var down = new GeomRef { P = new Point3D(0, 0, 0), N = new Vector3D(0, 0, -1) };
        var axis = new GeomRef { P = new Point3D(0, 0, 1), N = new Vector3D(0, 0, 1), IsAxis = true, Radius = 5.25 };
        AsmComponent? prev = null;
        for (int i = 0; i < 20; i++)
        {
            var c = asm.AddInstance(part, Frame3D.FromEuler(i * 7, -i * 3, i, i * 5, 0, i * 11));
            if (prev != null)
            {
                asm.Mates.Add(new Mate { Name = $"Съосност {i}", Type = MateType.Concentric, CompA = prev.Id, RefA = axis, CompB = c.Id, RefB = axis });
                asm.Mates.Add(new Mate { Name = $"Лице към лице {i}", Type = MateType.Mate, CompA = prev.Id, RefA = up, CompB = c.Id, RefB = down });
            }
            prev = c;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = MateSolver.Solve(asm);
        Assert.True(r.Ok, r.Summary());
        Assert.True(sw.ElapsedMilliseconds < 2000, $"решаването отне {sw.ElapsedMilliseconds} мс");
        T.AssertEq(19 * 2, asm.Components[^1].Z, 1e-5);
    }

    // ───────────── Файлове и съвместимост ─────────────

    [Fact]
    public void Old_files_without_assembly_open_with_an_empty_assembly()
    {
        var d = CadDocument.FromJson("{\"Version\":1,\"Entities\":[],\"Solids\":[{\"type\":\"box\",\"Width\":5,\"Depth\":5,\"Height\":5}]}");
        Assert.NotNull(d.Assembly);
        Assert.True(d.Assembly.IsEmpty);
        Assert.Single(d.Solids);
        var sample = Path.Combine(T.RepoRoot(), "пример-плоча-и-вал.rcad");
        if (File.Exists(sample)) Assert.NotNull(CadDocument.FromJson(File.ReadAllText(sample)).Assembly);
    }

    [Fact]
    public void Assembly_survives_json_roundtrip()
    {
        var (asm, _, _) = PlateWithBolts();
        MateSolver.Solve(asm);
        var doc = new CadDocument { Assembly = asm };
        var back = CadDocument.FromJson(doc.ToJson()).Assembly;
        Assert.Equal(asm.Components.Count, back.Components.Count);
        Assert.Equal(asm.Mates.Count, back.Mates.Count);
        Assert.Equal(asm.Parts.Count, back.Parts.Count);
        var r = MateSolver.Solve(back);
        Assert.True(r.Ok);
        Assert.Equal(0, r.Moved);
    }

    [Fact]
    public void Part_from_file_keeps_the_link_and_detects_changes()
    {
        var dir = T.TempDir();
        var partFile = Path.Combine(dir, "детайл.rcad");
        var asmFile = Path.Combine(dir, "сглобка.rcad");
        var src = new CadDocument();
        src.Solids.Add(new BoxSolid { Width = 10, Depth = 10, Height = 10, Name = "Куб" });
        File.WriteAllText(partFile, src.ToJson());

        var asm = new Assembly();
        var p = Assembly.FromFile(partFile, asmFile);
        asm.AddInstance(p, Frame3D.Identity);
        asm.AddInstance(p, Frame3D.Translation(new Vector3D(30, 0, 0)));
        Assert.Equal("детайл.rcad", p.FileRelPath);
        Assert.All(asm.CheckFileLinks(asmFile), x => Assert.Equal(Assembly.LinkState.Ok, x.State));

        ((BoxSolid)src.Solids[0]).Height = 25;
        File.WriteAllText(partFile, src.ToJson());
        var links = asm.CheckFileLinks(asmFile);
        Assert.Equal(Assembly.LinkState.Changed, links.Single().State);
        Assembly.ReloadFile(p, links[0].Path!, asmFile);
        Assert.Equal(25, ((BoxSolid)p.Solids[0]).Height);
        Assert.All(asm.CheckFileLinks(asmFile), x => Assert.Equal(Assembly.LinkState.Ok, x.State));

        // преместената папка: връзката се намира по относителния път
        var dir2 = T.TempDir();
        File.Copy(partFile, Path.Combine(dir2, "детайл.rcad"));
        p.FilePath = Path.Combine(dir, "няма.rcad");
        Assert.Equal(Path.Combine(dir2, "детайл.rcad"), Assembly.ResolveFile(p, Path.Combine(dir2, "сглобка.rcad")));
        File.Delete(partFile);
        Assert.Equal(Assembly.LinkState.Missing, asm.CheckFileLinks(asmFile).Single().State);
    }

    [Fact]
    public void Inserting_an_assembly_file_bakes_its_components()
    {
        var (asm, _, _) = PlateWithBolts();
        MateSolver.Solve(asm);
        var solids = Assembly.SolidsOf(new CadDocument { Assembly = asm });
        Assert.Equal(5, solids.Count);
        Assert.All(solids, s => Assert.IsType<MeshSolid>(s));
    }

    [Fact]
    public void Body_part_follows_changes_of_the_model_body()
    {
        var box = new BoxSolid { Name = "Основа", Width = 40, Depth = 20, Height = 10, X = 100 };
        var asm = new Assembly();
        var p = Assembly.FromBodies(new Solid3D[] { box }, "Основа");
        asm.AddInstance(p, Frame3D.Translation((Vector3D)p.Origin));
        Assert.Equal(new Point3D(120, 10, 0), p.Origin);
        Assert.Equal(0, asm.SyncBodies(new Solid3D[] { box }));
        box.Height = 30;
        Assert.Equal(1, asm.SyncBodies(new Solid3D[] { box }));
        Assert.Equal(30, ((BoxSolid)p.Solids[0]).Height);
        T.AssertEq(-20, p.Solids[0].X, 1e-9);
    }

    [Fact]
    public void Mesh_cache_does_not_rebuild_unchanged_solids()
    {
        var s = new CylinderSolid { Radius = 7.123, Height = 9.87, Segments = 77 };
        s.BuildMesh();
        int misses = MeshCache.Misses;
        for (int i = 0; i < 20; i++) { s.X = i; s.Color = "#00000" + (i % 10); s.BuildMesh(); }
        Assert.Equal(misses, MeshCache.Misses);
        s.Height = 11;
        s.BuildMesh();
        Assert.Equal(misses + 1, MeshCache.Misses);
    }

    [Fact]
    public void Balloons_are_placed_above_the_view_one_per_part()
    {
        var (asm, _, _) = PlateWithBolts();
        MateSolver.Solve(asm);
        var targets = AssemblyOps.BalloonTargets(asm);
        Assert.Equal(2, targets.Count);
        var balloons = AssemblyOps.PlaceBalloons(targets, new System.Windows.Rect(-60, 0, 120, 40), 5, "Размери");
        Assert.Equal(new[] { "1", "2" }, balloons.OrderBy(b => b.Number).Select(b => b.Number));
        Assert.All(balloons, b => Assert.True(b.Position.Y > 40));
    }
}
