using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Направо построени затворени мрежи (без булеви операции) — за детайли с много отвори
/// (матрици за пелети с хиляди отвори) и за зъбни колела. Триъгълниците се събират с правилна
/// посока (навън), а накрая стават многоъгълници за историята на детайла.
/// </summary>
public sealed class MeshKit
{
    public readonly List<(Point3D A, Point3D B, Point3D C)> Tris = new();

    public void Tri(Point3D a, Point3D b, Point3D c, bool flip = false)
    {
        if (a == b || b == c || a == c) return;   // изроден (напр. ветрило към една точка)
        if (flip) Tris.Add((a, c, b)); else Tris.Add((a, b, c));
    }

    /// <summary>Четириъгълник a-b-c-d (в този ред, навън по правилото на дясната ръка).</summary>
    public void Quad(Point3D a, Point3D b, Point3D c, Point3D d, bool flip = false)
    {
        Tri(a, b, c, flip);
        Tri(a, c, d, flip);
    }

    /// <summary>Тръба между два затворени пръстена с еднакъв брой точки (стената на отвор, стъпало).
    /// flip = обръща посоката на стените.</summary>
    public void Tube(IList<Point3D> r0, IList<Point3D> r1, bool flip)
    {
        int n = r0.Count;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Quad(r0[i], r0[j], r1[j], r1[i], flip);
        }
    }

    /// <summary>Лента между два затворени контура, звездообразни спрямо точката c в равнина с нормала n
    /// (вътрешният inner, външният outer — и двата обратно на часовника, гледано откъм n).
    /// Триъгълниците сочат към n (flip = обратно).</summary>
    public void Strip(IList<Point3D> inner, IList<Point3D> outer, Point3D c, Vector3D n, bool flip)
    {
        var (u, v) = Axes(n);
        double Ang(Point3D p) { var d = p - c; double x = Math.Atan2(Vector3D.DotProduct(d, v), Vector3D.DotProduct(d, u)); return x < 0 ? x + 2 * Math.PI : x; }
        // разгънатите ъгли от точката с най-малък ъгъл, растящи; последният = първият + 2π
        (int S, double[] A) Unwrap(IList<Point3D> l)
        {
            int s = 0; double m = double.MaxValue;
            for (int i = 0; i < l.Count; i++) { double x = Ang(l[i]); if (x < m) { m = x; s = i; } }
            var r = new double[l.Count + 1];
            r[0] = m;
            for (int k = 1; k < l.Count; k++)
            {
                double x = Ang(l[(s + k) % l.Count]);
                while (x < r[k - 1] - 1e-7) x += 2 * Math.PI;
                r[k] = x;
            }
            r[l.Count] = m + 2 * Math.PI;
            return (s, r);
        }
        var (si, ai) = Unwrap(inner);
        var (so, ao) = Unwrap(outer);
        int ni = inner.Count, no = outer.Count;
        Point3D I(int k) => inner[(si + k) % ni];
        Point3D O(int k) => outer[(so + k) % no];
        int a = 0, b = 0;
        while (a < ni || b < no)
        {
            bool takeInner = b >= no || (a < ni && ai[a + 1] <= ao[b + 1]);
            // вътрешен ръб напред или външен ръб напред — обратно на часовника, гледано откъм n
            if (takeInner) { Tri(I(a), O(b), I(a + 1), flip); a++; }
            else { Tri(I(a), O(b), O(b + 1), flip); b++; }
        }
    }

    /// <summary>Ортонормирани оси в равнина с нормала n (u × v = n).</summary>
    public static (Vector3D U, Vector3D V) Axes(Vector3D n)
    {
        n.Normalize();
        var u = Math.Abs(n.Z) > 0.9 ? new Vector3D(1, 0, 0) : Vector3D.CrossProduct(new Vector3D(0, 0, 1), n);
        u -= n * Vector3D.DotProduct(u, n);
        u.Normalize();
        var v = Vector3D.CrossProduct(n, u);
        return (u, v);
    }

    /// <summary>Многоъгълник с един отвор, триангулиран в 2D; върховете се превръщат в 3D през таблицата map.
    /// Триъгълниците са обратно на часовника в 2D → навън, ако flip = false.</summary>
    public void Face(List<Point> outer, List<Point>? hole, Dictionary<Point, Point3D> map, Func<Point, Point3D> fallback, bool flip)
    {
        var tris = Triangulator.Triangulate(outer, hole == null ? null : new List<List<Point>> { hole });
        foreach (var t in tris)
        {
            Point3D P(Point q) => map.TryGetValue(q, out var r) ? r : fallback(q);
            Tri(P(t[0]), P(t[1]), P(t[2]), flip);
        }
    }

    public List<Csg.Poly> ToPolys() => PolyUtil.FromTriangles(Tris);

    /// <summary>Проверка за затвореност: всеки ръб се среща точно два пъти, в противоположни посоки.
    /// Връща броя на „лошите“ ръбове (0 = затворено и правилно ориентирано).</summary>
    public static int OpenEdges(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris, double tol = 1e-5)
    {
        (long, long, long) K(Point3D p) => ((long)Math.Round(p.X / tol), (long)Math.Round(p.Y / tol), (long)Math.Round(p.Z / tol));
        var cnt = new Dictionary<((long, long, long), (long, long, long)), int>();
        void Add(Point3D a, Point3D b)
        {
            var ka = K(a); var kb = K(b);
            if (ka == kb) return;
            cnt[(ka, kb)] = cnt.TryGetValue((ka, kb), out var c) ? c + 1 : 1;
        }
        foreach (var (a, b, c) in tris) { Add(a, b); Add(b, c); Add(c, a); }
        int bad = 0;
        foreach (var kv in cnt)
        {
            cnt.TryGetValue((kv.Key.Item2, kv.Key.Item1), out var back);
            if (kv.Value != 1 || back != 1) bad++;
        }
        return bad;
    }
}

/// <summary>
/// Повърхнина с много отвори, разделена на пояси, а поясите — на клетки по ъгъла; във всяка клетка — по един отвор.
/// Параметрите: ъгъл θ (рад) и втора координата v (Z за цилиндъра, радиус за плоския диск).
/// Точките по границите на поясите са общи за съседните клетки → мрежата е затворена.
/// </summary>
public sealed class PerfSurface
{
    public sealed record Cell(double A0, double A1, List<Point>? Hole2, List<Point3D>? Hole3);
    public sealed record Band(double V0, double V1, List<Cell> Cells);

    /// <summary>(θ, v) → точка в 3D.</summary>
    public required Func<double, double, Point3D> Map3 { get; init; }
    /// <summary>(θ, v) → точка в равнината на триангулацията (развивка).</summary>
    public required Func<double, double, Point> Map2 { get; init; }
    /// <summary>Обратно на часовника в развивката = навън, ако Flip = false.</summary>
    public bool Flip { get; init; }
    public List<Band> Bands { get; } = new();
    /// <summary>Допълнителни ъгли по границата v (за да съвпадне с друга повърхнина, напр. чело с отвори).</summary>
    public List<(double V, List<double> Angles)> Extra { get; } = new();
    /// <summary>Равномерно деление на окръжността (освен ъглите на клетките).</summary>
    public int Uniform { get; init; } = 72;

    const double Tau = 2 * Math.PI, AEps = 1e-9;

    static double Norm(double a) { a %= Tau; if (a < 0) a += Tau; if (a >= Tau - AEps) a = 0; return a; }

    /// <summary>Ъглите на точките по границата v (общи за поясите от двете страни), подредени в [0, 2π).</summary>
    public List<double> Samples(double v)
    {
        var set = new List<double>();
        for (int i = 0; i < Uniform; i++) set.Add(Tau * i / Uniform);
        foreach (var (ev, ea) in Extra)
            if (Math.Abs(ev - v) < 1e-9) foreach (var a in ea) set.Add(Norm(a));
        foreach (var b in Bands)
            if (Math.Abs(b.V0 - v) < 1e-9 || Math.Abs(b.V1 - v) < 1e-9)
                foreach (var c in b.Cells) { set.Add(Norm(c.A0)); set.Add(Norm(c.A1)); }
        set.Sort();
        var res = new List<double>();
        foreach (var a in set) if (res.Count == 0 || a - res[^1] > AEps) res.Add(a);
        if (res.Count > 1 && Tau - res[^1] + res[0] <= AEps) res.RemoveAt(res.Count - 1);
        return res;
    }

    /// <summary>Ъглите от s строго между a0 и a1 (разгънати в този интервал), подредени.</summary>
    static List<double> Between(List<double> s, double a0, double a1)
    {
        var l = new List<double>();
        int k0 = (int)Math.Floor(a0 / Tau) - 1, k1 = (int)Math.Ceiling(a1 / Tau) + 1;
        for (int k = k0; k <= k1; k++)
            foreach (var x in s)
            {
                double t = x + Tau * k;
                if (t > a0 + 1e-7 && t < a1 - 1e-7) l.Add(t);
            }
        l.Sort();
        return l;
    }

    public void Build(MeshKit kit)
    {
        var cache = new Dictionary<double, List<double>>();
        List<double> S(double v) => cache.TryGetValue(v, out var l) ? l : cache[v] = Samples(v);
        foreach (var b in Bands)
        {
            var s0 = S(b.V0); var s1 = S(b.V1);
            foreach (var c in b.Cells)
            {
                var map = new Dictionary<Point, Point3D>();
                var outer = new List<Point>();
                void Add(double a, double v)
                {
                    var p2 = Map2(a, v);
                    map[p2] = Map3(a, v);
                    outer.Add(p2);
                }
                Add(c.A0, b.V0);
                foreach (var a in Between(s0, c.A0, c.A1)) Add(a, b.V0);
                Add(c.A1, b.V0);
                Add(c.A1, b.V1);
                var top = Between(s1, c.A0, c.A1);
                for (int i = top.Count - 1; i >= 0; i--) Add(top[i], b.V1);
                Add(c.A0, b.V1);
                if (c.Hole2 != null && c.Hole3 != null)
                    for (int i = 0; i < c.Hole2.Count; i++) map[c.Hole2[i]] = c.Hole3[i];
                kit.Face(outer, c.Hole2, map, q => Map3(0, 0), Flip);
            }
        }
    }

    /// <summary>Точките по границата v (по ъглите от Samples) — за челата и ръбовете.</summary>
    public List<Point3D> Ring(double v) => Samples(v).Select(a => Map3(a, v)).ToList();
}
