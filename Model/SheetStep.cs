using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>0.63: огънатата ламарина като точно тяло за STEP — плоските части са равнини, огъвките — цилиндри (R и R + t),
/// а страничните стени на огъвките — равнини с две дъги.</summary>
public partial class SheetFeature
{
    /// <summary>Отсечка/дъга от контура извън огъвките и плоската част, в която е (Sig — от коя страна на всяка огъвка).</summary>
    sealed record OutSeg(LoopSeg S, int[] Sig);

    /// <summary>Отсечка от контура през огъвка K: X — при началото на огъвката, Y — при края ѝ, S — мястото по линията.</summary>
    sealed record Side(int K, LoopSeg Seg, Point X, Point Y, double S);

    /// <summary>Огънатото тяло с точни повърхнини (в координатите на детайла) или StepUnsupportedException.</summary>
    public BrepSolid Brep()
    {
        var (loops, bends) = Flat();
        var groups = ExtrudeContours.FromOutlines(loops);
        if (groups.Groups.Count == 0) throw new StepUnsupportedException("Развивката няма затворен контур.");
        if (groups.Groups.Count > 1) throw new StepUnsupportedException("Развивката има няколко отделни части — STEP се прави за една.");
        var (outer, holes) = groups.Groups[0];
        var steps = Steps(loops, bends);
        return new SheetBrep(this, steps, Orient(outer, true), holes.Select(h => Orient(h, false)).ToList()).Build();
    }

    sealed class SheetBrep
    {
        readonly SheetFeature f;
        readonly List<Step> steps;
        readonly List<List<LoopSeg>> loops;
        readonly double t, r, k, tol;
        readonly List<Point> canon = new();
        readonly Dictionary<string, Frame3D> frames = new();

        public SheetBrep(SheetFeature f, List<Step> steps, List<Point> outer, List<List<Point>> holes)
        {
            this.f = f; this.steps = steps;
            t = f.Thickness; r = f.Radius; k = f.KValue;
            var box = Geo.BoundsOf(outer);
            tol = 1e-7 * Math.Max(box.Width, box.Height) + 1e-7;
            loops = new() { StepModel.Segments(outer) };
            loops.AddRange(holes.Select(StepModel.Segments));
        }

        static Vector A2(Step s) => new(s.A.X, s.A.Y);
        static Vector D2(Step s) => new(-s.A.Y, s.A.X);
        double U(int i, Point p) => A2(steps[i]) * (Vector)p - steps[i].At;

        Point Canon(Point p)
        {
            foreach (var q in canon) if (Geo.Dist(p, q) < tol * 10) return q;
            canon.Add(p);
            return p;
        }

        /// <summary>От коя страна на всяка огъвка е точката (0 — преди, 1 — след); в огъвка — null.</summary>
        int[]? SigOf(Point p, int skip = -1)
        {
            var sig = new int[steps.Count];
            for (int i = 0; i < steps.Count; i++)
            {
                if (i == skip) continue;
                double u = U(i, p);
                if (u <= tol * 10) sig[i] = 0;
                else if (u >= steps[i].Ba - tol * 10) sig[i] = 1;
                else return null;
            }
            return sig;
        }

        static string Key(int[] sig) => string.Concat(sig);

        /// <summary>Твърдото преместване на плоската част с тази страна спрямо огъвките.</summary>
        Frame3D Frame(int[] sig)
        {
            var key = Key(sig);
            if (frames.TryGetValue(key, out var fr)) return fr;
            var m = Frame3D.Identity;
            for (int i = 0; i < steps.Count; i++)
                if (sig[i] == 1) m = Rigid(steps[i]).Compose(m);
            return frames[key] = m;
        }

        /// <summary>Как огъвката мести частта след себе си (u ≥ дължината на огъвката) — както Bender.MapPoint, но като твърдо преместване.</summary>
        Frame3D Rigid(Step s)
        {
            double rn = r + k * t, th = s.Angle * Math.PI / 180, len = rn * th, axisH = s.Inner + r;
            double c = Math.Cos(th), sn = Math.Sin(th);
            Point3D Map(Point3D p)
            {
                double u = Vector3D.DotProduct((Vector3D)p, s.A) - s.At, h = Vector3D.DotProduct((Vector3D)p, s.B);
                double x = u - len, y = h - axisH;
                double x2 = x * c - y * sn, y2 = x * sn + y * c;
                return p + s.A * (x2 - u) + s.B * (y2 + axisH - h);
            }
            var o = Map(new Point3D());
            var ex = Map(new Point3D(1, 0, 0)) - o; var ey = Map(new Point3D(0, 1, 0)) - o; var ez = Map(new Point3D(0, 0, 1)) - o;
            return new Frame3D(ex.X, ey.X, ez.X, ex.Y, ey.Y, ez.Y, ex.Z, ey.Z, ez.Z, (Vector3D)o);
        }

        static Point ArcPt(LoopSeg s, double f)
        {
            double r0 = Geo.Dist(s.A, s.C);
            double a0 = Math.Atan2(s.A.Y - s.C.Y, s.A.X - s.C.X), a1 = Math.Atan2(s.B.Y - s.C.Y, s.B.X - s.C.X);
            double sw = s.Ccw ? a1 - a0 : a0 - a1;
            while (sw <= 1e-12) sw += 2 * Math.PI;
            double a = a0 + (s.Ccw ? 1 : -1) * sw * f;
            return new Point(s.C.X + r0 * Math.Cos(a), s.C.Y + r0 * Math.Sin(a));
        }

        static Point Mid(LoopSeg s) => s.Arc ? ArcPt(s, 0.5) : new Point((s.A.X + s.B.X) / 2, (s.A.Y + s.B.Y) / 2);

        public BrepSolid Build()
        {
            var outs = new List<OutSeg>();
            var sides = new List<Side>();
            foreach (var loop in loops)
                foreach (var seg in loop)
                    Split(seg, outs, sides);

            // огъвките: страните по линията — по двойки (материалът е между тях)
            var pieces = new List<(int K, Side S0, Side S1, int[] Before, int[] After)>();
            foreach (var g in sides.GroupBy(s => s.K))
            {
                var l = g.OrderBy(s => s.S).ToList();
                if (l.Count % 2 != 0) throw new StepUnsupportedException($"Огъвка {g.Key + 1}: контурът не я пресича на двойки — не мога да я опиша точно.");
                var d2 = D2(steps[g.Key]);
                for (int i = 0; i < l.Count; i += 2)
                {
                    Side s0 = l[i], s1 = l[i + 1];
                    // материалът е от s0 нагоре по линията: навън от s0 е −d, навън от s1 е +d
                    if (Right(s0.Seg) * d2 > 0 || Right(s1.Seg) * d2 < 0 || s1.S - s0.S < tol * 10)
                        throw new StepUnsupportedException($"Огъвка {g.Key + 1}: не мога да подредя ръбовете на контура в нея.");
                    var sig = SigOf(s0.X, g.Key);
                    foreach (var p in new[] { s0.Y, s1.X, s1.Y })
                        if (sig == null || SigOf(p, g.Key) is not { } q || Key(q) != Key(sig))
                            throw new StepUnsupportedException($"Огъвка {g.Key + 1} се пресича с друга огъвка в материала — такъв детайл не се изнася в STEP.");
                    for (int j = 0; j < g.Key; j++)
                        if (sig![j] == 1) throw new StepUnsupportedException($"Огъвка {g.Key + 1} е върху фланец, който вече е огънат — такъв детайл не се изнася в STEP.");
                    var before = (int[])sig!.Clone(); before[g.Key] = 0;
                    var after = (int[])sig.Clone(); after[g.Key] = 1;
                    pieces.Add((g.Key, s0, s1, before, after));
                }
            }

            // ръбовете на плоските части: контурът извън огъвките + краищата на огъвките (материалът — вляво)
            var edges = new List<OutSeg>(outs);
            foreach (var p in pieces)
            {
                edges.Add(new OutSeg(new LoopSeg(p.S0.X, p.S1.X), p.Before));
                edges.Add(new OutSeg(new LoopSeg(p.S1.Y, p.S0.Y), p.After));
            }
            var faces = Trace(edges);

            var solid = new BrepSolid { Name = f.Name };
            var z3 = new Vector3D(0, 0, 1);
            foreach (var (fLoops, sig) in faces)
            {
                var fr = Frame(sig);
                var n = fr.Rotate(z3);
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(fr, fLoops[0][0].A, 0), -n), MeanN = -n, Loops = fLoops.Select(l => l.Select(s => E(fr, s, 0)).ToList()).ToList() });
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(fr, fLoops[0][0].A, t), n), MeanN = n, Loops = fLoops.Select(l => l.Select(s => E(fr, s, t)).ToList()).ToList() });
            }
            foreach (var o in outs) solid.Faces.Add(Wall(Frame(o.Sig), o.S));
            foreach (var p in pieces) AddBend(solid, p.K, p.S0, p.S1, Frame(p.Before), Frame(p.After));
            solid.Orient();
            return solid;
        }

        static Vector Right(LoopSeg s)
        {
            var d = s.B - s.A; d.Normalize();
            return new Vector(d.Y, -d.X);
        }

        /// <summary>Разделя ръба на контура по краищата на огъвките: частите извън огъвките — в outs, частите през огъвка — в sides.</summary>
        void Split(LoopSeg seg, List<OutSeg> outs, List<Side> sides)
        {
            if (seg.Arc)
            {
                for (int i = 0; i <= 64; i++)
                    if (SigOf(ArcPt(seg, i / 64.0)) == null)
                        throw new StepUnsupportedException("Дъга от контура на развивката влиза в огъвка — в STEP през огъвката може да минава само прав ръб, перпендикулярен на линията на огъване.");
                outs.Add(new OutSeg(seg with { A = Canon(seg.A), B = Canon(seg.B) }, SigOf(Mid(seg))!));
                return;
            }
            var ts = new List<double> { 0, 1 };
            for (int i = 0; i < steps.Count; i++)
            {
                double ua = U(i, seg.A), ub = U(i, seg.B);
                if (Math.Abs(ub - ua) < 1e-15) continue;
                foreach (var c in new[] { 0, steps[i].Ba })
                {
                    double q = (c - ua) / (ub - ua);
                    if (q > 1e-9 && q < 1 - 1e-9) ts.Add(q);
                }
            }
            ts.Sort();
            var pts = new List<Point>();
            foreach (var q in ts)
            {
                var p = Canon(q == 0 ? seg.A : q == 1 ? seg.B : seg.A + (seg.B - seg.A) * q);
                if (pts.Count == 0 || pts[^1] != p) pts.Add(p);
            }
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var piece = new LoopSeg(pts[i], pts[i + 1]);
                var m = Mid(piece);
                if (SigOf(m) is { } sig)
                {
                    for (int j = 0; j < steps.Count; j++)
                        if (Math.Abs(U(j, piece.A)) < tol * 10 && Math.Abs(U(j, piece.B)) < tol * 10
                            || Math.Abs(U(j, piece.A) - steps[j].Ba) < tol * 10 && Math.Abs(U(j, piece.B) - steps[j].Ba) < tol * 10)
                            throw new StepUnsupportedException($"Ръб от контура лежи точно на края на огъвка {j + 1} — такъв детайл не се изнася в STEP.");
                    outs.Add(new OutSeg(piece, sig));
                    continue;
                }
                int kk = Enumerable.Range(0, steps.Count).First(j => U(j, m) > tol * 10 && U(j, m) < steps[j].Ba - tol * 10);
                var st = steps[kk];
                var dir = piece.B - piece.A;
                bool perp = Math.Abs(D2(st) * dir) < 1e-7 * dir.Length;
                double ua = U(kk, piece.A), ub = U(kk, piece.B);
                bool full = Math.Abs(Math.Min(ua, ub)) < tol * 10 && Math.Abs(Math.Max(ua, ub) - st.Ba) < tol * 10;
                if (!perp || !full)
                    throw new StepUnsupportedException($"Огъвка {kk + 1}: контурът я пресича под ъгъл или има връх/отвор в нея — в STEP през огъвката може да минава само прав ръб, перпендикулярен на линията на огъване.");
                if (SigOf(m, kk) == null)
                        throw new StepUnsupportedException($"Огъвка {kk + 1} се пресича с друга огъвка в материала — такъв детайл не се изнася в STEP.");
                var (x, y) = ua < ub ? (piece.A, piece.B) : (piece.B, piece.A);
                sides.Add(new Side(kk, piece, x, y, D2(st) * (Vector)x));
            }
        }

        /// <summary>Затворените контури на плоските части (външните — обратно на часовника, с отворите си) и страната им спрямо огъвките.</summary>
        List<(List<List<LoopSeg>> Loops, int[] Sig)> Trace(List<OutSeg> edges)
        {
            var from = new Dictionary<Point, List<int>>();
            for (int i = 0; i < edges.Count; i++)
            {
                if (!from.TryGetValue(edges[i].S.A, out var l)) from[edges[i].S.A] = l = new();
                l.Add(i);
            }
            if (from.Values.Any(l => l.Count > 1)) throw new StepUnsupportedException("Контурите на развивката се допират в точка — такъв детайл не се изнася в STEP.");
            var used = new bool[edges.Count];
            var cycles = new List<(List<LoopSeg> Segs, int[] Sig, List<Point> Poly, double Area)>();
            for (int i = 0; i < edges.Count; i++)
            {
                if (used[i]) continue;
                var cyc = new List<LoopSeg>();
                var sig = edges[i].Sig;
                int cur = i;
                while (!used[cur])
                {
                    used[cur] = true;
                    var e = edges[cur];
                    if (Key(e.Sig) != Key(sig)) throw new StepUnsupportedException("Плоска част от развивката минава през огъвка — не мога да я опиша точно.");
                    cyc.Add(e.S);
                    if (!from.TryGetValue(e.S.B, out var nx)) throw new StepUnsupportedException("Контурът на плоска част не се затваря.");
                    cur = nx[0];
                }
                if (cur != i) throw new StepUnsupportedException("Контурът на плоска част не се затваря.");
                var poly = new List<Point>();
                foreach (var s in cyc)
                {
                    int n = s.Arc ? 24 : 1;
                    for (int j = 0; j < n; j++) poly.Add(s.Arc ? ArcPt(s, (double)j / n) : s.A);
                }
                double area = Geo.SignedArea(poly);
                if (Math.Abs(area) < tol * tol * 100) continue;   // ивица с нулева ширина между две съседни огъвки
                cycles.Add((cyc, sig, poly, area));
            }
            var faces = cycles.Where(c => c.Area > 0).Select(c => (Loops: new List<List<LoopSeg>> { c.Segs }, c.Sig, c.Poly, c.Area)).ToList();
            foreach (var h in cycles.Where(c => c.Area < 0))
            {
                var host = faces.Where(o => Key(o.Sig) == Key(h.Sig) && Geo.PointInPolygon(Mid(h.Segs[0]), o.Poly)).OrderBy(o => o.Area).FirstOrDefault();
                if (host.Loops == null) throw new StepUnsupportedException("Отвор от развивката не е в плоска част.");
                host.Loops.Add(h.Segs);
            }
            return faces.Select(o => (o.Loops, o.Sig)).ToList();
        }

        static Point3D P3(Frame3D fr, Point p, double z) => fr.Transform(new Point3D(p.X, p.Y, z));

        static BHalfEdge E(Frame3D fr, LoopSeg s, double z) => s.Arc
            ? new BHalfEdge(P3(fr, s.A, z), P3(fr, s.B, z), true, P3(fr, s.C, z), fr.Rotate(new Vector3D(0, 0, s.Ccw ? 1 : -1)), Geo.Dist(s.A, s.C))
            : new BHalfEdge(P3(fr, s.A, z), P3(fr, s.B, z));

        /// <summary>Стената по ръба на контура (навън е вдясно от посоката му) — равнина или цилиндър.</summary>
        BFace Wall(Frame3D fr, LoopSeg s)
        {
            var loop = new List<BHalfEdge> { E(fr, s, 0), new(P3(fr, s.B, 0), P3(fr, s.B, t)), E(fr, s, t).Reversed(), new(P3(fr, s.A, t), P3(fr, s.A, 0)) };
            var zw = fr.Rotate(new Vector3D(0, 0, 1));
            if (!s.Arc)
            {
                var rt = Right(s);
                var n = fr.Rotate(new Vector3D(rt.X, rt.Y, 0));
                return new BFace { S = new BSurf(BSurfKind.Plane, P3(fr, s.A, 0), n), MeanN = n, Loops = { loop } };
            }
            var half = E(fr, s, 0).At(0.5);
            var c3 = P3(fr, s.C, 0);
            var rad = half - c3; rad.Normalize();
            var tan = Vector3D.CrossProduct(s.Ccw ? zw : -zw, rad);
            var right = Vector3D.CrossProduct(tan, zw);
            return new BFace { S = new BSurf(BSurfKind.Cylinder, c3, zw, Geo.Dist(s.A, s.C)), MeanN = right, Probe = half, Loops = { loop } };
        }

        /// <summary>Огъвка между страните s0 и s1: вътрешен и външен цилиндър и двете странични стени.</summary>
        void AddBend(BrepSolid solid, int kk, Side s0, Side s1, Frame3D fb, Frame3D fa)
        {
            var st = steps[kk];
            double zAx = st.Inner + (st.B.Z > 0 ? r : -r);   // оста е на R от вътрешната стена, към огъването
            var axis = fb.Rotate(Vector3D.CrossProduct(st.A, st.B));
            axis.Normalize();
            BHalfEdge Arc(Side s, double z)
            {
                var a = new BHalfEdge(P3(fb, s.X, z), P3(fa, s.Y, z), true, P3(fb, s.X, zAx), axis, Math.Abs(z - zAx));
                // проверка: дъгата минава там, където огъването мести средата на ръба
                var midFlat = s.X + A2(st) * (st.Ba / 2);
                var want = fb.Transform(Bender.MapPoint(new Point3D(midFlat.X, midFlat.Y, z), st.A, st.At, st.B, r, st.Angle, k, st.Inner, t));
                if ((a.At(0.5) - want).Length > 1e-6 * (1 + r + t) || Math.Abs((a.B - a.C).Length - a.R) > 1e-6 * (1 + r + t))
                    throw new StepUnsupportedException($"Огъвка {kk + 1} не се получи точно — такъв детайл не се изнася в STEP.");
                return a;
            }
            foreach (var z in new[] { 0.0, t })
            {
                double rad = Math.Abs(z - zAx), other = Math.Abs(t - z - zAx);
                var loop = new List<BHalfEdge>
                {
                    new(P3(fb, s0.X, z), P3(fb, s1.X, z)),
                    Arc(s1, z),
                    new(P3(fa, s1.Y, z), P3(fa, s0.Y, z)),
                    Arc(s0, z).Reversed(),
                };
                var midFlat = new Point((s0.X.X + s1.X.X) / 2, (s0.X.Y + s1.X.Y) / 2) + A2(st) * (st.Ba / 2);
                var probe = fb.Transform(Bender.MapPoint(new Point3D(midFlat.X, midFlat.Y, z), st.A, st.At, st.B, r, st.Angle, k, st.Inner, t));
                var c0 = P3(fb, s0.X, zAx);
                var v = probe - c0; v -= axis * Vector3D.DotProduct(v, axis); v.Normalize();
                // материалът е между R и R + t: навън от вътрешния цилиндър е към оста
                var mean = rad < other ? -v : v;
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cylinder, c0, axis, rad), MeanN = mean, Probe = probe, Loops = { loop } });
            }
            foreach (var s in new[] { s0, s1 })
            {
                var rt = Right(s.Seg);
                var n = fb.Rotate(new Vector3D(rt.X, rt.Y, 0));
                var loop = new List<BHalfEdge>
                {
                    Arc(s, 0),
                    new(P3(fa, s.Y, 0), P3(fa, s.Y, t)),
                    Arc(s, t).Reversed(),
                    new(P3(fb, s.X, t), P3(fb, s.X, 0)),
                };
                solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(fb, s.X, 0), n), MeanN = n, Loops = { loop } });
            }
        }
    }
}
