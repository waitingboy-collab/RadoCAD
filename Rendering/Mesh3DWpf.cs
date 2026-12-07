using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Превръщане на мрежата и положението на телата в WPF 3D обекти (само за програмата).</summary>
public static class Mesh3DWpf
{
    public static MeshGeometry3D ToWpf(this Mesh m)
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
}
