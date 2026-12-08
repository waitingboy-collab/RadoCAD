using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Твърдо преместване в пространството: завъртане (матрица 3×3) + преместване.
/// Точка: p' = R·p + T. Не зависи от WPF (Matrix3D), за да върви в тестовете на Linux.
/// </summary>
public readonly struct Frame3D
{
    // редове на матрицата на завъртане
    public readonly double A11, A12, A13, A21, A22, A23, A31, A32, A33;
    public readonly Vector3D T;

    public Frame3D(double a11, double a12, double a13, double a21, double a22, double a23, double a31, double a32, double a33, Vector3D t)
    {
        A11 = a11; A12 = a12; A13 = a13; A21 = a21; A22 = a22; A23 = a23; A31 = a31; A32 = a32; A33 = a33; T = t;
    }

    public static readonly Frame3D Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1, new Vector3D());

    public static Frame3D Translation(Vector3D t) => new(1, 0, 0, 0, 1, 0, 0, 0, 1, t);

    public Frame3D WithT(Vector3D t) => new(A11, A12, A13, A21, A22, A23, A31, A32, A33, t);

    public Point3D Transform(Point3D p) => new(
        A11 * p.X + A12 * p.Y + A13 * p.Z + T.X,
        A21 * p.X + A22 * p.Y + A23 * p.Z + T.Y,
        A31 * p.X + A32 * p.Y + A33 * p.Z + T.Z);

    /// <summary>Посока: само завъртане.</summary>
    public Vector3D Rotate(Vector3D v) => new(
        A11 * v.X + A12 * v.Y + A13 * v.Z,
        A21 * v.X + A22 * v.Y + A23 * v.Z,
        A31 * v.X + A32 * v.Y + A33 * v.Z);

    /// <summary>this ∘ o: първо o, после this.</summary>
    public Frame3D Then(Frame3D outer) => outer.Compose(this);

    /// <summary>this · o (първо се прилага o).</summary>
    public Frame3D Compose(Frame3D o) => new(
        A11 * o.A11 + A12 * o.A21 + A13 * o.A31, A11 * o.A12 + A12 * o.A22 + A13 * o.A32, A11 * o.A13 + A12 * o.A23 + A13 * o.A33,
        A21 * o.A11 + A22 * o.A21 + A23 * o.A31, A21 * o.A12 + A22 * o.A22 + A23 * o.A32, A21 * o.A13 + A22 * o.A23 + A23 * o.A33,
        A31 * o.A11 + A32 * o.A21 + A33 * o.A31, A31 * o.A12 + A32 * o.A22 + A33 * o.A32, A31 * o.A13 + A32 * o.A23 + A33 * o.A33,
        Rotate(o.T) + T);

    public Frame3D Inverse()
    {
        // R ортогонална: R⁻¹ = Rᵀ, T' = −Rᵀ·T
        var r = new Frame3D(A11, A21, A31, A12, A22, A32, A13, A23, A33, new Vector3D());
        return r.WithT(-r.Rotate(T));
    }

    /// <summary>Завъртане около ос през началото (дясно правило), ъгъл в радиани.</summary>
    public static Frame3D AxisAngle(Vector3D axis, double rad)
    {
        if (axis.LengthSquared < 1e-24) return Identity;
        axis /= axis.Length;
        double c = Math.Cos(rad), s = Math.Sin(rad), t = 1 - c, x = axis.X, y = axis.Y, z = axis.Z;
        return new Frame3D(
            t * x * x + c, t * x * y - s * z, t * x * z + s * y,
            t * x * y + s * z, t * y * y + c, t * y * z - s * x,
            t * x * z - s * y, t * y * z + s * x, t * z * z + c, new Vector3D());
    }

    /// <summary>Завъртане около ос през точка c.</summary>
    public static Frame3D AxisAngleAt(Point3D c, Vector3D axis, double rad)
    {
        var r = AxisAngle(axis, rad);
        return r.WithT((Vector3D)c - r.Rotate((Vector3D)c));
    }

    /// <summary>Най-малкото завъртане, което завърта посоката u в посоката v.</summary>
    public static Frame3D RotationBetween(Vector3D u, Vector3D v)
    {
        if (u.LengthSquared < 1e-24 || v.LengthSquared < 1e-24) return Identity;
        u /= u.Length; v /= v.Length;
        var ax = Vector3D.CrossProduct(u, v);
        double s = ax.Length, c = Vector3D.DotProduct(u, v);
        if (s < 1e-12)
        {
            if (c > 0) return Identity;
            // обратни посоки: 180° около произволна перпендикулярна ос
            return AxisAngle(AnyPerpendicular(u), Math.PI);
        }
        return AxisAngle(ax, Math.Atan2(s, c));
    }

    public static Vector3D AnyPerpendicular(Vector3D u)
    {
        var a = Math.Abs(u.X) < 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        var p = Vector3D.CrossProduct(u, a);
        return p / p.Length;
    }

    /// <summary>Положение от преместване и ъгли (градуси): първо около X, после Y, после Z (неподвижни оси).</summary>
    public static Frame3D FromEuler(double x, double y, double z, double rx, double ry, double rz)
    {
        const double k = Math.PI / 180;
        var r = AxisAngle(new Vector3D(0, 0, 1), rz * k)
            .Compose(AxisAngle(new Vector3D(0, 1, 0), ry * k))
            .Compose(AxisAngle(new Vector3D(1, 0, 0), rx * k));
        return r.WithT(new Vector3D(x, y, z));
    }

    /// <summary>Ъглите (градуси) за FromEuler: R = Rz·Ry·Rx.</summary>
    public (double Rx, double Ry, double Rz) ToEuler()
    {
        const double k = 180 / Math.PI;
        double sy = Math.Clamp(-A31, -1, 1);
        double ry = Math.Asin(sy), rx, rz;
        if (Math.Abs(sy) < 0.999999)
        {
            rx = Math.Atan2(A32, A33);
            rz = Math.Atan2(A21, A11);
        }
        else
        {
            // блокиране на кардана: само сборът/разликата е определен
            rz = 0;
            rx = Math.Atan2(-A23, A22);
        }
        return (Clean(rx * k), Clean(ry * k), Clean(rz * k));
    }

    static double Clean(double deg)
    {
        double r = Math.Round(deg, 9);
        if (r <= -180) r += 360;
        return r == 0 ? 0 : r; // без „-0“
    }

    /// <summary>Ортонормира матрицата (натрупани грешки при много завъртания).</summary>
    public Frame3D Orthonormalized()
    {
        var x = new Vector3D(A11, A21, A31);
        var y = new Vector3D(A12, A22, A32);
        x /= x.Length;
        y -= x * Vector3D.DotProduct(x, y);
        y /= y.Length;
        var z = Vector3D.CrossProduct(x, y);
        return new Frame3D(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z, T);
    }

    /// <summary>Ъгъл на завъртането (радиани) — мярка за разлика между две положения.</summary>
    public double RotationAngle() => Math.Acos(Math.Clamp((A11 + A22 + A33 - 1) / 2, -1, 1));

    /// <summary>Положението на тяло (завъртане около Z + преместване).</summary>
    public static Frame3D From(Placement3D p)
        => AxisAngle(new Vector3D(0, 0, 1), p.RotZ * Math.PI / 180).WithT(p.Offset);

    /// <summary>16 числа в реда на WPF Matrix3D (M11, M12, …, OffsetX, OffsetY, OffsetZ, M44) — за вектори-редове.</summary>
    public double[] ToRowMajorWpf() => new[]
    {
        A11, A21, A31, 0,
        A12, A22, A32, 0,
        A13, A23, A33, 0,
        T.X, T.Y, T.Z, 1,
    };
}

/// <summary>Помощни операции с мрежи в световни координати.</summary>
public static class MeshOps
{
    /// <summary>Мрежата на тялото, преместена с frame (след собственото му положение).</summary>
    public static IEnumerable<(Point3D A, Point3D B, Point3D C)> WorldTriangles(Solid3D s, Frame3D frame)
    {
        var mesh = s.BuildMesh();
        var tr = frame.Compose(Frame3D.From(s.GetTransform()));
        var idx = mesh.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
            yield return (tr.Transform(mesh.Positions[idx[i]]), tr.Transform(mesh.Positions[idx[i + 1]]), tr.Transform(mesh.Positions[idx[i + 2]]));
    }

    /// <summary>Обем на затворена мрежа (теорема на Гаус).</summary>
    public static double Volume(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris)
    {
        double v = 0;
        foreach (var (a, b, c) in tris)
            v += Vector3D.DotProduct((Vector3D)a, Vector3D.CrossProduct((Vector3D)b, (Vector3D)c)) / 6;
        return v;
    }

    public static Rect3D Bounds(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris)
    {
        var r = Rect3D.Empty;
        foreach (var (a, b, c) in tris) { r.Union(a); r.Union(b); r.Union(c); }
        return r;
    }

    /// <summary>„Изпича“ тялото с допълнително преместване в мрежово тяло (за вмъкване на сглобка като детайл).</summary>
    public static MeshSolid Bake(Solid3D s, Frame3D frame)
    {
        var mesh = s.BuildMesh();
        var tr = frame.Compose(Frame3D.From(s.GetTransform()));
        var polys = new List<Csg.Poly>();
        var idx = mesh.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            var a = tr.Transform(mesh.Positions[idx[i]]);
            var b = tr.Transform(mesh.Positions[idx[i + 1]]);
            var c = tr.Transform(mesh.Positions[idx[i + 2]]);
            if (Csg.Plane.From(a, b, c) is not Csg.Plane pl) continue;
            Vector3D N(int k) => mesh.Normals.Count > k ? tr.Rotate(mesh.Normals[k]) : pl.Normal;
            polys.Add(new Csg.Poly(new List<Csg.Vtx> { new(a, N(idx[i])), new(b, N(idx[i + 1])), new(c, N(idx[i + 2])) }, pl));
        }
        var m = MeshSolid.FromPolygons(polys);
        m.Name = s.Name;
        m.Color = s.Color;
        return m;
    }
}
