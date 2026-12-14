using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>0.65: закръгление и фаска в STEP — по горните и долните ръбове на основа-призма (цилиндър или наклонена равнина,
/// в ъглите — елипса/окръжност или отсечка) и по кръгови ръбове на отвори и валове (тор или конус).</summary>
public static partial class StepModel
{
    sealed record EdgeCut(double S, bool Round);

    /// <summary>Връх от контура на едно ниво (горе/долу) между страна p (преди върха) и q (след него).
    /// V — върхът на горната/долната стена; S — колко е срязан вертикалният ръб (по-голямото от двете); L — краят на вертикалния ръб.
    /// EndP / StartQ — докъде стига линията на p / откъдето почва линията на q (на височината на собствената им обработка);
    /// WallP / WallQ — ръбовете по стената p / q от L до EndP / StartQ (следата на по-голямата обработка върху стената на по-малката);
    /// Mid — пресечницата на двете обработки до (V, ниво); PBig / QBig — дали обработката на p / q е поне колкото другата.</summary>
    sealed record VCorner(Point V, double S, Point3D L, Point3D EndP, Point3D StartQ,
        List<BHalfEdge> WallP, List<BHalfEdge> WallQ, BHalfEdge? Mid, bool PBig, bool QBig);

    static string KindOf(bool round) => round ? "Закръглението" : "Фаската";
    static Vector Left(Vector d) => new(-d.Y, d.X);

    /// <summary>Призма с закръгления/фаски: по вертикалните ръбове (ъглите на контура) и по горните/долните ръбове.</summary>
    static BrepSolid PrismCorners(List<Point> outer, List<List<Point>> holes, double h, Frame3D frame, List<(EdgeRef E, double Size, bool Round)>? corners)
    {
        var vert = new List<(EdgeRef E, double Size, bool Round)>();
        var horiz = new List<(EdgeRef E, double Size, bool Round, bool Top)>();
        if (corners != null)
        {
            var inv = frame.Inverse();
            foreach (var c in corners)
            {
                var (e, size, round) = c;
                if (e.Circle) throw new StepUnsupportedException($"{KindOf(round)} по кръгов ръб не е по основата.");
                var a = inv.Transform(e.A); var b = inv.Transform(e.B);
                bool vertical = Geo.Dist(new Point(a.X, a.Y), new Point(b.X, b.Y)) < 1e-4;
                bool top = Math.Abs(a.Z - h) < 1e-4 && Math.Abs(b.Z - h) < 1e-4;
                bool bottom = Math.Abs(a.Z) < 1e-4 && Math.Abs(b.Z) < 1e-4;
                if (vertical) vert.Add(c);
                else if (top || bottom) horiz.Add((e, size, round, top));
                else throw new StepUnsupportedException($"{KindOf(round)} ({e.Text()}) не е по ръб на основата — в STEP се изнасят ръбовете по височината и горните/долните ръбове.");
            }
        }
        var (o, hs) = Corners(outer, holes, h, frame, vert);
        return horiz.Count == 0 ? Prism(o, hs, h, frame) : EdgePrism(o, hs, h, frame, horiz);
    }

    static IEnumerable<BHalfEdge> Back(IEnumerable<BHalfEdge> l) => l.Reverse().Select(e => e.Reversed());

    static Point Cross2(Point a1, Vector d1, Point a2, Vector d2)
    {
        double t = Geo.Cross(a2 - a1, d2) / Geo.Cross(d1, d2);
        return a1 + d1 * t;
    }

    /// <summary>Върховете на контура на едно ниво (z0 — горе h с sigma = −1, долу 0 с sigma = +1).</summary>
    static VCorner[] Level(List<LoopSeg> segs, EdgeCut?[] cut, double z0, int sigma)
    {
        int n = segs.Count;
        var res = new VCorner[n];
        var none = new List<BHalfEdge>();
        Point3D At(Point q, double depth) => new(q.X, q.Y, z0 + sigma * depth);
        for (int j = 0; j < n; j++)
        {
            int ip = (j - 1 + n) % n;
            var p = segs[ip]; var q = segs[j];
            var cp = cut[ip]; var cq = cut[j];
            var P = q.A;
            if (cp == null && cq == null)
            {
                var o = At(P, 0);
                res[j] = new VCorner(P, 0, o, o, o, none, none, null, true, true);
                continue;
            }
            bool round = (cp ?? cq)!.Round;
            string kind = KindOf(round);
            if (p.Arc || q.Arc) throw new StepUnsupportedException($"{kind} по ръб, който свършва при дъга от контура, не се изнася в STEP.");
            var dp = Geo.Unit(p.B - p.A); var dq = Geo.Unit(q.B - q.A);
            double cr = Geo.Cross(dp, dq);
            double sp = cp?.S ?? 0, sq = cq?.S ?? 0, s = Math.Max(sp, sq);
            bool same = cp != null && cq != null && cp.Round == cq.Round && Math.Abs(cp.S - cq.S) < 1e-9;
            if (cp != null && cq != null && cp.Round && cq.Round && !same)
                throw new StepUnsupportedException("Два съседни ръба с различни радиуси на закръглението се срещат в ъгъл — пресечницата им не е елипса и не се изнася в STEP.");
            Point V;
            bool straight = Math.Abs(cr) < 1e-9 && dp * dq > 0;
            if (straight)
            {
                if (!same) throw new StepUnsupportedException($"{kind} свършва по средата на права страна от контура (или се сменя там) — не се изнася в STEP.");
                V = P + Left(dq) * s;
            }
            else
            {
                if (cr < 0) throw new StepUnsupportedException($"{kind} по ръб до вдлъбнат ъгъл от контура не се изнася в STEP.");
                if (!same && dp * dq > 1e-9)
                    throw new StepUnsupportedException(cp == null || cq == null
                        ? $"{kind} свършва в тъп ъгъл до необработен ръб — в STEP се изнася само при ъгъл до 90°."
                        : "Два съседни ръба с различни закръгления/фаски се срещат в тъп ъгъл — в STEP се изнасят само при ъгъл до 90°.");
                V = Cross2(p.A + Left(dp) * sp, dp, q.A + Left(dq) * sq, dq);
            }
            var L = At(P, s);
            var T = At(V, 0);
            var wallP = none; var wallQ = none;
            Point3D endP = L, startQ = L, kx = L;
            if (sp > sq + 1e-9)
            {
                // следата на p по стената q, от L надолу до височината на q
                var (k, e) = Trace(P, dp, cp!, dq, sq, z0, sigma);
                if (cq == null) k = T;
                wallQ = new() { Edge(e, L, k) };
                startQ = kx = k;
            }
            else if (sq > sp + 1e-9)
            {
                var (k, e) = Trace(P, dq, cq!, -dp, sp, z0, sigma);
                if (cp == null) k = T;
                wallP = new() { Edge(e, L, k) };
                endP = kx = k;
            }
            BHalfEdge? mid = null;
            if (cp != null && cq != null) mid = Edge(MidCurve(P, dp, cp, dq, cq, V, z0, sigma), kx, T);
            res[j] = new VCorner(V, s, L, endP, startQ, wallP, wallQ, mid, sp >= sq - 1e-9, sq >= sp - 1e-9);
        }
        return res;
    }

    /// <summary>Крива за ръб: отсечка (null) или елипса/окръжност (център, нормала на равнината ѝ, голяма ос, полуоси).</summary>
    sealed record Conic(Point3D C, Vector3D N, Vector3D Major, double A, double B);

    /// <summary>Ръбът от a до b по кривата (по късата дъга).</summary>
    static BHalfEdge Edge(Conic? c, Point3D a, Point3D b)
    {
        if (c == null) return new BHalfEdge(a, b);
        foreach (var pt in new[] { a, b })
        {
            var d = pt - c.C;
            var y = Vector3D.CrossProduct(c.N, c.Major);
            double u = Vector3D.DotProduct(d, c.Major) / c.A, v = Vector3D.DotProduct(d, y) / c.B;
            if (Math.Abs(u * u + v * v - 1) > 1e-6 || Math.Abs(Vector3D.DotProduct(d, c.N)) > 1e-6)
                throw new StepUnsupportedException("Ъгълът на закръглението/фаската не се построява точно (вътрешна проверка).");
        }
        BHalfEdge Make(Vector3D ax) => Math.Abs(c.A - c.B) < 1e-9
            ? new BHalfEdge(a, b, true, c.C, ax, c.A)
            : new BHalfEdge(a, b, true, c.C, ax, c.A, c.Major, c.B);
        var e = Make(c.N);
        return e.Sweep() <= Math.PI ? e : Make(-c.N);
    }

    static Vector3D H(Vector v) => new(v.X, v.Y, 0);

    /// <summary>Следата на обработката на страната X (през P по dX) върху стената по w (Left(dX)·w > 0) — от L до височината sY.</summary>
    static (Point3D K, Conic? Curve) Trace(Point P, Vector dX, EdgeCut cX, Vector w, double sY, double z0, int sigma)
    {
        double s = cX.S, sin = Left(dX) * w;
        double din = cX.Round ? s - Math.Sqrt(Math.Max(0, s * s - (s - sY) * (s - sY))) : s - sY;
        var kp = P + w * (din / sin);
        var K = new Point3D(kp.X, kp.Y, z0 + sigma * sY);
        if (!cX.Round) return (K, null);
        // цилиндърът на X пресечен със стената: център на оста му в стената, голяма ос по стената, малка — отвесно
        var nW = new Vector(w.Y, -w.X);
        double x = -(Left(dX) * s * nW) / (dX * nW);
        var c2 = P + Left(dX) * s + dX * x;
        return (K, new Conic(new Point3D(c2.X, c2.Y, z0 + sigma * s), H(nW), H(w), s / Math.Abs(dX * nW), s));
    }

    /// <summary>Пресечницата на обработките на p и q (до V на нивото).</summary>
    static Conic? MidCurve(Point P, Vector dp, EdgeCut cp, Vector dq, EdgeCut cq, Point V, double z0, int sigma)
    {
        if (!cp.Round && !cq.Round) return null;   // две равнини — отсечка
        var up = new Vector3D(0, 0, 1);
        if (cp.Round && cq.Round)
        {
            // еднакви цилиндри — елипса в ъглополовящата равнина
            double s = cp.S;
            var c = new Point3D(V.X, V.Y, z0 + sigma * s);
            var maj = new Point3D(P.X, P.Y, z0 + sigma * s) - c;
            double a = maj.Length; maj /= a;
            return new Conic(c, Vector3D.CrossProduct(maj, up), maj, a, s);
        }
        // цилиндър (X) и наклонена равнина (Y)
        var (Px, dX, sX, dY, sY) = cp.Round ? (P, dp, cp.S, dq, cq.S) : (P, dq, cq.S, dp, cp.S);
        var nY = H(Left(dY)) + new Vector3D(0, 0, sigma); nY.Normalize();
        var onY = new Point3D(P.X + Left(dY).X * sY, P.Y + Left(dY).Y * sY, z0);
        var a0p = Px + Left(dX) * sX;
        var a0 = new Point3D(a0p.X, a0p.Y, z0 + sigma * sX);
        var d3 = H(dX);
        double t = Vector3D.DotProduct(onY - a0, nY) / Vector3D.DotProduct(d3, nY);
        var cen = a0 + d3 * t;
        var wv = Vector3D.CrossProduct(nY, d3); wv.Normalize();
        var mj = Vector3D.CrossProduct(wv, nY); mj.Normalize();
        return new Conic(cen, nY, mj, sX / Math.Abs(Vector3D.DotProduct(d3, nY)), sX);
    }

    /// <summary>Призма (контурите в XY на frame, височина h) със закръгления/фаски по горни и долни прави ръбове.</summary>
    static BrepSolid EdgePrism(List<Point> outer, List<List<Point>> holes, double h, Frame3D frame, List<(EdgeRef E, double Size, bool Round, bool Top)> edges)
    {
        var o = new List<Point>(outer); if (Geo.SignedArea(o) < 0) o.Reverse();
        var hs = holes.Select(x => { var l = new List<Point>(x); if (Geo.SignedArea(l) > 0) l.Reverse(); return l; }).ToList();
        var loops = new List<List<LoopSeg>> { Segments(o) };
        loops.AddRange(hs.Select(Segments));
        var top = loops.Select(l => new EdgeCut?[l.Count]).ToList();
        var bot = loops.Select(l => new EdgeCut?[l.Count]).ToList();
        var inv = frame.Inverse();
        foreach (var (e, size, round, isTop) in edges)
        {
            if (!(size > 0)) throw new StepUnsupportedException($"{KindOf(round)} е с нулев размер.");
            var a = inv.Transform(e.A); var b = inv.Transform(e.B);
            Point pa = new(a.X, a.Y), pb = new(b.X, b.Y);
            bool found = false;
            for (int li = 0; li < loops.Count && !found; li++)
                for (int si = 0; si < loops[li].Count && !found; si++)
                {
                    var s = loops[li][si];
                    if (s.Arc) continue;
                    if (Geo.Dist(s.A, pa) < 1e-4 && Geo.Dist(s.B, pb) < 1e-4 || Geo.Dist(s.A, pb) < 1e-4 && Geo.Dist(s.B, pa) < 1e-4)
                    {
                        (isTop ? top : bot)[li][si] = new EdgeCut(size, round);
                        found = true;
                    }
                }
            if (!found) throw new StepUnsupportedException($"{KindOf(round)} ({e.Text()}) не е по цяла права страна от контура на основата.");
        }

        var solid = new BrepSolid();
        var up = new Vector3D(0, 0, 1);
        static Point3D P(Point q, double z) => new(q.X, q.Y, z);
        var topLoops = new List<List<BHalfEdge>>();
        var botLoops = new List<List<BHalfEdge>>();
        for (int li = 0; li < loops.Count; li++)
        {
            var segs = loops[li];
            int n = segs.Count;
            var T = Level(segs, top[li], h, -1);
            var B = Level(segs, bot[li], 0, +1);
            for (int j = 0; j < n; j++)
                if (h - T[j].S <= B[j].S + 1e-6)
                    throw new StepUnsupportedException("Закръгленията/фаските горе и долу се застъпват — основата е твърде ниска за тях.");

            BHalfEdge FaceEdge(int i, VCorner[] X, double z)
            {
                var s = segs[i];
                var v0 = X[i].V; var v1 = X[(i + 1) % n].V;
                if (s.Arc) return new BHalfEdge(P(s.A, z), P(s.B, z), true, P(s.C, z), s.Ccw ? up : -up, Geo.Dist(s.A, s.C));
                if ((v1 - v0) * Geo.Unit(s.B - s.A) < 1e-6)
                    throw new StepUnsupportedException("Закръглението/фаската е по-голямо от страната на контура.");
                return new BHalfEdge(P(v0, z), P(v1, z));
            }
            topLoops.Add(Enumerable.Range(0, n).Select(i => FaceEdge(i, T, h)).ToList());
            botLoops.Add(Enumerable.Range(0, n).Select(i => FaceEdge(i, B, 0)).ToList());

            for (int i = 0; i < n; i++)
            {
                var s = segs[i];
                int j0 = i, j1 = (i + 1) % n;
                Point p0 = s.A, p1 = s.B;
                if (s.Arc)
                {
                    // дъга: само без обработка в краищата (Level го проверява) — цилиндрична стена по цялата височина
                    var e0 = new BHalfEdge(P(p0, 0), P(p1, 0), true, P(s.C, 0), s.Ccw ? up : -up, Geo.Dist(s.A, s.C));
                    var e1 = new BHalfEdge(P(p0, h), P(p1, h), true, P(s.C, h), s.Ccw ? up : -up, Geo.Dist(s.A, s.C));
                    var half = e0.At(0.5);
                    var rad = half - P(s.C, 0); rad.Normalize();
                    var tan = Vector3D.CrossProduct(s.Ccw ? up : -up, rad);
                    solid.Faces.Add(new BFace
                    {
                        S = new BSurf(BSurfKind.Cylinder, P(s.C, 0), up, Geo.Dist(s.A, s.C)), MeanN = Vector3D.CrossProduct(tan, up),
                        Loops = { new() { e0, new(P(p1, 0), P(p1, h)), e1.Reversed(), new(P(p0, h), P(p0, 0)) } },
                    });
                    continue;
                }
                var d = Geo.Unit(p1 - p0);
                var right = new Vector3D(d.Y, -d.X, 0);
                // линията на страната на собствената ѝ височина (от началото до края ѝ) — трябва да остане с дължина
                BHalfEdge Own(VCorner[] X)
                {
                    var a = X[j0].StartQ; var b = X[j1].EndP;
                    if (Vector3D.DotProduct(b - a, H(d)) < 1e-6)
                        throw new StepUnsupportedException("Закръглението/фаската е по-голямо от страната на контура.");
                    return new BHalfEdge(a, b);
                }
                // стената: долу от j0 към j1, нагоре при j1, горе обратно, надолу при j0
                var loop = new List<BHalfEdge>();
                loop.AddRange(B[j0].WallQ);
                loop.Add(Own(B));
                loop.AddRange(Back(B[j1].WallP));
                loop.Add(new BHalfEdge(B[j1].L, T[j1].L));
                loop.AddRange(T[j1].WallP);
                loop.Add(Own(T).Reversed());
                loop.AddRange(Back(T[j0].WallQ));
                loop.Add(new BHalfEdge(T[j0].L, B[j0].L));
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P(p0, 0), right), MeanN = right, Loops = { loop } });

                // закръглението/фаската по ръба горе и долу
                foreach (var (cut, X, z0, sigma) in new[] { (top[li][i], T, h, -1), (bot[li][i], B, 0.0, 1) })
                {
                    if (cut == null) continue;
                    double sz = cut.S;
                    // край j1 (тази страна е p): до (V, ниво); начало j0 (тази страна е q): от (V, ниво)
                    var atEnd = (X[j1].PBig ? X[j1].WallQ : new List<BHalfEdge>()).Concat(X[j1].Mid is { } m1 ? new[] { m1 } : Array.Empty<BHalfEdge>());
                    var atStart = (X[j0].QBig ? X[j0].WallP : new List<BHalfEdge>()).Concat(X[j0].Mid is { } m0 ? new[] { m0 } : Array.Empty<BHalfEdge>());
                    var band = new List<BHalfEdge> { Own(X) };
                    band.AddRange(atEnd);
                    band.Add(new(P(X[j1].V, z0), P(X[j0].V, z0)));
                    band.AddRange(Back(atStart));
                    var outN = right + new Vector3D(0, 0, -sigma); outN.Normalize();
                    if (!cut.Round)
                        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P(p0, z0 + sigma * sz), outN), MeanN = outN, Loops = { band } });
                    else
                    {
                        var axis0 = P(p0 + Left(d) * sz, z0 + sigma * sz);
                        var mid = axis0 + new Vector3D(d.X, d.Y, 0) * (Geo.Dist(p0, p1) / 2) + outN * sz;
                        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cylinder, axis0, new Vector3D(d.X, d.Y, 0), sz), MeanN = outN, Probe = mid, Loops = { band } });
                    }
                }
            }
        }
        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, new Point3D(0, 0, h), up), MeanN = up, Loops = topLoops });
        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, new Point3D(0, 0, 0), -up), MeanN = -up, Loops = botLoops });
        solid.Transform(frame);
        solid.Orient();
        return solid;
    }

    // ───────────── Кръгови ръбове: отвор, вал, кръгла издатина ─────────────

    static bool SameEdge(BHalfEdge x, BHalfEdge y, double tol = 1e-6)
        => (x.At(0.5) - y.At(0.5)).Length < tol
           && ((x.A - y.A).Length < tol && (x.B - y.B).Length < tol || (x.A - y.B).Length < tol && (x.B - y.A).Length < tol);

    /// <summary>Закръгление (тор) или фаска (конус 45°) по пълна окръжност между плоска стена и цилиндър.</summary>
    static void CircleEdges(BrepSolid solid, List<(EdgeRef E, double Size, bool Round)> edges)
    {
        foreach (var (e, size, round) in edges)
        {
            string kind = KindOf(round);
            if (!(size > 0)) throw new StepUnsupportedException($"{kind} е с нулев размер.");
            var c = e.C; double r = e.R;
            var en = e.N; en.Normalize();
            BFace? plane = null; int li = -1;
            foreach (var f in solid.Faces.Where(f => f.S.Kind == BSurfKind.Plane))
            {
                var nz = f.MeanN; nz.Normalize();
                if (Math.Abs(Math.Abs(Vector3D.DotProduct(nz, en)) - 1) > 1e-6) continue;
                if (Math.Abs(Vector3D.DotProduct(c - f.S.O, nz)) > 1e-5) continue;
                for (int l = 0; l < f.Loops.Count && plane == null; l++)
                    if (f.Loops[l].All(x => x.Arc && !x.IsEllipse && (x.C - c).Length < 1e-5 && Math.Abs(x.R - r) < 1e-5)
                        && Math.Abs(f.Loops[l].Sum(x => x.Sweep()) - 2 * Math.PI) < 1e-6)
                    { plane = f; li = l; }
                if (plane != null) break;
            }
            if (plane == null) throw new StepUnsupportedException($"{kind} ({e.Text()}): ръбът не е пълна окръжност на плоска стена на тялото.");
            var nOut = plane.MeanN; nOut.Normalize();
            int sign = li == 0 ? -1 : 1;   // външният контур на стената — материалът е вътре в окръжността (вал); иначе — отвор
            double a = size, r2 = r + sign * a;
            if (r2 <= 1e-6 || round && sign < 0 && r2 <= a + 1e-6)
                throw new StepUnsupportedException($"{kind} ({e.Text()}) е твърде голямо за диаметъра.");
            var arcs = plane.Loops[li];
            var cyl = solid.Faces.Where(f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - r) < 1e-5
                                             && f.Loops.SelectMany(l => l).Any(x => arcs.Any(y => SameEdge(x, y)))).ToList();
            if (!arcs.All(y => cyl.Any(f => f.Loops.SelectMany(l => l).Any(x => SameEdge(x, y)))))
                throw new StepUnsupportedException($"{kind} ({e.Text()}): ръбът не е между плоска стена и цилиндър.");
            foreach (var f in cyl)
            {
                double deepest = f.Loops.SelectMany(l => l).Min(x => Math.Min(Vector3D.DotProduct(x.A - c, nOut), Vector3D.DotProduct(x.B - c, nOut)));
                if (deepest > -a - 1e-6) throw new StepUnsupportedException($"{kind} ({e.Text()}) е по-голямо от цилиндричната стена.");
            }
            if (sign > 0)
                foreach (var l in plane.Loops.Where((_, k) => k != li))
                    foreach (var x in l)
                        for (int k = 0; k <= 32; k++)
                        {
                            var d = x.At(k / 32.0) - c; d -= nOut * Vector3D.DotProduct(d, nOut);
                            if (d.Length < r2 + 1e-6) throw new StepUnsupportedException($"{kind} ({e.Text()}) не се побира на стената.");
                        }

            var low = c - nOut * a;
            Point3D Up(Point3D p) => c + (p - c) * (r2 / r);
            Point3D Down(Point3D p) => p - nOut * a;
            bool OnRim(Point3D p) => Math.Abs(Vector3D.DotProduct(p - c, nOut)) < 1e-6 && Math.Abs((p - c).Length - r) < 1e-6;
            BHalfEdge Seam(Point3D p)
            {
                var rho = p - c; rho.Normalize();
                var top = c + rho * r2; var bottom = Down(p);
                if (!round) return new BHalfEdge(top, bottom);
                return new BHalfEdge(top, bottom, true, low + rho * r2, Vector3D.CrossProduct(nOut, -sign * rho), a);
            }
            var newLoop = new List<BHalfEdge>();
            foreach (var x in arcs)
            {
                var upArc = new BHalfEdge(Up(x.A), Up(x.B), true, c, x.Ax, r2);
                var dnArc = new BHalfEdge(Down(x.A), Down(x.B), true, low, x.Ax, r);
                newLoop.Add(upArc);
                var rm = x.At(0.5) - c; rm.Normalize();
                var outN = -sign * rm + nOut; outN.Normalize();
                BSurf surf;
                Point3D probe;
                if (round)
                {
                    surf = new BSurf(BSurfKind.Torus, low, nOut, r2, 0, a);
                    probe = low + rm * r2 + outN * a;
                }
                else
                {
                    surf = sign > 0 ? new BSurf(BSurfKind.Cone, low, nOut, r, Math.PI / 4) : new BSurf(BSurfKind.Cone, c, -nOut, r2, Math.PI / 4);
                    probe = c + rm * ((r + r2) / 2) - nOut * (a / 2);
                }
                solid.Faces.Add(new BFace { S = surf, MeanN = outN, Probe = probe, Loops = { new() { upArc, Seam(x.B), dnArc.Reversed(), Seam(x.A).Reversed() } } });
            }
            plane.Loops[li] = newLoop;
            BHalfEdge Move(BHalfEdge x)
            {
                if (x.Arc && (x.C - c).Length < 1e-6 && OnRim(x.A) && OnRim(x.B)) return new BHalfEdge(Down(x.A), Down(x.B), true, low, x.Ax, r);
                if (x.Arc) return x;
                return new BHalfEdge(OnRim(x.A) ? Down(x.A) : x.A, OnRim(x.B) ? Down(x.B) : x.B);
            }
            foreach (var f in cyl) f.Loops = f.Loops.Select(l => l.Select(Move).ToList()).ToList();
        }
    }
}
