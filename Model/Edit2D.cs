using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

/// <summary>
/// Редакционни операции в 2D: отрязване, удължаване, отместване, закръгление, фаска,
/// преобразувания (огледало, завъртане, мащаб), масиви, разтягане и разбиване.
/// Не зависят от интерфейса — връщат нови обекти или съобщение за грешка.
/// </summary>
public static class Edit2D
{
    const double Eps = 1e-7;

    // ───────────────────────── Път (линия / полилиния / правоъгълник) ─────────────────────────

    /// <summary>Начупена линия с параметър s = дължина от началото.</summary>
    public sealed class Path
    {
        public readonly List<Point> Pts;
        public readonly bool Closed;
        public readonly double[] Cum;
        public double Length => Cum[^1];
        public int SegCount => Closed ? Pts.Count : Pts.Count - 1;

        public Path(List<Point> pts, bool closed)
        {
            Pts = pts; Closed = closed && pts.Count >= 3;
            Cum = new double[SegCount + 1];
            for (int i = 0; i < SegCount; i++) Cum[i + 1] = Cum[i] + Geo.Dist(A(i), B(i));
        }

        public Point A(int i) => Pts[i];
        public Point B(int i) => Pts[(i + 1) % Pts.Count];

        public Point At(double s)
        {
            if (Closed) { s %= Length; if (s < 0) s += Length; }
            s = Math.Clamp(s, 0, Length);
            for (int i = 0; i < SegCount; i++)
            {
                double l = Cum[i + 1] - Cum[i];
                if (s <= Cum[i + 1] + 1e-12 || i == SegCount - 1)
                    return l < 1e-15 ? A(i) : A(i) + (B(i) - A(i)) * ((s - Cum[i]) / l);
            }
            return Pts[^1];
        }

        public double Project(Point p)
        {
            double best = double.MaxValue, bs = 0;
            for (int i = 0; i < SegCount; i++)
            {
                var ab = B(i) - A(i);
                double l2 = ab.LengthSquared;
                double t = l2 < 1e-18 ? 0 : Math.Clamp(((p - A(i)) * ab) / l2, 0, 1);
                double d = Geo.Dist(p, A(i) + ab * t);
                if (d < best) { best = d; bs = Cum[i] + t * Math.Sqrt(l2); }
            }
            return bs;
        }

        /// <summary>Частта от s0 до s1 (s1 &gt; s0; при затворен път може да е над дължината).</summary>
        public List<Point> Sub(double s0, double s1)
        {
            var l = new List<Point> { At(s0) };
            double L = Length;
            int laps = Closed ? 2 : 1;
            for (int lap = 0; lap < laps; lap++)
                for (int i = 1; i <= SegCount; i++)
                {
                    double s = Cum[i] + lap * L;
                    if (s > s0 + Eps && s < s1 - Eps) l.Add(B(i - 1));
                }
            l.Add(At(s1));
            return l;
        }
    }

    public static Path? ToPath(Entity2D e) => e switch
    {
        LineEntity l => new Path(new List<Point> { l.P1, l.P2 }, false),
        RectEntity r => new Path(r.Corners(), true),
        PolylineEntity p when p.Points.Count >= 2 => new Path(new List<Point>(p.Points), p.Closed),
        _ => null,
    };

    static Entity2D FromPoints(Entity2D original, List<Point> pts)
    {
        if (original is LineEntity && pts.Count == 2) return new LineEntity { P1 = pts[0], P2 = pts[1], Layer = original.Layer };
        return new PolylineEntity { Points = pts, Closed = false, Layer = original.Layer };
    }

    public static PolylineEntity RectToPolyline(RectEntity r) => new() { Points = r.Corners(), Closed = true, Layer = r.Layer };

    static List<Piece> CuttingPieces(IEnumerable<Entity2D> others)
        => others.SelectMany(Curves.Pieces).ToList();

    // ───────────────────────── TRIM ─────────────────────────

    /// <summary>
    /// Отрязва частта от target около точката click между най-близките пресичания с останалите обекти.
    /// Връща новите обекти (празен списък = обектът се изтрива) или null, ако няма какво да се отреже.
    /// </summary>
    public static List<Entity2D>? Trim(Entity2D target, Point click, IEnumerable<Entity2D> others)
    {
        var cutters = CuttingPieces(others);
        switch (target)
        {
            case CircleEntity c:
            {
                var angs = Distinct(cutters.SelectMany(q => Curves.IntersectCircle(c.Center, c.Radius, q)).Select(Geo.NormDeg), 360);
                if (angs.Count < 2) return angs.Count == 0 ? new List<Entity2D>() : null;
                double ac = Geo.AngleDeg(c.Center, click);
                double lo = angs.OrderBy(a => Geo.NormDeg(ac - a)).First();
                double hi = angs.OrderBy(a => Geo.NormDeg(a - ac)).First();
                return new List<Entity2D> { new ArcEntity { Center = c.Center, Radius = c.Radius, StartAngle = hi, EndAngle = lo, Layer = c.Layer } };
            }
            case ArcEntity a:
            {
                double sw = a.Sweep();
                var ps = cutters.SelectMany(q => Curves.IntersectCircle(a.Center, a.Radius, q))
                    .Select(x => Geo.NormDeg(x - a.StartAngle)).Where(p => p <= sw + 1e-6).ToList();
                double pc = Geo.NormDeg(Geo.AngleDeg(a.Center, click) - a.StartAngle);
                if (pc > sw) pc = pc - sw < 360 - pc ? sw : 0;
                double? lo = ps.Where(p => p < pc - 1e-6).Select(p => (double?)p).Max();
                double? hi = ps.Where(p => p > pc + 1e-6).Select(p => (double?)p).Min();
                var res = new List<Entity2D>();
                if (lo is double l && l > 1e-6) res.Add(new ArcEntity { Center = a.Center, Radius = a.Radius, StartAngle = a.StartAngle, EndAngle = a.StartAngle + l, Layer = a.Layer });
                if (hi is double h && sw - h > 1e-6) res.Add(new ArcEntity { Center = a.Center, Radius = a.Radius, StartAngle = a.StartAngle + h, EndAngle = a.StartAngle + sw, Layer = a.Layer });
                return res;
            }
        }

        var path = ToPath(target);
        if (path == null || path.Length < Eps) return null;
        var ss = new List<double>();
        for (int i = 0; i < path.SegCount; i++)
        {
            var seg = new SegPiece(path.A(i), path.B(i));
            foreach (var q in cutters)
                foreach (var pt in Curves.Intersect(seg, q))
                    ss.Add(path.Cum[i] + Geo.Dist(path.A(i), pt));
        }
        ss = Distinct(ss, path.Closed ? path.Length : double.NaN);
        double sc = path.Project(click);
        var outList = new List<Entity2D>();

        if (!path.Closed)
        {
            double? lo = ss.Where(s => s < sc - Eps).Select(s => (double?)s).Max();
            double? hi = ss.Where(s => s > sc + Eps).Select(s => (double?)s).Min();
            if (lo is double l && l > Eps) outList.Add(FromPoints(target, path.Sub(0, l)));
            if (hi is double h && path.Length - h > Eps) outList.Add(FromPoints(target, path.Sub(h, path.Length)));
            return outList;
        }

        if (ss.Count < 2) return ss.Count == 0 ? outList : null;
        double L = path.Length;
        double lo2 = ss.OrderBy(s => Mod(sc - s, L)).First();
        double hi2 = ss.OrderBy(s => Mod(s - sc, L)).First();
        double end = lo2 <= hi2 ? lo2 + L : lo2;
        outList.Add(FromPoints(target, path.Sub(hi2, end)));
        return outList;
    }

    static double Mod(double a, double m) { a %= m; return a < 0 ? a + m : a; }

    /// <summary>Сортирани стойности без повторения (period = кръгов период или NaN).</summary>
    static List<double> Distinct(IEnumerable<double> vals, double period)
    {
        var l = vals.OrderBy(v => v).ToList();
        var r = new List<double>();
        foreach (var v in l) if (r.Count == 0 || v - r[^1] > 1e-6) r.Add(v);
        if (!double.IsNaN(period) && r.Count > 1 && r[0] + period - r[^1] < 1e-6) r.RemoveAt(r.Count - 1);
        return r;
    }

    // ───────────────────────── EXTEND ─────────────────────────

    /// <summary>Удължава края на target, по-близък до click, до най-близкия обект. null = няма до какво.</summary>
    public static Entity2D? Extend(Entity2D target, Point click, IEnumerable<Entity2D> others)
    {
        var cutters = CuttingPieces(others);
        switch (target)
        {
            case LineEntity l:
            {
                bool atEnd = Geo.Dist(click, l.P2) <= Geo.Dist(click, l.P1);
                var np = ExtendRay(atEnd ? l.P1 : l.P2, atEnd ? l.P2 : l.P1, cutters);
                if (np == null) return null;
                var c = CadDocument.Clone<LineEntity>(l);
                if (atEnd) c.P2 = np.Value; else c.P1 = np.Value;
                return c;
            }
            case PolylineEntity p when !p.Closed && p.Points.Count >= 2:
            {
                bool atEnd = Geo.Dist(click, p.Points[^1]) <= Geo.Dist(click, p.Points[0]);
                var np = atEnd ? ExtendRay(p.Points[^2], p.Points[^1], cutters) : ExtendRay(p.Points[1], p.Points[0], cutters);
                if (np == null) return null;
                var c = CadDocument.Clone<PolylineEntity>(p);
                if (atEnd) c.Points[^1] = np.Value; else c.Points[0] = np.Value;
                return c;
            }
            case ArcEntity a when a.Sweep() < 359.9:
            {
                var sp = Geo.Polar(a.Center, a.Radius, a.StartAngle);
                var ep = Geo.Polar(a.Center, a.Radius, a.EndAngle);
                bool atEnd = Geo.Dist(click, ep) <= Geo.Dist(click, sp);
                double free = 360 - a.Sweep();
                double best = double.MaxValue;
                foreach (var ang in cutters.SelectMany(q => Curves.IntersectCircle(a.Center, a.Radius, q)))
                {
                    double d = atEnd ? Geo.NormDeg(ang - a.EndAngle) : Geo.NormDeg(a.StartAngle - ang);
                    if (d > 1e-6 && d < free - 1e-6 && d < best) best = d;
                }
                if (best == double.MaxValue) return null;
                var c = CadDocument.Clone<ArcEntity>(a);
                if (atEnd) c.EndAngle = a.EndAngle + best; else c.StartAngle = a.StartAngle - best;
                return c;
            }
        }
        return null;
    }

    /// <summary>Най-близката точка отвъд b по правата a→b.</summary>
    static Point? ExtendRay(Point a, Point b, List<Piece> cutters)
    {
        if (Geo.Dist(a, b) < Eps) return null;
        double best = double.MaxValue;
        Point? res = null;
        foreach (var q in cutters)
            foreach (var (pt, t) in Curves.IntersectLine(a, b, q))
                if (t > 1 + 1e-7 && t < best) { best = t; res = pt; }
        return res;
    }

    // ───────────────────────── OFFSET ─────────────────────────

    /// <summary>Успоредно копие на разстояние d към страната на точката side.</summary>
    public static Entity2D? Offset(Entity2D e, double d, Point side)
    {
        if (d <= 0) return null;
        switch (e)
        {
            case LineEntity l:
            {
                var u = Geo.Unit(l.P2 - l.P1);
                if (u.Length < 0.5) return null;
                var n = new Vector(-u.Y, u.X);
                double sg = Geo.Cross(l.P2 - l.P1, side - l.P1) >= 0 ? 1 : -1;
                return new LineEntity { P1 = l.P1 + n * d * sg, P2 = l.P2 + n * d * sg, Layer = l.Layer };
            }
            case CircleEntity c:
            {
                double r = Geo.Dist(side, c.Center) < c.Radius ? c.Radius - d : c.Radius + d;
                return r > Eps ? new CircleEntity { Center = c.Center, Radius = r, Layer = c.Layer } : null;
            }
            case ArcEntity a:
            {
                double r = Geo.Dist(side, a.Center) < a.Radius ? a.Radius - d : a.Radius + d;
                return r > Eps ? new ArcEntity { Center = a.Center, Radius = r, StartAngle = a.StartAngle, EndAngle = a.EndAngle, Layer = a.Layer } : null;
            }
            case RectEntity r:
            {
                var b = r.Bounds();
                double k = b.Contains(side) ? -d : d;
                if (b.Width + 2 * k <= Eps || b.Height + 2 * k <= Eps) return null;
                return new RectEntity { P1 = new Point(b.Left - k, b.Top - k), P2 = new Point(b.Right + k, b.Bottom + k), Layer = r.Layer };
            }
            case PolylineEntity p when p.Points.Count >= 2:
            {
                var pts = Clean(p.Points, p.Closed);
                if (pts.Count < 2) return null;
                double sg;
                if (p.Closed && pts.Count >= 3)
                {
                    bool inside = Geo.PointInPolygon(side, pts);
                    bool ccw = Geo.SignedArea(pts) > 0;
                    sg = inside == ccw ? 1 : -1; // +1 = наляво от посоката
                }
                else
                {
                    var path = new Path(pts, false);
                    double s = path.Project(side);
                    int i = 0;
                    while (i < path.SegCount - 1 && path.Cum[i + 1] < s) i++;
                    sg = Geo.Cross(path.B(i) - path.A(i), side - path.A(i)) >= 0 ? 1 : -1;
                }
                var res = OffsetPoly(pts, p.Closed && pts.Count >= 3, d * sg);
                return res == null ? null : new PolylineEntity { Points = res, Closed = p.Closed, Layer = p.Layer };
            }
        }
        return null;
    }

    static List<Point> Clean(IList<Point> pts, bool closed)
    {
        var l = new List<Point>();
        foreach (var p in pts) if (l.Count == 0 || Geo.Dist(l[^1], p) > Eps) l.Add(p);
        if (closed && l.Count > 1 && Geo.Dist(l[0], l[^1]) <= Eps) l.RemoveAt(l.Count - 1);
        return l;
    }

    /// <summary>Отместване на начупена линия (d &gt; 0 = наляво) с остри ъгли.</summary>
    static List<Point>? OffsetPoly(List<Point> pts, bool closed, double d)
    {
        int n = pts.Count, segs = closed ? n : n - 1;
        var lines = new List<(Point A, Point B)>();
        for (int i = 0; i < segs; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % n];
            var u = Geo.Unit(b - a);
            var nn = new Vector(-u.Y, u.X) * d;
            lines.Add((a + nn, b + nn));
        }
        var res = new List<Point>();
        for (int i = 0; i < n; i++)
        {
            if (!closed && i == 0) { res.Add(lines[0].A); continue; }
            if (!closed && i == n - 1) { res.Add(lines[^1].B); continue; }
            var l1 = lines[(i - 1 + segs) % segs];
            var l2 = lines[i % segs];
            var x = Curves.LineLine(l1.A, l1.B, l2.A, l2.B);
            res.Add(x is { } tu ? l1.A + (l1.B - l1.A) * tu.t : l2.A);
        }
        return res;
    }

    // ───────────────────────── FILLET / CHAMFER ─────────────────────────

    /// <summary>Закръгление (chamfer=false) или фаска между две линии.
    /// Връща грешка или null; result съдържа променените линии и новата дъга/линия.</summary>
    public static string? FilletLines(LineEntity l1, Point c1, LineEntity l2, Point c2, bool chamfer, double r, double d1, double d2,
        out List<Entity2D> result)
    {
        result = new List<Entity2D>();
        var x = Curves.LineLine(l1.P1, l1.P2, l2.P1, l2.P2);
        if (x == null) return "Линиите са успоредни.";
        var X = l1.P1 + (l1.P2 - l1.P1) * x.Value.t;
        var v1 = KeptDir(l1, c1, X); var v2 = KeptDir(l2, c2, X);
        if (v1 == null || v2 == null) return "Не може да се определи коя част да остане.";
        var corner = Corner(X, v1.Value, v2.Value, chamfer, r, d1, d2, out var err);
        if (corner == null) return err;
        var (t1, t2, extra) = corner.Value;
        double len1 = Far(l1, X, v1.Value), len2 = Far(l2, X, v2.Value);
        if ((t1 - X).Length > len1 + Eps || (t2 - X).Length > len2 + Eps) return chamfer ? "Фаската е по-голяма от линиите." : "Радиусът е твърде голям за тези линии.";

        var n1 = Retrim(l1, X, v1.Value, t1);
        var n2 = Retrim(l2, X, v2.Value, t2);
        if (n1 != null) result.Add(n1);
        if (n2 != null) result.Add(n2);
        if (extra != null) { extra.Layer = l1.Layer; result.Add(extra); }
        return null;
    }

    static Vector? KeptDir(LineEntity l, Point click, Point x)
    {
        var u = Geo.Unit(l.P2 - l.P1);
        if (u.Length < 0.5) return null;
        double sc = (click - x) * u;
        if (Math.Abs(sc) < 1e-9)
        {
            double a = (l.P1 - x) * u, b = (l.P2 - x) * u;
            sc = Math.Abs(a) > Math.Abs(b) ? a : b;
        }
        return sc >= 0 ? u : -u;
    }

    static double Far(LineEntity l, Point x, Vector v) => Math.Max((l.P1 - x) * v, (l.P2 - x) * v);

    static LineEntity? Retrim(LineEntity l, Point x, Vector v, Point t)
    {
        var far = (l.P1 - x) * v >= (l.P2 - x) * v ? l.P1 : l.P2;
        if (Geo.Dist(far, t) < Eps) return null;
        bool farIsP1 = far == l.P1;
        return new LineEntity { P1 = farIsP1 ? far : t, P2 = farIsP1 ? t : far, Layer = l.Layer };
    }

    /// <summary>Допирни точки и добавен обект (дъга или линия) за ъгъл във връх x с рамене v1, v2.</summary>
    static (Point T1, Point T2, Entity2D? Extra)? Corner(Point x, Vector v1, Vector v2, bool chamfer, double r, double d1, double d2, out string? err)
    {
        err = null;
        double cos = Math.Clamp(v1 * v2, -1, 1);
        double th = Math.Acos(cos);
        if (th < 1e-6 || Math.PI - th < 1e-6) { err = "Линиите са на една права."; return null; }
        if (chamfer)
        {
            var a = x + v1 * d1; var b = x + v2 * d2;
            return (a, b, Geo.Dist(a, b) > Eps ? new LineEntity { P1 = a, P2 = b } : null);
        }
        if (r <= Eps) return (x, x, null);
        double t = r / Math.Tan(th / 2);
        var t1 = x + v1 * t; var t2 = x + v2 * t;
        var c = x + Geo.Unit(v1 + v2) * (r / Math.Sin(th / 2));
        double a1 = Geo.AngleDeg(c, t1), a2 = Geo.AngleDeg(c, t2);
        var arc = Geo.NormDeg(a2 - a1) < 180
            ? new ArcEntity { Center = c, Radius = r, StartAngle = a1, EndAngle = a2 }
            : new ArcEntity { Center = c, Radius = r, StartAngle = a2, EndAngle = a1 };
        return (t1, t2, arc);
    }

    /// <summary>Закръгление/фаска на връх index от полилиния (дъгата се записва като точки).</summary>
    public static string? FilletPolylineVertex(PolylineEntity p, int index, bool chamfer, double r, double d1, double d2)
    {
        var pts = p.Points;
        int n = pts.Count;
        if (!p.Closed && (index <= 0 || index >= n - 1)) return "Изберете два съседни сегмента.";
        var V = pts[index]; var A = pts[(index - 1 + n) % n]; var B = pts[(index + 1) % n];
        var rep = VertexReplacement(A, V, B, chamfer, r, d1, d2, Geo.Dist(A, V), Geo.Dist(V, B), out var err);
        if (rep == null) return err;
        pts.RemoveAt(index);
        pts.InsertRange(index, rep);
        return null;
    }

    static List<Point>? VertexReplacement(Point a, Point v, Point b, bool chamfer, double r, double d1, double d2, double maxPrev, double maxNext, out string? err)
    {
        err = null;
        var vp = Geo.Unit(a - v); var vn = Geo.Unit(b - v);
        if (vp.Length < 0.5 || vn.Length < 0.5) { err = "Нулев сегмент."; return null; }
        var corner = Corner(v, vp, vn, chamfer, r, d1, d2, out err);
        if (corner == null) return null;
        var (t1, t2, _) = corner.Value;
        if ((t1 - v).Length > maxPrev + Eps || (t2 - v).Length > maxNext + Eps)
        { err = chamfer ? "Фаската е по-голяма от сегментите." : "Радиусът е твърде голям за тези сегменти."; return null; }
        if (chamfer || r <= Eps) return Geo.Dist(t1, t2) < Eps ? new List<Point> { t1 } : new List<Point> { t1, t2 };
        double th = Math.Acos(Math.Clamp(vp * vn, -1, 1));
        var c = v + Geo.Unit(vp + vn) * (r / Math.Sin(th / 2));
        double a1 = Geo.AngleDeg(c, t1), a2 = Geo.AngleDeg(c, t2);
        double d = Geo.NormDeg(a2 - a1);
        if (d > 180) d -= 360;
        int segs = Math.Max(2, (int)Math.Ceiling(Math.Abs(d) / 5));
        var l = new List<Point>();
        for (int k = 0; k <= segs; k++) l.Add(Geo.Polar(c, r, a1 + d * k / segs));
        return l;
    }

    /// <summary>Закръгля/фаскира всички ъгли на полилинията. Връща броя обработени ъгли.</summary>
    public static int FilletAllVertices(PolylineEntity p, bool chamfer, double r, double d1, double d2)
    {
        var pts = Clean(p.Points, p.Closed);
        int n = pts.Count;
        if (n < 3) return 0;
        bool closed = p.Closed;
        double Need(int i)
        {
            if (!closed && (i == 0 || i == n - 1)) return 0;
            var vp = Geo.Unit(pts[(i - 1 + n) % n] - pts[i]); var vn = Geo.Unit(pts[(i + 1) % n] - pts[i]);
            double th = Math.Acos(Math.Clamp(vp * vn, -1, 1));
            if (th < 1e-6 || Math.PI - th < 1e-6) return 0;
            return chamfer ? Math.Max(d1, d2) : r / Math.Tan(th / 2);
        }
        var need = Enumerable.Range(0, n).Select(Need).ToArray();
        var res = new List<Point>();
        int done = 0;
        for (int i = 0; i < n; i++)
        {
            if (need[i] <= 0 || (!closed && (i == 0 || i == n - 1))) { res.Add(pts[i]); continue; }
            int ip = (i - 1 + n) % n, inx = (i + 1) % n;
            double lp = Geo.Dist(pts[ip], pts[i]) - need[ip], ln = Geo.Dist(pts[i], pts[inx]) - need[inx];
            var rep = VertexReplacement(pts[ip], pts[i], pts[inx], chamfer, r, d1, d2, lp, ln, out _);
            if (rep == null) { res.Add(pts[i]); continue; }
            res.AddRange(rep);
            done++;
        }
        p.Points = Clean(res, closed);
        return done;
    }

    /// <summary>Индекс на сегмента от пътя, най-близък до точката.</summary>
    public static int NearestSegment(Path path, Point p)
    {
        int best = 0; double bd = double.MaxValue;
        for (int i = 0; i < path.SegCount; i++)
        {
            double d = Geo.DistToSegment(p, path.A(i), path.B(i));
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    // ───────────────────────── Преобразувания ─────────────────────────

    static bool AxisAligned(Matrix m)
    {
        double a = Geo.MapAngle(m, 0);
        return Math.Abs(a - Math.Round(a / 90) * 90) < 1e-6;
    }

    /// <summary>Преобразувано копие. Правоъгълник, завъртян на неправ ъгъл, става полилиния.</summary>
    public static Entity2D Transformed(Entity2D e, Matrix m)
    {
        Entity2D c = e is RectEntity r && !AxisAligned(m) ? RectToPolyline(r) : CadDocument.Clone(e);
        c.Id = e.Id;
        c.Transform(m);
        return c;
    }

    public static Matrix RotateAt(Point c, double deg) { var m = Matrix.Identity; m.RotateAt(deg, c.X, c.Y); return m; }
    public static Matrix ScaleAt(Point c, double f) { var m = Matrix.Identity; m.ScaleAt(f, f, c.X, c.Y); return m; }

    public static List<Entity2D> RectArray(IList<Entity2D> src, int rows, int cols, double dx, double dy)
    {
        var l = new List<Entity2D>();
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++)
            {
                if (i == 0 && j == 0) continue;
                foreach (var e in src)
                {
                    var c = CadDocument.Clone(e);
                    c.Translate(new Vector(j * dx, i * dy));
                    l.Add(c);
                }
            }
        return l;
    }

    /// <summary>Кръгов масив: count елемента (вкл. оригинала) в ъгъл fill (360 = пълна окръжност).</summary>
    public static List<Entity2D> PolarArray(IList<Entity2D> src, Point center, int count, double fill, bool rotateItems)
    {
        var l = new List<Entity2D>();
        if (count < 2) return l;
        double step = Math.Abs(Math.Abs(fill) - 360) < 1e-9 ? fill / count : fill / (count - 1);
        foreach (var e in src)
        {
            var b = e.Bounds();
            var refPt = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
            for (int k = 1; k < count; k++)
            {
                var m = RotateAt(center, step * k);
                if (rotateItems) l.Add(Transformed(e, m));
                else
                {
                    var c = CadDocument.Clone(e);
                    c.Translate(m.Transform(refPt) - refPt);
                    l.Add(c);
                }
            }
        }
        return l;
    }

    // ───────────────────────── STRETCH ─────────────────────────

    /// <summary>Разтягане: точките в рамката win се местят с v. null = обектът не се променя.</summary>
    public static Entity2D? Stretch(Entity2D e, Rect win, Vector v)
    {
        bool In(Point p) => win.Contains(p);
        var b = e.Bounds();
        if (!b.IsEmpty && win.Contains(b))
        {
            var c = CadDocument.Clone(e);
            c.Translate(v);
            return c;
        }
        switch (e)
        {
            case LineEntity l:
                if (!In(l.P1) && !In(l.P2)) return null;
                return new LineEntity { P1 = In(l.P1) ? l.P1 + v : l.P1, P2 = In(l.P2) ? l.P2 + v : l.P2, Layer = l.Layer };
            case PolylineEntity p:
                if (!p.Points.Any(In)) return null;
                var cp = CadDocument.Clone(p);
                cp.Points = p.Points.Select(q => In(q) ? q + v : q).ToList();
                return cp;
            case RectEntity r:
            {
                var cs = r.Corners();
                if (!cs.Any(In)) return null;
                var moved = cs.Select(q => In(q) ? q + v : q).ToList();
                bool rect = Math.Abs(moved[0].Y - moved[1].Y) < Eps && Math.Abs(moved[1].X - moved[2].X) < Eps &&
                            Math.Abs(moved[2].Y - moved[3].Y) < Eps && Math.Abs(moved[3].X - moved[0].X) < Eps;
                return rect ? new RectEntity { P1 = moved[0], P2 = moved[2], Layer = r.Layer }
                            : new PolylineEntity { Points = moved, Closed = true, Layer = r.Layer };
            }
            case CircleEntity or ArcEntity or DiameterDimEntity or RadiusDimEntity or CenterMarkEntity or AngularDimEntity:
            {
                Point c = e switch
                {
                    CircleEntity ci => ci.Center, ArcEntity a => a.Center, DiameterDimEntity d => d.Center,
                    RadiusDimEntity rd => rd.Center, CenterMarkEntity cm => cm.Center, AngularDimEntity ad => ad.Center, _ => default,
                };
                if (!In(c)) return null;
                var cl = CadDocument.Clone(e);
                cl.Translate(v);
                return cl;
            }
            case DimensionEntity d:
            {
                if (!In(d.P1) && !In(d.P2)) return null;
                var (d1, _) = d.DimPoints();
                var cd = CadDocument.Clone(d);
                if (In(d.P1)) cd.P1 += v;
                if (In(d.P2)) cd.P2 += v;
                cd.SetLineThrough(In(d.P1) && In(d.P2) ? d1 + v : d1);
                return cd;
            }
            case TextEntity t when In(t.Position):
            {
                var ct = CadDocument.Clone(t); ct.Translate(v); return ct;
            }
            case RoughnessEntity ro when In(ro.Position):
            {
                var cr = CadDocument.Clone(ro); cr.Translate(v); return cr;
            }
            case HatchEntity h:
                if (!h.Boundaries.Any(bd => bd.Any(In))) return null;
                var ch = CadDocument.Clone(h);
                ch.Boundaries = h.Boundaries.Select(bd => bd.Select(q => In(q) ? q + v : q).ToList()).ToList();
                return ch;
        }
        return null;
    }

    // ───────────────────────── EXPLODE ─────────────────────────

    /// <summary>Правоъгълник или полилиния → отделни линии. null = обектът не се разбива.</summary>
    public static List<Entity2D>? Explode(Entity2D e)
    {
        if (e is GroupEntity g) return g.Children.Select(c => CadDocument.Clone(c)).ToList();
        var path = e switch { RectEntity or PolylineEntity => ToPath(e), _ => null };
        if (path == null) return null;
        var l = new List<Entity2D>();
        for (int i = 0; i < path.SegCount; i++)
            if (Geo.Dist(path.A(i), path.B(i)) > Eps)
                l.Add(new LineEntity { P1 = path.A(i), P2 = path.B(i), Layer = e.Layer });
        return l;
    }

    // ───────────────────────── HATCH ─────────────────────────

    /// <summary>Контурите за щриховка около точка p: най-малкият затворен контур, който я съдържа,
    /// и контурите в него (отвори). null, ако точката не е в затворен контур.</summary>
    public static List<List<Point>>? HatchBoundaryAt(IEnumerable<Entity2D> ents, Point p)
    {
        var outlines = ents.Select(e => e.Outline()).Where(o => o != null && o.Count >= 3).Select(o => o!).ToList();
        var outer = outlines.Where(o => Geo.PointInPolygon(p, o)).OrderBy(o => Math.Abs(Geo.SignedArea(o))).FirstOrDefault();
        if (outer == null) return null;
        double ao = Math.Abs(Geo.SignedArea(outer));
        var res = new List<List<Point>> { outer };
        foreach (var o in outlines)
        {
            if (ReferenceEquals(o, outer) || Math.Abs(Geo.SignedArea(o)) >= ao) continue;
            if (Geo.PointInPolygon(p, o)) continue;
            if (o.All(q => Geo.PointInPolygon(q, outer))) res.Add(o);
        }
        return res;
    }

    /// <summary>Групира затворени контури на външни и вътрешни (отвори).</summary>
    public static List<List<List<Point>>> GroupContours(IEnumerable<List<Point>> contours)
    {
        var sorted = contours.OrderByDescending(o => Math.Abs(Geo.SignedArea(o))).ToList();
        var groups = new List<List<List<Point>>>();
        foreach (var c in sorted)
        {
            var parent = groups.FirstOrDefault(g => Geo.PointInPolygon(c[0], g[0]));
            if (parent != null) parent.Add(c); else groups.Add(new List<List<Point>> { c });
        }
        return groups;
    }
}
