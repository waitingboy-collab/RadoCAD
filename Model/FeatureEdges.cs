using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Ръб, пазен геометрично: прав (A–B) или кръгов (център C, нормала N, радиус R).</summary>
public class EdgeRef
{
    public bool Circle { get; set; }
    public Point3D A { get; set; }
    public Point3D B { get; set; }
    public Point3D C { get; set; }
    public Vector3D N { get; set; }
    public double R { get; set; }

    public string Text() => Circle ? $"кръг Ø{Geo.F(Math.Round(2 * R, 2))}" : $"ръб {Geo.F(Math.Round((B - A).Length, 2))} мм";

    /// <summary>Разстояние от точка до ръба.</summary>
    public double Distance(Point3D p)
    {
        if (Circle)
        {
            var n = N; n.Normalize();
            var d = p - C;
            double h = Vector3D.DotProduct(d, n);
            var radial = d - n * h;
            return Math.Sqrt(h * h + Math.Pow(radial.Length - R, 2));
        }
        var e = B - A;
        double t = Math.Clamp(Vector3D.DotProduct(p - A, e) / Math.Max(e.LengthSquared, 1e-18), 0, 1);
        return (p - (A + e * t)).Length;
    }

    /// <summary>Точки по ръба (за подсветка).</summary>
    public List<Point3D> Points(int seg = 64)
    {
        if (!Circle) return new() { A, B };
        var n = N; n.Normalize();
        var x = Frame3D.AnyPerpendicular(n);
        var y = Vector3D.CrossProduct(n, x);
        var l = new List<Point3D>();
        for (int i = 0; i <= seg; i++)
        {
            double a = 2 * Math.PI * i / seg;
            l.Add(C + x * (R * Math.Cos(a)) + y * (R * Math.Sin(a)));
        }
        return l;
    }

    public bool Same(EdgeRef o, double tol = 1e-3) => Circle == o.Circle && (Circle
        ? (C - o.C).Length < tol && Math.Abs(R - o.R) < tol
        : (A - o.A).Length < tol && (B - o.B).Length < tol || (A - o.B).Length < tol && (B - o.A).Length < tol);
}

/// <summary>Закръгление или фаска по ръбове между равнинни стени и по кръгови ръбове на цилиндри.</summary>
public abstract class EdgeFeature : Feature
{
    [Browsable(false)] public List<EdgeRef> Edges { get; set; } = new();

    protected abstract double Size { get; }
    protected abstract bool Round { get; }

    public override void Apply(FeatureContext ctx)
    {
        if (Edges.Count == 0) throw new InvalidOperationException("Не са избрани ръбове.");
        if (Size <= 0) throw new InvalidOperationException("Размерът трябва да е положителен.");
        var work = new FeatureContext(ctx.Part, ctx.Index)
        {
            Body = ctx.Body,
            Threads = new List<CosmeticThread>(ctx.Threads),
        };
        var bad = new List<string>();
        foreach (var e in Edges)
        {
            try
            {
                var (tool, cut) = EdgeTools.Tool(work.Body, e, Size, Round);
                work.Apply(new ToolBody { Polys = tool }, cut);
            }
            catch (InvalidOperationException ex) { bad.Add($"{e.Text()}: {ex.Message}"); }
        }
        if (bad.Count > 0)
            throw new InvalidOperationException("Операцията не е приложена. " + string.Join(" ", bad));
        ctx.Body = work.Body;
        ctx.Threads = work.Threads;
    }
}

public class FilletFeature : EdgeFeature
{
    [DisplayName("Радиус (мм)")] public double Radius { get; set; } = 2;
    protected override double Size => Radius;
    protected override bool Round => true;
    public override string Kind() => "Закръгление";
    public override string Icon() => "◜";
    public override string Summary() => $"R{F(Radius)} ×{Edges.Count}";
}

public class ChamferFeature : EdgeFeature
{
    [DisplayName("Фаска (мм, 45°)")] public double Distance { get; set; } = 1;
    protected override double Size => Distance;
    protected override bool Round => false;
    public override string Kind() => "Фаска";
    public override string Icon() => "◸";
    public override string Summary() => $"{F(Distance)}×45° ×{Edges.Count}";
}

/// <summary>Геометрия на закръгленията и фаските, намиране на ръбове.</summary>
public static class EdgeTools
{
    const string Unsupported = "Неподдържан ръб — поддържат се прави ръбове между две равнинни стени и кръгови ръбове на цилиндър върху равнинна стена.";

    /// <summary>Сечението на инструмента (в 2D, ръбът е в началото): фаска или закръгление.
    /// t1, t2 — посоките навътре в стените; n1, n2 — нормалите навън; convex → изрязване.</summary>
    public static List<Point> Section(Vector t1, Vector t2, Vector n1, Vector n2, bool convex, double size, bool round)
    {
        double cos = Math.Clamp(t1 * t2, -1, 1);
        double th = Math.Acos(cos);
        if (th < 1e-3 || th > Math.PI - 1e-3) throw new InvalidOperationException("Стените са успоредни.");
        double s = convex ? 1 : -1, d = Math.Max(0.01, size * 0.05);
        var o = new Point(0, 0);
        Point p1, p2;
        var arc = new List<Point>();
        if (round)
        {
            double a = size / Math.Tan(th / 2);
            p1 = o + t1 * a; p2 = o + t2 * a;
            var bis = Geo.Unit(t1 + t2);
            var c = o + bis * (size / Math.Sin(th / 2));
            double f2 = Math.Atan2(p2.Y - c.Y, p2.X - c.X), f1 = Math.Atan2(p1.Y - c.Y, p1.X - c.X);
            double sweep = f1 - f2;
            while (sweep > Math.PI) sweep -= 2 * Math.PI;
            while (sweep < -Math.PI) sweep += 2 * Math.PI;
            int n = Math.Max(4, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 24) - 1e-6));
            for (int i = 1; i < n; i++)
            {
                double f = f2 + sweep * i / n;
                arc.Add(new Point(c.X + size * Math.Cos(f), c.Y + size * Math.Sin(f)));
            }
        }
        else { p1 = o + t1 * size; p2 = o + t2 * size; }
        var poly = new List<Point> { p1, p1 + n1 * (s * d), o + (n1 + n2) * (s * d), p2 + n2 * (s * d), p2 };
        poly.AddRange(arc);
        return poly;
    }

    /// <summary>Инструментът за един ръб и дали се изрязва (изпъкнал ръб) или добавя (вдлъбнат).</summary>
    public static (List<Csg.Poly> Tool, bool Cut) Tool(List<Csg.Poly> body, EdgeRef e, double size, bool round)
        => e.Circle ? CircleTool(body, e, size, round) : LineTool(body, e, size, round);

    static (List<Csg.Poly>, bool) LineTool(List<Csg.Poly> body, EdgeRef edge, double size, bool round)
    {
        var a = edge.A; var b = edge.B;
        var ev = b - a;
        double len = ev.Length;
        if (len < 1e-6) throw new InvalidOperationException("Ръбът е с нулева дължина.");
        var e = ev / len;
        const double tol = 1e-3;

        // стените, които съдържат ръба
        var faces = new List<(Vector3D N, Csg.Poly P)>();
        bool curved = false;
        foreach (var p in body)
        {
            var pn = p.Plane.Normal;
            if (Math.Abs(Vector3D.DotProduct(pn, e)) > 1e-4) continue;
            if (Math.Abs(Vector3D.DotProduct(pn, (Vector3D)a) - p.Plane.W) > tol) continue;
            if (!TouchesLine(p, a, e, len, tol)) continue;
            if (!PolyUtil.IsFlat(p)) { curved = true; continue; }
            if (!faces.Any(f => Vector3D.DotProduct(f.N, pn) > 0.9999)) faces.Add((pn, p));
        }
        if (faces.Count < 2)
            throw new InvalidOperationException(curved ? Unsupported : "Ръбът не е намерен в тялото (променена ли е формата преди тази операция?).");
        if (faces.Count > 2) throw new InvalidOperationException("Ръбът е общ за повече от две стени.");

        var (n1, f1) = faces[0];
        var (n2, f2) = faces[1];
        var mid = a + e * (len / 2);
        Vector3D Into(Vector3D n, Csg.Poly f)
        {
            var t = Vector3D.CrossProduct(n, e); t.Normalize();
            var c = f.V.Aggregate(new Vector3D(), (s, v) => s + (Vector3D)v.P) / f.V.Count;
            return Vector3D.DotProduct((Point3D)c - mid, t) < 0 ? -t : t;
        }
        var t1 = Into(n1, f1); var t2 = Into(n2, f2);
        bool convex = Vector3D.DotProduct(n1, t2) < 0;

        // основа на сечението: u = t1, v = e × t1
        var u = t1; var v = Vector3D.CrossProduct(e, t1);
        Vector P2(Vector3D w) => new(Vector3D.DotProduct(w, u), Vector3D.DotProduct(w, v));
        var sec = Section(P2(t1), P2(t2), P2(n1), P2(n2), convex, size, round);
        CheckFits(body, mid, t1, n1, t2, n2, size, round, convex, Vector3D.AngleBetween(t1, t2));

        double ext = convex ? 0.01 : 0; // добавеният материал не излиза извън краищата на ръба
        var frame = PolyUtil.Basis(u, v, e, a - e * ext);
        var ex = new ExtrudeSolid { Outline = sec, Height = len + 2 * ext };
        return (PolyUtil.FromMesh(ex.BuildMeshUncached(), frame), convex);
    }

    /// <summary>Проверка, че фаската/закръглението се събира в стените.</summary>
    static void CheckFits(List<Csg.Poly> body, Point3D at, Vector3D t1, Vector3D n1, Vector3D t2, Vector3D n2, double size, bool round, bool convex, double angDeg)
    {
        double a = round ? size / Math.Tan(angDeg * Math.PI / 360) : size;
        var q1 = at + t1 * (a * 0.98); var q2 = at + t2 * (a * 0.98);
        if (!PolyUtil.OnFace(body, q1, n1, 1e-3) || !PolyUtil.OnFace(body, q2, n2, 1e-3))
            throw new InvalidOperationException(round ? "Радиусът е твърде голям за съседните стени." : "Фаската е твърде голяма за съседните стени.");
    }

    static bool TouchesLine(Csg.Poly p, Point3D a, Vector3D e, double len, double tol)
    {
        int n = p.V.Count;
        for (int i = 0; i < n; i++)
        {
            var p0 = p.V[i].P; var p1 = p.V[(i + 1) % n].P;
            if (DistToLine(p0, a, e) > tol || DistToLine(p1, a, e) > tol) continue;
            double s0 = Vector3D.DotProduct(p0 - a, e), s1 = Vector3D.DotProduct(p1 - a, e);
            double lo = Math.Max(Math.Min(s0, s1), 0), hi = Math.Min(Math.Max(s0, s1), len);
            if (hi - lo > tol) return true;
        }
        return false;
    }

    static double DistToLine(Point3D p, Point3D a, Vector3D e)
    {
        var d = p - a;
        return (d - e * Vector3D.DotProduct(d, e)).Length;
    }

    static (List<Csg.Poly>, bool) CircleTool(List<Csg.Poly> body, EdgeRef edge, double size, bool round)
    {
        var c = edge.C;
        var axis = edge.N; axis.Normalize();
        double r = edge.R;
        double tol = Math.Max(1e-3, r * 1e-3);

        // равнинната стена, на която лежи кръгът
        Csg.Poly? face = null;
        Point3D? vtx = null;
        foreach (var p in body)
        {
            if (Math.Abs(Math.Abs(Vector3D.DotProduct(p.Plane.Normal, axis)) - 1) > 1e-4) continue;
            if (Math.Abs(Vector3D.DotProduct(p.Plane.Normal, (Vector3D)c) - p.Plane.W) > tol) continue;
            if (!PolyUtil.IsFlat(p)) continue;
            foreach (var v in p.V)
                if (Math.Abs((v.P - c).Length - r) < tol * 5) { face = p; vtx = v.P; break; }
            if (face != null) break;
        }
        if (face == null || vtx == null) throw new InvalidOperationException("Кръговият ръб не е намерен в тялото.");
        var n1 = face.Plane.Normal;
        var rho = vtx.Value - c; rho -= n1 * Vector3D.DotProduct(rho, n1); rho.Normalize();
        var e0 = c + rho * r;
        double probe = Math.Min(0.5, Math.Max(0.02, r * 0.1));
        Vector3D t1;
        if (PolyUtil.OnFace(body, e0 + rho * probe, n1, tol)) t1 = rho;
        else if (PolyUtil.OnFace(body, e0 - rho * probe, n1, tol)) t1 = -rho;
        else throw new InvalidOperationException("Стената около кръговия ръб не е намерена.");

        bool concave = PolyUtil.Inside(body, e0 + n1 * probe - t1 * probe);
        bool convex = !concave;
        // цилиндърът е перпендикулярен на стената
        var t2 = convex ? -n1 : n1;
        var n2 = convex ? -t1 : t1;
        if (!PolyUtil.Inside(body, e0 + t2 * probe * 2 - n2 * probe * 0.5) && convex)
            throw new InvalidOperationException(Unsupported);

        // сечение в (r, z): r по rho, z по n1; ръбът е в (R, 0)
        Vector P2(Vector3D w) => new(Vector3D.DotProduct(w, rho), Vector3D.DotProduct(w, n1));
        var sec = Section(P2(t1), P2(t2), P2(n1), P2(n2), convex, size, round)
            .Select(p => new Point(p.X + r, p.Y)).ToList();
        if (sec.Min(p => p.X) < 0) throw new InvalidOperationException(round ? "Радиусът е твърде голям за отвора." : "Фаската е твърде голяма за отвора.");
        var q1 = e0 + t1 * (size * 0.98);
        if (!PolyUtil.OnFace(body, q1, n1, tol))
            throw new InvalidOperationException(round ? "Радиусът е твърде голям за стената." : "Фаската е твърде голяма за стената.");

        var rs = new RevolveSolid { Profile = sec, Angle = 360, Segments = 96 };
        var frame = PolyUtil.Basis(rho, Vector3D.CrossProduct(n1, rho), n1, c);
        return (PolyUtil.FromMesh(rs.BuildMeshUncached(), frame), convex);
    }

    // ───────────────────── намиране на ръб при щракване ─────────────────────

    /// <summary>Най-близкият ръб до точката p (в координатите на детайла), в допуск tol.</summary>
    public static EdgeRef? Pick(IList<(Point3D A, Point3D B, Point3D C)> tris, IList<Vector3D> flatNormal, Point3D p, double tol)
    {
        EdgeRef? best = CircleNear(tris, flatNormal, p, tol);
        double bestD = best != null ? best.Distance(p) : tol;
        // прави ръбове: страна на равнинен триъгълник, общ с равнинен триъгълник с друга нормала
        int bi = -1, bk = -1;
        double bd = bestD;
        for (int i = 0; i < tris.Count; i++)
        {
            if (flatNormal[i].LengthSquared < 0.5) continue;
            for (int k = 0; k < 3; k++)
            {
                var (s0, s1) = Side(tris[i], k);
                double d = SegDist(p, s0, s1);
                if (d < bd) { bd = d; bi = i; bk = k; }
            }
        }
        if (bi >= 0 && bd < bestD - 1e-9)
        {
            var (s0, s1) = Side(tris[bi], bk);
            var line = LineEdge(tris, flatNormal, bi, s0, s1, p);
            if (line != null) return line;
        }
        return best;
    }

    static (long, long, long) Key(Point3D p) => ((long)Math.Round(p.X * 1e4), (long)Math.Round(p.Y * 1e4), (long)Math.Round(p.Z * 1e4));

    /// <summary>Кръгов ръб между равнинна стена и извита стена близо до точката (нечувствително към Т-съединенията от CSG).</summary>
    static EdgeRef? CircleNear(IList<(Point3D A, Point3D B, Point3D C)> tris, IList<Vector3D> flat, Point3D p, double tol)
    {
        var byVertex = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < tris.Count; i++)
            foreach (var v in new[] { tris[i].A, tris[i].B, tris[i].C })
            {
                var k = Key(v);
                if (!byVertex.TryGetValue(k, out var l)) byVertex[k] = l = new();
                l.Add(i);
            }
        // ръбови върхове: общи за равнинен и извит триъгълник, близо до точката
        var cands = new List<(Point3D V, double D)>();
        foreach (var (k, l) in byVertex)
        {
            if (!l.Any(i => flat[i].LengthSquared < 0.5) || !l.Any(i => flat[i].LengthSquared > 0.5)) continue;
            var v = new Point3D(k.Item1 * 1e-4, k.Item2 * 1e-4, k.Item3 * 1e-4);
            double d = (v - p).Length;
            if (d < tol * 4) cands.Add((v, d));
        }
        foreach (var (v0, _) in cands.OrderBy(c => c.D).Take(4))
        {
            var l0 = byVertex[Key(v0)];
            foreach (var n in l0.Where(i => flat[i].LengthSquared > 0.5).Select(i => flat[i]).Distinct())
            {
                // извитата област около върха
                var seen = new HashSet<int>();
                var queue = new Queue<int>(l0.Where(i => flat[i].LengthSquared < 0.5));
                foreach (var q in queue) seen.Add(q);
                var pts = new Dictionary<(long, long, long), Point3D>();
                while (queue.Count > 0 && seen.Count < 50000)
                {
                    int t = queue.Dequeue();
                    foreach (var v in new[] { tris[t].A, tris[t].B, tris[t].C })
                    {
                        if (Math.Abs(Vector3D.DotProduct(v - v0, n)) < 1e-3) pts[Key(v)] = v;
                        foreach (int u in byVertex[Key(v)])
                            if (flat[u].LengthSquared < 0.5 && seen.Add(u)) queue.Enqueue(u);
                    }
                }
                if (pts.Count < 5) continue;
                var fit = PartGeometry.FitCircle(pts.Values.ToList(), n);
                if (fit == null) continue;
                var (cen, r, rms) = fit.Value;
                if (r < 1e-4 || rms > r * 0.01) continue;
                var e = new EdgeRef { Circle = true, C = cen, N = n, R = r };
                if (e.Distance(p) < tol) return e;
            }
        }
        return null;
    }

    static (Point3D, Point3D) Side((Point3D A, Point3D B, Point3D C) t, int k)
        => k == 0 ? (t.A, t.B) : k == 1 ? (t.B, t.C) : (t.C, t.A);

    static double SegDist(Point3D p, Point3D a, Point3D b)
    {
        var e = b - a;
        double t = Math.Clamp(Vector3D.DotProduct(p - a, e) / Math.Max(e.LengthSquared, 1e-18), 0, 1);
        return (p - (a + e * t)).Length;
    }

    /// <summary>Пълният ръб по линията през s0–s1: общата част от страните на триъгълниците от двете стени.</summary>
    static EdgeRef? LineEdge(IList<(Point3D A, Point3D B, Point3D C)> tris, IList<Vector3D> flatNormal, int ti, Point3D s0, Point3D s1, Point3D click)
    {
        var e = s1 - s0; double len = e.Length;
        if (len < 1e-9) return null;
        e /= len;
        const double tol = 1e-3;
        var n1 = flatNormal[ti];
        var iv1 = new List<(double, double)>();
        var others = new Dictionary<int, (Vector3D N, List<(double, double)> Iv)>();
        for (int i = 0; i < tris.Count; i++)
        {
            var n = flatNormal[i];
            if (n.LengthSquared < 0.5) continue;
            for (int k = 0; k < 3; k++)
            {
                var (a, b) = Side(tris[i], k);
                if (DistToLine(a, s0, e) > tol || DistToLine(b, s0, e) > tol) continue;
                double x0 = Vector3D.DotProduct(a - s0, e), x1 = Vector3D.DotProduct(b - s0, e);
                var iv = (Math.Min(x0, x1), Math.Max(x0, x1));
                if (iv.Item2 - iv.Item1 < tol) continue;
                if (Vector3D.DotProduct(n, n1) > 0.9999) iv1.Add(iv);
                else
                {
                    int key = others.Keys.FirstOrDefault(kk => Vector3D.DotProduct(others[kk].N, n) > 0.9999, -1);
                    if (key < 0) { key = others.Count; others[key] = (n, new()); }
                    others[key].Iv.Add(iv);
                }
            }
        }
        double c = Vector3D.DotProduct(click - s0, e);
        foreach (var (n2, iv2) in others.Values)
        {
            if (Math.Abs(Vector3D.DotProduct(n1, n2)) > 0.9999) continue;
            var common = Intersect(Merge(iv1), Merge(iv2));
            foreach (var (lo, hi) in common)
                if (c >= lo - 0.5 && c <= hi + 0.5)
                    return new EdgeRef { A = s0 + e * lo, B = s0 + e * hi };
        }
        return null;
    }

    static List<(double Lo, double Hi)> Merge(List<(double, double)> l)
    {
        var s = l.OrderBy(x => x.Item1).ToList();
        var r = new List<(double, double)>();
        foreach (var x in s)
        {
            if (r.Count > 0 && x.Item1 <= r[^1].Item2 + 1e-3) r[^1] = (r[^1].Item1, Math.Max(r[^1].Item2, x.Item2));
            else r.Add(x);
        }
        return r;
    }

    static List<(double, double)> Intersect(List<(double Lo, double Hi)> a, List<(double Lo, double Hi)> b)
    {
        var r = new List<(double, double)>();
        foreach (var x in a)
            foreach (var y in b)
            {
                double lo = Math.Max(x.Lo, y.Lo), hi = Math.Min(x.Hi, y.Hi);
                if (hi - lo > 1e-3) r.Add((lo, hi));
            }
        return Merge(r);
    }

    /// <summary>Триъгълниците на мрежа и нормалата на равнинните (нулев вектор за извити).</summary>
    public static (List<(Point3D, Point3D, Point3D)> Tris, List<Vector3D> Flat) Analyze(Mesh m)
    {
        var tris = new List<(Point3D, Point3D, Point3D)>();
        var flat = new List<Vector3D>();
        var idx = m.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            Point3D a = m.Positions[idx[i]], b = m.Positions[idx[i + 1]], c = m.Positions[idx[i + 2]];
            var n = Vector3D.CrossProduct(b - a, c - a);
            if (n.LengthSquared < 1e-18) continue;
            n.Normalize();
            bool isFlat = true;
            for (int k = 0; k < 3 && m.Normals.Count > idx[i + k]; k++)
            {
                var vn = m.Normals[idx[i + k]];
                if (vn.LengthSquared < 1e-18) continue;
                vn.Normalize();
                if (Vector3D.DotProduct(vn, n) < 0.9995) isFlat = false;
            }
            tris.Add((a, b, c));
            flat.Add(isFlat ? n : new Vector3D());
        }
        return (tris, flat);
    }
}
