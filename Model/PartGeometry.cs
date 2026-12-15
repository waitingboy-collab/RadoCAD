using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Геометрията на детайл в собствените му координати: триъгълници, съседство,
/// плоски лица, цилиндрични повърхности, кръгови ръбове (отвори) и точки за привличане.
/// Изчислява се веднъж за форма на детайла (кеш по геометричния ключ).
/// </summary>
public sealed class PartGeometry
{
    public readonly List<Point3D> A = new(), B = new(), C = new();
    public readonly List<Vector3D> N = new();
    /// <summary>Индекс на първия триъгълник на всяко тяло на детайла.</summary>
    public readonly List<int> SolidStart = new();
    public Rect3D Bounds = Rect3D.Empty;
    public double Size => Bounds.IsEmpty ? 1 : Math.Max(1e-6, Math.Max(Bounds.SizeX, Math.Max(Bounds.SizeY, Bounds.SizeZ)));

    int[][] nbr = Array.Empty<int[]>();
    int[] planeId = Array.Empty<int>();
    readonly List<GeomRef> planes = new();
    List<(Point3D P, Vector3D N, double R, int Plane)>? circles;
    List<Point3D>? snaps;

    public int Count => A.Count;

    static readonly object gate = new();
    static readonly Dictionary<string, PartGeometry> cache = new();

    public static PartGeometry Of(PartDef p)
    {
        var key = p.GeometryKey();
        lock (gate) if (cache.TryGetValue(key, out var g)) return g;
        var built = Build(p.Solids);
        lock (gate)
        {
            if (cache.Count > 256) cache.Clear();
            cache[key] = built;
        }
        return built;
    }

    public static PartGeometry Build(IEnumerable<Solid3D> solids)
    {
        var g = new PartGeometry();
        foreach (var s in solids)
        {
            g.SolidStart.Add(g.Count);
            g.AddTriangles(MeshOps.WorldTriangles(s, Frame3D.Identity));
        }
        g.BuildAdjacency();
        g.BuildPlanes();
        return g;
    }

    /// <summary>Геометрията на тяло, дадено направо с триъгълници (напр. междинно тяло на детайл с история).</summary>
    public static PartGeometry FromTriangles(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris)
    {
        var g = new PartGeometry();
        g.SolidStart.Add(0);
        g.AddTriangles(tris);
        g.BuildAdjacency();
        g.BuildPlanes();
        return g;
    }

    void AddTriangles(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris)
    {
        foreach (var (a, b, c) in tris)
        {
            var n = Vector3D.CrossProduct(b - a, c - a);
            if (n.LengthSquared < 1e-24) { n = new Vector3D(0, 0, 1); }
            else n /= n.Length;
            A.Add(a); B.Add(b); C.Add(c); N.Add(n);
            Bounds.Union(a); Bounds.Union(b); Bounds.Union(c);
        }
    }

    public Point3D Centroid(int t) => new((A[t].X + B[t].X + C[t].X) / 3, (A[t].Y + B[t].Y + C[t].Y) / 3, (A[t].Z + B[t].Z + C[t].Z) / 3);
    public Point3D V(int t, int k) => k == 0 ? A[t] : k == 1 ? B[t] : C[t];
    public double Area(int t) => Vector3D.CrossProduct(B[t] - A[t], C[t] - A[t]).Length / 2;

    // ───────────── Съседство (по общи ръбове след „заваряване“ на върховете) ─────────────

    int[,] vid = new int[0, 3];

    void BuildAdjacency()
    {
        double q = Size * 1e-7 + 1e-9;
        var weld = new Dictionary<(long, long, long), int>();
        int Id(Point3D p)
        {
            var k = ((long)Math.Round(p.X / q), (long)Math.Round(p.Y / q), (long)Math.Round(p.Z / q));
            if (!weld.TryGetValue(k, out int id)) { id = weld.Count; weld[k] = id; }
            return id;
        }
        vid = new int[Count, 3];
        var edges = new Dictionary<(int, int), List<int>>();
        for (int t = 0; t < Count; t++)
        {
            for (int k = 0; k < 3; k++) vid[t, k] = Id(V(t, k));
            for (int k = 0; k < 3; k++)
            {
                int u = vid[t, k], w = vid[t, (k + 1) % 3];
                if (u == w) continue;
                var e = u < w ? (u, w) : (w, u);
                if (!edges.TryGetValue(e, out var l)) edges[e] = l = new List<int>(2);
                l.Add(t);
            }
        }
        var tmp = new List<int>[Count];
        for (int t = 0; t < Count; t++) tmp[t] = new List<int>(3);
        foreach (var l in edges.Values)
            for (int i = 0; i < l.Count; i++)
                for (int j = 0; j < l.Count; j++)
                    if (i != j && !tmp[l[i]].Contains(l[j])) tmp[l[i]].Add(l[j]);
        // CSG разделя ръбовете (Т-съединения) — свързваме и триъгълници, които делят връх и равнина
        var byVertex = new Dictionary<int, List<int>>();
        for (int t = 0; t < Count; t++)
            for (int k = 0; k < 3; k++)
            {
                if (!byVertex.TryGetValue(vid[t, k], out var l)) byVertex[vid[t, k]] = l = new List<int>();
                l.Add(t);
            }
        foreach (var l in byVertex.Values)
        {
            if (l.Count > 64) continue;
            foreach (int i in l)
                foreach (int j in l)
                    if (i != j && !tmp[i].Contains(j) && Vector3D.DotProduct(N[i], N[j]) > 0.99999 && SamePlane(i, j))
                        tmp[i].Add(j);
        }
        nbr = tmp.Select(l => l.ToArray()).ToArray();
    }

    bool SamePlane(int i, int j) => Math.Abs(Vector3D.DotProduct(N[i], Centroid(j) - A[i])) < Size * 1e-6 + 1e-9;

    // ───────────── Плоски лица ─────────────

    void BuildPlanes()
    {
        planeId = Enumerable.Repeat(-1, Count).ToArray();
        for (int t = 0; t < Count; t++)
        {
            if (planeId[t] >= 0) continue;
            int id = planes.Count;
            var region = Grow(t, (i, j) => Vector3D.DotProduct(N[i], N[j]) > 0.99999 && SamePlane(t, j));
            double area = 0; var c = new Vector3D();
            foreach (int r in region) { planeId[r] = id; double a = Area(r); area += a; c += (Vector3D)Centroid(r) * a; }
            var p = area > 0 ? (Point3D)(c / area) : Centroid(t);
            planes.Add(new GeomRef { P = p, N = N[t] });
            planeArea.Add(area);
        }
    }

    readonly List<double> planeArea = new();

    /// <summary>Свързана област от триъгълници, в която съседите отговарят на условието.</summary>
    public List<int> Grow(int seed, Func<int, int, bool> ok)
    {
        var seen = new HashSet<int> { seed };
        var stack = new Stack<int>();
        stack.Push(seed);
        var res = new List<int>();
        while (stack.Count > 0)
        {
            int t = stack.Pop();
            res.Add(t);
            foreach (int n in nbr[t])
                if (!seen.Contains(n) && ok(t, n)) { seen.Add(n); stack.Push(n); }
        }
        return res;
    }

    /// <summary>Плоското лице, към което принадлежи триъгълникът (център на тежестта на лицето + нормала).</summary>
    public GeomRef PlanarFace(int tri) => planes[planeId[tri]];

    /// <summary>Номерът на плоското лице на триъгълника (за кръговите ръбове от Circles()).</summary>
    public int PlaneOf(int tri) => planeId[tri];

    /// <summary>Триъгълниците на плоското лице (за оцветяване).</summary>
    public List<int> PlaneTriangles(int tri)
    {
        int id = planeId[tri];
        var l = new List<int>();
        for (int t = 0; t < Count; t++) if (planeId[t] == id) l.Add(t);
        return l;
    }

    public double PlaneArea(int tri) => planeArea[planeId[tri]];

    /// <summary>
    /// Препратка от стара версия на детайла (преди смяна на размер): ако още лежи на лице/ос — null (без промяна).
    /// Иначе точката се „разтяга“ от стария към новия габарит и се взема най-близкото лице със същата нормала
    /// (или най-близката успоредна кръгова ос с близък радиус). Така капакът следва новата височина на кутията.
    /// </summary>
    public GeomRef? Refit(GeomRef r, PartGeometry old)
    {
        var n = r.N / Math.Max(1e-12, r.N.Length);
        double tol = Size * 1e-5 + 1e-6;
        if (!r.IsAxis)
        {
            // 0.78: лицето в старата геометрия; ако още е на мястото си (същата равнина и се застъпва) — без промяна
            int of = old.PlaneAt(r);
            if (of < 0) return FindPlaneTriangles(r).Count > 0 ? null : RefitByStretch(r, old, n);
            if (StillThere(old, of)) return null;
            // иначе — най-подобното лице със същата нормала: място (както е и разтегнато по габарита), лице, съседи
            var oc = old.planes[of].P;
            var oq = Stretch(oc, old.Bounds, Bounds);
            var oNbr = old.NeighbourNormals(of);
            double oArea = Math.Max(1e-12, old.planeArea[of]);
            int best = -1; double bestCost = double.MaxValue;
            for (int id = 0; id < planes.Count; id++)
            {
                if (Vector3D.DotProduct(planes[id].N, n) < 0.9999) continue;
                var c = planes[id].P;
                double pos = Math.Min((c - oc).Length, (c - oq).Length) / Size;
                double area = Math.Abs(Math.Log(Math.Max(1e-12, planeArea[id]) / oArea));
                var nb = NeighbourNormals(id);
                double jac = oNbr.Count + nb.Count == 0 ? 1 : (double)oNbr.Intersect(nb).Count() / oNbr.Union(nb).Count();
                double cost = pos + 0.5 * area + 0.5 * (1 - jac);
                if (cost < bestCost) { bestCost = cost; best = id; }
            }
            if (best < 0) return null;
            // препратката се мести с лицето: точката отива в центъра на новото лице (като при създаването)
            var q = r.P + (planes[best].P - oc);
            return new GeomRef { P = q + n * Vector3D.DotProduct(n, planes[best].P - q), N = r.N, IsAxis = false, Radius = r.Radius };
        }
        // ос: съответната кръгова ос в старата геометрия → най-подобната в новата; препратката се мести с разликата
        static double LineDist(Point3D a, Point3D b, Vector3D n) { var d = b - a; return (d - n * Vector3D.DotProduct(d, n)).Length; }
        bool Par((Point3D P, Vector3D N, double R, int Plane) c) => Math.Abs(Math.Abs(Vector3D.DotProduct(c.N, n)) - 1) < 1e-4;
        var oldC = old.AxisList().Where(Par).OrderBy(c => LineDist(r.P, c.P, n) + Math.Abs(c.R - r.Radius)).ToList();
        if (oldC.Count == 0 || LineDist(r.P, oldC[0].P, n) > 0.05 + 0.02 * r.Radius) return null;
        var o = oldC[0];
        var circ = AxisList().Where(Par).ToList();
        if (circ.Count == 0 || circ.Any(c => LineDist(o.P, c.P, n) < tol && Math.Abs(c.R - o.R) < tol)) return null;
        var qc = Stretch(o.P, old.Bounds, Bounds);
        // 0.78: мястото — по-близкото от „на същото място“ и „разтегнато“ (плочата расте, а отворите остават);
        // радиусът — като отношение, за да не надделее при голяма промяна на диаметъра
        double Cost((Point3D P, Vector3D N, double R, int Plane) c)
            => Math.Min(LineDist(o.P, c.P, n), LineDist(qc, c.P, n)) / Size + 0.5 * Math.Abs(Math.Log(Math.Max(1e-12, c.R) / Math.Max(1e-12, o.R)))
               + 0.2 * Math.Min(Math.Abs(Vector3D.DotProduct(n, c.P - o.P)), Math.Abs(Vector3D.DotProduct(n, c.P - qc))) / Size;
        var bc = circ.OrderBy(Cost).First();
        var shift = bc.P - o.P;
        shift -= n * Vector3D.DotProduct(shift, n);
        return new GeomRef { P = r.P + shift, N = r.N, IsAxis = true, Radius = r.Radius + bc.R - o.R };
    }

    /// <summary>Старият начин (до 0.77): точката се разтяга по габарита и се взема най-близкото лице със същата нормала.</summary>
    GeomRef? RefitByStretch(GeomRef r, PartGeometry old, Vector3D n)
    {
        var q = Stretch(r.P, old.Bounds, Bounds);
        GeomRef? best = null; double bestD = double.MaxValue;
        foreach (var pl in planes)
        {
            if (Vector3D.DotProduct(pl.N, n) < 0.9999) continue;
            double d = Math.Abs(Vector3D.DotProduct(n, pl.P - q));
            if (d < bestD) { bestD = d; best = pl; }
        }
        if (best == null) return null;
        return new GeomRef { P = q + n * Vector3D.DotProduct(n, best.P - q), N = r.N, IsAxis = false, Radius = r.Radius };
    }

    /// <summary>Плоското лице, на което лежи препратката (в равнината му, с най-близък център) или −1.</summary>
    public int PlaneAt(GeomRef r)
    {
        int best = -1; double bestD = double.MaxValue;
        var n = r.N / Math.Max(1e-12, r.N.Length);
        for (int id = 0; id < planes.Count; id++)
        {
            if (Vector3D.DotProduct(planes[id].N, n) < 0.9999) continue;
            if (Math.Abs(Vector3D.DotProduct(n, r.P - planes[id].P)) > Size * 1e-5 + 1e-7) continue;
            double d = (planes[id].P - r.P).Length;
            if (d < bestD) { bestD = d; best = id; }
        }
        return best;
    }

    /// <summary>Лицето от старата геометрия още е тук: в същата равнина има лице, което покрива някоя от точките му.</summary>
    bool StillThere(PartGeometry old, int of)
    {
        var n = old.planes[of].N;
        double tol = Size * 1e-5 + 1e-7;
        var mine = new List<int>();
        for (int id = 0; id < planes.Count; id++)
            if (Vector3D.DotProduct(planes[id].N, n) >= 0.9999 && Math.Abs(Vector3D.DotProduct(n, old.planes[of].P - planes[id].P)) <= tol) mine.Add(id);
        if (mine.Count == 0) return false;
        var tris = new List<int>();
        for (int t = 0; t < Count; t++) if (mine.Contains(planeId[t])) tris.Add(t);
        var samples = new List<int>();
        for (int t = 0; t < old.Count; t++) if (old.planeId[t] == of) samples.Add(t);
        int step = Math.Max(1, samples.Count / 64);
        for (int k = 0; k < samples.Count; k += step)
        {
            var p = old.Centroid(samples[k]);
            foreach (int t in tris) if (Inside(p, t)) return true;
        }
        return false;
    }

    /// <summary>Точката (в равнината на триъгълника) е вътре в него.</summary>
    bool Inside(Point3D p, int t)
    {
        var n = N[t];
        double e = -1e-9 * Size;
        return Vector3D.DotProduct(Vector3D.CrossProduct(B[t] - A[t], p - A[t]), n) >= e
            && Vector3D.DotProduct(Vector3D.CrossProduct(C[t] - B[t], p - B[t]), n) >= e
            && Vector3D.DotProduct(Vector3D.CrossProduct(A[t] - C[t], p - C[t]), n) >= e;
    }

    List<HashSet<(int, int, int)>>? planeNbrs;

    /// <summary>Нормалите (закръглени до ~15°) на лицата, които опират в лицето — „отпечатък“ за разпознаване след промяна.</summary>
    public HashSet<(int, int, int)> NeighbourNormals(int plane)
    {
        if (planeNbrs == null)
        {
            var l = new List<HashSet<(int, int, int)>>();
            for (int i = 0; i < planes.Count; i++) l.Add(new());
            for (int t = 0; t < Count; t++)
                foreach (int m in nbr[t])
                    if (planeId[m] != planeId[t])
                        l[planeId[t]].Add(((int)Math.Round(N[m].X * 4), (int)Math.Round(N[m].Y * 4), (int)Math.Round(N[m].Z * 4)));
            planeNbrs = l;
        }
        return planeNbrs[plane];
    }

    static Point3D Stretch(Point3D p, Rect3D from, Rect3D to)
    {
        if (from.IsEmpty || to.IsEmpty) return p;
        static double S(double v, double a0, double s0, double a1, double s1) => s0 < 1e-9 ? v - a0 + a1 : a1 + (v - a0) / s0 * s1;
        return new Point3D(S(p.X, from.X, from.SizeX, to.X, to.SizeX), S(p.Y, from.Y, from.SizeY, to.Y, to.SizeY), S(p.Z, from.Z, from.SizeZ, to.Z, to.SizeZ));
    }
    /// <summary>Триъгълниците на плоското лице, на което лежи препратката (за оцветяване на ограничение).</summary>
    public List<int> FindPlaneTriangles(GeomRef r)
    {
        int best = -1; double bestD = double.MaxValue;
        var n = r.N / Math.Max(1e-12, r.N.Length);
        for (int id = 0; id < planes.Count; id++)
        {
            if (Vector3D.DotProduct(planes[id].N, n) < 0.9999) continue;
            if (Math.Abs(Vector3D.DotProduct(n, r.P - planes[id].P)) > Size * 1e-5 + 1e-7) continue;
            double d = (planes[id].P - r.P).Length;
            if (d < bestD) { bestD = d; best = id; }
        }
        var l = new List<int>();
        if (best >= 0) for (int t = 0; t < Count; t++) if (planeId[t] == best) l.Add(t);
        return l;
    }

    /// <summary>Гладка (извита) повърхност около триъгълника: съседи с ъгъл между нормалите под 35°.</summary>
    public List<int> SmoothRegion(int tri)
        => Grow(tri, (i, j) => Vector3D.DotProduct(N[i], N[j]) > Math.Cos(35 * Math.PI / 180));

    /// <summary>
    /// Оста на цилиндрична повърхност, изчислена от триъгълниците ѝ: посоката е перпендикулярна
    /// на всички нормали (най-малкото собствено число), центърът и радиусът — от окръжност
    /// по метода на най-малките квадрати. Ако е щракнато плоско лице — най-близкият кръгов ръб (отвор).
    /// </summary>
    public GeomRef? Axis(int tri, Point3D? near = null)
    {
        var region = SmoothRegion(tri);
        if (region.Count >= 6 && CylinderAxis(region) is GeomRef cyl) return cyl;
        // плоско лице: кръговият ръб на лицето, най-близо до точката
        var circ = Circles().Where(c => c.Plane == planeId[tri]).ToList();
        if (circ.Count == 0) return null;
        var q = near ?? Centroid(tri);
        var best = circ.OrderBy(c => (c.P - q).Length - c.R).First();
        return new GeomRef { P = best.P, N = best.N, Radius = best.R, IsAxis = true };
    }

    /// <summary>Оста на цилиндрична област от триъгълници или null (не е цилиндър).</summary>
    GeomRef? CylinderAxis(List<int> region)
    {
        {
            var cov = new double[3, 3];
            foreach (int t in region)
            {
                var n = N[t]; double a = Area(t);
                double[] v = { n.X, n.Y, n.Z };
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) cov[i, j] += a * v[i] * v[j];
            }
            var (vals, vecs) = Eigen3(cov);
            double sum = vals[0] + vals[1] + vals[2];
            // vals във възходящ ред: оста е vecs[0]; нормалите трябва да се разпръскват в равнината ⊥ на оста
            if (sum > 0 && vals[0] / sum < 0.02 && vals[1] / sum > 0.1)
            {
                var axis = vecs[0];
                var pts = new List<Point3D>();
                foreach (int t in region) { pts.Add(A[t]); pts.Add(B[t]); pts.Add(C[t]); }
                var fit = FitCircle(pts, axis);
                if (fit != null) return new GeomRef { P = fit.Value.Center, N = axis, Radius = fit.Value.R, IsAxis = true };
            }
        }
        return null;
    }

    List<(Point3D P, Vector3D N, double R, int Plane)>? axes;

    /// <summary>0.78: всички оси на детайла — кръговите ръбове на лицата и цилиндричните стени (отвори и валове от булеви операции).</summary>
    public List<(Point3D P, Vector3D N, double R, int Plane)> AxisList()
    {
        if (axes != null) return axes;
        var l = new List<(Point3D P, Vector3D N, double R, int Plane)>(Circles());
        var seen = new bool[Count];
        for (int t = 0; t < Count; t++)
        {
            if (seen[t]) continue;
            var reg = SmoothRegion(t);
            foreach (int k in reg) seen[k] = true;
            if (reg.Count >= 6 && CylinderAxis(reg) is GeomRef a) l.Add((a.P, a.N, a.Radius, -1));
        }
        axes = l;
        return l;
    }

    /// <summary>Кръговите ръбове на плоските лица (отвори, валове) — център, нормала, радиус.</summary>
    public List<(Point3D P, Vector3D N, double R, int Plane)> Circles()
    {
        if (circles != null) return circles;
        circles = new();
        // триъгълниците по лица — веднъж (иначе е бавно при хиляди отвори)
        var byPlane = new List<int>[planes.Count];
        for (int id = 0; id < planes.Count; id++) byPlane[id] = new List<int>();
        for (int t = 0; t < Count; t++) byPlane[planeId[t]].Add(t);
        for (int id = 0; id < planes.Count; id++)
        {
            // ръбове на лицето, които не са общи с друг триъгълник на същото лице
            var tris = byPlane[id];
            if (tris.Count < 3) continue;
            var cnt = new Dictionary<(int, int), int>();
            var pos = new Dictionary<int, Point3D>();
            foreach (int t in tris)
                for (int k = 0; k < 3; k++)
                {
                    int u = vid[t, k], w = vid[t, (k + 1) % 3];
                    pos[u] = V(t, k);
                    var e = u < w ? (u, w) : (w, u);
                    cnt[e] = cnt.TryGetValue(e, out int c) ? c + 1 : 1;
                }
            var adj = new Dictionary<int, List<int>>();
            foreach (var (e, c) in cnt)
            {
                if (c != 1) continue;
                (adj.TryGetValue(e.Item1, out var l1) ? l1 : adj[e.Item1] = new()).Add(e.Item2);
                (adj.TryGetValue(e.Item2, out var l2) ? l2 : adj[e.Item2] = new()).Add(e.Item1);
            }
            var done = new HashSet<int>();
            foreach (int start in adj.Keys)
            {
                if (done.Contains(start)) continue;
                var loop = new List<int>();
                var st = new Stack<int>(); st.Push(start); done.Add(start);
                while (st.Count > 0)
                {
                    int v = st.Pop(); loop.Add(v);
                    foreach (int w in adj[v]) if (done.Add(w)) st.Push(w);
                }
                if (loop.Count < 8) continue;
                var pts = loop.Select(v => pos[v]).ToList();
                var fit = FitCircle(pts, planes[id].N);
                if (fit == null) continue;
                var (cen, r, rms) = fit.Value;
                if (r < 1e-6 || rms > r * 0.01) continue;
                // всички точки на една окръжност (не дъга на правоъгълен контур)
                if (pts.Any(p => Math.Abs(Dist2(p, cen, planes[id].N) - r) > r * 0.03)) continue;
                circles.Add((cen, planes[id].N, r, id));
            }
        }
        return circles;
    }

    static double Dist2(Point3D p, Point3D c, Vector3D n)
    {
        var d = p - c;
        return (d - n * Vector3D.DotProduct(d, n)).Length;
    }

    /// <summary>Точки за привличане: върхове, среди на острите ръбове и центрове на отвори.</summary>
    public List<Point3D> SnapPoints()
    {
        if (snaps != null) return snaps;
        var set = new Dictionary<(long, long, long), Point3D>();
        double q = Size * 1e-6 + 1e-9;
        void Add(Point3D p) => set.TryAdd(((long)Math.Round(p.X / q), (long)Math.Round(p.Y / q), (long)Math.Round(p.Z / q)), p);
        for (int t = 0; t < Count; t++)
        {
            for (int k = 0; k < 3; k++)
            {
                var a = V(t, k); var b = V(t, (k + 1) % 3);
                // остър ръб: съседът по този ръб е с различна нормала
                bool sharp = nbr[t].Where(n => HasEdge(n, vid[t, k], vid[t, (k + 1) % 3])).All(n => Vector3D.DotProduct(N[t], N[n]) < 0.9);
                if (sharp) { Add(a); Add(b); Add(new Point3D((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2)); }
            }
            if (set.Count > 6000) break;
        }
        foreach (var c in Circles()) Add(c.P);
        snaps = set.Values.ToList();
        return snaps;
    }

    bool HasEdge(int t, int u, int w)
    {
        int m = 0;
        for (int k = 0; k < 3; k++) if (vid[t, k] == u || vid[t, k] == w) m++;
        return m >= 2;
    }

    /// <summary>Само центровете на отворите/валовете (за привличане при местене).</summary>
    public List<Point3D> HoleCenters() => Circles().Select(c => c.P).ToList();

    /// <summary>Триъгълникът, на който принадлежи индекс във втората мрежа (тяло i, триъгълник k).</summary>
    public int TriIndex(int solid, int triInSolid) => solid < SolidStart.Count ? SolidStart[solid] + triInSolid : -1;

    // ───────────── Математика ─────────────

    /// <summary>Окръжност през точките в равнината ⊥ n (метод на Kåsa): център, радиус, средна грешка.</summary>
    public static (Point3D Center, double R, double Rms)? FitCircle(IList<Point3D> pts, Vector3D n)
    {
        if (pts.Count < 3) return null;
        n /= n.Length;
        var u = Frame3D.AnyPerpendicular(n);
        var v = Vector3D.CrossProduct(n, u);
        var o = new Vector3D();
        foreach (var p in pts) o += (Vector3D)p;
        o /= pts.Count;
        double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, sxz = 0, syz = 0, sz = 0; int m = pts.Count;
        var xy = new List<(double X, double Y)>(m);
        foreach (var p in pts)
        {
            var d = (Vector3D)p - o;
            double x = Vector3D.DotProduct(d, u), y = Vector3D.DotProduct(d, v), z = x * x + y * y;
            xy.Add((x, y));
            sxx += x * x; sxy += x * y; syy += y * y; sx += x; sy += y; sxz += x * z; syz += y * z; sz += z;
        }
        // [sxx sxy sx; sxy syy sy; sx sy m] · [D E F] = −[sxz syz sz]
        var M = new double[3, 3] { { sxx, sxy, sx }, { sxy, syy, sy }, { sx, sy, m } };
        var r = new[] { -sxz, -syz, -sz };
        var sol = Solve3(M, r);
        if (sol == null) return null;
        double cx = -sol[0] / 2, cy = -sol[1] / 2, rr = cx * cx + cy * cy - sol[2];
        if (rr <= 0) return null;
        double R = Math.Sqrt(rr), err = 0;
        foreach (var (x, y) in xy) { double e = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - R; err += e * e; }
        // центърът — по оста в средата на точките
        var c = (Point3D)(o + u * cx + v * cy);
        return (c, R, Math.Sqrt(err / m));
    }

    static double[]? Solve3(double[,] a, double[] b)
    {
        double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        double d = Det(a);
        if (Math.Abs(d) < 1e-30) return null;
        var res = new double[3];
        for (int c = 0; c < 3; c++)
        {
            var m = (double[,])a.Clone();
            for (int r = 0; r < 3; r++) m[r, c] = b[r];
            res[c] = Det(m) / d;
        }
        return res;
    }

    /// <summary>Собствени числа (възходящо) и вектори на симетрична матрица 3×3 (Якоби).</summary>
    public static (double[] Values, Vector3D[] Vectors) Eigen3(double[,] src)
    {
        var a = (double[,])src.Clone();
        var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (int sweep = 0; sweep < 50; sweep++)
        {
            double off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
            if (off < 1e-15) break;
            for (int p = 0; p < 2; p++)
                for (int q = p + 1; q < 3; q++)
                {
                    if (Math.Abs(a[p, q]) < 1e-18) continue;
                    double th = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                    double t = Math.Sign(th) / (Math.Abs(th) + Math.Sqrt(th * th + 1));
                    if (th == 0) t = 1;
                    double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < 3; k++)
                    {
                        double akp = a[k, p], akq = a[k, q];
                        a[k, p] = c * akp - s * akq; a[k, q] = s * akp + c * akq;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        double apk = a[p, k], aqk = a[q, k];
                        a[p, k] = c * apk - s * aqk; a[q, k] = s * apk + c * aqk;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        double vkp = v[k, p], vkq = v[k, q];
                        v[k, p] = c * vkp - s * vkq; v[k, q] = s * vkp + c * vkq;
                    }
                }
        }
        var idx = new[] { 0, 1, 2 }.OrderBy(i => a[i, i]).ToArray();
        return (idx.Select(i => a[i, i]).ToArray(), idx.Select(i => { var x = new Vector3D(v[0, i], v[1, i], v[2, i]); return x / x.Length; }).ToArray());
    }
}
