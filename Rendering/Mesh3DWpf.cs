using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Превръщане на мрежата и положението на телата в WPF 3D обекти (само за програмата).</summary>
public static class Mesh3DWpf
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, MeshGeometry3D> cache = new();

    /// <summary>WPF мрежата (замразена). Кешира се за всяка мрежа — мрежите от MeshCache не се изграждат наново.</summary>
    public static MeshGeometry3D ToWpf(this Mesh m) => cache.GetValue(m, Convert);

    static MeshGeometry3D Convert(Mesh m)
    {
        var g = new MeshGeometry3D
        {
            Positions = new Point3DCollection(m.Positions),
            Normals = new Vector3DCollection(m.Normals),
            TriangleIndices = new System.Windows.Media.Int32Collection(m.TriangleIndices),
        };
        g.Freeze();
        return g;
    }

    public static Transform3D ToWpf(this Placement3D p)
    {
        var g = new Transform3DGroup();
        g.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), p.RotZ)));
        g.Children.Add(new TranslateTransform3D(p.Offset));
        g.Freeze();
        return g;
    }

    /// <summary>Твърдото преместване като WPF трансформация (WPF ползва вектори-редове).</summary>
    public static Transform3D ToWpf(this Frame3D f)
    {
        var a = f.ToRowMajorWpf();
        var t = new MatrixTransform3D(new Matrix3D(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]));
        t.Freeze();
        return t;
    }
}
