using System.IO;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.72: застъпени слети, извадени и сечени тела от призми с успоредни оси — по слоеве, точно.</summary>
[Collection("FeatureCache")]
public class StepStackTests
{
    static BrepSolid Brep(MeshSolid ms, double expected, string? file = null)
    {
        var b = StepModel.FromSolid(ms);
        Assert.Null(b.CheckClosed());
        foreach (var f in b.Faces)
            Assert.True(Vector3D.DotProduct(BrepSolid.AreaVector(f.Loops[0]), f.MeanN) > 0, $"{f.S.Kind}: контурът е обърнат");
        T.AssertEq(expected, StepEdgeTests.Volume(b), 1e-6 * expected);
        var mb = MeshOps.Bounds(MeshOps.WorldTriangles(ms, Frame3D.Identity));
        var box = SheetStepTests.Bounds(b);
        T.AssertEq(mb.X, box.X, 0.05); T.AssertEq(mb.Y, box.Y, 0.05); T.AssertEq(mb.Z, box.Z, 0.05);
        T.AssertEq(mb.SizeX, box.SizeX, 0.05); T.AssertEq(mb.SizeY, box.SizeY, 0.05); T.AssertEq(mb.SizeZ, box.SizeZ, 0.05);
        if (file != null)
        {
            var path = Path.Combine(T.TempDir(), file);
            StepExport.Export(new[] { ms }, path);
            Assert.Contains("MANIFOLD_SOLID_BREP", File.ReadAllText(path));
            if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
        }
        return b;
    }

    static BoxSolid Plate() => new() { Name = "Плоча", Width = 40, Depth = 40, Height = 20 };

    [Fact]
    public void Overlapping_boxes_of_different_heights()
    {
        var col = new BoxSolid { Name = "Колона", Width = 20, Depth = 20, Height = 30, X = 10, Y = 10, Z = 10 };   // влиза в плочата и стърчи
        var u = Brep(Csg.UnionSolids(new Solid3D[] { Plate(), col }), 40 * 40 * 20 + 20 * 20 * 20, "zastapeni-kutii.step");
        Assert.Equal(6 + 5, u.Faces.Count);   // плочата + 4 стени и горната стена на колоната
        Brep(Csg.IntersectSolids(new Solid3D[] { Plate(), col }), 20 * 20 * 10, "sechenie-kutii.step");
        // колоната отдолу нагоре през плочата и навън отдолу — изваждане: проходен квадратен отвор
        var through = new BoxSolid { Width = 10, Depth = 10, Height = 40, X = 5, Y = 5, Z = -10 };
        Brep(Csg.SubtractSolids(Plate(), new Solid3D[] { through }), 40 * 40 * 20 - 10 * 10 * 20);
    }

    [Fact]
    public void Rotated_and_upside_down_boxes()
    {
        // завъртяна около Z кутия, застъпена с плочата (осите са успоредни)
        var rot = new BoxSolid { Width = 30, Depth = 10, Height = 25, X = 25, Y = 15, Z = 5, RotZ = 30 };
        var ms = Csg.UnionSolids(new Solid3D[] { Plate(), rot });
        Brep(ms, T.Volume(ms), "zavartyana-kutia.step");
        // обърната (оста надолу) кутия, която влиза в плочата отгоре и стърчи под нея
        var flip = new BoxSolid { Width = 10, Depth = 20, Height = 30, X = 5, Y = 30, Z = 25, RotX = 180 };
        var ms2 = Csg.UnionSolids(new Solid3D[] { Plate(), flip });
        Brep(ms2, T.Volume(ms2), "obarnata-kutia.step");
        // наклонена около X кутия: призма по оста X (сечението ѝ е завъртян правоъгълник), както и плочата
        var tilt = new BoxSolid { Width = 20, Depth = 20, Height = 30, X = 10, Y = 10, Z = 10, RotX = 20 };
        var ms3 = Csg.UnionSolids(new Solid3D[] { Plate(), tilt });
        Brep(ms3, T.Volume(ms3), "naklonena-kutia.step");
    }

    [Fact]
    public void Cylinder_notch_across_an_edge_and_a_corner_column()
    {
        // цилиндър по ръба на плочата: изрязва полукръгъл жлеб по цялата височина
        var notch = new CylinderSolid { Radius = 6, Height = 40, X = 20, Y = 0, Z = -10 };
        var b = Brep(Csg.SubtractSolids(Plate(), new Solid3D[] { notch }), 40 * 40 * 20 - Math.PI * 36 / 2 * 20, "zhleb-po-raba.step");
        Assert.Contains(b.Faces, f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - 6) < 1e-9);
        // колона в ъгъла, по-висока от плочата: четвъртината ѝ е в плочата
        var col = new CylinderSolid { Radius = 10, Height = 30, X = 40, Y = 40 };
        Brep(Csg.UnionSolids(new Solid3D[] { Plate(), col }), 40 * 40 * 20 + Math.PI * 100 * 30 - Math.PI * 100 / 4 * 20, "kolona-v-agala.step");
    }

    [Fact]
    public void Nested_union_then_subtract()
    {
        var a = Plate();
        var b = new BoxSolid { Width = 20, Depth = 40, Height = 10, X = 30, Y = 0, Z = 15 };   // застъпва ръба и стърчи
        var u = Csg.UnionSolids(new Solid3D[] { a, b });
        var pocket = new BoxSolid { Width = 30, Depth = 10, Height = 20, X = 15, Y = 15, Z = 10 };   // джоб през двете
        var ms = Csg.SubtractSolids(u, new Solid3D[] { pocket });
        Assert.NotNull(((MeshSolid)ms.Operands![0]).Operands);
        Brep(ms, T.Volume(ms), "vlozheni.step");
    }

    [Fact]
    public void Separate_bodies_are_explained()
    {
        var far = new BoxSolid { Width = 10, Depth = 10, Height = 10, X = 100 };
        var ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(Csg.UnionSolids(new Solid3D[] { Plate(), far })));
        Assert.Contains("не се допират", ex.Message);
        // изрязване, което разделя плочата на две
        var cut = new BoxSolid { Width = 2, Depth = 60, Height = 40, X = 19, Y = -10, Z = -10 };
        ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(Csg.SubtractSolids(Plate(), new Solid3D[] { cut })));
        Assert.Contains("не се допират", ex.Message);
    }
}
