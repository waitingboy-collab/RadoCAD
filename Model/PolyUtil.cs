using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Помощни функции за тела като списъци от многоъгълници (CSG) — без WPF.</summary>
public static class PolyUtil
{
    /// <summary>Ортонормиран базис (колони x, y, z) с начало o.</summary>
    public static Frame3D Basis(Vector3D x, Vector3D y, Vector3D z, Point3D o)
        => new(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z, (Vector3D)o);

    public static double Det(Frame3D f)
        => f.A11 * (f.A22 * f.A33 - f.A23 * f.A32) - f.A12 * (f.A21 * f.A33 - f.A23 * f.A31) + f.A13 * (f.A21 * f.A32 - f.A22 * f.A31);

    /// <summary>Огледало спрямо равнина през q с нормала m.</summary>
    public static Frame3D Mirror(Point3D q, Vector3D m)
    {
        m.Normalize();
        double x = m.X, y = m.Y, z = m.Z;
        var r = new Frame3D(1 - 2 * x * x, -2 * x * y, -2 * x * z, -2 * x * y, 1 - 2 * y * y, -2 * y * z, -2 * x * z, -2 * y * z, 1 - 2 * z * z, new Vector3D());
        return r.WithT(m * (2 * Vector3D.DotProduct(m, (Vector3D)q)));
    }

    public static List<Csg.Poly> FromMesh(Mesh mesh, Frame3D tr)
    {
        var res = new List<Csg.Poly>(mesh.TriangleCount);
        var idx = mesh.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            var a = tr.Transform(mesh.Positions[idx[i]]);
            var b = tr.Transform(mesh.Positions[idx[i + 1]]);
            var c = tr.Transform(mesh.Positions[idx[i + 2]]);
            if (Csg.Plane.From(a, b, c) is not Csg.Plane pl) continue;
            Vector3D N(int k) => mesh.Normals.Count > k ? tr.Rotate(mesh.Normals[k]) : pl.Normal;
            res.Add(new Csg.Poly(new List<Csg.Vtx> { new(a, N(idx[i])), new(b, N(idx[i + 1])), new(c, N(idx[i + 2])) }, pl));
        }
        return res;
    }

    /// <summary>Тялото (в собственото му положение), преместено допълнително с tr.</summary>
    public static List<Csg.Poly> FromSolid(Solid3D s, Frame3D tr)
        => FromMesh(s.BuildMesh(), tr.Compose(Frame3D.From(s.GetTransform())));

    /// <summary>Премества многоъгълниците; при огледало обръща реда на върховете (лицата остават навън).</summary>
    public static List<Csg.Poly> Transform(List<Csg.Poly> src, Frame3D f)
    {
        bool mirror = Det(f) < 0;
        var res = new List<Csg.Poly>(src.Count);
        foreach (var p in src)
        {
            var v = new List<Csg.Vtx>(p.V.Count);
            foreach (var x in p.V) v.Add(new Csg.Vtx(f.Transform(x.P), f.Rotate(x.N)));
            if (mirror) v.Reverse();
            var n = f.Rotate(p.Plane.Normal);
            res.Add(new Csg.Poly(v, new Csg.Plane(n, Vector3D.DotProduct(n, (Vector3D)v[0].P))));
        }
        return res;
    }

    public static IEnumerable<(Point3D A, Point3D B, Point3D C)> Tris(IEnumerable<Csg.Poly> polys)
    {
        foreach (var p in polys)
            for (int i = 1; i + 1 < p.V.Count; i++)
                yield return (p.V[0].P, p.V[i].P, p.V[i + 1].P);
    }

    public static double Volume(IEnumerable<Csg.Poly> polys) => MeshOps.Volume(Tris(polys));

    public static Rect3D Bounds(IEnumerable<Csg.Poly> polys)
    {
        var r = Rect3D.Empty;
        foreach (var p in polys) foreach (var v in p.V) r.Union(v.P);
        return r;
    }

    /// <summary>Най-голямото разстояние от точката o по посоката d до връх на тялото (0, ако е зад нея).</summary>
    public static double Reach(IEnumerable<Csg.Poly> polys, Point3D o, Vector3D d)
    {
        double m = 0;
        foreach (var p in polys) foreach (var v in p.V) m = Math.Max(m, Vector3D.DotProduct(v.P - o, d));
        return m;
    }

    /// <summary>Пресичане на лъч с триъгълник (Möller–Trumbore): параметърът t или null.</summary>
    public static double? RayTri(Point3D o, Vector3D d, Point3D a, Point3D b, Point3D c)
    {
        var e1 = b - a; var e2 = c - a;
        var p = Vector3D.CrossProduct(d, e2);
        double det = Vector3D.DotProduct(e1, p);
        if (Math.Abs(det) < 1e-14) return null;
        double inv = 1 / det;
        var s = o - a;
        double u = Vector3D.DotProduct(s, p) * inv;
        if (u < -1e-9 || u > 1 + 1e-9) return null;
        var q = Vector3D.CrossProduct(s, e1);
        double v = Vector3D.DotProduct(d, q) * inv;
        if (v < -1e-9 || u + v > 1 + 1e-9) return null;
        return Vector3D.DotProduct(e2, q) * inv;
    }

    /// <summary>Всички пресичания на лъча с тялото (t &gt; tmin), подредени.</summary>
    public static List<double> RayHits(IEnumerable<Csg.Poly> polys, Point3D o, Vector3D d, double tmin = 1e-6)
    {
        var l = new List<double>();
        foreach (var (a, b, c) in Tris(polys))
            if (RayTri(o, d, a, b, c) is double t && t > tmin) l.Add(t);
        l.Sort();
        return l;
    }

    /// <summary>Точката вътре в затвореното тяло ли е (четност на пресичанията).</summary>
    public static bool Inside(IEnumerable<Csg.Poly> polys, Point3D p)
    {
        // „неудобна“ посока, за да не минава лъчът точно през ръбове
        var d = new Vector3D(0.5772, 0.5781, 0.5766);
        d.Normalize();
        var hits = RayHits(polys, p, d, 1e-9);
        int n = 0;
        for (int i = 0; i < hits.Count; i++)
            if (i == 0 || hits[i] - hits[i - 1] > 1e-9) n++;
        return n % 2 == 1;
    }

    /// <summary>Равнинна ли е стената (нормалите във върховете съвпадат с нормалата на равнината).</summary>
    public static bool IsFlat(Csg.Poly p)
    {
        foreach (var v in p.V)
        {
            if (v.N.LengthSquared < 1e-18) continue;
            var n = v.N; n.Normalize();
            if (Vector3D.DotProduct(n, p.Plane.Normal) < 0.9995) return false;
        }
        return true;
    }

    /// <summary>Точката лежи ли върху равнинна стена на тялото с нормала n (в допуск tol).</summary>
    public static bool OnFace(IEnumerable<Csg.Poly> polys, Point3D pt, Vector3D n, double tol = 1e-3)
    {
        foreach (var p in polys)
        {
            if (Vector3D.DotProduct(p.Plane.Normal, n) < 0.9999) continue;
            if (Math.Abs(Vector3D.DotProduct(p.Plane.Normal, (Vector3D)pt) - p.Plane.W) > tol) continue;
            if (InConvex(p, pt, tol)) return true;
        }
        return false;
    }

    /// <summary>Точка в изпъкнал многоъгълник (в неговата равнина).</summary>
    public static bool InConvex(Csg.Poly p, Point3D pt, double tol = 1e-6)
    {
        var n = p.Plane.Normal;
        int cnt = p.V.Count;
        for (int i = 0; i < cnt; i++)
        {
            var a = p.V[i].P; var b = p.V[(i + 1) % cnt].P;
            var e = b - a;
            double len = e.Length;
            if (len < 1e-12) continue;
            var inward = Vector3D.CrossProduct(n, e) / len;
            if (Vector3D.DotProduct(pt - a, inward) < -tol) return false;
        }
        return true;
    }

    /// <summary>Затворено тяло от триъгълници. Ако обемът излезе отрицателен, всички се обръщат.</summary>
    public static List<Csg.Poly> FromTriangles(List<(Point3D A, Point3D B, Point3D C)> tris,
        List<(Vector3D A, Vector3D B, Vector3D C)>? normals = null)
    {
        double vol = MeshOps.Volume(tris);
        bool flip = vol < 0;
        var res = new List<Csg.Poly>(tris.Count);
        for (int i = 0; i < tris.Count; i++)
        {
            var (a, b, c) = tris[i];
            (Vector3D na, Vector3D nb, Vector3D nc) = normals != null ? normals[i] : default;
            if (flip) { (b, c) = (c, b); (nb, nc) = (nc, nb); na = -na; nb = -nb; nc = -nc; }
            if (Csg.Plane.From(a, b, c) is not Csg.Plane pl) continue;
            Vector3D Fix(Vector3D n) => n.LengthSquared < 1e-18 || Vector3D.DotProduct(n, pl.Normal) < 0.2 ? pl.Normal : n;
            res.Add(new Csg.Poly(new List<Csg.Vtx> { new(a, Fix(na)), new(b, Fix(nb)), new(c, Fix(nc)) }, pl));
        }
        return res;
    }

    /// <summary>Многоъгълник, отместен навътре с d (CCW контур; при CW — навън). Null при изродяване.</summary>
    public static List<Point>? Inset(IList<Point> loop, double d)
    {
        int n = loop.Count;
        if (n < 3) return null;
        var res = new List<Point>(n);
        for (int i = 0; i < n; i++)
        {
            var p0 = loop[(i - 1 + n) % n]; var p1 = loop[i]; var p2 = loop[(i + 1) % n];
            var e1 = Geo.Unit(p1 - p0); var e2 = Geo.Unit(p2 - p1);
            var n1 = new Vector(-e1.Y, e1.X); var n2 = new Vector(-e2.Y, e2.X);
            double k = 1 + n1 * n2;
            var off = k < 0.05 ? n2 * d : (n1 + n2) * (d / k);
            res.Add(p1 + off);
        }
        double a0 = Geo.SignedArea(loop.ToList()), a1 = Geo.SignedArea(res);
        if (Math.Sign(a0) != Math.Sign(a1) || Math.Abs(a1) < 1e-9) return null;
        // проверка за самопресичане (грубо: никой нов ръб не пресича друг)
        for (int i = 0; i < n; i++)
            for (int j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;
                if (SegX(res[i], res[(i + 1) % n], res[j], res[(j + 1) % n])) return null;
            }
        return res;
    }

    static bool SegX(Point a, Point b, Point c, Point d)
    {
        double d1 = Geo.Cross(b - a, c - a), d2 = Geo.Cross(b - a, d - a);
        double d3 = Geo.Cross(d - c, a - c), d4 = Geo.Cross(d - c, b - c);
        return (d1 > 1e-9 && d2 < -1e-9 || d1 < -1e-9 && d2 > 1e-9) && (d3 > 1e-9 && d4 < -1e-9 || d3 < -1e-9 && d4 > 1e-9);
    }
}
