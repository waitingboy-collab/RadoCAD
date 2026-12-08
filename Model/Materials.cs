using System.ComponentModel;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

public enum MaterialKind
{
    [Description("Стомана (7850 kg/m³)")] Steel,
    [Description("Неръждаема стомана (7900 kg/m³)")] Stainless,
    [Description("Алуминий (2700 kg/m³)")] Aluminium,
    [Description("Месинг (8500 kg/m³)")] Brass,
    [Description("Ръчна плътност")] Custom,
}

public static class Materials
{
    public static double Density(MaterialKind k, double custom) => k switch
    {
        MaterialKind.Steel => 7850,
        MaterialKind.Stainless => 7900,
        MaterialKind.Aluminium => 2700,
        MaterialKind.Brass => 8500,
        _ => custom,
    };

    public static string Name(MaterialKind k) => k switch
    {
        MaterialKind.Steel => "Стомана",
        MaterialKind.Stainless => "Неръждаема стомана",
        MaterialKind.Aluminium => "Алуминий",
        MaterialKind.Brass => "Месинг",
        _ => "",
    };
}

/// <summary>Обем (мм³), повърхнина (мм²), маса (кг) и център на тежестта (мм).</summary>
public readonly record struct MassProps(double Volume, double Area, double Mass, Point3D Center)
{
    public static readonly MassProps Zero = new(0, 0, 0, new Point3D());

    public string Text() =>
        $"Обем: {Geo.F(Math.Round(Volume, 1))} мм³ ({Geo.F(Math.Round(Volume / 1000, 3))} см³)\n" +
        $"Повърхнина: {Geo.F(Math.Round(Area, 1))} мм²\n" +
        $"Маса: {Geo.F(Math.Round(Mass, 4))} кг\n" +
        $"Център на тежестта: X {Geo.F(Math.Round(Center.X, 3))}, Y {Geo.F(Math.Round(Center.Y, 3))}, Z {Geo.F(Math.Round(Center.Z, 3))} мм";
}

/// <summary>Маса и център на тежестта на затворени мрежи (теорема на Гаус, тетраедри от началото).</summary>
public static class MassCalc
{
    public static MassProps Of(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris, double density)
    {
        double v = 0, area = 0; var c = new Vector3D();
        foreach (var (a, b, cc) in tris)
        {
            var va = (Vector3D)a; var vb = (Vector3D)b; var vc = (Vector3D)cc;
            double dv = Vector3D.DotProduct(va, Vector3D.CrossProduct(vb, vc)) / 6;
            v += dv;
            c += (va + vb + vc) * (dv / 4);
            area += Vector3D.CrossProduct(vb - va, vc - va).Length / 2;
        }
        var center = Math.Abs(v) > 1e-12 ? (Point3D)(c / v) : new Point3D();
        return new MassProps(v, area, v * 1e-9 * density, center);
    }

    /// <summary>Тялото в собственото му положение (X/Y/Z/завъртане), с допълнително преместване.</summary>
    public static MassProps Of(Solid3D s, Frame3D? frame = null)
        => Of(MeshOps.WorldTriangles(s, frame ?? Frame3D.Identity), s.DensityValue());

    public static MassProps Combine(IEnumerable<MassProps> parts)
    {
        double v = 0, a = 0, m = 0; var c = new Vector3D();
        foreach (var p in parts) { v += p.Volume; a += p.Area; m += p.Mass; c += (Vector3D)p.Center * p.Mass; }
        return new MassProps(v, a, m, m > 1e-15 ? (Point3D)(c / m) : new Point3D());
    }

    /// <summary>Детайл от сглобката (в собствените му координати).</summary>
    public static MassProps Of(PartDef p) => Combine(p.Solids.Select(s => Of(s)));

    /// <summary>Цялата сглобка: видимите компоненти в положението им.</summary>
    public static MassProps Of(Assembly asm)
        => Combine(asm.Components.Where(c => c.Visible).SelectMany(c =>
            asm.PartOf(c)?.Solids.Select(s => Of(s, c.Pose())) ?? Enumerable.Empty<MassProps>()));
}
