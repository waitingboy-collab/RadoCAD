using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

public readonly record struct Seg2(Point A, Point B, bool Hidden);

public enum ViewKind { Front, Top, Left }

/// <summary>Резултат от един изглед: линии (видими/скрити), щриховка и граници.</summary>
public sealed class ViewResult
{
    public List<Seg2> Lines { get; } = new();
    public List<(Point A, Point B)> Hatch { get; } = new();
    public Rect Bounds
    {
        get
        {
            var r = Rect.Empty;
            foreach (var s in Lines) { r.Union(s.A); r.Union(s.B); }
            return r;
        }
    }
}

/// <summary>
/// Ортогонални 2D изгледи от 3D тела (европейска проекция, ISO метод E):
/// ръбове, силуети, скрити линии и разрез с щриховка.
/// </summary>
public static class ViewGenerator
{
    public sealed class Tri
    {
        public Point3D A, B, C;
        public Vector3D N;
    }

    // ───────────── Входни данни ─────────────

    public static List<Tri> CollectTriangles(IEnumerable<Solid3D> solids)
    {
        var list = new List<Tri>();
        foreach (var s in solids)
        {
            var mesh = s.BuildMesh();
            var tr = s.GetTransform();
            var idx = mesh.TriangleIndices;
            for (int i = 0; i + 2 < idx.Count; i += 3)
            {
                var a = tr.Transform(mesh.Positions[idx[i]]);
                var b = tr.Transform(mesh.Positions[idx[i + 1]]);
                var c = tr.Transform(mesh.Positions[idx[i + 2]]);
                var n = Vector3D.CrossProduct(b - a, c - a);
                if (n.Length < 1e-14) continue;
                n.Normalize();
                list.Add(new Tri { A = a, B = b, C = c, N = n });
            }
        }
        return list;
    }

    public static Rect3D Bounds(List<Tri> tris)
    {
        var r = Rect3D.Empty;
        foreach (var t in tris) { r.Union(t.A); r.Union(t.B); r.Union(t.C); }
        return r;
    }

    static double SizeOf(Rect3D b) => b.IsEmpty ? 1 : Math.Max(1e-6, Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ)));

    /// <summary>Посоки на екрана (надясно, нагоре) и към наблюдателя за всеки изглед.</summary>
    static (Vector3D R, Vector3D U, Vector3D D) Basis(ViewKind k) => k switch
    {
        ViewKind.Front => (new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0)),
        ViewKind.Top => (new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), new Vector3D(0, 0, 1)),
        _ => (new Vector3D(0, -1, 0), new Vector3D(0, 0, 1), new Vector3D(-1, 0, 0)),
    };

    // ───────────── Козметични резби ─────────────

    /// <summary>Резбите на детайлите с история в световни координати.</summary>
    public static List<CosmeticThread> WorldThreads(IEnumerable<Solid3D> solids, Frame3D? extra = null)
    {
        var res = new List<CosmeticThread>();
        foreach (var fp in solids.OfType<FeaturePart>())
        {
            var f = (extra ?? Frame3D.Identity).Compose(Frame3D.From(fp.GetTransform()));
            try { res.AddRange(fp.Threads().Select(t => t.Transform(f))); } catch { }
        }
        return res;
    }

    /// <summary>
    /// Условно изобразяване на вътрешна резба (ISO 6410): по оста на гледане — тънка ¾ окръжност
    /// с номиналния диаметър; отстрани — скрити линии на номиналния диаметър и линия в края на резбата.
    /// Координатите са като в MakeView (+ отместване off).
    /// </summary>
    public static List<Entity2D> ThreadMarks(IEnumerable<CosmeticThread> threads, ViewKind kind, Vector off, string thinLayer, string hiddenLayer)
    {
        var (r, u, d) = Basis(kind);
        var res = new List<Entity2D>();
        Point P(Point3D q) => new Point(Vector3D.DotProduct((Vector3D)q, r), Vector3D.DotProduct((Vector3D)q, u)) + off;
        foreach (var t in threads)
        {
            var ax = t.Dir; ax.Normalize();
            // външна резба (на вал): тънката линия е на малкия диаметър и се вижда (не е скрита)
            double R = t.External ? t.Minor / 2 : t.Major / 2;
            string side3 = t.External ? thinLayer : hiddenLayer;
            if (Math.Abs(Vector3D.DotProduct(ax, d)) > 0.999)
            {
                // ¾ окръжност (отворена в горния десен квадрант)
                res.Add(new ArcEntity { Center = P(t.Start), Radius = R, StartAngle = 90, EndAngle = 0, Layer = thinLayer });
            }
            else if (Math.Abs(Vector3D.DotProduct(ax, d)) < 1e-3)
            {
                var side = Vector3D.CrossProduct(ax, d); side.Normalize();
                var end = t.Start + ax * t.Length;
                foreach (var sg in new[] { -1.0, 1.0 })
                    res.Add(new LineEntity { P1 = P(t.Start + side * (R * sg)), P2 = P(end + side * (R * sg)), Layer = side3 });
                res.Add(new LineEntity { P1 = P(end + side * R), P2 = P(end - side * R), Layer = side3 });
            }
        }
        return res;
    }

    // ───────────── Изгледи ─────────────

    public static ViewResult MakeView(List<Tri> tris, ViewKind kind, bool includeHidden)
    {
        var r = new ViewResult();
        double size = SizeOf(Bounds(tris));
        r.Lines.AddRange(Cleanup(Project(tris, kind, includeHidden, null), size));
        return r;
    }

    /// <summary>Разрез с равнина Y = y0, гледан отпред (предната част е премахната).</summary>
    public static ViewResult MakeSection(List<Tri> tris, double y0, double hatchStep)
    {
        var r = new ViewResult();
        double size = SizeOf(Bounds(tris));
        y0 += size * 1.37e-7; // избягва върхове точно в равнината
        var cut = SectionSegments(tris, y0);
        var behind = ClipBehind(tris, y0);
        var segs = Project(behind, ViewKind.Front, false, p => cut.Count > 0 && EvenOdd(p, cut));
        segs.AddRange(cut.Select(c => new Seg2(c.A, c.B, false)));
        r.Lines.AddRange(Cleanup(segs, size));
        r.Hatch.AddRange(Hatch(cut, hatchStep, 45));
        return r;
    }

    /// <summary>Проектира ръбовете (остри ръбове + силуети) и ги класифицира като видими/скрити.</summary>
    public static List<Seg2> Project(List<Tri> tris, ViewKind kind, bool includeHidden, Func<Point, bool>? cutRegion)
    {
        var result = new List<Seg2>();
        if (tris.Count == 0) return result;
        var (R, U, D) = Basis(kind);
        double size = SizeOf(Bounds(tris));
        double q = size * 1e-6, depthEps = size * 1e-5;
        int n = tris.Count;

        Point P2(Point3D p) => new(p.X * R.X + p.Y * R.Y + p.Z * R.Z, p.X * U.X + p.Y * U.Y + p.Z * U.Z);
        double W(Point3D p) => p.X * D.X + p.Y * D.Y + p.Z * D.Z;

        // проектирани триъгълници + решетка за бързо търсене
        var pa = new Point[n]; var pb = new Point[n]; var pc = new Point[n];
        var wa = new double[n]; var wb = new double[n]; var wc = new double[n];
        var area = new double[n]; var box = new Rect[n];
        var all = Rect.Empty;
        for (int i = 0; i < n; i++)
        {
            var t = tris[i];
            pa[i] = P2(t.A); pb[i] = P2(t.B); pc[i] = P2(t.C);
            wa[i] = W(t.A); wb[i] = W(t.B); wc[i] = W(t.C);
            area[i] = Cr(pb[i] - pa[i], pc[i] - pa[i]);
            box[i] = new Rect(pa[i], pb[i]);
            box[i].Union(pc[i]);
            all.Union(box[i]);
        }
        var grid = new Grid2(all, 64);
        double minArea = size * size * 1e-10;
        for (int i = 0; i < n; i++) if (Math.Abs(area[i]) > minArea) grid.Add(i, box[i]);

        bool Occluded(Point p, double w, List<int> own)
        {
            if (cutRegion != null && cutRegion(p)) return true;
            foreach (int t in grid.Query(p))
            {
                if (own.Contains(t) || !box[t].Contains(p)) continue;
                double s = Cr(p - pa[t], pc[t] - pa[t]) / area[t];
                double u = Cr(pb[t] - pa[t], p - pa[t]) / area[t];
                const double e = 1e-7;
                if (s <= e || u <= e || 1 - s - u <= e) continue;
                double depth = wa[t] * (1 - s - u) + wb[t] * s + wc[t] * u;
                if (depth > w + depthEps) return true;
            }
            return false;
        }

        // ръбове → съседни триъгълници
        var edges = new Dictionary<(long, long, long, long, long, long), List<int>>();
        (long, long, long) K(Point3D p) => ((long)Math.Round(p.X / q), (long)Math.Round(p.Y / q), (long)Math.Round(p.Z / q));
        void AddEdge(Point3D a, Point3D b, int t)
        {
            var ka = K(a); var kb = K(b);
            if (ka == kb) return;
            var key = ka.CompareTo(kb) <= 0
                ? (ka.Item1, ka.Item2, ka.Item3, kb.Item1, kb.Item2, kb.Item3)
                : (kb.Item1, kb.Item2, kb.Item3, ka.Item1, ka.Item2, ka.Item3);
            if (!edges.TryGetValue(key, out var l)) edges[key] = l = new List<int>(2);
            l.Add(t);
        }
        for (int i = 0; i < n; i++)
        {
            AddEdge(tris[i].A, tris[i].B, i);
            AddEdge(tris[i].B, tris[i].C, i);
            AddEdge(tris[i].C, tris[i].A, i);
        }

        double cosSharp = Math.Cos(25 * Math.PI / 180);
        foreach (var kv in edges)
        {
            var ts = kv.Value;
            bool include;
            if (ts.Count == 2)
            {
                var n1 = tris[ts[0]].N; var n2 = tris[ts[1]].N;
                double d1 = Vector3D.DotProduct(n1, D), d2 = Vector3D.DotProduct(n2, D);
                include = Vector3D.DotProduct(n1, n2) < cosSharp
                          || (d1 > 1e-9 && d2 < -1e-9) || (d1 < -1e-9 && d2 > 1e-9);
            }
            else include = true; // граничен или неманифолдов ръб

            if (!include) continue;
            var k = kv.Key;
            var P = new Point3D(k.Item1 * q, k.Item2 * q, k.Item3 * q);
            var Q = new Point3D(k.Item4 * q, k.Item5 * q, k.Item6 * q);
            Point a2 = P2(P), b2 = P2(Q);
            double len = (b2 - a2).Length;
            if (len < q * 10) continue; // ръб, успореден на погледа

            int pieces = Math.Clamp((int)Math.Ceiling(len / size * 60), 1, 60);
            bool cur = false;
            Point start = a2;
            for (int i = 0; i < pieces; i++)
            {
                double t0 = (double)i / pieces, tm = (i + 0.5) / pieces;
                var m3 = P + (Q - P) * tm;
                bool hid = Occluded(P2(m3), W(m3), ts);
                var p0 = a2 + (b2 - a2) * t0;
                if (i == 0) { cur = hid; start = p0; }
                else if (hid != cur)
                {
                    if (!cur || includeHidden) result.Add(new Seg2(start, p0, cur));
                    cur = hid; start = p0;
                }
            }
            if (!cur || includeHidden) result.Add(new Seg2(start, b2, cur));
        }
        return result;
    }

    // ───────────── Почистване: сливане на колинеарни, премахване на дубликати ─────────────

    sealed class LineGroup
    {
        public Vector Dir, Nrm;
        public double SumC;
        public int Count;
        public readonly List<(double T0, double T1, bool Hidden)> Spans = new();
    }

    public static List<Seg2> Cleanup(List<Seg2> segs, double size)
    {
        const double tolA = 1e-4;
        double tolC = size * 1e-4 + 1e-9;
        var groups = new Dictionary<(long, long), LineGroup>();
        foreach (var s in segs)
        {
            var d = s.B - s.A;
            if (d.Length < tolC) continue;
            double th = Math.Atan2(d.Y, d.X);
            if (th < 0) th += Math.PI;
            if (th > Math.PI - tolA / 2) th -= Math.PI;
            var dir = new Vector(Math.Cos(th), Math.Sin(th));
            var nrm = new Vector(-dir.Y, dir.X);
            double c = s.A.X * nrm.X + s.A.Y * nrm.Y;
            var key = ((long)Math.Round(th / tolA), (long)Math.Round(c / tolC));
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = new LineGroup { Dir = dir, Nrm = nrm };
            g.SumC += s.A.X * g.Nrm.X + s.A.Y * g.Nrm.Y;
            g.Count++;
            double ta = s.A.X * g.Dir.X + s.A.Y * g.Dir.Y, tb = s.B.X * g.Dir.X + s.B.Y * g.Dir.Y;
            g.Spans.Add((Math.Min(ta, tb), Math.Max(ta, tb), s.Hidden));
        }

        var outList = new List<Seg2>();
        foreach (var g in groups.Values)
        {
            double c = g.SumC / g.Count;
            var vis = Union(g.Spans.Where(x => !x.Hidden).Select(x => (x.T0, x.T1)), tolC);
            var hid = Union(g.Spans.Where(x => x.Hidden).Select(x => (x.T0, x.T1)), tolC);
            Point At(double t) => new(g.Dir.X * t + g.Nrm.X * c, g.Dir.Y * t + g.Nrm.Y * c);
            foreach (var (a, b) in vis) outList.Add(new Seg2(At(a), At(b), false));
            foreach (var (a, b) in Subtract(hid, vis, tolC * 10)) outList.Add(new Seg2(At(a), At(b), true));
        }
        return outList;
    }

    static List<(double A, double B)> Union(IEnumerable<(double A, double B)> spans, double tol)
    {
        var res = new List<(double A, double B)>();
        foreach (var s in spans.OrderBy(x => x.A))
        {
            if (res.Count > 0 && s.A <= res[^1].B + tol) res[^1] = (res[^1].A, Math.Max(res[^1].B, s.B));
            else res.Add(s);
        }
        return res;
    }

    static List<(double A, double B)> Subtract(List<(double A, double B)> spans, List<(double A, double B)> cut, double minLen)
    {
        var res = new List<(double A, double B)>();
        foreach (var s in spans)
        {
            var pieces = new List<(double A, double B)> { s };
            foreach (var c in cut)
            {
                var next = new List<(double A, double B)>();
                foreach (var p in pieces)
                {
                    if (c.B <= p.A || c.A >= p.B) { next.Add(p); continue; }
                    if (c.A > p.A) next.Add((p.A, c.A));
                    if (c.B < p.B) next.Add((c.B, p.B));
                }
                pieces = next;
            }
            res.AddRange(pieces.Where(p => p.B - p.A > minLen));
        }
        return res;
    }

    // ───────────── Разрез ─────────────

    /// <summary>Сечение на триъгълниците с равнината Y = y0 → отсечки в координати (X, Z).</summary>
    public static List<(Point A, Point B)> SectionSegments(List<Tri> tris, double y0)
    {
        var res = new List<(Point, Point)>();
        foreach (var t in tris)
        {
            var v = new[] { t.A, t.B, t.C };
            var pts = new List<Point>(2);
            for (int i = 0; i < 3; i++)
            {
                var p = v[i]; var q = v[(i + 1) % 3];
                double dp = p.Y - y0, dq = q.Y - y0;
                if ((dp < 0) == (dq < 0)) continue;
                double k = dp / (dp - dq);
                pts.Add(new Point(p.X + (q.X - p.X) * k, p.Z + (q.Z - p.Z) * k));
            }
            if (pts.Count == 2 && (pts[1] - pts[0]).Length > 1e-12) res.Add((pts[0], pts[1]));
        }
        return res;
    }

    /// <summary>Оставя само частта на триъгълниците зад равнината (Y ≥ y0).</summary>
    public static List<Tri> ClipBehind(List<Tri> tris, double y0)
    {
        var res = new List<Tri>();
        foreach (var t in tris)
        {
            var v = new[] { t.A, t.B, t.C };
            var outPts = new List<Point3D>(4);
            for (int i = 0; i < 3; i++)
            {
                var cur = v[i]; var prev = v[(i + 2) % 3];
                bool cin = cur.Y >= y0, pin = prev.Y >= y0;
                if (cin != pin)
                {
                    double k = (y0 - prev.Y) / (cur.Y - prev.Y);
                    outPts.Add(prev + (cur - prev) * k);
                }
                if (cin) outPts.Add(cur);
            }
            for (int i = 1; i + 1 < outPts.Count; i++)
                res.Add(new Tri { A = outPts[0], B = outPts[i], C = outPts[i + 1], N = t.N });
        }
        return res;
    }

    public static bool EvenOdd(Point p, List<(Point A, Point B)> segs)
    {
        bool inside = false;
        foreach (var (a, b) in segs)
        {
            if ((a.Y > p.Y) == (b.Y > p.Y)) continue;
            double x = a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
            if (x > p.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>Щриховка под ъгъл (правило четно-нечетно, поддържа отвори).</summary>
    public static List<(Point A, Point B)> Hatch(List<(Point A, Point B)> segs, double step, double angleDeg)
    {
        var res = new List<(Point, Point)>();
        if (segs.Count == 0 || step <= 0) return res;
        double a = angleDeg * Math.PI / 180, ca = Math.Cos(a), sa = Math.Sin(a);
        Point Rot(Point p) => new(p.X * ca + p.Y * sa, -p.X * sa + p.Y * ca);
        Point Back(Point p) => new(p.X * ca - p.Y * sa, p.X * sa + p.Y * ca);
        var rs = segs.Select(s => (A: Rot(s.A), B: Rot(s.B))).ToList();
        double ymin = rs.Min(s => Math.Min(s.A.Y, s.B.Y)), ymax = rs.Max(s => Math.Max(s.A.Y, s.B.Y));
        int lines = 0;
        for (double y = Math.Ceiling(ymin / step) * step; y <= ymax && lines < 5000; y += step, lines++)
        {
            var xs = new List<double>();
            foreach (var (p, q) in rs)
            {
                if ((p.Y <= y && y < q.Y) || (q.Y <= y && y < p.Y))
                    xs.Add(p.X + (y - p.Y) * (q.X - p.X) / (q.Y - p.Y));
            }
            xs.Sort();
            for (int i = 0; i + 1 < xs.Count; i += 2)
                if (xs[i + 1] - xs[i] > 1e-9) res.Add((Back(new Point(xs[i], y)), Back(new Point(xs[i + 1], y))));
        }
        return res;
    }

    static double Cr(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;

    /// <summary>Равномерна 2D решетка за бързо намиране на триъгълници около точка.</summary>
    sealed class Grid2
    {
        readonly Rect b;
        readonly int nx, ny;
        readonly List<int>[] cells;
        static readonly List<int> Empty = new();

        public Grid2(Rect bounds, int n)
        {
            b = bounds.IsEmpty ? new Rect(0, 0, 1, 1) : bounds;
            if (b.Width <= 0) b.Width = 1;
            if (b.Height <= 0) b.Height = 1;
            nx = ny = n;
            cells = new List<int>[nx * ny];
        }

        int Cx(double x) => Math.Clamp((int)((x - b.X) / b.Width * nx), 0, nx - 1);
        int Cy(double y) => Math.Clamp((int)((y - b.Y) / b.Height * ny), 0, ny - 1);

        public void Add(int id, Rect r)
        {
            for (int i = Cx(r.Left); i <= Cx(r.Right); i++)
                for (int j = Cy(r.Top); j <= Cy(r.Bottom); j++)
                    (cells[j * nx + i] ??= new List<int>()).Add(id);
        }

        public List<int> Query(Point p)
        {
            if (p.X < b.Left || p.X > b.Right || p.Y < b.Top || p.Y > b.Bottom) return Empty;
            return cells[Cy(p.Y) * nx + Cx(p.X)] ?? Empty;
        }
    }
}
