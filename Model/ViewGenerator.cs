using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

public readonly record struct Seg2(Point A, Point B, bool Hidden);

/// <summary>Истинска окръжност/дъга в изгледа (0.55): център, радиус, начален ъгъл и обхват (°, обратно на часовника).</summary>
public readonly record struct ViewArc(Point C, double R, double Start, double Sweep, bool Hidden)
{
    public bool Full => Sweep >= 359.99;
}

public enum ViewKind { Front, Top, Left }

/// <summary>Резултат от един изглед: линии (видими/скрити), щриховка и граници.</summary>
public sealed class ViewResult
{
    public List<Seg2> Lines { get; } = new();
    /// <summary>Окръжностите и дъгите от цилиндри/отвори, гледани по оста (вместо къси отсечки).</summary>
    public List<ViewArc> Arcs { get; } = new();
    public List<(Point A, Point B)> Hatch { get; } = new();
    public Rect Bounds
    {
        get
        {
            var r = Rect.Empty;
            foreach (var s in Lines) { r.Union(s.A); r.Union(s.B); }
            foreach (var a in Arcs) { r.Union(new Point(a.C.X - a.R, a.C.Y - a.R)); r.Union(new Point(a.C.X + a.R, a.C.Y + a.R)); }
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

    /// <summary>Изглед, в който кръговите ръбове (circles — от Circles3D), гледани по оста си, са истински
    /// окръжности/дъги (видими и скрити части поотделно), а не къси отсечки.</summary>
    public static ViewResult MakeView(List<Tri> tris, ViewKind kind, bool includeHidden, List<(Point3D P, Vector3D N, double R)> circles)
    {
        var r = MakeView(tris, kind, includeHidden);
        FitArcs(r, circles, kind, SizeOf(Bounds(tris)));
        return r;
    }

    /// <summary>Кръговите ръбове на тялото (отвори, валове, челата на цилиндри) — от PartGeometry:
    /// кръговите контури на плоските стени и осите на цилиндричните стени (устойчиво и след изрязване).</summary>
    public static List<(Point3D P, Vector3D N, double R)> Circles3D(List<Tri> tris)
    {
        if (tris.Count == 0) return new();
        try
        {
            var g = PartGeometry.FromTriangles(tris.Select(t => (t.A, t.B, t.C)));
            var res = g.Circles().Select(c => (c.P, c.N, c.R)).ToList();
            var seen = new bool[g.Count];
            for (int t = 0; t < g.Count; t++)
            {
                if (seen[t]) continue;
                var region = g.SmoothRegion(t);
                foreach (int i in region) seen[i] = true;
                if (region.Count < 6 || region.All(i => Vector3D.DotProduct(g.N[i], g.N[t]) > 0.9999)) continue;
                if (g.Axis(t) is { IsAxis: true } ax && ax.Radius > 1e-6)
                    res.Add((ax.P, ax.N, ax.Radius));
            }
            return res;
        }
        catch { return new(); }
    }

    /// <summary>Заменя отсечките, които лежат на окръжност (хорди на многоъгълника), с истински дъги.</summary>
    public static void FitArcs(ViewResult v, IEnumerable<(Point3D P, Vector3D N, double R)> circles, ViewKind kind, double size)
    {
        var (R, U, D) = Basis(kind);
        double eps = size * 1e-5 + 1e-9;
        var cand = new List<(Point C, double Rad)>();
        foreach (var c in circles)
        {
            if (Math.Abs(Vector3D.DotProduct(c.N, D)) < 0.9999 || c.R < eps * 10) continue;
            var p = new Point(Vector3D.DotProduct((Vector3D)c.P, R), Vector3D.DotProduct((Vector3D)c.P, U));
            if (!cand.Any(x => Geo.Dist(x.C, p) < eps * 10 && Math.Abs(x.Rad - c.R) < eps * 10)) cand.Add((p, c.R));
        }
        if (cand.Count == 0) return;
        var vis = new List<(double S, double E)>[cand.Count];
        var hid = new List<(double S, double E)>[cand.Count];
        var rsum = new double[cand.Count]; var rn = new int[cand.Count];
        for (int i = 0; i < cand.Count; i++) { vis[i] = new(); hid[i] = new(); }
        var keep = new List<Seg2>();
        foreach (var s in v.Lines)
        {
            int best = -1; double bestErr = double.MaxValue;
            double len = (s.B - s.A).Length;
            for (int i = 0; i < cand.Count; i++)
            {
                var (c, rr) = cand[i];
                if (len > 0.8 * rr) continue;
                bool On(Point q) { double d = Geo.Dist(q, c); return d >= rr * 0.92 - eps && d <= rr + eps; }
                if (!On(s.A) || !On(s.B) || !On(Geo.Mid(s.A, s.B))) continue;
                double err = Math.Abs(Geo.Dist(s.A, c) - rr) + Math.Abs(Geo.Dist(s.B, c) - rr);
                if (err < bestErr) { bestErr = err; best = i; }
            }
            if (best < 0) { keep.Add(s); continue; }
            var (cc, _) = cand[best];
            double a0 = Geo.NormDeg(Geo.AngleDeg(cc, s.A)), a1 = Geo.NormDeg(Geo.AngleDeg(cc, s.B));
            double sw = Geo.NormDeg(a1 - a0);
            if (sw > 180) { (a0, a1) = (a1, a0); sw = 360 - sw; }
            (s.Hidden ? hid[best] : vis[best]).Add((a0, a0 + sw));
            rsum[best] = Math.Max(rsum[best], Math.Max(Geo.Dist(s.A, cc), Geo.Dist(s.B, cc))); rn[best]++;
        }
        v.Lines.Clear();
        v.Lines.AddRange(keep);
        for (int i = 0; i < cand.Count; i++)
        {
            var c = cand[i].C;
            if (rn[i] == 0) continue;
            double rr = rsum[i];   // върховете на мрежата лежат точно на окръжността, вътрешните точки — навътре
            double snap = Math.Round(rr, 3);
            if (Math.Abs(rr - snap) < eps * 10 + 1e-4) rr = snap;   // мрежата е закръглена — номиналният размер е на 0,001 мм
            var vu = ArcUnion(vis[i]);
            foreach (var (s, e) in vu) v.Arcs.Add(new ViewArc(c, rr, Geo.NormDeg(s), Math.Min(360, e - s), false));
            foreach (var (s, e) in ArcSubtract(ArcUnion(hid[i]), vu))
                v.Arcs.Add(new ViewArc(c, rr, Geo.NormDeg(s), Math.Min(360, e - s), true));
        }
    }

    const double ArcTol = 0.02;   // градуса

    /// <summary>Обединение на дъги [S, E] (S в [0, 360), E − S ≤ 360); пълна окръжност → (0, 360).</summary>
    static List<(double S, double E)> ArcUnion(List<(double S, double E)> l)
    {
        var res = new List<(double S, double E)>();
        foreach (var x in l.OrderBy(x => x.S))
        {
            if (res.Count > 0 && x.S <= res[^1].E + ArcTol) res[^1] = (res[^1].S, Math.Max(res[^1].E, x.E));
            else res.Add(x);
        }
        if (res.Count > 1 && res[^1].E >= res[0].S + 360 - ArcTol)
        {
            res[0] = (res[^1].S - 360, Math.Max(res[0].E, res[^1].E - 360));
            res.RemoveAt(res.Count - 1);
        }
        if (res.Count == 1 && res[0].E - res[0].S >= 360 - ArcTol) return new() { (0, 360) };
        return res.Where(x => x.E - x.S > ArcTol).ToList();
    }

    /// <summary>Частите от дъгите a, които не са в b (по окръжността).</summary>
    static List<(double S, double E)> ArcSubtract(List<(double S, double E)> a, List<(double S, double E)> b)
    {
        var res = new List<(double S, double E)>();
        foreach (var h in a)
        {
            var parts = new List<(double S, double E)> { h };
            foreach (var bv in b)
                foreach (var k in new[] { -360.0, 0, 360 })
                {
                    double bs = bv.S + k, be = bv.E + k;
                    var next = new List<(double, double)>();
                    foreach (var (s, e) in parts)
                    {
                        if (be <= s + ArcTol || bs >= e - ArcTol) { next.Add((s, e)); continue; }
                        if (bs > s + ArcTol) next.Add((s, bs));
                        if (be < e - ArcTol) next.Add((be, e));
                    }
                    parts = next;
                }
            res.AddRange(parts.Where(x => x.E - x.S > ArcTol));
        }
        return res;
    }

    /// <summary>Махa „шевовете“ вътре в плоска стена: единичен ръб, от чиято друга страна (в същата
    /// равнина) има друг триъгълник от същата стена, не е истински ръб — булевите операции оставят
    /// такива при несъгласувано триангулиране.</summary>
    static void DropFlatSeams(Dictionary<(long, long, long, long, long, long), List<int>> edges, List<Tri> tris, double q, double size)
    {
        var singles = edges.Where(kv => kv.Value.Count == 1).Select(kv => kv.Key).ToList();
        if (singles.Count == 0 || singles.Count > 50000) return;
        double cell = Math.Max(size / 48, q * 100);
        (long, long, long) C(Point3D p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));
        var grid = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < tris.Count; i++)
        {
            var t = tris[i];
            var lo = C(new Point3D(Math.Min(t.A.X, Math.Min(t.B.X, t.C.X)), Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)), Math.Min(t.A.Z, Math.Min(t.B.Z, t.C.Z))));
            var hi = C(new Point3D(Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)), Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)), Math.Max(t.A.Z, Math.Max(t.B.Z, t.C.Z))));
            if ((hi.Item1 - lo.Item1 + 1) * (hi.Item2 - lo.Item2 + 1) * (hi.Item3 - lo.Item3 + 1) > 4096) continue;
            for (long x = lo.Item1; x <= hi.Item1; x++)
                for (long y = lo.Item2; y <= hi.Item2; y++)
                    for (long z = lo.Item3; z <= hi.Item3; z++)
                    {
                        if (!grid.TryGetValue((x, y, z), out var l)) grid[(x, y, z)] = l = new();
                        l.Add(i);
                    }
        }
        double planeTol = q * 20, inset = q * 30;
        bool Covered(Point3D p, Vector3D n, int self)
        {
            if (!grid.TryGetValue(C(p), out var l)) return false;
            foreach (int j in l)
            {
                if (j == self) continue;
                var t = tris[j];
                if (Vector3D.DotProduct(t.N, n) < 0.9999 || Math.Abs(Vector3D.DotProduct(p - t.A, t.N)) > planeTol) continue;
                var e0 = t.B - t.A; var e1 = t.C - t.A; var w = p - t.A;
                double d00 = Vector3D.DotProduct(e0, e0), d01 = Vector3D.DotProduct(e0, e1), d11 = Vector3D.DotProduct(e1, e1);
                double d20 = Vector3D.DotProduct(w, e0), d21 = Vector3D.DotProduct(w, e1);
                double den = d00 * d11 - d01 * d01;
                if (Math.Abs(den) < 1e-30) continue;
                double v = (d11 * d20 - d01 * d21) / den, u = (d00 * d21 - d01 * d20) / den;
                if (v >= -1e-9 && u >= -1e-9 && v + u <= 1 + 1e-9) return true;
            }
            return false;
        }
        foreach (var k in singles)
        {
            int ti = edges[k][0];
            var t = tris[ti];
            var a = new Point3D(k.Item1 * q, k.Item2 * q, k.Item3 * q);
            var b = new Point3D(k.Item4 * q, k.Item5 * q, k.Item6 * q);
            var ab = b - a;
            if (ab.LengthSquared < inset * inset * 4) continue;
            var out_ = Vector3D.CrossProduct(ab, t.N);
            if (out_.LengthSquared < 1e-30) continue;
            out_.Normalize();
            var cen = new Point3D((t.A.X + t.B.X + t.C.X) / 3, (t.A.Y + t.B.Y + t.C.Y) / 3, (t.A.Z + t.B.Z + t.C.Z) / 3);
            if (Vector3D.DotProduct(cen - a, out_) > 0) out_ = -out_;
            bool all = true;
            foreach (double f in new[] { 0.2, 0.5, 0.8 })
                if (!Covered(a + ab * f + out_ * inset, t.N, ti)) { all = false; break; }
            if (all) edges.Remove(k);
        }
    }

    /// <summary>След булеви операции мрежата има Т-възли: дълъг ръб от едната страна срещу няколко къси
    /// от другата. Без това такива ръбове изглеждат „гранични“ и в изгледа излизат фалшиви линии по
    /// плоските стени. Разделя единичните ръбове в точките на другите единични ръбове, лежащи върху тях.</summary>
    static void SplitTJunctions(Dictionary<(long, long, long, long, long, long), List<int>> edges, double q, double size)
    {
        var singles = edges.Where(kv => kv.Value.Count == 1).Select(kv => kv.Key).ToList();
        if (singles.Count == 0 || singles.Count > 50000) return;
        static Point3D A(in (long, long, long, long, long, long) k, double q) => new(k.Item1 * q, k.Item2 * q, k.Item3 * q);
        static Point3D B(in (long, long, long, long, long, long) k, double q) => new(k.Item4 * q, k.Item5 * q, k.Item6 * q);
        var verts = new HashSet<(long, long, long)>();
        foreach (var k in singles) { verts.Add((k.Item1, k.Item2, k.Item3)); verts.Add((k.Item4, k.Item5, k.Item6)); }
        double cell = Math.Max(size / 64, q * 100);
        var grid = new Dictionary<(long, long, long), List<Point3D>>();
        (long, long, long) C(Point3D p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));
        foreach (var v in verts)
        {
            var p = new Point3D(v.Item1 * q, v.Item2 * q, v.Item3 * q);
            var c = C(p);
            if (!grid.TryGetValue(c, out var l)) grid[c] = l = new();
            l.Add(p);
        }
        double tol = q * 20;
        foreach (var k in singles)
        {
            var a = A(k, q); var b = B(k, q);
            var ab = b - a; double len2 = ab.LengthSquared;
            if (len2 < tol * tol) continue;
            var ca = C(a); var cb = C(b);
            long nx = Math.Abs(ca.Item1 - cb.Item1) + 1, ny = Math.Abs(ca.Item2 - cb.Item2) + 1, nz = Math.Abs(ca.Item3 - cb.Item3) + 1;
            if (nx * ny * nz > 4096) continue;
            var cuts = new List<double>();
            for (long x = Math.Min(ca.Item1, cb.Item1); x <= Math.Max(ca.Item1, cb.Item1); x++)
                for (long y = Math.Min(ca.Item2, cb.Item2); y <= Math.Max(ca.Item2, cb.Item2); y++)
                    for (long z = Math.Min(ca.Item3, cb.Item3); z <= Math.Max(ca.Item3, cb.Item3); z++)
                    {
                        if (!grid.TryGetValue((x, y, z), out var l)) continue;
                        foreach (var p in l)
                        {
                            double t = Vector3D.DotProduct(p - a, ab) / len2;
                            if (t * t * len2 < tol * tol || (1 - t) * (1 - t) * len2 < tol * tol || t <= 0 || t >= 1) continue;
                            if ((a + ab * t - p).LengthSquared < tol * tol) cuts.Add(t);
                        }
                    }
            if (cuts.Count == 0) continue;
            int tri = edges[k][0];
            edges.Remove(k);
            cuts.Sort(); cuts.Insert(0, 0); cuts.Add(1);
            (long, long, long) Key(Point3D p) => ((long)Math.Round(p.X / q), (long)Math.Round(p.Y / q), (long)Math.Round(p.Z / q));
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                var ka = Key(a + ab * cuts[i]); var kb = Key(a + ab * cuts[i + 1]);
                if (ka == kb) continue;
                var key = ka.CompareTo(kb) <= 0
                    ? (ka.Item1, ka.Item2, ka.Item3, kb.Item1, kb.Item2, kb.Item3)
                    : (kb.Item1, kb.Item2, kb.Item3, ka.Item1, ka.Item2, ka.Item3);
                if (!edges.TryGetValue(key, out var l)) edges[key] = l = new List<int>(2);
                if (!l.Contains(tri)) l.Add(tri);
            }
        }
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
                const double e = -1e-9; // точка точно върху общ ръб на два предни триъгълника също е закрита
                if (s < e || u < e || 1 - s - u < e) continue;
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
        SplitTJunctions(edges, q, size);
        DropFlatSeams(edges, tris, q, size);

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
