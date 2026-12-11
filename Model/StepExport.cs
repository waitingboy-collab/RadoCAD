using System.IO;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Формата не може да се опише точно с равнини и цилиндри — STEP не се поддържа за нея.</summary>
public sealed class StepUnsupportedException : Exception
{
    public StepUnsupportedException(string message) : base(message) { }
}

// ─────────────────────────── Точен B-rep ───────────────────────────

public enum BSurfKind { Plane, Cylinder, Cone }

/// <summary>Повърхнина: равнина (O, Z = нормала), цилиндър (ос през O по Z, радиус R) или конус
/// (ос през O по Z, радиус R при O, расте по +Z под ъгъл Semi).</summary>
public sealed record BSurf(BSurfKind Kind, Point3D O, Vector3D Z, double R = 0, double Semi = 0)
{
    /// <summary>Естествената нормала на повърхнината в точка p (навън от оста при цилиндър/конус).</summary>
    public Vector3D Natural(Point3D p)
    {
        if (Kind == BSurfKind.Plane) return Z;
        var d = p - O;
        var rad = d - Z * Vector3D.DotProduct(d, Z);
        if (rad.Length < 1e-12) return Z;
        rad.Normalize();
        return Kind == BSurfKind.Cylinder ? rad : rad * Math.Cos(Semi) - Z * Math.Sin(Semi);
    }
}

/// <summary>Половин ръб: отсечка от A до B или дъга от A до B обратно на часовника около Ax (център C, радиус R).</summary>
public sealed record BHalfEdge(Point3D A, Point3D B, bool Arc = false, Point3D C = default, Vector3D Ax = default, double R = 0)
{
    public BHalfEdge Reversed() => Arc ? new BHalfEdge(B, A, true, C, -Ax, R) : new BHalfEdge(B, A);

    /// <summary>Ъгълът на дъгата от A до B около Ax (0…2π).</summary>
    public double Sweep()
    {
        var (x, y) = Basis();
        var b = B - C;
        double a = Math.Atan2(Vector3D.DotProduct(b, y), Vector3D.DotProduct(b, x));
        if (a <= 1e-12) a += 2 * Math.PI;
        return a;
    }

    (Vector3D X, Vector3D Y) Basis()
    {
        var x = A - C; x.Normalize();
        var z = Ax; z.Normalize();
        return (x, Vector3D.CrossProduct(z, x));
    }

    /// <summary>Точка по ръба при t ∈ [0, 1].</summary>
    public Point3D At(double t)
    {
        if (!Arc) return A + (B - A) * t;
        var (x, y) = Basis();
        double a = Sweep() * t;
        return C + x * (R * Math.Cos(a)) + y * (R * Math.Sin(a));
    }
}

/// <summary>Лице: повърхнина, нормала навън от материала (средна — за посоката на контурите) и контури (първият е външният).</summary>
public sealed class BFace
{
    public required BSurf S;
    public required Vector3D MeanN;
    public List<List<BHalfEdge>> Loops = new();
}

/// <summary>Затворено тяло от лица (точни равнини, цилиндри и конуси).</summary>
public sealed class BrepSolid
{
    public string Name = "";
    public List<BFace> Faces = new();

    /// <summary>Подрежда контурите: външният — обратно на часовника около нормалата, вътрешните — по часовника.</summary>
    public void Orient()
    {
        foreach (var f in Faces)
            for (int i = 0; i < f.Loops.Count; i++)
            {
                double s = Vector3D.DotProduct(AreaVector(f.Loops[i]), f.MeanN);
                if (i == 0 ? s < 0 : s > 0)
                {
                    var l = f.Loops[i];
                    l.Reverse();
                    for (int k = 0; k < l.Count; k++) l[k] = l[k].Reversed();
                }
            }
    }

    /// <summary>Векторът на площта на контура (по Нюел; дъгите — на 24 части).</summary>
    public static Vector3D AreaVector(List<BHalfEdge> loop)
    {
        var pts = new List<Point3D>();
        foreach (var e in loop)
        {
            int n = e.Arc ? 24 : 1;
            for (int i = 0; i < n; i++) pts.Add(e.At((double)i / n));
        }
        var a = new Vector3D();
        for (int i = 0; i < pts.Count; i++)
            a += Vector3D.CrossProduct((Vector3D)pts[i], (Vector3D)pts[(i + 1) % pts.Count]);
        return a / 2;
    }

    public void Transform(Frame3D f)
    {
        BHalfEdge T(BHalfEdge e) => e.Arc ? new BHalfEdge(f.Transform(e.A), f.Transform(e.B), true, f.Transform(e.C), f.Rotate(e.Ax), e.R) : new BHalfEdge(f.Transform(e.A), f.Transform(e.B));
        foreach (var face in Faces)
        {
            face.S = face.S with { O = f.Transform(face.S.O), Z = f.Rotate(face.S.Z) };
            face.MeanN = f.Rotate(face.MeanN);
            face.Loops = face.Loops.Select(l => l.Select(T).ToList()).ToList();
        }
    }

    /// <summary>Проверка: всеки ръб е в точно две лица, веднъж във всяка посока (затворено и ориентирано тяло).</summary>
    public string? CheckClosed(double tol = 1e-6)
    {
        var use = new Dictionary<string, (int Fwd, int Back)>();
        string K(Point3D p) => $"{Math.Round(p.X / tol) + 0.0},{Math.Round(p.Y / tol) + 0.0},{Math.Round(p.Z / tol) + 0.0}";
        foreach (var f in Faces)
            foreach (var l in f.Loops)
                foreach (var e in l)
                {
                    string a = K(e.A), b = K(e.B), m = K(e.At(0.5));
                    bool fwd = string.CompareOrdinal(a, b) < 0;
                    string key = (fwd ? a + "|" + b : b + "|" + a) + "|" + m;
                    use.TryGetValue(key, out var u);
                    use[key] = fwd ? (u.Fwd + 1, u.Back) : (u.Fwd, u.Back + 1);
                }
        foreach (var (k, u) in use)
            if (u.Fwd != 1 || u.Back != 1) return $"ръб {k}: {u.Fwd}/{u.Back}";
        return null;
    }
}

// ─────────────────────────── Призма с отвори ───────────────────────────

/// <summary>Част от 2D контур: отсечка A→B или дъга A→B около C (Ccw = обратно на часовника).</summary>
public readonly record struct LoopSeg(Point A, Point B, bool Arc = false, Point C = default, bool Ccw = true);

/// <summary>Отвор: стена с център P и нормала навън N, радиус R; през (до успоредната стена) или глух с дълбочина Depth и връх Tip.</summary>
public readonly record struct BHole(Point3D P, Vector3D N, double R, bool Through, double Depth, double Tip);

public static class StepModel
{
    /// <summary>Разделя затворен многоъгълник на отсечки и дъги: поредици от ≥ 3 еднакви хорди с еднакъв малък
    /// завой (≤ 20°) са дъга на окръжност (така се връщат окръжностите и дъгите от 2D чертежа); пълната окръжност — две половини.</summary>
    public static List<LoopSeg> Segments(List<Point> pts)
    {
        var p = new List<Point>();
        foreach (var q in pts) if (p.Count == 0 || Geo.Dist(p[^1], q) > 1e-9) p.Add(q);
        if (p.Count > 1 && Geo.Dist(p[0], p[^1]) < 1e-9) p.RemoveAt(p.Count - 1);
        int n = p.Count;
        if (n < 3) throw new StepUnsupportedException("Контурът има по-малко от 3 точки.");
        double size = Geo.BoundsOf(p) is var bb ? Math.Max(bb.Width, bb.Height) : 1;
        double tolL = size * 1e-7 + 1e-9, tolA = 1e-6;
        double Len(int i) => Geo.Dist(p[i], p[(i + 1) % n]);
        // завой при върха i+1 (между отсечки i и i+1), със знак (+ = наляво)
        double Turn(int i)
        {
            var a = p[(i + 1) % n] - p[i]; var b = p[(i + 2) % n] - p[(i + 1) % n];
            return Math.Atan2(Geo.Cross(a, b), a.X * b.X + a.Y * b.Y);
        }
        const double maxTurn = 20 * Math.PI / 180;
        bool Same(int i, int j) => Math.Abs(Len(i) - Len(j)) < tolL && Math.Abs(Turn(i) - Turn(j)) < tolA;
        bool ArcLike(int i) => Math.Abs(Turn(i)) > 1e-9 && Math.Abs(Turn(i)) <= maxTurn;

        // пълна окръжност: всички хорди и завои еднакви
        if (n >= 18 && Enumerable.Range(0, n).All(i => ArcLike(i) && Same(i, 0)))
        {
            var c = Circum(p[0], p[n / 3], p[2 * n / 3]);
            bool ccw = Turn(0) > 0;
            var o = new Point(2 * c.X - p[0].X, 2 * c.Y - p[0].Y);
            return new() { new LoopSeg(p[0], o, true, c, ccw), new LoopSeg(o, p[0], true, c, ccw) };
        }
        // начало: отсечка, след която завоят се сменя (за да не почва по средата на дъга)
        int start = 0;
        for (int i = 0; i < n; i++)
            if (!(ArcLike((i - 1 + n) % n) && ArcLike(i) && Same((i - 1 + n) % n, i))) { start = i; break; }
        var res = new List<LoopSeg>();
        int k = 0;
        while (k < n)
        {
            int i = (start + k) % n;
            // дъга: отсечки i..j с еднакъв завой между тях (завоите Turn(i)…Turn(j−1) еднакви)
            int m = 0;
            while (k + m + 1 < n && ArcLike((i + m) % n) && Same(i, (i + m) % n) && Math.Abs(Len((i + m + 1) % n) - Len(i)) < tolL) m++;
            int segs = m + 1;   // отсечки i … i+m
            if (segs >= 3)
            {
                var a = p[i]; var b = p[(i + segs) % n];
                var mid = p[(i + segs / 2) % n];
                var c = Circum(a, mid, b);
                if (segs % 2 == 1) c = Circum(a, p[(i + 1) % n], b);
                bool ccw = Turn(i) > 0;
                double sweep = Math.Abs(Turn(i)) * segs;
                if (sweep > Math.PI * 1.98)
                {
                    var o = new Point(2 * c.X - a.X, 2 * c.Y - a.Y);
                    res.Add(new LoopSeg(a, o, true, c, ccw));
                    res.Add(new LoopSeg(o, b, true, c, ccw));
                }
                else res.Add(new LoopSeg(a, b, true, c, ccw));
                k += segs;
            }
            else { res.Add(new LoopSeg(p[i], p[(i + 1) % n])); k++; }
        }
        return res;
    }

    static Point Circum(Point a, Point b, Point c)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-18) throw new StepUnsupportedException("Дъгата в контура е изродена.");
        double a2 = a.X * a.X + a.Y * a.Y, b2 = b.X * b.X + b.Y * b.Y, c2 = c.X * c.X + c.Y * c.Y;
        return new Point((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d, (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
    }

    /// <summary>Призма: контурите (първият — външният) в равнината XY на frame, височина h по Z; плюс отворите (в координатите на frame-а на детайла).</summary>
    public static BrepSolid Prism(List<Point> outer, List<List<Point>> holes, double h, Frame3D frame, IList<BHole>? drill = null, string name = "")
    {
        if (h <= 1e-9) throw new StepUnsupportedException("Височината е нула.");
        var o = new List<Point>(outer); if (Geo.SignedArea(o) < 0) o.Reverse();
        var hs = holes.Select(x => { var l = new List<Point>(x); if (Geo.SignedArea(l) > 0) l.Reverse(); return l; }).ToList();
        var loops = new List<List<LoopSeg>> { Segments(o) };
        loops.AddRange(hs.Select(Segments));
        var zw = frame.Rotate(new Vector3D(0, 0, 1));
        Point3D P3(Point q, double z) => frame.Transform(new Point3D(q.X, q.Y, z));
        Vector3D V3(Vector v) => frame.Rotate(new Vector3D(v.X, v.Y, 0));
        BHalfEdge E(LoopSeg s, double z) => s.Arc
            ? new BHalfEdge(P3(s.A, z), P3(s.B, z), true, P3(s.C, z), s.Ccw ? zw : -zw, Geo.Dist(s.A, s.C))
            : new BHalfEdge(P3(s.A, z), P3(s.B, z));
        var solid = new BrepSolid { Name = name };
        // дъно и горна стена
        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(new Point(), 0), -zw), MeanN = -zw, Loops = loops.Select(l => l.Select(s => E(s, 0)).ToList()).ToList() });
        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(new Point(), h), zw), MeanN = zw, Loops = loops.Select(l => l.Select(s => E(s, h)).ToList()).ToList() });
        // стени: навън от материала е вдясно от посоката на контура (външният е обратно на часовника, отворите — по часовника)
        foreach (var l in loops)
            foreach (var s in l)
            {
                var loop = new List<BHalfEdge> { E(s, 0), new(P3(s.B, 0), P3(s.B, h)), E(s, h).Reversed(), new(P3(s.A, h), P3(s.A, 0)) };
                if (!s.Arc)
                {
                    var d = s.B - s.A;
                    var n = V3(new Vector(d.Y, -d.X)); n.Normalize();
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(s.A, 0), n), MeanN = n, Loops = { loop } });
                }
                else
                {
                    // средата на дъгата и допирателната там
                    var half = E(s, 0).At(0.5);
                    var c3 = P3(s.C, 0);
                    var rad = half - c3; rad.Normalize();
                    var tan = Vector3D.CrossProduct(s.Ccw ? zw : -zw, rad);
                    var right = Vector3D.CrossProduct(tan, zw);   // вдясно от посоката, в равнината
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cylinder, c3, zw, Geo.Dist(s.A, s.C)), MeanN = right, Loops = { loop } });
                }
            }
        if (drill != null && drill.Count > 0) AddHoles(solid, drill, q =>
        {
            // вътре в призмата (в координатите на frame) с запас eps
            var inv = frame.Inverse();
            var lq = inv.Transform(q);
            if (lq.Z <= 1e-6 || lq.Z >= h - 1e-6) return false;
            var p2 = new Point(lq.X, lq.Y);
            if (!Geo.PointInPolygon(p2, o) || DistToLoop(p2, o) < 1e-6) return false;
            foreach (var x in hs) if (Geo.PointInPolygon(p2, x) || DistToLoop(p2, x) < 1e-6) return false;
            return true;
        });
        solid.Orient();
        return solid;
    }

    static double DistToLoop(Point p, List<Point> l)
    {
        double best = double.MaxValue;
        for (int i = 0; i < l.Count; i++) best = Math.Min(best, Geo.DistToSegment(p, l[i], l[(i + 1) % l.Count]));
        return best;
    }

    /// <summary>Пробива отворите в плоските стени на тялото; inside(q) — дали точка е вътре в материала.</summary>
    static void AddHoles(BrepSolid solid, IList<BHole> holes, Func<Point3D, bool> inside)
    {
        // отворите да не се пресичат помежду си
        for (int i = 0; i < holes.Count; i++)
            for (int j = i + 1; j < holes.Count; j++)
            {
                var (a0, a1) = Ends(holes[i]); var (b0, b1) = Ends(holes[j]);
                if (SegDist(a0, a1, b0, b1) < holes[i].R + holes[j].R + 0.01)
                    throw new StepUnsupportedException("Два отвора се пресичат или допират — STEP с точни цилиндри се прави само за отделни отвори.");
            }
        foreach (var hole in holes)
        {
            var n = hole.N; n.Normalize();
            var z = -n;   // навътре
            double r = hole.R;
            var entry = FindFace(solid, hole.P, n, r) ?? throw new StepUnsupportedException("Отвор не е върху плоска стена на тялото (или е твърде близо до ръба ѝ).");
            Point3D endC; BFace? exit = null;
            if (hole.Through)
            {
                // изходът: най-близката успоредна плоска стена по оста, с целия кръг в нея
                double bestT = double.MaxValue;
                foreach (var f in solid.Faces)
                {
                    if (f.S.Kind != BSurfKind.Plane || Vector3D.DotProduct(f.MeanN, z) < 1 - 1e-9) continue;
                    double t = Vector3D.DotProduct(f.S.O - hole.P, f.MeanN) / Vector3D.DotProduct(z, f.MeanN);
                    if (t <= 1e-6 || t >= bestT) continue;
                    if (FindFace(new BrepSolid { Faces = { f } }, hole.P + z * t, f.MeanN, r) == null) continue;
                    bestT = t; exit = f;
                }
                if (exit == null) throw new StepUnsupportedException("Отворът „през всичко“ не излиза през успоредна плоска стена.");
                endC = hole.P + z * bestT;
            }
            else endC = hole.P + z * hole.Depth;
            double len = (endC - hole.P).Length;
            // целият отвор (с върха) трябва да е в материала — не пресича други стени или отвори
            double reach = hole.Through ? len : len + hole.Tip;
            var u = Frame3D.AnyPerpendicular(z); u.Normalize();
            var w = Vector3D.CrossProduct(z, u);
            for (int a = 0; a < 16; a++)
            {
                var dir = u * Math.Cos(a * Math.PI / 8) + w * Math.Sin(a * Math.PI / 8);
                for (int k = 1; k < 20; k++)
                {
                    double t = reach * k / 20;
                    double rr = !hole.Through && t > len ? r * (1 - (t - len) / Math.Max(1e-9, hole.Tip)) : r;
                    if (!inside(hole.P + z * t + dir * (rr + 0.005))) throw new StepUnsupportedException("Отворът пресича друга стена или кухина — STEP с точни цилиндри се прави само за отвори изцяло в материала.");
                }
            }
            if (!hole.Through && !inside(hole.P + z * (len + hole.Tip * 0.5)))
                throw new StepUnsupportedException("Глухият отвор излиза от тялото.");

            // кръгът на входа: две половини около n
            var e1 = hole.P + u * r; var e2 = hole.P - u * r;
            var f1 = endC + u * r; var f2 = endC - u * r;
            entry.Loops.Add(new() { new(e1, e2, true, hole.P, n, r), new(e2, e1, true, hole.P, n, r) });
            var mid = Vector3D.CrossProduct(n, u);   // средата на първата половина (от e1 към e2 около n)
            if (exit != null) exit.Loops.Add(new() { new(f1, f2, true, endC, n, r), new(f2, f1, true, endC, n, r) });
            // стената: две половини цилиндър; навън от материала = към оста
            foreach (var (a, b, fa, fb, md) in new[] { (e1, e2, f1, f2, mid), (e2, e1, f2, f1, -mid) })
                solid.Faces.Add(new BFace
                {
                    S = new BSurf(BSurfKind.Cylinder, hole.P, n, r), MeanN = -md,
                    Loops = { new() { new(a, b, true, hole.P, n, r), new(b, fb), new(fb, fa, true, endC, -n, r), new(fa, a) } },
                });
            if (exit == null)
            {
                if (hole.Tip > 1e-9)
                {
                    // връх на свредлото: две половини конус до върха
                    var apex = endC + z * hole.Tip;
                    double semi = Math.Atan2(r, hole.Tip);
                    foreach (var (a, b, md) in new[] { (f1, f2, mid), (f2, f1, -mid) })
                        solid.Faces.Add(new BFace
                        {
                            S = new BSurf(BSurfKind.Cone, endC, n, r, semi), MeanN = -md * Math.Cos(semi) + n * Math.Sin(semi),
                            Loops = { new() { new(a, b, true, endC, n, r), new(b, apex), new(apex, a) } },
                        });
                }
                else
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, endC, n), MeanN = n, Loops = { new() { new(f1, f2, true, endC, n, r), new(f2, f1, true, endC, n, r) } } });
            }
        }
    }

    static (Point3D, Point3D) Ends(BHole h)
    {
        var n = h.N; n.Normalize();
        return (h.P + n * 0.01, h.P - n * (h.Through ? 1e6 : h.Depth + h.Tip));
    }

    static double SegDist(Point3D p1, Point3D q1, Point3D p2, Point3D q2)
    {
        double best = double.MaxValue;
        for (int i = 0; i <= 40; i++)
        {
            var a = p1 + (q1 - p1) * (i / 40.0);
            best = Math.Min(best, PointSeg(a, p2, q2));
            var b = p2 + (q2 - p2) * (i / 40.0);
            best = Math.Min(best, PointSeg(b, p1, q1));
        }
        return best;
    }

    static double PointSeg(Point3D p, Point3D a, Point3D b)
    {
        var ab = b - a; double l2 = ab.LengthSquared;
        double t = l2 < 1e-18 ? 0 : Math.Clamp(Vector3D.DotProduct(p - a, ab) / l2, 0, 1);
        return (p - (a + ab * t)).Length;
    }

    /// <summary>Плоската стена с нормала n, в която лежи кръгът (c, r) изцяло (със запас).</summary>
    static BFace? FindFace(BrepSolid s, Point3D c, Vector3D n, double r)
    {
        foreach (var f in s.Faces)
        {
            if (f.S.Kind != BSurfKind.Plane || Vector3D.DotProduct(f.MeanN, n) < 1 - 1e-9) continue;
            if (Math.Abs(Vector3D.DotProduct(c - f.S.O, f.MeanN)) > 1e-4) continue;
            var x = Frame3D.AnyPerpendicular(f.MeanN); x.Normalize();
            var y = Vector3D.CrossProduct(f.MeanN, x);
            Point P2(Point3D q) => new(Vector3D.DotProduct(q - f.S.O, x), Vector3D.DotProduct(q - f.S.O, y));
            var polys = f.Loops.Select(l => l.SelectMany(e => Enumerable.Range(0, e.Arc ? 48 : 1).Select(i => P2(e.At(i / (e.Arc ? 48.0 : 1))))).ToList()).ToList();
            var cc = P2(c);
            int inside = polys.Count(p => Geo.PointInPolygon(cc, p));
            if (inside % 2 != 1 || !Geo.PointInPolygon(cc, polys[0])) continue;
            if (polys.Any(p => DistToLoop(cc, p) < r + 0.01)) continue;
            return f;
        }
        return null;
    }

    // ───────────── От тялото на RadoCAD ─────────────

    /// <summary>Точното тяло (в световни координати) или StepUnsupportedException с обяснение.</summary>
    public static BrepSolid FromSolid(Solid3D s)
    {
        var b = Local(s);
        b.Name = s.Name;
        b.Transform(Frame3D.From(s.GetTransform()));
        if (b.CheckClosed(1e-5) is { } err) throw new StepUnsupportedException("Тялото не е затворено (" + err + ").");
        return b;
    }

    static BrepSolid Local(Solid3D s, IList<BHole>? holes = null)
    {
        switch (s)
        {
            case BoxSolid box:
                return Prism(new() { new(0, 0), new(box.Width, 0), new(box.Width, box.Depth), new(0, box.Depth) }, new(), box.Height, Frame3D.Identity, holes);
            case CylinderSolid c:
                return Prism(Geo.CirclePoints(new Point(0, 0), c.Radius, 72), new(), c.Height, Frame3D.Identity, holes);
            case ExtrudeSolid e:
                return Prism(e.Outline, e.Holes.Where(x => x.Count >= 3).ToList(), e.Height, Frame3D.Identity, holes);
            case FeaturePart fp:
                return FromFeatures(fp);
            default:
                throw new StepUnsupportedException($"„{s.Kind()}“ не може да се опише точно с равнини и цилиндри.");
        }
    }

    /// <summary>Детайл с история: основа (кутия, цилиндър, екструзия или екструдирана скица) + прости отвори.</summary>
    static BrepSolid FromFeatures(FeaturePart fp)
    {
        var live = fp.Features.Where(f => !f.Suppressed).ToList();
        if (live.Count == 0) throw new StepUnsupportedException("Детайлът няма операции.");
        var holes = new List<BHole>();
        Func<IList<BHole>, BrepSolid>? baseBody = null;
        fp.Evaluate();   // грешките на операциите
        foreach (var f in live)
        {
            if (f.Error != null) throw new StepUnsupportedException($"Операцията „{f.Name}“ има грешка: {f.Error}");
            switch (f)
            {
                case BaseFeature bf when baseBody == null && bf.Solid is BoxSolid or CylinderSolid or ExtrudeSolid:
                {
                    var src = bf.Solid!;
                    var tr = Frame3D.From(src.GetTransform());
                    baseBody = hs => { var b = Local(src, hs.Select(h => Inverse(h, tr)).ToList()); b.Transform(tr); return b; };
                    break;
                }
                case SketchFeature:
                    break;
                case ExtrudeFeature ex when baseBody == null && !ex.Cut && ex.End == ExtrudeEnd.Depth:
                {
                    var sk = fp.Features.OfType<SketchFeature>().FirstOrDefault(x => x.Id == ex.SketchId) ?? throw new StepUnsupportedException("Скицата на екструзията липсва.");
                    var regions = sk.Regions();
                    if (regions.Count != 1) throw new StepUnsupportedException("Скицата на екструзията има няколко отделни области — STEP се прави за една.");
                    var (z0, z1) = ex.Span(new FeatureContext(fp, fp.Features.IndexOf(ex)), sk);
                    if (z1 < z0) (z0, z1) = (z1, z0);
                    var frame = sk.Frame().Compose(Frame3D.Translation(new Vector3D(0, 0, z0)));
                    var (outer, inner) = regions[0];
                    baseBody = hs => { var b = Prism(outer, inner, z1 - z0, Frame3D.Identity, hs.Select(h => Inverse(h, frame)).ToList()); b.Transform(frame); return b; };
                    break;
                }
                case HoleFeature hf when baseBody != null && hf.Type is HoleType.Simple or HoleType.Tapped:
                {
                    double r = hf.DrillD() / 2, tip = hf.ThroughAll ? 0 : r / Math.Tan(59 * Math.PI / 180);
                    foreach (var sp in hf.Spots) holes.Add(new BHole(sp.P, sp.N, r, hf.ThroughAll, hf.Depth, tip));
                    break;
                }
                case HoleFeature hf2:
                    throw new StepUnsupportedException($"Отвор „{hf2.Name}“ ({hf2.Type}) — зенкер и конус не се изнасят в STEP; само прост отвор и отвор за резба.");
                case ThreadFeature:
                    break;   // козметична резба — не мени тялото
                default:
                    throw new StepUnsupportedException($"Операцията „{f.Name}“ ({f.Kind()}) не може да се опише точно с равнини и цилиндри.");
            }
        }
        if (baseBody == null) throw new StepUnsupportedException("Детайлът няма основа от кутия, цилиндър или екструзия.");
        return baseBody(holes);
    }

    static BHole Inverse(BHole h, Frame3D f)
    {
        var inv = f.Inverse();
        return h with { P = inv.Transform(h.P), N = inv.Rotate(h.N) };
    }
}

// ─────────────────────────── Запис (ISO 10303-21, AP214) ───────────────────────────

public static class StepWriter
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string R(double v)
    {
        if (Math.Abs(v) < 1e-12) v = 0;
        var s = v.ToString("0.0###########", Inv);
        return s;
    }

    /// <summary>Текст за STEP: апострофите се удвояват, не-ASCII — като \X2\hhhh\X0\.</summary>
    public static string Str(string s)
    {
        var sb = new StringBuilder("'");
        foreach (var ch in s)
        {
            if (ch == '\'') sb.Append("''");
            else if (ch == '\\') sb.Append("\\\\");
            else if (ch >= 32 && ch < 127) sb.Append(ch);
            else sb.Append($"\\X2\\{(int)ch:X4}\\X0\\");
        }
        return sb.Append('\'').ToString();
    }

    public static string Write(IList<BrepSolid> solids, string productName, string fileName, string app)
    {
        var data = new StringBuilder();
        int id = 0;
        int Add(string s) { id++; data.Append('#').Append(id).Append('=').Append(s).Append(";\n"); return id; }
        string Ref(int i) => "#" + i;
        string List(IEnumerable<int> l) => "(" + string.Join(",", l.Select(Ref)) + ")";

        int ctxApp = Add("APPLICATION_CONTEXT('core data for automotive mechanical design processes')");
        Add($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,{Ref(ctxApp)})");
        int pctx = Add($"PRODUCT_CONTEXT('',{Ref(ctxApp)},'mechanical')");
        int prod = Add($"PRODUCT({Str(productName)},{Str(productName)},'',({Ref(pctx)}))");
        Add($"PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,({Ref(prod)}))");
        int pdf = Add($"PRODUCT_DEFINITION_FORMATION('','',{Ref(prod)})");
        int pdctx = Add($"PRODUCT_DEFINITION_CONTEXT('part definition',{Ref(ctxApp)},'design')");
        int pd = Add($"PRODUCT_DEFINITION('design','',{Ref(pdf)},{Ref(pdctx)})");
        int pds = Add($"PRODUCT_DEFINITION_SHAPE('','',{Ref(pd)})");
        int lu = Add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))");
        int au = Add("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))");
        int su = Add("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())");
        int unc = Add($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-07),{Ref(lu)},'distance_accuracy_value','confusion accuracy')");
        int gctx = Add($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT(({Ref(unc)}))GLOBAL_UNIT_ASSIGNED_CONTEXT(({Ref(lu)},{Ref(au)},{Ref(su)}))REPRESENTATION_CONTEXT('Context #1','3D Context with UNIT and UNCERTAINTY'))");

        var pts = new Dictionary<string, int>();
        int Pt(Point3D p)
        {
            string k = $"{R(p.X)},{R(p.Y)},{R(p.Z)}";
            if (!pts.TryGetValue(k, out var i)) pts[k] = i = Add($"CARTESIAN_POINT('',({k}))");
            return i;
        }
        int Dir(Vector3D v) { v.Normalize(); return Add($"DIRECTION('',({R(v.X)},{R(v.Y)},{R(v.Z)}))"); }
        int Ax(Point3D o, Vector3D z, Vector3D? x = null)
        {
            z.Normalize();
            var xx = x ?? Frame3D.AnyPerpendicular(z);
            xx -= z * Vector3D.DotProduct(xx, z);
            if (xx.LengthSquared < 1e-18) xx = Frame3D.AnyPerpendicular(z);
            return Add($"AXIS2_PLACEMENT_3D('',{Ref(Pt(o))},{Ref(Dir(z))},{Ref(Dir(xx))})");
        }

        int origin = Ax(new Point3D(), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0));
        var breps = new List<int>();
        foreach (var s in solids)
        {
            var verts = new Dictionary<string, int>();
            string VK(Point3D p) => $"{Math.Round(p.X, 6) + 0.0},{Math.Round(p.Y, 6) + 0.0},{Math.Round(p.Z, 6) + 0.0}";
            int Vert(Point3D p)
            {
                var k = VK(p);
                if (!verts.TryGetValue(k, out var i)) verts[k] = i = Add($"VERTEX_POINT('',{Ref(Pt(p))})");
                return i;
            }
            // ръб: (връх1, връх2, средата) → EDGE_CURVE в посоката на първото използване
            var edges = new Dictionary<string, (int Id, string From)>();
            int Oriented(BHalfEdge e)
            {
                string a = VK(e.A), b = VK(e.B), m = VK(e.At(0.5));
                string key = (string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a) + "|" + m;
                if (!edges.TryGetValue(key, out var ed))
                {
                    int curve;
                    if (e.Arc)
                    {
                        var x = e.A - e.C;
                        curve = Add($"CIRCLE('',{Ref(Ax(e.C, e.Ax, x))},{R(e.R)})");
                    }
                    else
                    {
                        var d = e.B - e.A;
                        int vec = Add($"VECTOR('',{Ref(Dir(d))},{R(d.Length)})");
                        curve = Add($"LINE('',{Ref(Pt(e.A))},{Ref(vec)})");
                    }
                    int ec = Add($"EDGE_CURVE('',{Ref(Vert(e.A))},{Ref(Vert(e.B))},{Ref(curve)},.T.)");
                    ed = (ec, a);
                    edges[key] = ed;
                }
                bool same = ed.From == a;
                return Add($"ORIENTED_EDGE('',*,*,{Ref(ed.Id)},{(same ? ".T." : ".F.")})");
            }
            var faces = new List<int>();
            foreach (var f in s.Faces)
            {
                var bounds = new List<int>();
                for (int li = 0; li < f.Loops.Count; li++)
                {
                    var oe = f.Loops[li].Select(Oriented).ToList();
                    int loop = Add($"EDGE_LOOP('',{List(oe)})");
                    bounds.Add(Add($"{(li == 0 ? "FACE_OUTER_BOUND" : "FACE_BOUND")}('',{Ref(loop)},.T.)"));
                }
                int surf = f.S.Kind switch
                {
                    BSurfKind.Plane => Add($"PLANE('',{Ref(Ax(f.S.O, f.S.Z))})"),
                    BSurfKind.Cylinder => Add($"CYLINDRICAL_SURFACE('',{Ref(Ax(f.S.O, f.S.Z))},{R(f.S.R)})"),
                    _ => Add($"CONICAL_SURFACE('',{Ref(Ax(f.S.O, f.S.Z))},{R(f.S.R)},{R(f.S.Semi)})"),
                };
                // посоката на лицето спрямо естествената нормала на повърхнината — в точка от външния контур
                var probe = (f.Loops[0].FirstOrDefault(e => e.Arc) ?? f.Loops[0][0]).At(0.5);
                bool sense = Vector3D.DotProduct(f.S.Natural(probe), f.MeanN) > 0;
                faces.Add(Add($"ADVANCED_FACE('',{List(bounds)},{Ref(surf)},{(sense ? ".T." : ".F.")})"));
            }
            int shell = Add($"CLOSED_SHELL('',{List(faces)})");
            breps.Add(Add($"MANIFOLD_SOLID_BREP({Str(s.Name)},{Ref(shell)})"));
        }
        int rep = Add($"ADVANCED_BREP_SHAPE_REPRESENTATION('',{List(breps.Prepend(origin))},{Ref(gctx)})");
        Add($"SHAPE_DEFINITION_REPRESENTATION({Ref(pds)},{Ref(rep)})");

        var sb = new StringBuilder();
        sb.Append("ISO-10303-21;\nHEADER;\n");
        sb.Append("FILE_DESCRIPTION(('RadoCAD model'),'2;1');\n");
        sb.Append($"FILE_NAME({Str(fileName)},'{DateTime.Now:yyyy-MM-ddTHH:mm:ss}',(''),(''),{Str(app)},{Str(app)},'');\n");
        sb.Append("FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;\n");
        sb.Append(data);
        sb.Append("ENDSEC;\nEND-ISO-10303-21;\n");
        return sb.ToString();
    }
}

/// <summary>Износ на 3D телата като STEP AP214 с точни равнини, цилиндри и конуси (0.55).</summary>
public static class StepExport
{
    /// <summary>Точните тела и списък с телата, за които STEP не се поддържа (име и причина).</summary>
    public static (List<BrepSolid> Ok, List<(string Name, string Why)> Bad) Build(IEnumerable<Solid3D> solids)
    {
        var ok = new List<BrepSolid>();
        var bad = new List<(string, string)>();
        foreach (var s in solids)
        {
            try { ok.Add(StepModel.FromSolid(s)); }
            catch (StepUnsupportedException ex) { bad.Add((string.IsNullOrWhiteSpace(s.Name) ? s.Kind() : s.Name, ex.Message)); }
        }
        return (ok, bad);
    }

    /// <summary>Записва STEP; хвърля StepUnsupportedException, ако някое тяло не може да се опише точно.</summary>
    public static void Export(IEnumerable<Solid3D> solids, string path, string app = "RadoCAD")
    {
        var (ok, bad) = Build(solids);
        if (bad.Count > 0) throw new StepUnsupportedException(string.Join("\n", bad.Select(b => $"„{b.Name}“: {b.Why}")));
        if (ok.Count == 0) throw new StepUnsupportedException("Няма 3D тела.");
        string name = Path.GetFileNameWithoutExtension(path);
        File.WriteAllText(path, StepWriter.Write(ok, name, Path.GetFileName(path), app), new UTF8Encoding(false));
    }
}
