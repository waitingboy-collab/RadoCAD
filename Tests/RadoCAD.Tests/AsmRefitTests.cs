using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.78: ограниченията в сглобката не губят лицето/оста при голяма промяна на детайла.</summary>
public class AsmRefitTests
{
    readonly string Dir = T.TempDir();

    static readonly Vector3D Up = new(0, 0, 1);

    /// <summary>Плоското лице с нормала n, чийто център отговаря на условието (първото по ред).</summary>
    static GeomRef Face(PartGeometry g, Vector3D n, Func<Point3D, bool> where)
    {
        for (int t = 0; t < g.Count; t++)
            if (Vector3D.DotProduct(g.N[t], n) > 0.9999 && where(g.PlanarFace(t).P))
            {
                var f = g.PlanarFace(t);
                return new GeomRef { P = f.P, N = f.N };
            }
        throw new InvalidOperationException("няма такова лице");
    }

    /// <summary>Детайл от две тела: плоча 100×100 (дебелина h) и колона 20×20 (височина c) встрани.</summary>
    static List<Solid3D> PlateAndPillar(double h, double c) => new()
    {
        new BoxSolid { Width = 100, Depth = 100, Height = h },
        new BoxSolid { Width = 20, Depth = 20, Height = c, X = 200 },
    };

    [Fact]
    public void Face_is_found_by_likeness_not_by_the_stretched_bounding_box()
    {
        // горното лице на плочата (z = 10); после плочата става 35, а колоната — от 40 на 30.
        // Разтегнат по габарита (0…40 → 0…35), центърът отива на z = 8.75 — по-близо до колоната (30), отколкото до плочата (35).
        var old = PartGeometry.Build(PlateAndPillar(10, 40));
        var r = Face(old, Up, p => p.X < 150);
        var g = PartGeometry.Build(PlateAndPillar(35, 30));
        var n = g.Refit(r, old);
        Assert.NotNull(n);
        T.AssertEq(35, n!.P.Z, 1e-9);
        Assert.True(n.P.X < 150, $"препратката отиде на колоната: {n.P}");
    }

    [Fact]
    public void Unchanged_face_stays_when_something_else_changes()
    {
        var old = PartGeometry.Build(PlateAndPillar(10, 40));
        var r = Face(old, Up, p => p.X < 150);
        var g = PartGeometry.Build(PlateAndPillar(10, 90));   // само колоната — габаритът е друг
        Assert.Null(g.Refit(r, old));
    }

    /// <summary>Плоча L×40×10 с отвори Ø d1 при x = 20 и Ø20 при x = 80.</summary>
    static List<Solid3D> PlateWithHoles(double length, double d1)
    {
        var m = Csg.SubtractSolids(new BoxSolid { Width = length, Depth = 40, Height = 10 }, new List<Solid3D>
        {
            new CylinderSolid { Radius = d1 / 2, Height = 30, X = 20, Y = 20, Z = -10 },
            new CylinderSolid { Radius = 10, Height = 30, X = 80, Y = 20, Z = -10 },
        });
        return new() { m };
    }

    [Fact]
    public void Hole_axis_stays_on_its_hole_when_the_plate_grows()
    {
        // плочата става 300 дълга, отворите остават на местата си, а реферираният отвор става Ø12.
        // Разтегнат по габарита, x = 20 отива на 60 — по-близо до другия отвор (80).
        var old = PartGeometry.Build(PlateWithHoles(100, 10));
        var circ = old.AxisList().First(c => Math.Abs(c.P.X - 20) < 0.5 && Math.Abs(c.N.Z) > 0.99);
        var r = new GeomRef { P = circ.P, N = circ.N, Radius = circ.R, IsAxis = true };
        T.AssertEq(5, r.Radius, 0.05);
        var g = PartGeometry.Build(PlateWithHoles(300, 12));
        var n = g.Refit(r, old);
        Assert.NotNull(n);
        T.AssertEq(20, n!.P.X, 0.05);
        T.AssertEq(20, n.P.Y, 0.05);
        T.AssertEq(6, n.Radius, 0.05);
    }

    [Fact]
    public void Big_diameter_change_keeps_the_same_hole()
    {
        var old = PartGeometry.Build(PlateWithHoles(100, 10));
        var circ = old.AxisList().First(c => Math.Abs(c.P.X - 20) < 0.5 && Math.Abs(c.N.Z) > 0.99);
        var r = new GeomRef { P = circ.P, N = circ.N, Radius = circ.R, IsAxis = true };
        var g = PartGeometry.Build(PlateWithHoles(100, 30));   // Ø10 → Ø30 (по-голям от другия Ø20)
        var n = g.Refit(r, old);
        Assert.NotNull(n);
        T.AssertEq(20, n!.P.X, 0.05);
        T.AssertEq(15, n.Radius, 0.1);
    }

    [Fact]
    public void Standard_part_rebuild_moves_the_mates()
    {
        var asm = new Assembly();
        var plate = new PartDef { Name = "Плоча", Solids = new() { new BoxSolid { Width = 60, Depth = 60, Height = 10 } } };
        var cp = asm.AddInstance(plate, Frame3D.Identity);
        var washer = asm.StandardPart("washer|M10", "Шайба")!;
        var cw = asm.AddInstance(washer, Frame3D.Translation(new Vector3D(30, 30, 10)));
        var wg = PartGeometry.Of(washer);
        double top0 = wg.Bounds.Z + wg.Bounds.SizeZ;
        var top = Face(wg, Up, p => Math.Abs(p.Z - top0) < 1e-6);
        // гайка/капак отгоре: горното лице на шайбата е подравнено с нещо — тук важи само препратката
        var m = new Mate { Name = "горе", Type = MateType.Flush, CompA = cw.Id, RefA = top, CompB = cp.Id, RefB = new GeomRef { P = new Point3D(0, 0, 10), N = Up } };
        asm.Mates.Add(m);

        washer.Spec = "washer|M16";
        Assert.Null(asm.Rebuild(washer));
        var g = PartGeometry.Of(washer);
        double top1 = g.Bounds.Z + g.Bounds.SizeZ;
        Assert.NotEqual(top0, top1, 6);
        T.AssertEq(top1, m.RefA.P.Z, 1e-6);   // препратката е на новото горно лице
        Assert.True(g.FindPlaneTriangles(m.RefA).Count > 0);
    }

    [Fact]
    public void Reload_from_file_moves_the_mates()
    {
        var path = Path.Combine(Dir, "kub.rcad");
        void Write(double h)
        {
            var d = new CadDocument();
            d.Solids.Add(new BoxSolid { Name = "Куб", Width = 20, Depth = 20, Height = h });
            File.WriteAllText(path, d.ToJson());
        }
        Write(10);
        var asm = new Assembly();
        var p = Assembly.FromFile(path, null);
        var c = asm.AddInstance(p, Frame3D.Identity);
        var base_ = new PartDef { Name = "Основа", Solids = new() { new BoxSolid { Width = 50, Depth = 50, Height = 5 } } };
        var cb = asm.AddInstance(base_, Frame3D.Identity);
        var top = Face(PartGeometry.Of(p), Up, q => Math.Abs(q.Z - 10) < 1e-6);
        var m = new Mate { Name = "горе", Type = MateType.Flush, CompA = c.Id, RefA = top, CompB = cb.Id, RefB = new GeomRef { P = new Point3D(0, 0, 5), N = Up } };
        asm.Mates.Add(m);

        Write(45);
        asm.Reload(p, path, null);
        T.AssertEq(45, m.RefA.P.Z, 1e-9);
        Assert.True(PartGeometry.Of(p).FindPlaneTriangles(m.RefA).Count > 0);
    }
}
