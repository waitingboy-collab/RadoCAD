using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// 0.72: слети, извадени и сечени тела от призми с успоредни оси (кутия, цилиндър, екструзия, и вложени сливания
/// от тях) — по слоеве по общата ос: във всеки слой точната булева операция на сеченията им. Така минават и
/// застъпени тела с различни височини, прорези през ръба, джобове от няколко тела и т.н.
/// </summary>
public static partial class StepModel
{
    /// <summary>Тяло като слоеве по оста: Z[i]..Z[i + 1] — областта R[i] (в рамката на оста).</summary>
    sealed class Stack
    {
        public List<double> Z = new();
        public List<List<List<LoopSeg>>> R = new();

        public List<List<LoopSeg>> At(double z)
        {
            for (int i = 0; i < R.Count; i++) if (Z[i] < z && z < Z[i + 1]) return R[i];
            return new();
        }
    }

    static ExactRegion.Op RegionOp(Csg.Op op) => op switch
    {
        Csg.Op.Union => ExactRegion.Op.Union,
        Csg.Op.Subtract => ExactRegion.Op.Difference,
        _ => ExactRegion.Op.Intersect,
    };

    static Stack Combine(Stack a, Stack b, ExactRegion.Op op)
    {
        var zs = new List<double>();
        foreach (var z in a.Z.Concat(b.Z).OrderBy(z => z)) if (zs.Count == 0 || z - zs[^1] > 1e-9) zs.Add(z);
        var res = new Stack();
        for (int i = 0; i + 1 < zs.Count; i++)
        {
            double m = (zs[i] + zs[i + 1]) / 2;
            res.R.Add(ExactRegion.Bool(a.At(m), b.At(m), op));
        }
        res.Z = zs;
        // празните слоеве в краищата — навън
        while (res.R.Count > 0 && res.R[0].Count == 0) { res.R.RemoveAt(0); res.Z.RemoveAt(0); }
        while (res.R.Count > 0 && res.R[^1].Count == 0) { res.R.RemoveAt(res.R.Count - 1); res.Z.RemoveAt(res.Z.Count - 1); }
        if (res.R.Count == 0) res.Z.Clear();
        return res;
    }

    /// <summary>Сечението на призмата в собствените ѝ координати (точни окръжности и дъги).</summary>
    static List<List<LoopSeg>> RegionOf(Solid3D s, PrismCand c)
    {
        if (s is CylinderSolid cyl) return ExactRegion.Circle(new Point(0, 0), cyl.Radius);
        var o = new List<Point>(c.Outer); if (Geo.SignedArea(o) < 0) o.Reverse();
        var res = new List<List<LoopSeg>> { Segments(o) };
        foreach (var h in c.Holes)
        {
            var l = new List<Point>(h); if (Geo.SignedArea(l) > 0) l.Reverse();
            res.Add(Segments(l));
        }
        return res;
    }

    /// <summary>Тялото като слоеве по оста dir (в рамката с обратна Finv), или null — не е от призми по тази ос.</summary>
    static Stack? StackOf(Solid3D s, Frame3D parent, Frame3D finv, Vector3D dir)
    {
        if (s is MeshSolid { Operands.Count: >= 2 } ms)
        {
            var fr = parent.Compose(Frame3D.From(ms.GetTransform()));
            Stack? acc = null;
            foreach (var o in ms.Operands)
            {
                var st = StackOf(o, fr, finv, dir);
                if (st == null) return null;
                acc = acc == null ? st : Combine(acc, st, RegionOp(ms.Op));
            }
            return acc;
        }
        foreach (var c in PrismsOf(s, parent))
        {
            var z = c.Frame.Rotate(new Vector3D(0, 0, 1)); z.Normalize();
            double dz = Vector3D.DotProduct(z, dir);
            if (Math.Abs(Math.Abs(dz) - 1) > 1e-9) continue;
            var m = finv.Compose(c.Frame);
            double z0 = m.Transform(new Point3D()).Z;
            if (dz < 0) z0 -= c.H;
            Point Map(Point p) { var q = m.Transform(new Point3D(p.X, p.Y, 0)); return new Point(q.X, q.Y); }
            var region = RegionOf(s, c).Select(l =>
            {
                var r = l.Select(g => dz > 0
                    ? g with { A = Map(g.A), B = Map(g.B), C = Map(g.C) }
                    : g with { A = Map(g.B), B = Map(g.A), C = Map(g.C) }).ToList();   // огледално — контурът се обръща
                if (dz < 0) r.Reverse();
                return r;
            }).ToList();
            return new Stack { Z = { z0, z0 + c.H }, R = { region } };
        }
        return null;
    }

    /// <summary>Листата (самите призми и другите тела) на вложените сливания.</summary>
    static IEnumerable<(Solid3D S, Frame3D Parent)> Leaves(Solid3D s, Frame3D parent)
    {
        if (s is MeshSolid { Operands.Count: >= 2 } ms)
        {
            var fr = parent.Compose(Frame3D.From(ms.GetTransform()));
            foreach (var o in ms.Operands)
                foreach (var l in Leaves(o, fr)) yield return l;
        }
        else yield return (s, parent);
    }

    /// <summary>Слятото/извадено/сеченото тяло по слоеве (в координатите на ms), или null — частите не са призми с обща ос.</summary>
    static BrepSolid? Stacked(MeshSolid ms)
    {
        var leaves = ms.Operands!.SelectMany(o => Leaves(o, Frame3D.Identity)).ToList();
        var dirs = new List<Vector3D>();
        foreach (var (s, p) in leaves)
            foreach (var c in PrismsOf(s, p))
            {
                var z = c.Frame.Rotate(new Vector3D(0, 0, 1)); z.Normalize();
                if (!dirs.Any(d => Vector3D.CrossProduct(d, z).Length < 1e-9)) dirs.Add(z);
            }
        foreach (var dir in dirs)
        {
            var x = Frame3D.AnyPerpendicular(dir); x.Normalize();
            var frame = PolyUtil.Basis(x, Vector3D.CrossProduct(dir, x), dir, new Point3D());
            var finv = frame.Inverse();
            Stack? acc = null;
            bool ok = true;
            foreach (var o in ms.Operands!)
            {
                var st = StackOf(o, Frame3D.Identity, finv, dir);
                if (st == null) { ok = false; break; }
                acc = acc == null ? st : Combine(acc, st, RegionOp(ms.Op));
            }
            if (!ok || acc == null) continue;
            if (acc.R.Count == 0) throw new StepUnsupportedException("Резултатът е празен — не остава материал.");
            if (acc.R.Any(r => r.Count == 0))
                throw new StepUnsupportedException("Телата не се допират — резултатът е от няколко отделни тела; в STEP се изнася едно тяло.");
            var solid = Layered(acc.Z, acc.R, ms.Name);
            solid.Transform(frame);
            solid.Orient();
            if (Components(solid) > 1)
                throw new StepUnsupportedException("Телата не се допират — резултатът е от няколко отделни тела; в STEP се изнася едно тяло.");
            return solid;
        }
        return null;
    }

    /// <summary>Броят свързани части на тялото (лица със общ ръб са в една).</summary>
    static int Components(BrepSolid s)
    {
        static string K(Point3D p) => $"{Math.Round(p.X * 1e5)},{Math.Round(p.Y * 1e5)},{Math.Round(p.Z * 1e5)}";
        int n = s.Faces.Count;
        var up = Enumerable.Range(0, n).ToArray();
        int Find(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var owner = new Dictionary<string, int>();
        for (int i = 0; i < n; i++)
            foreach (var e in s.Faces[i].Loops.SelectMany(l => l))
            {
                string a = K(e.A), b = K(e.B), key = (string.CompareOrdinal(a, b) < 0 ? a + b : b + a) + K(e.At(0.5));
                if (owner.TryGetValue(key, out var j)) up[Find(i)] = Find(j);
                else owner[key] = i;
            }
        return Enumerable.Range(0, n).Select(Find).Distinct().Count();
    }
}
