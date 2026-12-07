using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>CSG: обединение, изваждане и сечение (проверка по обема).</summary>
public class CsgTests
{
    static readonly BoxSolid Box = new() { Width = 50, Depth = 30, Height = 20 };
    static CylinderSolid Cyl() => new() { Radius = 5, Height = 40, X = 25, Y = 15, Z = -10, Segments = 64 };
    // площ на 64-ъгълника, вписан в окръжност R5
    static readonly double CylArea = 64 * 0.5 * 25 * Math.Sin(2 * Math.PI / 64);

    [Fact]
    public void Subtract_cylinder_from_box_makes_a_through_hole()
    {
        var sub = Csg.SubtractSolids(Box, new Solid3D[] { Cyl() });
        T.AssertEq(30000 - CylArea * 20, T.Volume(sub), 1);
    }

    [Fact]
    public void Intersect_box_and_cylinder()
    {
        var inter = Csg.IntersectSolids(new Solid3D[] { Box, Cyl() });
        T.AssertEq(CylArea * 20, T.Volume(inter), 1);
    }

    [Fact]
    public void Union_box_and_cylinder()
    {
        var uni = Csg.UnionSolids(new Solid3D[] { Box, Cyl() });
        T.AssertEq(30000 + CylArea * 20, T.Volume(uni), 1);
    }

    [Fact]
    public void Union_of_two_overlapping_boxes()
    {
        var b2 = new BoxSolid { Width = 50, Depth = 30, Height = 20, X = 25 };
        var uni = Csg.UnionSolids(new Solid3D[] { Box, b2 });
        T.AssertEq(75 * 30 * 20, T.Volume(uni), 1e-3);
    }

    [Fact]
    public void Subtracting_a_bigger_box_throws()
    {
        var big = new BoxSolid { Width = 60, Depth = 40, Height = 30, X = -5, Y = -5, Z = -5 };
        Assert.Throws<InvalidOperationException>(() => Csg.SubtractSolids(Box, new Solid3D[] { big }));
    }

    [Fact]
    public void Subtract_keeps_the_result_after_json_roundtrip()
    {
        var sub = Csg.SubtractSolids(Box, new Solid3D[] { Cyl() });
        var doc = new CadDocument();
        doc.Solids.Add(sub);
        var back = CadDocument.FromJson(doc.ToJson());
        T.AssertEq(T.Volume(sub), T.Volume(back.Solids.Single()), 1e-6);
    }
}
