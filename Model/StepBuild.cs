using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Отвор: стена с център P и нормала навън N, радиус R; през (до успоредната стена) или глух с дълбочина Depth и връх Tip.
/// По избор — цилиндричен зенкер (радиус CbR, дълбочина CbDepth) или конусен зенкер 90° (радиус на входа CsR).</summary>
public readonly record struct BHole(Point3D P, Vector3D N, double R, bool Through, double Depth, double Tip, double CbR = 0, double CbDepth = 0, double CsR = 0)
{
    public double MaxR => Math.Max(R, Math.Max(CbR, CsR));

    /// <summary>Стъпалата на стената от входа: (дълбочина, радиус); съседни с еднаква дълбочина — плоско стъпало.</summary>
    public List<(double T, double R)> Rings(double len)
    {
        if (CbR > R + 1e-9)
        {
            if (CbDepth <= 1e-9 || CbDepth >= len - 1e-6) throw new StepUnsupportedException("Зенкерът е по-дълбок от отвора.");
            return new() { (0, CbR), (CbDepth, CbR), (CbDepth, R), (len, R) };
        }
        if (CsR > R + 1e-9)
        {
            double hs = CsR - R;   // конус 90°
            if (hs >= len - 1e-6) throw new StepUnsupportedException("Конусният зенкер е по-дълбок от отвора.");
            return new() { (0, CsR), (hs, R), (len, R) };
        }
        return new() { (0, R), (len, R) };
    }

    /// <summary>Радиусът на кухината на дълбочина t (при стъпало — по-големият; след дъното — върхът на свредлото).</summary>
    public double RadAt(double t, double len)
    {
        if (t > len) return Tip > 1e-9 ? R * Math.Max(0, 1 - (t - len) / Tip) : 0;
        var rings = Rings(len);
        double best = 0;
        for (int i = 0; i + 1 < rings.Count; i++)
        {
            var (t0, r0) = rings[i]; var (t1, r1) = rings[i + 1];
            if (t < t0 - 1e-9 || t > t1 + 1e-9) continue;
            double r = t1 - t0 < 1e-12 ? Math.Max(r0, r1) : r0 + (r1 - r0) * (t - t0) / (t1 - t0);
            best = Math.Max(best, r);
        }
        return best;
    }

    public BHole Transform(Frame3D f) => this with { P = f.Transform(P), N = f.Rotate(N) };
}

/// <summary>Изрязване или издатина от скица върху плоска стена: контурите в XY на Frame, инструментът — между Z0 и Z1 по Z на Frame.</summary>
public sealed record BPrismOp(string Name, Frame3D Frame, List<Point> Outer, List<List<Point>> Holes, double Z0, double Z1, bool Cut, bool Blind)
{
    /// <summary>Копие, преместено с f; огледалното се обръща (y → −y в скицата), за да остане дясна координатна система.</summary>
    public BPrismOp Transform(Frame3D f)
    {
        var fr = f.Compose(Frame);
        if (PolyUtil.Det(fr) > 0) return this with { Frame = fr };
        var flip = new Frame3D(1, 0, 0, 0, -1, 0, 0, 0, 1, new Vector3D());
        static List<Point> M(List<Point> l) => l.Select(p => new Point(p.X, -p.Y)).ToList();
        return this with { Frame = fr.Compose(flip), Outer = M(Outer), Holes = Holes.Select(M).ToList() };
    }
}

/// <summary>Точка вътре в мрежата на тялото ли е (четност на пресичанията по лъч).</summary>
sealed class MeshInside
{
    readonly (Point3D A, Point3D B, Point3D C)[] tris;
    readonly Rect3D box;

    public MeshInside(IEnumerable<Csg.Poly> body)
    {
        tris = PolyUtil.Tris(body).ToArray();
        box = PolyUtil.Bounds(body);
    }

    public bool Inside(Point3D p)
    {
        if (tris.Length == 0 || p.X < box.X || p.Y < box.Y || p.Z < box.Z || p.X > box.X + box.SizeX || p.Y > box.Y + box.SizeY || p.Z > box.Z + box.SizeZ) return false;
        var d = new Vector3D(0.5772, 0.5781, 0.5766);
        d.Normalize();
        var hits = new List<double>();
        foreach (var (a, b, c) in tris)
            if (PolyUtil.RayTri(p, d, a, b, c) is double t && t > 1e-9) hits.Add(t);
        hits.Sort();
        int n = 0;
        for (int i = 0; i < hits.Count; i++)
            if (i == 0 || hits[i] - hits[i - 1] > 1e-9) n++;
        return n % 2 == 1;
    }
}

public static partial class StepModel
{
    // ───────────── Тяло на въртене ─────────────

    static LoopSeg Rev(LoopSeg s) => s with { A = s.B, B = s.A, Ccw = !s.Ccw };

    /// <summary>Средата на сегмента и нормалата навън (вдясно от посоката — контурът е обратно на часовника).</summary>
    static (Point M, Vector N) MidOut(LoopSeg s)
    {
        if (!s.Arc)
        {
            var d = s.B - s.A;
            var n = new Vector(d.Y, -d.X); n.Normalize();
            return (new Point((s.A.X + s.B.X) / 2, (s.A.Y + s.B.Y) / 2), n);
        }
        double rho = Geo.Dist(s.A, s.C);
        double a0 = Math.Atan2(s.A.Y - s.C.Y, s.A.X - s.C.X), a1 = Math.Atan2(s.B.Y - s.C.Y, s.B.X - s.C.X);
        double sw = s.Ccw ? a1 - a0 : a0 - a1;
        while (sw <= 1e-12) sw += 2 * Math.PI;
        double am = a0 + (s.Ccw ? sw / 2 : -sw / 2);
        var rad = new Vector(Math.Cos(am), Math.Sin(am));
        return (s.C + rad * rho, s.Ccw ? rad : -rad);
    }

    static List<Point> Sample(List<LoopSeg> segs)
    {
        var pts = new List<Point>();
        foreach (var s in segs)
        {
            if (!s.Arc) { pts.Add(s.A); continue; }
            double rho = Geo.Dist(s.A, s.C);
            double a0 = Math.Atan2(s.A.Y - s.C.Y, s.A.X - s.C.X), a1 = Math.Atan2(s.B.Y - s.C.Y, s.B.X - s.C.X);
            double sw = s.Ccw ? a1 - a0 : a0 - a1;
            while (sw <= 1e-12) sw += 2 * Math.PI;
            for (int i = 0; i < 24; i++)
            {
                double a = a0 + (s.Ccw ? 1 : -1) * sw * i / 24;
                pts.Add(new Point(s.C.X + rho * Math.Cos(a), s.C.Y + rho * Math.Sin(a)));
            }
        }
        return pts;
    }

    /// <summary>Профил (r = X, z = Y) от отсечки и дъги, завъртян около оста Z на frame на angle градуса:
    /// равнини, цилиндри, конуси, сфери (дъга с център на оста) и торове.</summary>
    public static BrepSolid Revolve(List<LoopSeg> profile, double angleDeg, Frame3D frame, string name = "")
    {
        if (profile.Count < 2) throw new StepUnsupportedException("Профилът на въртенето е празен.");
        var segs = profile.Select(s => s with
        {
            A = new Point(Math.Abs(s.A.X) < 1e-9 ? 0 : s.A.X, s.A.Y),
            B = new Point(Math.Abs(s.B.X) < 1e-9 ? 0 : s.B.X, s.B.Y),
        }).ToList();
        if (Geo.SignedArea(Sample(segs)) < 0) { segs.Reverse(); segs = segs.Select(Rev).ToList(); }
        double size = Math.Max(1, Sample(segs).Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))));
        if (Sample(segs).Any(p => p.X < -1e-7 * size)) throw new StepUnsupportedException("Профилът на въртенето пресича оста.");
        foreach (var s in segs.Where(s => s.Arc))
        {
            double rho = Geo.Dist(s.A, s.C);
            if (Math.Abs(s.C.X) > 1e-6 * size && s.C.X < rho + 1e-7 * size)
                throw new StepUnsupportedException("Дъга в профила на въртенето има център по-близо до оста от радиуса си — такава повърхнина не се изнася.");
            if (MidOut(s).M.X < -1e-7 * size) throw new StepUnsupportedException("Профилът на въртенето пресича оста.");
        }

        double ang = Math.Clamp(angleDeg, 0, 360);
        if (ang < 1e-6) throw new StepUnsupportedException("Ъгълът на завъртане е нула.");
        bool full = ang >= 359.999;
        double total = full ? 2 * Math.PI : ang * Math.PI / 180;
        int pieces = full ? 2 : Math.Max(1, (int)Math.Ceiling(total / Math.PI - 1e-9));
        var th = Enumerable.Range(0, pieces + 1).Select(k => total * k / pieces).ToArray();

        var zA = frame.Rotate(new Vector3D(0, 0, 1)); zA.Normalize();
        Point3D P(Point q, double t) => frame.Transform(new Point3D(q.X * Math.Cos(t), q.X * Math.Sin(t), q.Y));
        Point3D OnAxis(double z) => frame.Transform(new Point3D(0, 0, z));
        Vector3D Eth(double t) { var v = frame.Rotate(new Vector3D(-Math.Sin(t), Math.Cos(t), 0)); v.Normalize(); return v; }
        Vector3D V3(Vector v, double t) { var r = frame.Rotate(new Vector3D(v.X * Math.Cos(t), v.X * Math.Sin(t), v.Y)); r.Normalize(); return r; }
        // успоредник (кръг около оста) в точката q от t0 до t1 (t1 > t0, ≤ 180°); null — точката е на оста
        BHalfEdge? Par(Point q, double t0, double t1) => q.X < 1e-9 ? null : new BHalfEdge(P(q, t0), P(q, t1), true, OnAxis(q.Y), zA, q.X);
        // меридиан: сегментът от профила в полуравнината на ъгъл t
        BHalfEdge Mer(LoopSeg s, double t) => !s.Arc
            ? new BHalfEdge(P(s.A, t), P(s.B, t))
            : new BHalfEdge(P(s.A, t), P(s.B, t), true, P(s.C, t), s.Ccw ? -Eth(t) : Eth(t), Geo.Dist(s.A, s.C));

        var solid = new BrepSolid { Name = name };
        foreach (var s in segs)
        {
            bool onAxis = !s.Arc && s.A.X < 1e-9 && s.B.X < 1e-9;
            if (onAxis) continue;
            var (mid, nOut) = MidOut(s);
            bool flat = !s.Arc && Math.Abs(s.B.Y - s.A.Y) < 1e-9;
            if (flat && full)
            {
                // плоска стена на пълно завъртане — едно лице с окръжностите (по две половини)
                var n3 = nOut.Y > 0 ? zA : -zA;
                var face = new BFace { S = new BSurf(BSurfKind.Plane, OnAxis(s.A.Y), n3), MeanN = n3 };
                foreach (var q in new[] { s.A, s.B }.Where(q => q.X >= 1e-9).OrderByDescending(q => q.X))
                    face.Loops.Add(new() { Par(q, 0, Math.PI)!, Par(q, Math.PI, 2 * Math.PI)! });
                if (face.Loops.Count > 0) solid.Faces.Add(face);
                continue;
            }
            BSurf surf;
            if (s.Arc)
            {
                double rho = Geo.Dist(s.A, s.C);
                surf = Math.Abs(s.C.X) <= 1e-6 * size
                    ? new BSurf(BSurfKind.Sphere, OnAxis(s.C.Y), zA, rho)
                    : new BSurf(BSurfKind.Torus, OnAxis(s.C.Y), zA, s.C.X, 0, rho);
            }
            else if (flat) surf = new BSurf(BSurfKind.Plane, OnAxis(s.A.Y), nOut.Y > 0 ? zA : -zA);
            else if (Math.Abs(s.B.X - s.A.X) < 1e-9) surf = new BSurf(BSurfKind.Cylinder, OnAxis(0), zA, s.A.X);
            else
            {
                // конус: O — при по-големия радиус, Z — към по-големия радиус
                var (sm, lg) = s.A.X < s.B.X ? (s.A, s.B) : (s.B, s.A);
                surf = new BSurf(BSurfKind.Cone, OnAxis(lg.Y), lg.Y > sm.Y ? zA : -zA, lg.X, Math.Atan2(lg.X - sm.X, Math.Abs(lg.Y - sm.Y)));
            }
            for (int k = 0; k < pieces; k++)
            {
                double t0 = th[k], t1 = th[k + 1], tm = (t0 + t1) / 2;
                // обратно на часовника около нормалата навън: първо по ъгъла, после по профила
                var loop = new List<BHalfEdge>();
                if (Par(s.A, t0, t1) is { } pa) loop.Add(pa);
                loop.Add(Mer(s, t1));
                if (Par(s.B, t0, t1) is { } pb) loop.Add(pb.Reversed());
                loop.Add(Mer(s, t0).Reversed());
                solid.Faces.Add(new BFace { S = surf, MeanN = V3(nOut, tm), Probe = P(mid, tm), Loops = { loop } });
            }
        }
        if (!full)
        {
            // челата: профилът в началната и крайната полуравнина
            foreach (var (t, sign) in new[] { (0.0, -1.0), (total, 1.0) })
            {
                var n3 = Eth(t) * sign;
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P(segs[0].A, t), n3), MeanN = n3, Loops = { segs.Select(s => Mer(s, t)).ToList() } });
            }
        }
        solid.Orient();
        return solid;
    }

    /// <summary>Профилът на конус (от долния до горния радиус) като отсечки.</summary>
    static List<LoopSeg> ConeProfile(double rb, double rt, double h)
    {
        var pts = new List<Point> { new(0, 0) };
        if (rb > 1e-9) pts.Add(new(rb, 0));
        if (rt > 1e-9) pts.Add(new(rt, h));
        pts.Add(new(0, h));
        if (pts.Count < 3) throw new StepUnsupportedException("Конусът е изроден.");
        return pts.Select((p, i) => new LoopSeg(p, pts[(i + 1) % pts.Count])).ToList();
    }

    static List<LoopSeg> SphereProfile(double r) => new()
    {
        new LoopSeg(new Point(0, -r), new Point(0, r), true, new Point(0, 0), true),
        new LoopSeg(new Point(0, r), new Point(0, -r)),
    };

    // ───────────── Отвори ─────────────

    /// <summary>Пробива отворите в плоските стени на тялото; inside(q) — дали точка е в материала на готовия детайл.</summary>
    public static void AddHoles(BrepSolid solid, IList<BHole> holes, Func<Point3D, bool> inside)
    {
        CheckApart(holes);
        foreach (var h in holes) AddHole(solid, h, inside);
    }

    /// <summary>Отворите да не се пресичат помежду си.</summary>
    static void CheckApart(IList<BHole> holes)
    {
        for (int i = 0; i < holes.Count; i++)
            for (int j = i + 1; j < holes.Count; j++)
            {
                var (a0, a1) = Ends(holes[i]); var (b0, b1) = Ends(holes[j]);
                if (SegDist(a0, a1, b0, b1) < holes[i].MaxR + holes[j].MaxR + 0.01)
                    throw new StepUnsupportedException("Два отвора се пресичат или допират — STEP с точни цилиндри се прави само за отделни отвори.");
            }
    }

    static void AddHole(BrepSolid solid, BHole hole, Func<Point3D, bool> inside)
    {
        var n = hole.N; n.Normalize();
        var z = -n;   // навътре
        double r = hole.R;
        var entry = FindFace(solid, hole.P, n, hole.MaxR) ?? throw new StepUnsupportedException("Отвор не е върху плоска стена на тялото (или е твърде близо до ръба ѝ).");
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
        var rings = hole.Rings(len);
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
                if (!inside(hole.P + z * t + dir * (hole.RadAt(t, len) + 0.005))) throw new StepUnsupportedException("Отворът пресича друга стена или кухина — STEP с точни цилиндри се прави само за отвори изцяло в материала.");
            }
        }
        if (!hole.Through && !inside(hole.P + z * (len + hole.Tip + 0.01)))   // точно след върха — материал
            throw new StepUnsupportedException("Глухият отвор излиза от тялото.");

        var mid = Vector3D.CrossProduct(n, u);   // средата на първата половина (от +u към −u около n)
        Point3D C(double t) => hole.P + z * t;
        (Point3D, Point3D) Ends2(double t, double rr) => (C(t) + u * rr, C(t) - u * rr);
        List<BHalfEdge> Circle(double t, double rr)
        {
            var (e1, e2) = Ends2(t, rr);
            return new() { new(e1, e2, true, C(t), n, rr), new(e2, e1, true, C(t), n, rr) };
        }

        entry.Loops.Add(Circle(0, rings[0].R));
        for (int i = 0; i + 1 < rings.Count; i++)
        {
            var (ta, ra) = rings[i]; var (tb, rb) = rings[i + 1];
            if (Math.Abs(tb - ta) < 1e-12)
            {
                // плоско стъпало (дъното на цилиндричния зенкер), с лице към входа
                var big = Math.Max(ra, rb); var small = Math.Min(ra, rb);
                var nn = rb < ra ? n : -n;
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, C(ta), nn), MeanN = nn, Loops = { Circle(ta, big), Circle(ta, small) } });
                continue;
            }
            var (a1, a2) = Ends2(ta, ra); var (b1, b2) = Ends2(tb, rb);
            foreach (var (a, b, fa, fb, md) in new[] { (a1, a2, b1, b2, mid), (a2, a1, b2, b1, -mid) })
            {
                var loop = new List<BHalfEdge> { new(a, b, true, C(ta), n, ra), new(b, fb), new(fb, fa, true, C(tb), -n, rb), new(fa, a) };
                if (Math.Abs(ra - rb) < 1e-12)
                    // цилиндър; навън от материала = към оста
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cylinder, hole.P, n, ra), MeanN = -md, Loops = { loop } });
                else
                {
                    // конус (конусен зенкер): O — при по-големия радиус, Z — към по-големия радиус
                    double semi = Math.Atan2(Math.Abs(ra - rb), tb - ta);
                    var (tl, rl, zdir) = ra > rb ? (ta, ra, n) : (tb, rb, -n);
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cone, C(tl), zdir, rl, semi), MeanN = -md * Math.Cos(semi) + zdir * Math.Sin(semi), Loops = { loop } });
                }
            }
        }
        var (f1, f2) = Ends2(len, r);
        if (exit != null) { exit.Loops.Add(Circle(len, r)); return; }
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
            solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, endC, n), MeanN = n, Loops = { Circle(len, r) } });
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

    /// <summary>Контурите на плоската стена като многоъгълници в 2D (x, y — в равнината ѝ).</summary>
    static (List<List<Point>> Polys, Func<Point3D, Point> P2) FacePolys(BFace f)
    {
        var x = Frame3D.AnyPerpendicular(f.MeanN); x.Normalize();
        var y = Vector3D.CrossProduct(f.MeanN, x); y.Normalize();
        Point P2(Point3D q) => new(Vector3D.DotProduct(q - f.S.O, x), Vector3D.DotProduct(q - f.S.O, y));
        var polys = f.Loops.Select(l => l.SelectMany(e => Enumerable.Range(0, e.Arc ? 48 : 1).Select(i => P2(e.At(i / (e.Arc ? 48.0 : 1))))).ToList()).ToList();
        return (polys, P2);
    }

    /// <summary>Плоската стена с нормала n, в която лежи кръгът (c, r) изцяло (със запас).</summary>
    static BFace? FindFace(BrepSolid s, Point3D c, Vector3D n, double r)
    {
        foreach (var f in s.Faces)
        {
            if (f.S.Kind != BSurfKind.Plane || Vector3D.DotProduct(f.MeanN, n) < 1 - 1e-9) continue;
            if (Math.Abs(Vector3D.DotProduct(c - f.S.O, f.MeanN)) > 1e-4) continue;
            var (polys, P2) = FacePolys(f);
            var cc = P2(c);
            int inside = polys.Count(p => Geo.PointInPolygon(cc, p));
            if (inside % 2 != 1 || !Geo.PointInPolygon(cc, polys[0])) continue;
            if (polys.Any(p => DistToLoop(cc, p) < r + 0.01)) continue;
            return f;
        }
        return null;
    }

    /// <summary>Плоската стена с нормала n, в която лежи областта (външен контур outer в 3D) изцяло, без да покрива отвор или друг контур на стената.</summary>
    static BFace? FindRegionFace(BrepSolid s, List<Point3D> outer, Vector3D n)
    {
        foreach (var f in s.Faces)
        {
            if (f.S.Kind != BSurfKind.Plane || Vector3D.DotProduct(f.MeanN, n) < 1 - 1e-9) continue;
            if (outer.Any(q => Math.Abs(Vector3D.DotProduct(q - f.S.O, f.MeanN)) > 1e-4)) continue;
            var (polys, P2) = FacePolys(f);
            var reg = outer.Select(P2).ToList();
            if (!reg.All(q => Geo.PointInPolygon(q, polys[0]) && polys.Skip(1).All(p => !Geo.PointInPolygon(q, p)))) continue;
            if (reg.Any(q => polys.Any(p => DistToLoop(q, p) < 0.01))) continue;
            if (polys.Skip(1).Any(p => Geo.PointInPolygon(p[0], reg))) continue;
            return f;
        }
        return null;
    }

    // ───────────── Изрязване и издатина от скица ─────────────

    static void AddPrismOp(BrepSolid solid, BPrismOp op, MeshInside mesh)
    {
        var fr = op.Frame;
        var n = fr.Rotate(new Vector3D(0, 0, 1)); n.Normalize();
        var origin = fr.Transform(new Point3D());
        string what = op.Cut ? "Изрязването" : "Екструзията";
        var outerCcw = new List<Point>(op.Outer); if (Geo.SignedArea(outerCcw) < 0) outerCcw.Reverse();
        var holesCw = op.Holes.Select(h => { var l = new List<Point>(h); if (Geo.SignedArea(l) > 0) l.Reverse(); return l; }).ToList();
        List<Point3D> At(List<Point> l, double z) => l.Select(p => fr.Transform(new Point3D(p.X, p.Y, z))).ToList();

        // входна стена: успоредна на скицата, в края на инструмента, с нормала навън от него
        BFace? entry = null; double zE = 0; int sgn = 0;   // sgn — посоката на инструмента от входа (по n)
        foreach (var f in solid.Faces)
        {
            if (f.S.Kind != BSurfKind.Plane) continue;
            double dn = Vector3D.DotProduct(f.MeanN, n);
            if (Math.Abs(Math.Abs(dn) - 1) > 1e-9) continue;
            double zf = Vector3D.DotProduct(f.S.O - origin, n);
            // изрязване: входът е в края, от който инструментът влиза навътре (нормалата сочи навън от инструмента)
            // издатина: стената е в основата на инструмента (нормалата сочи към него)
            int s = 0;
            if (op.Cut)
            {
                if (dn > 0 && Math.Abs(zf - op.Z1) < 0.02) s = -1;
                else if (dn < 0 && Math.Abs(zf - op.Z0) < 0.02) s = 1;
            }
            else
            {
                if (dn > 0 && Math.Abs(zf - op.Z0) < 1e-4) s = 1;
                else if (dn < 0 && Math.Abs(zf - op.Z1) < 1e-4) s = -1;
            }
            if (s == 0) continue;
            if (FindRegionFace(new BrepSolid { Faces = { f } }, At(outerCcw, zf), f.MeanN) == null) continue;
            entry = f; zE = zf; sgn = s; break;
        }
        if (entry == null)
            throw new StepUnsupportedException($"{what} „{op.Name}“ не започва от плоска стена на тялото (или контурът излиза извън стената / покрива отвор в нея).");

        var m = entry.MeanN;
        double depth;
        BFace? exit = null;
        if (op.Cut)
        {
            double far = sgn < 0 ? op.Z0 : op.Z1;
            double d = Math.Abs(far - zE);
            // изход: най-близката успоредна стена с обратна нормала, в която се побира контурът
            double best = double.MaxValue;
            foreach (var f in solid.Faces)
            {
                if (f == entry || f.S.Kind != BSurfKind.Plane || Vector3D.DotProduct(f.MeanN, -m) < 1 - 1e-9) continue;
                double t = (Vector3D.DotProduct(f.S.O - origin, n) - zE) * sgn;
                if (t <= 1e-6 || t >= best || (op.Blind && t > d + 0.02)) continue;
                if (FindRegionFace(new BrepSolid { Faces = { f } }, At(outerCcw, zE + sgn * t), f.MeanN) == null) continue;
                best = t; exit = f;
            }
            if (exit != null)
            {
                if (holesCw.Count > 0) throw new StepUnsupportedException($"{what} „{op.Name}“ минава през детайла с остров вътре — островът би бил отделно тяло.");
                depth = best;
            }
            else if (op.Blind) depth = d;
            else throw new StepUnsupportedException($"{what} „{op.Name}“ „през всичко“ не излиза през успоредна плоска стена.");
        }
        else depth = Math.Abs(op.Z1 - op.Z0);
        if (depth <= 1e-6) throw new StepUnsupportedException($"{what} „{op.Name}“ е с нулева дълбочина.");

        // проверка по мрежата на готовия детайл: от едната страна на всяка стена — материал, от другата — празно
        const double dl = 0.01;
        double zFar = zE + sgn * depth;
        foreach (var loop in holesCw.Prepend(outerCcw))
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i]; var b = loop[(i + 1) % loop.Count];
                var d2 = b - a; if (d2.Length < 1e-9) continue;
                var no = new Vector(d2.Y, -d2.X); no.Normalize();   // навън от областта
                var mp = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                foreach (var f in new[] { 0.2, 0.5, 0.8 })
                {
                    double zz = zE + sgn * depth * f;
                    bool pin = mesh.Inside(fr.Transform(new Point3D(mp.X - no.X * dl, mp.Y - no.Y * dl, zz)));
                    bool pout = mesh.Inside(fr.Transform(new Point3D(mp.X + no.X * dl, mp.Y + no.Y * dl, zz)));
                    if (op.Cut ? pin || !pout : !pin || pout)
                        throw new StepUnsupportedException(op.Cut
                            ? $"{what} „{op.Name}“ пресича друга стена, отвор или кухина — STEP се прави само за изрязване изцяло в материала."
                            : $"Екструзията „{op.Name}“ се допира или слива с друга част на детайла — STEP се прави само за издатина върху свободна стена.");
                }
            }

        // инструментът: призма между входа и другия край
        double z0 = Math.Min(zE, zFar), z1 = Math.Max(zE, zFar);
        var tool = Prism(op.Outer, op.Holes, z1 - z0, fr.Compose(Frame3D.Translation(new Vector3D(0, 0, z0))));
        BFace Cap(double z) => tool.Faces.First(f => f.S.Kind == BSurfKind.Plane && Math.Abs(Math.Abs(Vector3D.DotProduct(f.MeanN, n)) - 1) < 1e-9
                                                    && Math.Abs(Vector3D.DotProduct(f.S.O - origin, n) - z) < 1e-6);
        var entryCap = Cap(zE);
        var farCap = Cap(zFar);
        tool.Faces.Remove(entryCap);
        if (exit != null) tool.Faces.Remove(farCap);
        // входната стена губи областта; островите (или отворите на издатината) остават от нея като отделни лица
        entry.Loops.Add(entryCap.Loops[0]);
        foreach (var l in entryCap.Loops.Skip(1))
            solid.Faces.Add(new BFace { S = entry.S, MeanN = m, Loops = { l } });
        if (exit != null) exit.Loops.Add(farCap.Loops[0]);
        foreach (var f in tool.Faces)
        {
            if (op.Cut) f.MeanN = -f.MeanN;   // стените и дъното на джоба гледат към кухината
            solid.Faces.Add(f);
        }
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

    static BrepSolid Local(Solid3D s) => s switch
    {
        FeaturePart fp => FromFeatures(fp),
        MeshSolid { Operands.Count: >= 2 } ms => FromBoolean(ms),   // 0.67
        MeshSolid { Source: MeshSolid.StlSource } => throw new StepUnsupportedException("Внесеното от STL тяло е само мрежа от триъгълници — няма точни повърхнини за STEP."),
        MeshSolid => throw new StepUnsupportedException("Слятото тяло е от версия преди 0.67 и не пази телата, от които е направено — слейте (извадете) ги наново, за да се изнесе в STEP."),
        _ => Base(s, Frame3D.Identity, null),
    };

    /// <summary>Основа за призма: контур, отвори и височина (null — тялото не е призма).</summary>
    static (List<Point> Outer, List<List<Point>> Holes, double H)? PrismOf(Solid3D s) => s switch
    {
        BoxSolid box => (new() { new(0, 0), new(box.Width, 0), new(box.Width, box.Depth), new(0, box.Depth) }, new(), box.Height),
        CylinderSolid c => (Geo.CirclePoints(new Point(0, 0), c.Radius, 72), new(), c.Height),
        ExtrudeSolid e => (e.Outline, e.Holes.Where(x => x.Count >= 3).ToList(), e.Height),
        _ => null,
    };

    /// <summary>Тяло на въртене: профил и ъгъл (null — не е).</summary>
    static (List<LoopSeg> Profile, double Angle)? RevolveOf(Solid3D s) => s switch
    {
        RevolveSolid r when r.Profile.Count >= 3 => (Segments(r.Profile), Math.Clamp(r.Angle, 1, 360)),
        RevolveSolid => throw new StepUnsupportedException("Профилът на въртенето е празен."),
        ConeSolid c => (ConeProfile(c.BottomRadius, c.TopRadius, c.Height), 360),
        SphereSolid sp => (SphereProfile(sp.Radius), 360),
        _ => null,
    };

    static BrepSolid Base(Solid3D s, Frame3D frame, List<(EdgeRef E, double Size, bool Round)>? corners, IReadOnlyList<RevCut>? grooves = null)
    {
        if (grooves is { Count: > 0 } && s is CylinderSolid cy)
        {
            // 0.66: цилиндър с канал — като тяло на въртене от правоъгълника
            if (corners is { Count: > 0 }) throw new StepUnsupportedException("Закръгление/фаска по прав ръб на цилиндър с канал не се изнася в STEP (по кръгов ръб — да).");
            var rect = new List<Point> { new(0, 0), new(cy.Radius, 0), new(cy.Radius, cy.Height), new(0, cy.Height) };
            return Revolve(Grooved(Segments(rect), frame, grooves), 360, frame);
        }
        if (PrismOf(s) is { } p)
        {
            return PrismCorners(p.Outer, p.Holes, p.H, frame, corners);
        }
        if (RevolveOf(s) is { } r)
        {
            if (corners is { Count: > 0 }) throw new StepUnsupportedException("Закръгление/фаска по прав ръб на тяло на въртене не се изнася в STEP (по кръгов ръб — да).");
            return Revolve(Grooved(r.Profile, frame, grooves ?? new List<RevCut>()), r.Angle, frame);
        }
        throw new StepUnsupportedException($"„{s.Kind()}“ не може да се опише точно с равнини, цилиндри, конуси, сфери и торове.");
    }

    // ───────────── Закръгление и фаска по ръбовете по височината на призмата ─────────────

    static (List<Point>, List<List<Point>>) Corners(List<Point> outer, List<List<Point>> holes, double h, Frame3D frame, List<(EdgeRef E, double Size, bool Round)>? corners)
    {
        if (corners == null || corners.Count == 0) return (outer, holes);
        var loops = new List<List<Point>> { new(outer) };
        loops.AddRange(holes.Select(x => new List<Point>(x)));
        var inv = frame.Inverse();
        foreach (var (e, size, round) in corners)
        {
            string kind = round ? "Закръглението" : "Фаската";
            if (e.Circle) throw new StepUnsupportedException($"{kind} по кръгов ръб не се изнася в STEP (само по ръбовете по височината на основата).");
            var a = inv.Transform(e.A); var b = inv.Transform(e.B);
            if (Geo.Dist(new Point(a.X, a.Y), new Point(b.X, b.Y)) > 1e-4 || Math.Abs(Math.Min(a.Z, b.Z)) > 1e-4 || Math.Abs(Math.Max(a.Z, b.Z) - h) > 1e-4)
                throw new StepUnsupportedException($"{kind} ({e.Text()}) не е по ръб по цялата височина на основата — в STEP се изнасят само те (ъглите на контура).");
            var q = new Point(a.X, a.Y);
            bool done = false;
            for (int li = 0; li < loops.Count && !done; li++)
            {
                int idx = loops[li].FindIndex(p => Geo.Dist(p, q) < 1e-4);
                if (idx < 0) continue;
                loops[li] = Corner(loops[li], idx, size, round, kind);
                done = true;
            }
            if (!done) throw new StepUnsupportedException($"{kind} ({e.Text()}) не е на ъгъл от контура на основата.");
        }
        return (loops[0], loops.Skip(1).ToList());
    }

    /// <summary>Заменя ъгъла i от контура с дъга (закръгление, по хорди ≤ 10°, за да се познае като дъга) или с отсечка (фаска).</summary>
    static List<Point> Corner(List<Point> l, int i, double size, bool round, string kind)
    {
        int n = l.Count;
        var q = l[i]; var p = l[(i - 1 + n) % n]; var nx = l[(i + 1) % n];
        var t1 = Geo.Unit(p - q); var t2 = Geo.Unit(nx - q);
        double th = Math.Acos(Math.Clamp(t1 * t2, -1, 1));
        if (th < 1e-3 || th > 160 * Math.PI / 180) throw new StepUnsupportedException($"{kind} не е на ясен ъгъл от контура.");
        double a = round ? size / Math.Tan(th / 2) : size;
        if (a >= Geo.Dist(p, q) - 1e-6 || a >= Geo.Dist(nx, q) - 1e-6) throw new StepUnsupportedException($"{kind} е по-голямо от съседната стена.");
        var p1 = q + t1 * a; var p2 = q + t2 * a;
        var ins = new List<Point> { p1 };
        if (round)
        {
            var c = q + Geo.Unit(t1 + t2) * (size / Math.Sin(th / 2));
            double f1 = Math.Atan2(p1.Y - c.Y, p1.X - c.X), f2 = Math.Atan2(p2.Y - c.Y, p2.X - c.X);
            double sw = f2 - f1;
            while (sw > Math.PI) sw -= 2 * Math.PI;
            while (sw < -Math.PI) sw += 2 * Math.PI;
            int m = Math.Max(3, (int)Math.Ceiling(Math.Abs(sw) / (10 * Math.PI / 180) - 1e-9));
            for (int k = 1; k < m; k++)
            {
                double f = f1 + sw * k / m;
                ins.Add(new Point(c.X + size * Math.Cos(f), c.Y + size * Math.Sin(f)));
            }
        }
        ins.Add(p2);
        var res = new List<Point>(l);
        res.RemoveAt(i);
        res.InsertRange(i, ins);
        return res;
    }

    // ───────────── Детайл с история ─────────────

    /// <summary>Детайл с история: основа (кутия, цилиндър, екструзия, въртене, конус, сфера или екструдирана/завъртяна скица),
    /// после отвори (и със зенкер), изрязвания и издатини от скица върху плоски стени, масиви и огледала от тях,
    /// закръгления и фаски по ръбовете по височината на основата.</summary>
    static BrepSolid FromFeatures(FeaturePart fp)
    {
        var live = fp.Features.Where(f => !f.Suppressed).ToList();
        if (live.Count == 0) throw new StepUnsupportedException("Детайлът няма операции.");
        var result = fp.Evaluate();   // и грешките на операциите
        Func<List<(EdgeRef, double, bool)>, BrepSolid>? baseBody = null;
        bool prismBase = false;
        var corners = new List<(EdgeRef, double, bool)>();
        var grooves = new List<RevCut>();   // 0.66: канали (изрязване със завъртане) в тялото на въртене
        bool revBase = false;
        var ops = new List<object>();
        var byId = new Dictionary<string, List<object>>();
        foreach (var f in live)
        {
            if (f.Error != null) throw new StepUnsupportedException($"Операцията „{f.Name}“ има грешка: {f.Error}");
            switch (f)
            {
                case BaseFeature bf when baseBody == null && bf.Solid != null:
                {
                    var src = bf.Solid;
                    var tr = Frame3D.From(src.GetTransform());
                    prismBase = PrismOf(src) != null;
                    revBase = RevolveOf(src) != null || src is CylinderSolid;
                    if (!prismBase && RevolveOf(src) == null) throw new StepUnsupportedException($"Основата „{src.Kind()}“ не може да се опише точно с равнини, цилиндри, конуси, сфери и торове.");
                    baseBody = c => Base(src, tr, c, grooves);
                    break;
                }
                case SheetFeature sh when baseBody == null:
                    baseBody = c => c.Count > 0 ? throw new StepUnsupportedException("Закръгление/фаска по прав ръб на ламарина не се изнася в STEP.") : sh.Brep();   // 0.63: огъната ламарина
                    break;
                case CorpusTemplate ct when baseBody == null:   // 0.70: корпус (база или капак)
                    baseBody = c => c.Count > 0 ? throw new StepUnsupportedException("Закръгление/фаска по ръб на корпус не се изнася в STEP.") : CorpusBrep(ct);
                    break;
                case TemplateFeature tf:
                    throw new StepUnsupportedException($"Шаблонът „{tf.Title()}“ още не се изнася в STEP (засега — само корпусът).");
                case SketchFeature:
                case ThreadFeature:   // козметична резба — не мени тялото
                    break;
                case ExtrudeFeature ex when baseBody == null && !ex.Cut:
                {
                    var sk = Sketch(fp, ex.SketchId, f);
                    if (ex.End != ExtrudeEnd.Depth) throw new StepUnsupportedException($"„{f.Name}“: първата екструзия трябва да е на дълбочина.");
                    var regions = sk.Regions();
                    if (regions.Count != 1) throw new StepUnsupportedException("Скицата на екструзията има няколко отделни области — STEP се прави за една.");
                    var (z0, z1) = ex.Span(new FeatureContext(fp, fp.Features.IndexOf(ex)), sk);
                    if (z1 < z0) (z0, z1) = (z1, z0);
                    var frame = sk.Frame().Compose(Frame3D.Translation(new Vector3D(0, 0, z0)));
                    var (outer, inner) = regions[0];
                    prismBase = true;
                    baseBody = c =>
                    {
                        return PrismCorners(outer, inner, z1 - z0, frame, c);
                    };
                    break;
                }
                case RevolveFeature rv when baseBody == null && !rv.Cut:
                {
                    var (prof, angle, frame) = RevolveBase(fp, rv);
                    revBase = true;
                    baseBody = c =>
                    {
                        if (c.Count > 0) throw new StepUnsupportedException("Закръгление/фаска по прав ръб на тяло на въртене не се изнася в STEP (по кръгов ръб — да).");
                        return Revolve(Grooved(prof, frame, grooves), angle, frame);
                    };
                    break;
                }
                case ExtrudeFeature ex2 when baseBody != null:
                {
                    var list = PrismOps(fp, ex2);
                    ops.AddRange(list); byId[f.Id] = list;
                    break;
                }
                case HoleFeature hf when baseBody != null:
                {
                    var list = Holes(hf).Cast<object>().ToList();
                    ops.AddRange(list); byId[f.Id] = list;
                    break;
                }
                case PatternFeature pf when baseBody != null:
                {
                    var frames = pf.Frames().ToList();
                    foreach (var id in pf.TargetIds)
                    {
                        var t = fp.Features.FirstOrDefault(x => x.Id == id);
                        if (t == null || t.Suppressed) continue;
                        if (!byId.TryGetValue(id, out var src))
                            throw new StepUnsupportedException($"„{f.Name}“ повтаря „{t.Name}“ ({t.Kind()}) — в STEP се повтарят само отвори, изрязвания и издатини от скица.");
                        foreach (var fr in frames)
                            ops.AddRange(src.Select(o => o is BHole h ? (object)h.Transform(fr) : ((BPrismOp)o).Transform(fr)));
                    }
                    break;
                }
                case RevolveFeature rc when baseBody != null && rc.Cut:
                    if (!revBase) throw new StepUnsupportedException($"„{f.Name}“ (изрязване със завъртане) — в STEP се изнася само върху тяло на въртене или цилиндър, около оста му.");
                    grooves.Add(RevolveCut(fp, rc));
                    break;
                case FilletFeature fl when baseBody != null:
                    corners.AddRange(fl.Edges.Select(e => (e, fl.Radius, true)));
                    break;
                case ChamferFeature ch when baseBody != null:
                    corners.AddRange(ch.Edges.Select(e => (e, ch.Distance, false)));
                    break;
                case EdgeFeature ef:
                    throw new StepUnsupportedException($"„{ef.Name}“ ({ef.Kind()}) — в STEP закръгление и фаска се изнасят само по ръбовете по височината на основа-призма (кутия, екструзия).");
                default:
                    throw new StepUnsupportedException($"Операцията „{f.Name}“ ({f.Kind()}) не може да се опише точно с равнини, цилиндри, конуси, сфери и торове.");
            }
        }
        if (baseBody == null) throw new StepUnsupportedException("Детайлът няма основа от кутия, цилиндър, екструзия или въртене.");
        var solid = baseBody(corners.Where(c => !c.Item1.Circle).ToList());
        var circles = corners.Where(c => c.Item1.Circle).ToList();
        if (ops.Count == 0 && circles.Count == 0) return solid;
        // отворите и джобовете се проверяват спрямо тялото преди закръгленията/фаските (те махат материал до ръбовете им)
        int firstEdge = fp.Features.FindIndex(f => !f.Suppressed && f is EdgeFeature);
        var mesh = new MeshInside(firstEdge < 0 ? result.Body : fp.BodyBefore(firstEdge));
        CheckApart(ops.OfType<BHole>().ToList());
        foreach (var op in ops)
        {
            if (op is BHole h) AddHole(solid, h, mesh.Inside);
            else AddPrismOp(solid, (BPrismOp)op, mesh);
        }
        CircleEdges(solid, circles);   // 0.65: тор или конус по кръговите ръбове — след отворите
        solid.Orient();
        return solid;
    }

    static SketchFeature Sketch(FeaturePart fp, string id, Feature user)
        => fp.Features.OfType<SketchFeature>().FirstOrDefault(x => x.Id == id) ?? throw new StepUnsupportedException($"Скицата на „{user.Name}“ липсва.");

    static (List<LoopSeg> Profile, double Angle, Frame3D Frame) RevolveBase(FeaturePart fp, RevolveFeature rv)
    {
        var sk = Sketch(fp, rv.SketchId, rv);
        var (a, u) = sk.AxisLine() ?? (new Point(0, 0), new Vector(0, 1));
        if (rv.Reverse) u = -u;
        var regions = sk.Regions();
        if (regions.Count != 1) throw new StepUnsupportedException("Скицата на въртенето има няколко отделни области — STEP се прави за една.");
        if (regions[0].Holes.Count > 0) throw new StepUnsupportedException("Профилът на въртенето има отвор — вътрешната кухина не се изнася в STEP.");
        var cr = regions[0].Outer.Select(p => Geo.Cross(u, p - a)).ToList();
        double side = cr.Max() > 1e-6 ? 1 : -1;
        var w = new Vector(-u.Y, u.X) * side;
        var f = sk.Frame();
        var z3 = f.Rotate(new Vector3D(u.X, u.Y, 0));
        var x3 = f.Rotate(new Vector3D(w.X, w.Y, 0));
        var frame = PolyUtil.Basis(x3, Vector3D.CrossProduct(z3, x3), z3, f.Transform(new Point3D(a.X, a.Y, 0)));
        var prof = regions[0].Outer.Select(p => new Point(Math.Abs(Geo.Cross(u, p - a)), (p - a) * u)).ToList();
        return (Segments(prof), Math.Clamp(rv.Angle, 1, 360), frame);
    }

    /// <summary>Отворите на операцията (по една точка) с размерите по ISO.</summary>
    static List<BHole> Holes(HoleFeature hf)
    {
        var row = HoleTable.Get(hf.Size);
        double r = hf.DrillD() / 2, tip = hf.ThroughAll ? 0 : r / Math.Tan(59 * Math.PI / 180);
        double cbR = 0, cbD = 0, csR = 0;
        if (hf.Type == HoleType.Counterbore) { cbR = Math.Max(row.CbD / 2, r + 0.1); cbD = row.CbDepth; }
        if (hf.Type == HoleType.Countersink) csR = Math.Max(row.CsD / 2, r + 0.1);
        return hf.Spots.Select(sp => new BHole(sp.P, sp.N, r, hf.ThroughAll, hf.Depth, tip, cbR, cbD, csR)).ToList();
    }

    /// <summary>Изрязване/издатина от скица след основата — по едно за всяка област на скицата.</summary>
    static List<object> PrismOps(FeaturePart fp, ExtrudeFeature ex)
    {
        var sk = Sketch(fp, ex.SketchId, ex);
        if (ex.Side == ExtrudeSide.Both) throw new StepUnsupportedException($"„{ex.Name}“ е в двете посоки — в STEP се изнася само екструзия/изрязване в една посока от стена.");
        double z0, z1;
        if (ex.End == ExtrudeEnd.Depth) (z0, z1) = ex.Span(new FeatureContext(fp, fp.Features.IndexOf(ex)), sk);
        else
        {
            if (!ex.Cut) throw new StepUnsupportedException($"„{ex.Name}“ — издатината в STEP трябва да е на дълбочина.");
            // изрязването влиза от равнината на скицата навътре; краят — изходната стена
            bool rev = ex.Side == ExtrudeSide.Reverse;
            (z0, z1) = rev ? (-0.01, 1e6) : (-1e6, 0.01);
        }
        if (z1 < z0) (z0, z1) = (z1, z0);
        var frame = sk.Frame();
        var regions = sk.Regions();
        if (regions.Count == 0) throw new StepUnsupportedException($"Скицата на „{ex.Name}“ няма затворен контур.");
        return regions.Select(rg => (object)new BPrismOp(ex.Name, frame, rg.Outer, rg.Holes, z0, z1, ex.Cut, ex.End == ExtrudeEnd.Depth)).ToList();
    }
}
