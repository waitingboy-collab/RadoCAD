using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// 0.70: точни булеви операции с плоски области от отсечки и дъги. Областта е списък от затворени контури
/// (LoopSeg): външните — обратно на часовника, отворите — по часовника (материалът е вляво от посоката).
/// Пресичанията (права–права, права–окръжност, окръжност–окръжност) се смятат точно, частите се избират
/// по това дали средата им е вътре в другата област, после се свързват отново в контури.
/// </summary>
public static class ExactRegion
{
    public enum Op { Union, Intersect, Difference }

    /// <summary>Две точки по-близо от това (мм) са една.</summary>
    internal const double PTol = 1e-7;

    public static List<List<LoopSeg>> Rect(double x0, double y0, double x1, double y1) => new()
    {
        new() { new(new(x0, y0), new(x1, y0)), new(new(x1, y0), new(x1, y1)), new(new(x1, y1), new(x0, y1)), new(new(x0, y1), new(x0, y0)) },
    };

    /// <summary>Многоъгълник (обратно на часовника), без повторени точки.</summary>
    public static List<List<LoopSeg>> Polygon(IEnumerable<Point> pts)
    {
        var p = new List<Point>();
        foreach (var q in pts) if (p.Count == 0 || Geo.Dist(p[^1], q) > PTol) p.Add(q);
        if (p.Count > 1 && Geo.Dist(p[0], p[^1]) <= PTol) p.RemoveAt(p.Count - 1);
        if (Geo.SignedArea(p) < 0) p.Reverse();
        return new() { p.Select((q, i) => new LoopSeg(q, p[(i + 1) % p.Count])).ToList() };
    }

    /// <summary>Окръжност като две половини (обратно на часовника).</summary>
    public static List<List<LoopSeg>> Circle(Point c, double r)
    {
        var a = new Point(c.X + r, c.Y); var b = new Point(c.X - r, c.Y);
        return new() { new() { new(a, b, true, c, true), new(b, a, true, c, true) } };
    }

    /// <summary>Отделни (непресичащи се) кръгове.</summary>
    public static List<List<LoopSeg>> Circles(IEnumerable<Point> cs, double r) => cs.SelectMany(c => Circle(c, r)).ToList();

    public static List<List<LoopSeg>> Union(List<List<LoopSeg>> a, List<List<LoopSeg>> b) => Bool(a, b, Op.Union);
    public static List<List<LoopSeg>> Minus(List<List<LoopSeg>> a, List<List<LoopSeg>> b) => Bool(a, b, Op.Difference);

    // ───────────── Геометрия на една част ─────────────

    static double Ang(Point p, Point c) => Math.Atan2(p.Y - c.Y, p.X - c.X);

    internal static double Sweep(LoopSeg s)
    {
        double d = s.Ccw ? Ang(s.B, s.C) - Ang(s.A, s.C) : Ang(s.A, s.C) - Ang(s.B, s.C);
        while (d <= 1e-12) d += 2 * Math.PI;
        while (d > 2 * Math.PI) d -= 2 * Math.PI;
        return d;
    }

    internal static double Radius(LoopSeg s) => Geo.Dist(s.A, s.C);

    /// <summary>Правоъгълникът около частта (дъгата — с крайните си точки по осите), разширен с e.</summary>
    internal static (double X0, double Y0, double X1, double Y1) Box(LoopSeg s, double e)
    {
        double x0 = Math.Min(s.A.X, s.B.X), x1 = Math.Max(s.A.X, s.B.X), y0 = Math.Min(s.A.Y, s.B.Y), y1 = Math.Max(s.A.Y, s.B.Y);
        if (s.Arc)
        {
            double r = Radius(s);
            foreach (var d in new[] { new Vector(1, 0), new Vector(0, 1), new Vector(-1, 0), new Vector(0, -1) })
            {
                var p = s.C + d * r;
                double t = Param(s, p);
                if (t <= 0 || t >= 1) continue;
                x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y);
            }
        }
        return (x0 - e, y0 - e, x1 + e, y1 + e);
    }
    static double Length(LoopSeg s) => s.Arc ? Radius(s) * Sweep(s) : Geo.Dist(s.A, s.B);

    public static Point At(LoopSeg s, double t)
    {
        if (!s.Arc) return s.A + (s.B - s.A) * t;
        double a = Ang(s.A, s.C) + (s.Ccw ? 1 : -1) * Sweep(s) * t, r = Radius(s);
        return new Point(s.C.X + r * Math.Cos(a), s.C.Y + r * Math.Sin(a));
    }

    /// <summary>Посоката на движение в точката с параметър t.</summary>
    static Vector Tangent(LoopSeg s, double t)
    {
        if (!s.Arc) { var d = s.B - s.A; d.Normalize(); return d; }
        var rv = At(s, t) - s.C; rv.Normalize();
        return s.Ccw ? new Vector(-rv.Y, rv.X) : new Vector(rv.Y, -rv.X);
    }

    /// <summary>Параметърът (0 в A, 1 в B) на точка от кривата на частта; извън дъгата — отрицателен близо до A, > 1 близо до B.</summary>
    internal static double Param(LoopSeg s, Point p)
    {
        if (!s.Arc) { var d = s.B - s.A; return (p - s.A) * d / d.LengthSquared; }
        double d2 = s.Ccw ? Ang(p, s.C) - Ang(s.A, s.C) : Ang(s.A, s.C) - Ang(p, s.C);
        while (d2 < 0) d2 += 2 * Math.PI;
        while (d2 >= 2 * Math.PI) d2 -= 2 * Math.PI;
        double sw = Sweep(s);
        if (d2 > sw && 2 * Math.PI - d2 < d2 - sw) d2 -= 2 * Math.PI;
        return d2 / sw;
    }

    static bool InRange(LoopSeg s, Point p)
    {
        double t = Param(s, p), len = Length(s);
        return t * len >= -PTol && (t - 1) * len <= PTol;
    }

    /// <summary>Лежи ли точката строго вътре в частта (не в краищата ѝ).</summary>
    internal static bool Inner(LoopSeg s, Point p)
    {
        double off = s.Arc ? Math.Abs(Geo.Dist(p, s.C) - Radius(s)) : Math.Abs(Vector.CrossProduct(s.B - s.A, p - s.A)) / Geo.Dist(s.A, s.B);
        if (off > PTol) return false;
        double t = Param(s, p), len = Length(s);
        return t * len > PTol && (1 - t) * len > PTol;
    }

    // ───────────── Пресичания ─────────────

    static List<Point> Cross(LoopSeg s, LoopSeg u)
    {
        var raw = new List<Point>();
        if (!s.Arc && !u.Arc) LineLine(s, u, raw);
        else if (!s.Arc) LineCircle(s, u.C, Radius(u), raw);
        else if (!u.Arc) LineCircle(u, s.C, Radius(s), raw);
        else CircleCircle(s, u, raw);
        return raw.Where(p => InRange(s, p) && InRange(u, p)).ToList();
    }

    static void LineLine(LoopSeg s, LoopSeg u, List<Point> res)
    {
        var d1 = s.B - s.A; var d2 = u.B - u.A;
        double den = Vector.CrossProduct(d1, d2);
        if (Math.Abs(den) < 1e-12 * d1.Length * d2.Length)
        {
            if (Math.Abs(Vector.CrossProduct(d1, u.A - s.A)) / d1.Length < PTol) res.AddRange(new[] { s.A, s.B, u.A, u.B });
            return;
        }
        res.Add(s.A + d1 * (Vector.CrossProduct(u.A - s.A, d2) / den));
    }

    static void LineCircle(LoopSeg s, Point c, double r, List<Point> res)
    {
        var d = s.B - s.A; d.Normalize();
        var f = s.A + d * ((c - s.A) * d);
        double h = Geo.Dist(c, f);
        if (h > r + 1e-9) return;
        if (h > r - 1e-9) { res.Add(f); return; }
        double w = Math.Sqrt(r * r - h * h);
        res.Add(f + d * w); res.Add(f - d * w);
    }

    static void CircleCircle(LoopSeg s, LoopSeg u, List<Point> res)
    {
        double r1 = Radius(s), r2 = Radius(u), dd = Geo.Dist(s.C, u.C);
        if (dd < 1e-9)
        {
            if (Math.Abs(r1 - r2) < 1e-9) res.AddRange(new[] { s.A, s.B, u.A, u.B });
            return;
        }
        if (dd > r1 + r2 + 1e-9 || dd < Math.Abs(r1 - r2) - 1e-9) return;
        double a = (r1 * r1 - r2 * r2 + dd * dd) / (2 * dd), h2 = r1 * r1 - a * a;
        var e = (u.C - s.C) / dd;
        var p = s.C + e * a;
        if (h2 <= 1e-18) { res.Add(p); return; }
        double h = Math.Sqrt(h2);
        var n = new Vector(-e.Y, e.X);
        res.Add(p + n * h); res.Add(p - n * h);
    }

    /// <summary>Точки в рамките на допуска се сливат в една (първата).</summary>
    internal sealed class Pool
    {
        // мрежа от клетки 1e-6 (> PTol): търси се в клетката на точката и в съседните — без обхождане на всички точки
        const double Cell = 1e-6;
        readonly Dictionary<(long, long), List<Point>> grid = new();
        public Point Get(Point p)
        {
            long cx = (long)Math.Floor(p.X / Cell), cy = (long)Math.Floor(p.Y / Cell);
            Point? best = null; int order = int.MaxValue;
            for (long i = cx - 1; i <= cx + 1; i++)
                for (long j = cy - 1; j <= cy + 1; j++)
                    if (grid.TryGetValue((i, j), out var l))
                        foreach (var q in l)
                            if (Math.Abs(q.X - p.X) < PTol && Math.Abs(q.Y - p.Y) < PTol && seq[q] < order) { best = q; order = seq[q]; }
            if (best is { } b) return b;
            if (!grid.TryGetValue((cx, cy), out var cell)) grid[(cx, cy)] = cell = new();
            cell.Add(p);
            seq[p] = seq.Count;
            return p;
        }
        readonly Dictionary<Point, int> seq = new();
        public LoopSeg Get(LoopSeg s) => s with { A = Get(s.A), B = Get(s.B) };
        public List<List<LoopSeg>> Get(List<List<LoopSeg>> r) => r.Select(l => l.Select(Get).ToList()).ToList();
    }

    static List<LoopSeg> Split(LoopSeg s, IEnumerable<Point> pts, Pool pool)
    {
        var a = pool.Get(s.A); var b = pool.Get(s.B);
        var inner = pts.Select(pool.Get).Where(p => p != a && p != b).Distinct()
                       .Select(p => (P: p, T: Param(s, p))).Where(x => x.T > 0 && x.T < 1).OrderBy(x => x.T).Select(x => x.P);
        var res = new List<LoopSeg>();
        var cur = a;
        foreach (var p in inner.Append(b))
        {
            if (p != cur) res.Add(s with { A = cur, B = p });
            cur = p;
        }
        return res;
    }

    // ───────────── Булева операция ─────────────

    enum Where { In, Out, Same, Opposite }

    public static List<List<LoopSeg>> Bool(List<List<LoopSeg>> a, List<List<LoopSeg>> b, Op op)
    {
        var pool = new Pool();
        var sa = a.SelectMany(l => l).ToList();
        var sb = b.SelectMany(l => l).ToList();
        foreach (var s in sa.Concat(sb)) { pool.Get(s.A); pool.Get(s.B); }
        var cutA = sa.Select(_ => new List<Point>()).ToList();
        var cutB = sb.Select(_ => new List<Point>()).ToList();
        for (int i = 0; i < sa.Count; i++)
            for (int j = 0; j < sb.Count; j++)
                foreach (var p in Cross(sa[i], sb[j])) { cutA[i].Add(p); cutB[j].Add(p); }
        var pa = sa.SelectMany((s, i) => Split(s, cutA[i], pool)).ToList();
        var pb = sb.SelectMany((s, j) => Split(s, cutB[j], pool)).ToList();

        var keep = new List<LoopSeg>();
        foreach (var s in pa)
        {
            var w = Classify(s, pb, b);
            if (op switch
            {
                Op.Union => w is Where.Out or Where.Same,
                Op.Intersect => w is Where.In or Where.Same,
                _ => w is Where.Out or Where.Opposite,
            }) keep.Add(s);
        }
        foreach (var s in pb)
        {
            var w = Classify(s, pa, a);
            if (op == Op.Union && w == Where.Out) keep.Add(s);
            else if (op == Op.Intersect && w == Where.In) keep.Add(s);
            else if (op == Op.Difference && w == Where.In) keep.Add(Reverse(s));
        }
        return Link(keep);
    }

    static LoopSeg Reverse(LoopSeg s) => s with { A = s.B, B = s.A, Ccw = !s.Ccw };

    static Where Classify(LoopSeg s, List<LoopSeg> other, List<List<LoopSeg>> region)
    {
        var m = At(s, 0.5);
        foreach (var u in other)
            if (u.Arc == s.Arc && ((u.A == s.A && u.B == s.B) || (u.A == s.B && u.B == s.A)) && Geo.Dist(At(u, 0.5), m) < 10 * PTol)
                return u.A == s.A ? Where.Same : Where.Opposite;
        return Inside(region, m) ? Where.In : Where.Out;
    }

    /// <summary>Точката вътре в областта ли е (четност на пресичанията по лъч в „неудобна“ посока).</summary>
    public static bool Inside(List<List<LoopSeg>> region, Point p)
    {
        var d = new Vector(Math.Cos(0.6180339887), Math.Sin(0.6180339887));
        int n = 0;
        foreach (var s in region.SelectMany(l => l))
        {
            if (!s.Arc)
            {
                var e = s.B - s.A;
                double den = Vector.CrossProduct(d, e);
                if (Math.Abs(den) < 1e-15) continue;
                var w = s.A - p;
                double t = Vector.CrossProduct(w, e) / den, u = Vector.CrossProduct(w, d) / den;
                if (t > 0 && u >= 0 && u < 1) n++;
            }
            else
            {
                var f = p - s.C;
                double r = Radius(s), bq = f * d, disc = bq * bq - (f * f - r * r);
                if (disc <= 0) continue;
                double sq = Math.Sqrt(disc);
                foreach (var t in new[] { -bq - sq, -bq + sq })
                    if (t > 0) { double u = Param(s, p + d * t); if (u >= 0 && u < 1) n++; }
            }
        }
        return n % 2 == 1;
    }

    /// <summary>Свързва избраните части в затворени контури; при няколко продължения от един връх взема
    /// най-острия завой наляво (така областите, допрени в точка, остават отделни).</summary>
    static List<List<LoopSeg>> Link(List<LoopSeg> segs)
    {
        var used = new bool[segs.Count];
        var from = new Dictionary<Point, List<int>>();
        for (int j = 0; j < segs.Count; j++) { if (!from.TryGetValue(segs[j].A, out var l)) from[segs[j].A] = l = new(); l.Add(j); }
        var res = new List<List<LoopSeg>>();
        for (int i0 = 0; i0 < segs.Count; i0++)
        {
            if (used[i0]) continue;
            var loop = new List<LoopSeg>();
            int i = i0;
            while (true)
            {
                used[i] = true;
                loop.Add(segs[i]);
                var end = segs[i].B;
                if (end == loop[0].A) break;
                var back = -Tangent(segs[i], 1);
                int best = -1; double bestA = double.MaxValue;
                foreach (int j in from.GetValueOrDefault(end) ?? new())
                {
                    if (used[j]) continue;
                    var t = Tangent(segs[j], 0);
                    double ang = -Math.Atan2(Vector.CrossProduct(back, t), back * t);
                    if (ang <= 1e-12) ang += 2 * Math.PI;
                    if (ang < bestA) { bestA = ang; best = j; }
                }
                if (best < 0) throw new StepUnsupportedException("Контурът след булевата операция не се затваря.");
                i = best;
            }
            Simplify(loop);
            if (Math.Abs(Area(loop)) > 1e-10) res.Add(loop);
        }
        return res;
    }

    /// <summary>Слива съседни части по една права или по една окръжност (пълната окръжност остава от две части).</summary>
    static void Simplify(List<LoopSeg> l)
    {
        bool changed = true;
        while (changed && l.Count > 2)
        {
            changed = false;
            for (int i = 0; i < l.Count && l.Count > 2; i++)
            {
                var s = l[i]; int j = (i + 1) % l.Count; var u = l[j];
                bool merge;
                if (!s.Arc && !u.Arc)
                {
                    var d1 = s.B - s.A; var d2 = u.B - u.A;
                    merge = Math.Abs(Vector.CrossProduct(d1, d2)) < 1e-12 * d1.Length * d2.Length && d1 * d2 > 0;
                }
                else merge = s.Arc && u.Arc && s.Ccw == u.Ccw && Geo.Dist(s.C, u.C) < PTol && Math.Abs(Radius(s) - Radius(u)) < PTol
                             && Sweep(s) + Sweep(u) < 2 * Math.PI - 1e-6;
                if (!merge) continue;
                l[i] = s with { B = u.B };
                l.RemoveAt(j);
                changed = true;
                break;
            }
        }
    }

    /// <summary>Лицето на контура със знак (+ обратно на часовника); дъгите — точно.</summary>
    public static double Area(List<LoopSeg> l)
    {
        double a = 0;
        foreach (var s in l)
        {
            a += (s.A.X * s.B.Y - s.B.X * s.A.Y) / 2;
            if (s.Arc)
            {
                double r = Radius(s), th = Sweep(s);
                a += (s.Ccw ? 1 : -1) * r * r / 2 * (th - Math.Sin(th));
            }
        }
        return a;
    }

    public static double Area(List<List<LoopSeg>> region) => region.Sum(Area);

    /// <summary>Областта по лица: всеки външен контур с отворите в него.</summary>
    public static List<(List<LoopSeg> Outer, List<List<LoopSeg>> Holes)> Faces(List<List<LoopSeg>> region)
    {
        var outers = region.Where(l => Area(l) > 0).OrderBy(Area).ToList();
        var res = outers.Select(o => (Outer: o, Holes: new List<List<LoopSeg>>())).ToList();
        foreach (var h in region.Where(l => Area(l) < 0))
        {
            var p = At(h[0], 0.5);
            int k = res.FindIndex(f => Inside(new() { f.Outer }, p));
            if (k < 0) throw new StepUnsupportedException("Отвор в областта е извън всички външни контури.");
            res[k].Holes.Add(h);
        }
        return res;
    }
}

public static partial class StepModel
{
    /// <summary>
    /// 0.70: тяло от слоеве по Z (в координатите на шаблона): слой k е областта regions[k] между z[k] и z[k + 1].
    /// Стените са равнини и цилиндри (еднаквите части на съседни слоеве са една стена), хоризонталните лица са
    /// разликите на съседните слоеве (отгоре — гледат нагоре, отдолу — надолу).
    /// </summary>
    public static BrepSolid Layered(IReadOnlyList<double> z, IReadOnlyList<List<List<LoopSeg>>> regions, string name = "")
    {
        int n = regions.Count;
        if (z.Count != n + 1) throw new ArgumentException("z");
        var pool = new ExactRegion.Pool();
        var R = regions.Select(pool.Get).ToList();
        var empty = new List<List<LoopSeg>>();
        var zw = new Vector3D(0, 0, 1);
        Point3D P3(Point q, double h) => new(q.X, q.Y, h);
        BHalfEdge E(LoopSeg s, double h) => s.Arc
            ? new BHalfEdge(P3(s.A, h), P3(s.B, h), true, P3(s.C, h), s.Ccw ? zw : -zw, ExactRegion.Radius(s))
            : new BHalfEdge(P3(s.A, h), P3(s.B, h));

        // върховете на всяко ниво: краищата на контурите отдолу, отгоре и на хоризонталните лица
        var V = new List<Point[]>();   // подредени по X — за бързо търсене в ивица
        var flats = new List<(int K, List<List<LoopSeg>> Region, bool Up)>();
        for (int k = 0; k <= n; k++)
        {
            var below = k > 0 ? R[k - 1] : empty;
            var above = k < n ? R[k] : empty;
            var up = pool.Get(ExactRegion.Minus(below, above));
            var down = pool.Get(ExactRegion.Minus(above, below));
            V.Add(new[] { below, above, up, down }.SelectMany(r => r).SelectMany(l => l).SelectMany(s => new[] { s.A, s.B }).Distinct().OrderBy(p => p.X).ToArray());
            flats.Add((k, up, true));
            flats.Add((k, down, false));
        }
        IEnumerable<LoopSeg> At(LoopSeg s, int k)
        {
            var (x0, y0, x1, y1) = ExactRegion.Box(s, 10 * ExactRegion.PTol);
            var vk = V[k];
            int lo = 0, hi = vk.Length;
            while (lo < hi) { int mid = (lo + hi) / 2; if (vk[mid].X < x0) lo = mid + 1; else hi = mid; }
            var pts = vk.Skip(lo).TakeWhile(p => p.X <= x1).Where(p => p.Y >= y0 && p.Y <= y1 && p != s.A && p != s.B && ExactRegion.Inner(s, p)).OrderBy(p => ExactRegion.Param(s, p)).ToList();
            var cur = s.A;
            foreach (var p in pts.Append(s.B)) { yield return s with { A = cur, B = p }; cur = p; }
        }

        var solid = new BrepSolid { Name = name };
        foreach (var (k, reg, up) in flats)
            foreach (var (outer, holes) in ExactRegion.Faces(reg))
            {
                var nz = up ? zw : -zw;
                var f = new BFace { S = new BSurf(BSurfKind.Plane, new Point3D(0, 0, z[k]), nz), MeanN = nz };
                foreach (var l in holes.Prepend(outer)) f.Loops.Add(l.SelectMany(s => At(s, k)).Select(s => E(s, z[k])).ToList());
                solid.Faces.Add(f);
            }

        // стени: една част на контура в няколко поредни слоя е една стена
        static bool Same(LoopSeg a, LoopSeg b) => a.A == b.A && a.B == b.B && a.Arc == b.Arc && (!a.Arc || (a.Ccw == b.Ccw && Geo.Dist(a.C, b.C) < ExactRegion.PTol));
        var cols = new List<(LoopSeg S, int K0, int K1)>();
        var open = new List<(LoopSeg S, int K0)>();
        for (int k = 0; k < n; k++)
        {
            var next = new List<(LoopSeg S, int K0)>();
            foreach (var s in R[k].SelectMany(l => l))
            {
                int i = open.FindIndex(o => Same(o.S, s));
                if (i >= 0) { next.Add((s, open[i].K0)); open.RemoveAt(i); }
                else next.Add((s, k));
            }
            cols.AddRange(open.Select(o => (o.S, o.K0, k)));
            open = next;
        }
        cols.AddRange(open.Select(o => (o.S, o.K0, n)));
        foreach (var (s, k0, k1) in cols)
        {
            var loop = At(s, k0).Select(x => E(x, z[k0])).ToList();
            for (int j = k0; j < k1; j++) loop.Add(new BHalfEdge(P3(s.B, z[j]), P3(s.B, z[j + 1])));
            loop.AddRange(At(s, k1).Select(x => E(x, z[k1]).Reversed()).Reverse());
            for (int j = k1; j > k0; j--) loop.Add(new BHalfEdge(P3(s.A, z[j]), P3(s.A, z[j - 1])));
            if (!s.Arc)
            {
                var d = s.B - s.A;
                var nr = new Vector3D(d.Y, -d.X, 0); nr.Normalize();
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(s.A, z[k0]), nr), MeanN = nr, Loops = { loop } });
            }
            else
            {
                var mid = ExactRegion.At(s, 0.5);
                var rad = mid - s.C; rad.Normalize();
                var nr = s.Ccw ? new Vector3D(rad.X, rad.Y, 0) : new Vector3D(-rad.X, -rad.Y, 0);   // вдясно от посоката
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cylinder, P3(s.C, z[k0]), zw, ExactRegion.Radius(s)), MeanN = nr, Loops = { loop } });
            }
        }
        MergeStraight(solid);
        solid.Orient();
        return solid;
    }

    /// <summary>Две прави ръбчета едно след друго по една права, с връх само между тях двете, стават един ръб
    /// (напр. вертикалният ръб на стена през няколко слоя).</summary>
    static void MergeStraight(BrepSolid s)
    {
        static string K(Point3D p) => $"{Math.Round(p.X * 1e6)},{Math.Round(p.Y * 1e6)},{Math.Round(p.Z * 1e6)}";
        var deg = new Dictionary<string, int>();
        foreach (var e in s.Faces.SelectMany(f => f.Loops).SelectMany(l => l)) deg[K(e.A)] = deg.GetValueOrDefault(K(e.A)) + 1;
        foreach (var l in s.Faces.SelectMany(f => f.Loops))
        {
            bool changed = true;
            while (changed && l.Count > 3)
            {
                changed = false;
                for (int i = 0; i < l.Count; i++)
                {
                    int j = (i + 1) % l.Count;
                    var e1 = l[i]; var e2 = l[j];
                    if (e1.Arc || e2.Arc || deg[K(e1.B)] != 2) continue;
                    var d1 = e1.B - e1.A; var d2 = e2.B - e2.A;
                    if (Vector3D.CrossProduct(d1, d2).Length > 1e-9 * d1.Length * d2.Length || Vector3D.DotProduct(d1, d2) <= 0) continue;
                    l[i] = new BHalfEdge(e1.A, e2.B);
                    l.RemoveAt(j);
                    changed = true;
                    break;
                }
            }
        }
    }
}
