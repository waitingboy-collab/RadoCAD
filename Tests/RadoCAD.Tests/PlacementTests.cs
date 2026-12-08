using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.17 — поставяне с щракване: наклон на телата, поза върху стена, привличане към отвор, подът, автоматични ограничения.</summary>
public class PlacementTests
{
    static void Near(Point3D e, Point3D a, double tol = 1e-6)
        => Assert.True((e - a).Length < tol, $"очаквано ({e.X}; {e.Y}; {e.Z}), получено ({a.X}; {a.Y}; {a.Z})");

    static void Parallel(Vector3D e, Vector3D a, double tol = 1e-6)
    {
        e /= e.Length; a /= a.Length;
        Assert.True((e - a).Length < tol, $"очаквана посока ({e.X}; {e.Y}; {e.Z}), получена ({a.X}; {a.Y}; {a.Z})");
    }

    /// <summary>Плоча 100×60×10 с отвор Ø11 в (30, 30).</summary>
    static ExtrudeSolid Plate() => new()
    {
        Outline = new() { new(0, 0), new(100, 0), new(100, 60), new(0, 60) },
        Holes = new() { Geo.CirclePoints(new Point(30, 30), 5.5) },
        Height = 10,
    };

    static PartGeometry Local(Solid3D s)
    {
        var m = s.BuildMesh();
        var ix = m.TriangleIndices;
        var tris = new List<(Point3D, Point3D, Point3D)>();
        for (int i = 0; i + 2 < ix.Count; i += 3) tris.Add((m.Positions[ix[i]], m.Positions[ix[i + 1]], m.Positions[ix[i + 2]]));
        return PartGeometry.FromTriangles(tris);
    }

    /// <summary>Триъгълник от горната стена (z = 10), който съдържа точката q в XY.</summary>
    static int TopTri(PartGeometry g, Point q, double z = 10)
    {
        for (int t = 0; t < g.Count; t++)
        {
            if (g.N[t].Z < 0.999 || Math.Abs(g.A[t].Z - z) > 1e-6) continue;
            var a = new Point(g.A[t].X, g.A[t].Y); var b = new Point(g.B[t].X, g.B[t].Y); var c = new Point(g.C[t].X, g.C[t].Y);
            double d1 = Cross(a, b, q), d2 = Cross(b, c, q), d3 = Cross(c, a, q);
            bool neg = d1 < -1e-9 || d2 < -1e-9 || d3 < -1e-9, pos = d1 > 1e-9 || d2 > 1e-9 || d3 > 1e-9;
            if (!(neg && pos)) return t;
        }
        return -1;
    }

    static double Cross(Point a, Point b, Point q) => (b.X - a.X) * (q.Y - a.Y) - (b.Y - a.Y) * (q.X - a.X);

    // ───────────── Наклон на телата ─────────────

    [Fact]
    public void Rotz_only_placement_is_unchanged()
    {
        var b = new BoxSolid { X = 5, Y = 6, Z = 7, RotZ = 30 };
        var p = new Point3D(10, 2, 3);
        double c = Math.Cos(Math.PI / 6), s = Math.Sin(Math.PI / 6);
        Near(new Point3D(10 * c - 2 * s + 5, 10 * s + 2 * c + 6, 10), b.GetTransform().Transform(p), 1e-9);
    }

    [Fact]
    public void Solid_set_pose_roundtrip_with_tilt()
    {
        var f = Frame3D.FromEuler(1, 2, 3, 90, 0, 45);
        var s = new BoxSolid();
        s.SetPose(f);
        Assert.NotEqual(0, s.RotX);
        var p = new Point3D(3, 4, 5);
        Near(f.Transform(p), s.GetTransform().Transform(p), 1e-7);
        // наклонът се пази при запис (JSON)
        var copy = CadDocument.Clone(s);
        Near(f.Transform(p), copy.GetTransform().Transform(p), 1e-7);
        // детайл с история пази наклона
        var fp = FeaturePart.FromSolid(s);
        Near(f.Transform(p), fp.GetTransform().Transform(p), 1e-7);
    }

    // ───────────── Поза ─────────────

    [Fact]
    public void Box_sits_on_top_face()
    {
        var box = new BoxSolid { Width = 20, Depth = 10, Height = 5 };
        var spec = PlaceSpec.Bottom(MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity)));
        var pose = Placement.Pose(new Point3D(50, 30, 10), new Vector3D(0, 0, 1), spec, 0);
        box.SetPose(pose);
        var wb = MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity));
        T.AssertEq(10, wb.Z, 1e-6);                                     // дъното е на стената
        T.AssertEq(40, wb.X, 1e-6); T.AssertEq(25, wb.Y, 1e-6);       // центрирано в точката
        T.AssertEq(5, wb.SizeZ, 1e-6);
    }

    [Fact]
    public void Box_on_vertical_face_points_along_normal()
    {
        var box = new BoxSolid { Width = 20, Depth = 10, Height = 5 };
        var spec = PlaceSpec.Bottom(MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity)));
        var pose = Placement.Pose(new Point3D(100, 30, 5), new Vector3D(1, 0, 0), spec, 0);
        box.SetPose(pose);
        var wb = MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity));
        T.AssertEq(100, wb.X, 1e-6);
        T.AssertEq(5, wb.SizeX, 1e-6);   // височината на кутията е по нормалата +X
        Assert.True(Math.Abs(box.RotX) > 1e-6 || Math.Abs(box.RotY) > 1e-6);
    }

    [Fact]
    public void Bottom_face_flips_the_part_underneath()
    {
        var box = new BoxSolid { Width = 20, Depth = 10, Height = 5 };
        var spec = PlaceSpec.Bottom(MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity)));
        box.SetPose(Placement.Pose(new Point3D(50, 30, 0), new Vector3D(0, 0, -1), spec, 0));
        var wb = MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity));
        T.AssertEq(-5, wb.Z, 1e-6);
        T.AssertEq(0, wb.Z + wb.SizeZ, 1e-6);
    }

    [Fact]
    public void Spin_rotates_about_the_normal()
    {
        var box = new BoxSolid { Width = 20, Depth = 10, Height = 5 };
        var spec = PlaceSpec.Bottom(MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity)));
        box.SetPose(Placement.Pose(new Point3D(0, 0, 0), new Vector3D(0, 0, 1), spec, 90));
        var wb = MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity));
        T.AssertEq(10, wb.SizeX, 1e-6); T.AssertEq(20, wb.SizeY, 1e-6);
        T.AssertEq(90, box.RotZ, 1e-6);
    }

    [Fact]
    public void Bolt_seats_with_head_on_face_and_shank_in_hole()
    {
        var bolt = StdParts.BuildSolid("bolt|M10|40|0", "Болт")!;
        var b = MeshOps.Bounds(MeshOps.WorldTriangles(bolt, Frame3D.Identity));
        var spec = Placement.ForStandard("bolt|M10|40|0", b, false);
        Assert.True(spec.Into);
        bolt.SetPose(Placement.Pose(new Point3D(30, 30, 10), new Vector3D(0, 0, 1), spec, 0).Compose(Frame3D.From(bolt.GetTransform())));
        var wb = MeshOps.Bounds(MeshOps.WorldTriangles(bolt, Frame3D.Identity));
        var k = StdParts.Sizes.First(m => m.Name == "M10").K;
        T.AssertEq(10 + k, wb.Z + wb.SizeZ, 1e-6);   // главата е над стената
        T.AssertEq(10 - 40, wb.Z, 1e-4);             // стеблото (40 мм) е под нея
        T.AssertEq(30, wb.X + wb.SizeX / 2, 1e-6);

        // обърнат: стои на главата си
        var flipped = Placement.ForStandard("bolt|M10|40|0", b, true);
        var bolt2 = StdParts.BuildSolid("bolt|M10|40|0", "Болт")!;
        bolt2.SetPose(Placement.Pose(new Point3D(0, 0, 0), new Vector3D(0, 0, 1), flipped, 0).Compose(Frame3D.From(bolt2.GetTransform())));
        T.AssertEq(0, MeshOps.Bounds(MeshOps.WorldTriangles(bolt2, Frame3D.Identity)).Z, 1e-6);
    }

    [Fact]
    public void Nut_and_flipped_box_sit_on_the_face()
    {
        var nut = StdParts.BuildSolid("nut|M10", "Гайка")!;
        var b = MeshOps.Bounds(MeshOps.WorldTriangles(nut, Frame3D.Identity));
        nut.SetPose(Placement.Pose(new Point3D(0, 0, 10), new Vector3D(0, 0, 1), Placement.ForStandard("nut|M10", b, false), 0).Compose(Frame3D.From(nut.GetTransform())));
        T.AssertEq(10, MeshOps.Bounds(MeshOps.WorldTriangles(nut, Frame3D.Identity)).Z, 1e-6);

        var box = new BoxSolid { Width = 20, Depth = 10, Height = 5 };
        var bb = MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity));
        box.SetPose(Placement.Pose(new Point3D(0, 0, 10), new Vector3D(0, 0, 1), PlaceSpec.Top(bb), 0));
        var wb = MeshOps.Bounds(MeshOps.WorldTriangles(box, Frame3D.Identity));
        T.AssertEq(10, wb.Z, 1e-6); T.AssertEq(5, wb.SizeZ, 1e-6);
    }

    // ───────────── Мястото ─────────────

    [Fact]
    public void Plain_face_point_is_rounded_to_half_millimetre()
    {
        var g = Local(Plate());
        int t = TopTri(g, new Point(70.3, 40.2));
        Assert.True(t >= 0);
        var s = Placement.Find(g, t, new Point3D(70.3, 40.2, 10), 2, new Vector3D(0, 0, 1));
        Assert.NotNull(s);
        Near(new Point3D(70.5, 40, 10), s!.Value.P);
        Parallel(new Vector3D(0, 0, 1), s.Value.N);
        Assert.Equal(0, s.Value.Hole);
    }

    [Fact]
    public void Point_near_hole_snaps_to_its_centre()
    {
        var g = Local(Plate());
        var q = new Point(36.5, 31);   // на 6.6 мм от центъра (R 5.5 → до 6.9 мм се привлича)
        int t = TopTri(g, q);
        Assert.True(t >= 0);
        var s = Placement.Find(g, t, new Point3D(q.X, q.Y, 10), 1, new Vector3D(0, 0, 1));
        Assert.NotNull(s);
        Near(new Point3D(30, 30, 10), s!.Value.P, 1e-3);
        T.AssertEq(5.5, s.Value.Hole, 0.01);
    }

    [Fact]
    public void Hole_wall_gives_the_rim_facing_the_viewer()
    {
        var g = Local(Plate());
        // триъгълник от стената на отвора (нормалата е хоризонтална)
        int t = Enumerable.Range(0, g.Count).First(i => Math.Abs(g.N[i].Z) < 1e-6
            && Math.Abs(Math.Sqrt(Math.Pow(g.A[i].X - 30, 2) + Math.Pow(g.A[i].Y - 30, 2)) - 5.5) < 0.01);
        var q = new Point3D((g.A[t].X + g.B[t].X + g.C[t].X) / 3, (g.A[t].Y + g.B[t].Y + g.C[t].Y) / 3, (g.A[t].Z + g.B[t].Z + g.C[t].Z) / 3);
        var top = Placement.Find(g, t, q, 1, new Vector3D(0.3, 0.2, 1));
        Assert.NotNull(top);
        Near(new Point3D(30, 30, 10), top!.Value.P, 1e-3);
        Parallel(new Vector3D(0, 0, 1), top.Value.N);
        var bottom = Placement.Find(g, t, q, 1, new Vector3D(0.3, 0.2, -1));
        Near(new Point3D(30, 30, 0), bottom!.Value.P, 1e-3);
        Parallel(new Vector3D(0, 0, -1), bottom.Value.N);
    }

    [Fact]
    public void Ground_is_the_floor_plane()
    {
        var s = Placement.Ground(new Point3D(10, 20, 100), new Vector3D(0.1, 0.2, -1));
        Assert.NotNull(s);
        Near(new Point3D(20, 40, 0), s!.Value.P);
        Assert.True(s.Value.Ground);
        Assert.Null(Placement.Ground(new Point3D(0, 0, 100), new Vector3D(0, 0, 1)));
    }

    [Fact]
    public void Seat_to_world_follows_the_body()
    {
        var w = Frame3D.FromEuler(100, 0, 0, 0, 0, 90);
        var s = Placement.ToWorld(new Seat(new Point3D(10, 0, 5), new Vector3D(1, 0, 0), 0, false), w);
        Near(new Point3D(100, 10, 5), s.P);
        Parallel(new Vector3D(0, 1, 0), s.N);
    }

    // ───────────── Сглобка ─────────────

    [Fact]
    public void Bolt_in_hole_gets_concentric_and_mate_that_hold()
    {
        var asm = new Assembly();
        var platePart = new PartDef { Name = "Плоча", Solids = new() { Plate() } };
        var plate = asm.AddInstance(platePart, Frame3D.Identity);   // първият — фиксиран
        var boltPart = asm.StandardPart("bolt|M10|40|0", "Болт M10×40")!;

        var g = PartGeometry.Of(platePart);
        int t = TopTri(g, new Point(36.5, 31));
        var seat = Placement.Find(g, t, new Point3D(36.5, 31, 10), 1, new Vector3D(0, 0, 1))!.Value;
        Assert.True(seat.Hole > 0);
        var hole = new GeomRef { P = seat.P, N = seat.N, IsAxis = true, Radius = seat.Hole };
        var face = new GeomRef { P = seat.P, N = seat.N };

        var b = MeshOps.Bounds(boltPart.Solids.SelectMany(s => MeshOps.WorldTriangles(s, Frame3D.Identity)));
        var spec = Placement.ForStandard(boltPart.Spec, b, false);
        var pose = Placement.Pose(seat.P, seat.N, spec, 0);
        var bolt = asm.AddInstance(boltPart, pose);
        var mates = Placement.SeatMates(asm, plate, hole, face, bolt, spec);
        Assert.Equal(new[] { MateType.Concentric, MateType.Mate }, mates.Select(m => m.Type).ToArray());

        // ограниченията вече са изпълнени — решаването не мести болта
        var before = bolt.Pose();
        var r = MateSolver.Solve(asm);
        Assert.True(r.Ok, r.Summary());
        Near(before.Transform(new Point3D(0, 0, 0)), bolt.Pose().Transform(new Point3D(0, 0, 0)), 1e-6);
        // главата лежи на плочата, оста минава през центъра на отвора
        var k = StdParts.Sizes.First(m => m.Name == "M10").K;
        Near(new Point3D(30, 30, 10), bolt.Pose().Transform(new Point3D(0, 0, k)), 1e-3);
    }
}
