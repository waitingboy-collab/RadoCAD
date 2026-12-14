using System.IO;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.67: слети и извадени тела в STEP — от пазените тела (MeshSolid.Operands).</summary>
[Collection("FeatureCache")]
public class StepBooleanTests
{
    static BrepSolid Brep(MeshSolid ms, double expectedVolume)
    {
        var b = StepModel.FromSolid(ms);
        Assert.Null(b.CheckClosed());
        T.AssertEq(expectedVolume, StepEdgeTests.Volume(b), 1e-6 * expectedVolume);
        // габаритът — като на мрежата
        var mb = MeshOps.Bounds(MeshOps.WorldTriangles(ms, Frame3D.Identity));
        var pts = b.Faces.SelectMany(f => f.Loops.SelectMany(l => l.SelectMany(e => new[] { e.At(0), e.At(0.25), e.At(0.5), e.At(0.75) }))).ToList();
        T.AssertEq(mb.SizeX, pts.Max(p => p.X) - pts.Min(p => p.X), 1e-3);
        T.AssertEq(mb.SizeY, pts.Max(p => p.Y) - pts.Min(p => p.Y), 1e-3);
        T.AssertEq(mb.SizeZ, pts.Max(p => p.Z) - pts.Min(p => p.Z), 1e-3);
        return b;
    }

    static void Export(Solid3D s, string file)
    {
        var path = Path.Combine(T.TempDir(), file);
        StepExport.Export(new[] { s }, path);
        Assert.Contains("ADVANCED_FACE", File.ReadAllText(path));
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
    }

    static int Count(BrepSolid b, BSurfKind k) => b.Faces.Count(f => f.S.Kind == k);

    [Fact]
    public void Union_of_side_by_side_boxes_and_a_column_on_top()
    {
        var a = new BoxSolid { Name = "Плоча", Width = 60, Depth = 40, Height = 20 };
        var b = new BoxSolid { Name = "Ухо", Width = 20, Depth = 20, Height = 20, X = 60, Y = 10 };
        var c = new CylinderSolid { Name = "Колона", Radius = 8, Height = 15, X = 20, Y = 20, Z = 20 };
        var ms = Csg.UnionSolids(new Solid3D[] { a, b, c });
        Assert.Equal(3, ms.Operands!.Count);
        var br = Brep(ms, 60 * 40 * 20 + 20 * 20 * 20 + Math.PI * 64 * 15);
        Assert.Equal(2, Count(br, BSurfKind.Cylinder));   // колоната — две половини
        // Т-образната основа е една призма: 8 стени отстрани + горе + долу, плюс горната стена на колоната
        Assert.Equal(8 + 2 + 1, Count(br, BSurfKind.Plane));
        Export(ms, "slivane-T-kolona.step");
    }

    [Fact]
    public void Union_with_a_feature_part_as_the_base()
    {
        var plate = FeaturePart.FromSolid(new BoxSolid { Width = 80, Depth = 50, Height = 10 });
        plate.Name = "Плоча";
        plate.Features.Add(new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new(15, 25, 10), N = new(0, 0, 1) } } });
        plate.Evaluate();
        var col = new CylinderSolid { Name = "Колона", Radius = 10, Height = 30, X = 50, Y = 25, Z = 10 };
        var ms = Csg.UnionSolids(new Solid3D[] { plate, col });
        var br = Brep(ms, 80 * 50 * 10 - Math.PI * 4.5 * 4.5 * 10 + Math.PI * 100 * 30);
        Assert.Equal(4, Count(br, BSurfKind.Cylinder));   // отворът и колоната
        Export(ms, "slivane-detail-kolona.step");
    }

    [Fact]
    public void Union_keeps_its_position_after_a_move_and_a_reload()
    {
        var ms = Csg.UnionSolids(new Solid3D[]
        {
            new BoxSolid { Width = 30, Depth = 30, Height = 10, X = 5, Y = 5, Z = 5 },
            new BoxSolid { Width = 10, Depth = 10, Height = 10, X = 15, Y = 15, Z = 15 },
        });
        ms.X += 100; ms.RotZ = 90;
        var copy = CadDocument.Clone(ms);   // запис и четене
        Assert.Equal(2, copy.Operands!.Count);
        var br = Brep(copy, 30 * 30 * 10 + 10 * 10 * 10);
        var mb = MeshOps.Bounds(MeshOps.WorldTriangles(copy, Frame3D.Identity));
        var xs = br.Faces.SelectMany(f => f.Loops.SelectMany(l => l.Select(e => e.A))).ToList();
        T.AssertEq(mb.X, xs.Min(p => p.X), 1e-3);
        T.AssertEq(mb.Y, xs.Min(p => p.Y), 1e-3);
        T.AssertEq(mb.Z, xs.Min(p => p.Z), 1e-3);
    }

    [Fact]
    public void Subtract_a_through_cylinder_and_a_pocket_box()
    {
        var plate = new BoxSolid { Name = "Плоча", Width = 100, Depth = 60, Height = 20 };
        var hole = new CylinderSolid { Name = "Отвор", Radius = 5, Height = 40, X = 30, Y = 30, Z = -10 };
        var pocket = new BoxSolid { Name = "Джоб", Width = 20, Depth = 20, Height = 10, X = 60, Y = 20, Z = 15 };
        var ms = Csg.SubtractSolids(plate, new Solid3D[] { hole, pocket });
        var br = Brep(ms, 100 * 60 * 20 - Math.PI * 25 * 20 - 20 * 20 * 5);
        Assert.Equal(2, Count(br, BSurfKind.Cylinder));
        Assert.Equal(6 + 5, Count(br, BSurfKind.Plane));   // плочата и джобът (4 стени + дъно)
        Export(ms, "izvazhdane-otvor-dzhob.step");
    }

    [Fact]
    public void What_does_not_go_gives_a_reason()
    {
        string Why(Solid3D s) => Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(s)).Message;
        var a = new BoxSolid { Width = 40, Depth = 40, Height = 20 };
        // влиза в плочата наклонена по две оси (няма обща ос) — от 0.72 застъпените с успоредни оси вече стават
        var b = new BoxSolid { Width = 20, Depth = 20, Height = 30, X = 10, Y = 10, Z = 10, RotX = 20, RotY = 15 };
        Assert.Contains("не стои", Why(Csg.UnionSolids(new Solid3D[] { a, b })));
        Assert.Contains("Сечение", Why(Csg.IntersectSolids(new Solid3D[] { a, b })));
        var old = Csg.UnionSolids(new Solid3D[] { a, b });
        old.Operands = null;
        Assert.Contains("0.67", Why(old));
        // сфера, извадена от кутия — не е призма
        var s = new SphereSolid { Radius = 5, X = 20, Y = 20, Z = 20 };
        Assert.Contains("не е призма", Why(Csg.SubtractSolids(a, new Solid3D[] { s })));
    }
}
