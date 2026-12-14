using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Булеви операции върху затворени триъгълни мрежи чрез BSP дървета
/// (по алгоритъма на csg.js). Използва се за сливане (обединение) на 3D тела.
/// </summary>
public static class Csg
{
    const double Eps = 1e-5;
    const int Coplanar = 0, Front = 1, Back = 2, Spanning = 3;

    public readonly record struct Vtx(Point3D P, Vector3D N)
    {
        public Vtx Flip() => new(P, -N);
        public Vtx Lerp(Vtx o, double t)
            => new(P + (o.P - P) * t, N + (o.N - N) * t);
    }

    public readonly record struct Plane(Vector3D Normal, double W)
    {
        public Plane Flip() => new(-Normal, -W);

        public static Plane? From(Point3D a, Point3D b, Point3D c)
        {
            var n = Vector3D.CrossProduct(b - a, c - a);
            if (n.Length < 1e-12) return null;
            n.Normalize();
            return new Plane(n, Vector3D.DotProduct(n, (Vector3D)a));
        }

        public void Split(Poly poly, List<Poly> coFront, List<Poly> coBack, List<Poly> front, List<Poly> back)
        {
            int type = 0;
            var types = new int[poly.V.Count];
            for (int i = 0; i < poly.V.Count; i++)
            {
                double t = Vector3D.DotProduct(Normal, (Vector3D)poly.V[i].P) - W;
                int ty = t < -Eps ? Back : t > Eps ? Front : Coplanar;
                type |= ty;
                types[i] = ty;
            }
            switch (type)
            {
                case Coplanar:
                    (Vector3D.DotProduct(Normal, poly.Plane.Normal) > 0 ? coFront : coBack).Add(poly);
                    break;
                case Front: front.Add(poly); break;
                case Back: back.Add(poly); break;
                default:
                    var f = new List<Vtx>();
                    var b = new List<Vtx>();
                    int n = poly.V.Count;
                    for (int i = 0; i < n; i++)
                    {
                        int j = (i + 1) % n;
                        int ti = types[i], tj = types[j];
                        var vi = poly.V[i]; var vj = poly.V[j];
                        if (ti != Back) f.Add(vi);
                        if (ti != Front) b.Add(vi);
                        if ((ti | tj) == Spanning)
                        {
                            double t = (W - Vector3D.DotProduct(Normal, (Vector3D)vi.P)) /
                                       Vector3D.DotProduct(Normal, vj.P - vi.P);
                            var v = vi.Lerp(vj, t);
                            f.Add(v);
                            b.Add(v);
                        }
                    }
                    if (f.Count >= 3) front.Add(new Poly(f, poly.Plane));
                    if (b.Count >= 3) back.Add(new Poly(b, poly.Plane));
                    break;
            }
        }
    }

    /// <summary>Изпъкнал многоъгълник с равнина.</summary>
    public sealed class Poly
    {
        public List<Vtx> V;
        public Plane Plane;
        public Poly(List<Vtx> v, Plane plane) { V = v; Plane = plane; }

        public Poly Flipped()
        {
            var l = new List<Vtx>(V.Count);
            for (int i = V.Count - 1; i >= 0; i--) l.Add(V[i].Flip());
            return new Poly(l, Plane.Flip());
        }
    }

    sealed class Node
    {
        Plane? plane;
        Node? front, back;
        List<Poly> polys = new();

        public Node(List<Poly>? list = null) { if (list != null) Build(list); }

        public void Invert()
        {
            for (int i = 0; i < polys.Count; i++) polys[i] = polys[i].Flipped();
            if (plane is Plane p) plane = p.Flip();
            front?.Invert();
            back?.Invert();
            (front, back) = (back, front);
        }

        public List<Poly> ClipPolygons(List<Poly> list)
        {
            if (plane is not Plane p) return new List<Poly>(list);
            var f = new List<Poly>();
            var b = new List<Poly>();
            foreach (var poly in list) p.Split(poly, f, b, f, b);
            if (front != null) f = front.ClipPolygons(f);
            b = back != null ? back.ClipPolygons(b) : new List<Poly>();
            f.AddRange(b);
            return f;
        }

        public void ClipTo(Node bsp)
        {
            polys = bsp.ClipPolygons(polys);
            front?.ClipTo(bsp);
            back?.ClipTo(bsp);
        }

        public List<Poly> AllPolygons()
        {
            var l = new List<Poly>(polys);
            if (front != null) l.AddRange(front.AllPolygons());
            if (back != null) l.AddRange(back.AllPolygons());
            return l;
        }

        public void Build(List<Poly> list)
        {
            if (list.Count == 0) return;
            plane ??= list[0].Plane;
            var p = plane.Value;
            var f = new List<Poly>();
            var b = new List<Poly>();
            foreach (var poly in list) p.Split(poly, polys, polys, f, b);
            if (f.Count > 0) (front ??= new Node()).Build(f);
            if (b.Count > 0) (back ??= new Node()).Build(b);
        }
    }

    /// <summary>Мрежата на тялото в световни координати като списък от многоъгълници.</summary>
    public static List<Poly> FromSolid(Solid3D s)
    {
        var mesh = s.BuildMesh();
        var tr = s.GetTransform();
        var res = new List<Poly>();
        var idx = mesh.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            var a = tr.Transform(mesh.Positions[idx[i]]);
            var b = tr.Transform(mesh.Positions[idx[i + 1]]);
            var c = tr.Transform(mesh.Positions[idx[i + 2]]);
            if (Plane.From(a, b, c) is not Plane pl) continue;
            Vector3D N(int k) => mesh.Normals.Count > k ? tr.Transform(mesh.Normals[k]) : pl.Normal;
            res.Add(new Poly(new List<Vtx>
            {
                new(a, N(idx[i])), new(b, N(idx[i + 1])), new(c, N(idx[i + 2])),
            }, pl));
        }
        return res;
    }

    public static List<Poly> Union(List<Poly> a, List<Poly> b)
    {
        var na = new Node(a);
        var nb = new Node(b);
        na.ClipTo(nb);
        nb.ClipTo(na);
        nb.Invert();
        nb.ClipTo(na);
        nb.Invert();
        na.Build(nb.AllPolygons());
        return na.AllPolygons();
    }

    /// <summary>A минус B (по csg.js).</summary>
    public static List<Poly> Subtract(List<Poly> a, List<Poly> b)
    {
        var na = new Node(a);
        var nb = new Node(b);
        na.Invert();
        na.ClipTo(nb);
        nb.ClipTo(na);
        nb.Invert();
        nb.ClipTo(na);
        nb.Invert();
        na.Build(nb.AllPolygons());
        na.Invert();
        return na.AllPolygons();
    }

    /// <summary>Общата част на A и B (по csg.js).</summary>
    public static List<Poly> Intersect(List<Poly> a, List<Poly> b)
    {
        var na = new Node(a);
        var nb = new Node(b);
        na.Invert();
        nb.ClipTo(na);
        nb.Invert();
        na.ClipTo(nb);
        nb.ClipTo(na);
        na.Build(nb.AllPolygons());
        na.Invert();
        return na.AllPolygons();
    }

    public enum Op { Union, Subtract, Intersect }

    /// <summary>
    /// Слива телата в едно. Изпълнява се в нишка с голям стек, защото BSP дървото е рекурсивно.
    /// </summary>
    public static MeshSolid UnionSolids(IList<Solid3D> solids) => Combine(solids, Op.Union);

    /// <summary>Първото тяло минус всички останали.</summary>
    public static MeshSolid SubtractSolids(Solid3D target, IList<Solid3D> tools)
        => Combine(new[] { target }.Concat(tools).ToList(), Op.Subtract);

    /// <summary>Общата част на всички тела.</summary>
    public static MeshSolid IntersectSolids(IList<Solid3D> solids) => Combine(solids, Op.Intersect);

    /// <summary>Изпълнява действието в нишка с голям стек (BSP дървото е рекурсивно). Грешката се предава нататък.</summary>
    public static void RunWithBigStack(Action action)
    {
        Exception? error = null;
        var th = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        }, 256 * 1024 * 1024);
        th.Start();
        th.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    static MeshSolid Combine(IList<Solid3D> solids, Op op)
    {
        List<Poly>? result = null;
        string what = op switch { Op.Subtract => "Изваждането", Op.Intersect => "Сечението", _ => "Сливането" };
        try
        {
            RunWithBigStack(() =>
            {
                var acc = FromSolid(solids[0]);
                for (int i = 1; i < solids.Count; i++)
                {
                    var b = FromSolid(solids[i]);
                    acc = op switch { Op.Subtract => Subtract(acc, b), Op.Intersect => Intersect(acc, b), _ => Union(acc, b) };
                }
                result = acc;
            });
        }
        catch (Exception ex) { throw new InvalidOperationException($"{what} не успя: " + ex.Message, ex); }
        if (result!.Count == 0) throw new InvalidOperationException($"{what} дава празно тяло — телата не се застъпват.");
        var ms = MeshSolid.FromPolygons(result!);
        // 0.67: пазим телата (в координатите на новото тяло), за да може STEP да го построи точно
        ms.Op = op;
        ms.Operands = solids.Select(s =>
        {
            var c = CadDocument.Clone(s);
            c.X -= ms.X; c.Y -= ms.Y; c.Z -= ms.Z;
            c.Selected = false;
            return c;
        }).ToList();
        return ms;
    }
}
