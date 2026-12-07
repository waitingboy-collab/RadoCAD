using System.Windows;

namespace RadoCAD.Model;

/// <summary>Елементарна крива: отсечка или дъга (окръжност = дъга с 360°).</summary>
public abstract class Piece
{
    public abstract Point Nearest(Point p);
}

public sealed class SegPiece : Piece
{
    public readonly Point A, B;
    public SegPiece(Point a, Point b) { A = a; B = b; }

    public override Point Nearest(Point p)
    {
        var ab = B - A;
        double l2 = ab.LengthSquared;
        if (l2 < 1e-18) return A;
        double t = Math.Clamp(((p - A) * ab) / l2, 0, 1);
        return A + ab * t;
    }
}

public sealed class ArcPiece : Piece
{
    public readonly Point C;
    public readonly double R, Start, Sweep;
    public ArcPiece(Point c, double r, double start, double sweep) { C = c; R = r; Start = Geo.NormDeg(start); Sweep = sweep; }

    public bool Full => Sweep >= 359.999;
    public Point StartPt => Geo.Polar(C, R, Start);
    public Point EndPt => Geo.Polar(C, R, Start + Sweep);

    public bool Contains(double deg, double tol = 1e-6)
    {
        if (Full) return true;
        double d = Geo.NormDeg(deg - Start);
        return d <= Sweep + tol || d >= 360 - tol;
    }

    public override Point Nearest(Point p)
    {
        if ((p - C).Length < 1e-12) return StartPt;
        double a = Geo.AngleDeg(C, p);
        if (Contains(a)) return Geo.Polar(C, R, a);
        var s = StartPt; var e = EndPt;
        return Geo.Dist(p, s) <= Geo.Dist(p, e) ? s : e;
    }
}

/// <summary>Пресичания, проекции и допирателни между линии, дъги и окръжности.</summary>
public static class Curves
{
    const double T = 1e-9;

    /// <summary>Разбива обект на отсечки и дъги (размери, текст и щриховки нямат).</summary>
    public static List<Piece> Pieces(Entity2D e)
    {
        var l = new List<Piece>();
        switch (e)
        {
            case LineEntity ln:
                if (Geo.Dist(ln.P1, ln.P2) > T) l.Add(new SegPiece(ln.P1, ln.P2));
                break;
            case RectEntity r: AddPoly(l, r.Corners(), true); break;
            case PolylineEntity p: AddPoly(l, p.Points, p.Closed); break;
            case CircleEntity c: if (c.Radius > T) l.Add(new ArcPiece(c.Center, c.Radius, 0, 360)); break;
            case ArcEntity a: if (a.Radius > T) l.Add(new ArcPiece(a.Center, a.Radius, a.StartAngle, a.Sweep())); break;
            case GroupEntity g: foreach (var c in g.Children) l.AddRange(Pieces(c)); break;
        }
        return l;
    }

    static void AddPoly(List<Piece> l, IList<Point> pts, bool closed)
    {
        int n = closed ? pts.Count : pts.Count - 1;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            if (Geo.Dist(a, b) > T) l.Add(new SegPiece(a, b));
        }
    }

    // ───────────── основни пресичания (параметрични) ─────────────

    /// <summary>Пресичане на правите a+t(b-a) и c+u(d-c); null при успоредни.</summary>
    public static (double t, double u)? LineLine(Point a, Point b, Point c, Point d)
    {
        var r = b - a; var s = d - c;
        double den = Geo.Cross(r, s);
        if (Math.Abs(den) < 1e-12 * Math.Max(1, r.Length * s.Length)) return null;
        var qp = c - a;
        return (Geo.Cross(qp, s) / den, Geo.Cross(qp, r) / den);
    }

    /// <summary>Параметри t на правата a+t(b-a) в пресечните точки с окръжността.</summary>
    public static List<double> LineCircle(Point a, Point b, Point c, double r)
    {
        var res = new List<double>();
        var d = b - a; var f = a - c;
        double A = d * d, B = 2 * (f * d), C = f * f - r * r;
        if (A < 1e-18) return res;
        double disc = B * B - 4 * A * C;
        double tol = 1e-9 * Math.Max(1, r * r) * A;
        if (disc < -tol) return res;
        if (disc <= tol) { res.Add(-B / (2 * A)); return res; }
        double sq = Math.Sqrt(disc);
        res.Add((-B - sq) / (2 * A));
        res.Add((-B + sq) / (2 * A));
        return res;
    }

    public static List<Point> CircleCircle(Point c1, double r1, Point c2, double r2)
    {
        var res = new List<Point>();
        double d = Geo.Dist(c1, c2);
        if (d < 1e-12 || d > r1 + r2 + 1e-9 || d < Math.Abs(r1 - r2) - 1e-9) return res;
        double a = (r1 * r1 - r2 * r2 + d * d) / (2 * d);
        double h2 = r1 * r1 - a * a;
        double h = h2 > 0 ? Math.Sqrt(h2) : 0;
        var u = (c2 - c1) / d;
        var m = c1 + u * a;
        var n = new Vector(-u.Y, u.X);
        res.Add(m + n * h);
        if (h > 1e-9) res.Add(m - n * h);
        return res;
    }

    // ───────────── пресичания между криви ─────────────

    public static List<Point> Intersect(Piece p, Piece q)
    {
        var res = new List<Point>();
        switch (p, q)
        {
            case (SegPiece s1, SegPiece s2):
                if (LineLine(s1.A, s1.B, s2.A, s2.B) is { } ss && In01(ss.t) && In01(ss.u)) res.Add(s1.A + (s1.B - s1.A) * ss.t);
                break;
            case (SegPiece s, ArcPiece a): SegArc(s, a, res); break;
            case (ArcPiece a, SegPiece s): SegArc(s, a, res); break;
            case (ArcPiece a1, ArcPiece a2):
                foreach (var pt in CircleCircle(a1.C, a1.R, a2.C, a2.R))
                    if (a1.Contains(Geo.AngleDeg(a1.C, pt)) && a2.Contains(Geo.AngleDeg(a2.C, pt))) res.Add(pt);
                break;
        }
        return res;
    }

    static bool In01(double t) => t >= -1e-9 && t <= 1 + 1e-9;

    static void SegArc(SegPiece s, ArcPiece a, List<Point> res)
    {
        foreach (var t in LineCircle(s.A, s.B, a.C, a.R))
        {
            if (!In01(t)) continue;
            var pt = s.A + (s.B - s.A) * t;
            if (a.Contains(Geo.AngleDeg(a.C, pt))) res.Add(pt);
        }
    }

    /// <summary>Пресичания на безкрайната права a→b с крива q: (точка, параметър t).</summary>
    public static List<(Point P, double T)> IntersectLine(Point a, Point b, Piece q)
    {
        var res = new List<(Point, double)>();
        switch (q)
        {
            case SegPiece s:
                if (LineLine(a, b, s.A, s.B) is { } tu && In01(tu.u)) res.Add((a + (b - a) * tu.t, tu.t));
                break;
            case ArcPiece arc:
                foreach (var t in LineCircle(a, b, arc.C, arc.R))
                {
                    var pt = a + (b - a) * t;
                    if (arc.Contains(Geo.AngleDeg(arc.C, pt))) res.Add((pt, t));
                }
                break;
        }
        return res;
    }

    /// <summary>Пресичания на цялата окръжност (c, r) с крива q: ъгли в градуси.</summary>
    public static List<double> IntersectCircle(Point c, double r, Piece q)
    {
        var res = new List<double>();
        switch (q)
        {
            case SegPiece s:
                foreach (var t in LineCircle(s.A, s.B, c, r))
                    if (In01(t)) res.Add(Geo.AngleDeg(c, s.A + (s.B - s.A) * t));
                break;
            case ArcPiece a:
                foreach (var pt in CircleCircle(c, r, a.C, a.R))
                    if (a.Contains(Geo.AngleDeg(a.C, pt))) res.Add(Geo.AngleDeg(c, pt));
                break;
        }
        return res;
    }

    // ───────────── за привличането ─────────────

    /// <summary>Основата на перпендикуляра от p към кривата (само ако лежи върху нея).</summary>
    public static IEnumerable<Point> PerpendicularFeet(Point p, Piece q)
    {
        switch (q)
        {
            case SegPiece s:
                var ab = s.B - s.A;
                double l2 = ab.LengthSquared;
                if (l2 < 1e-18) yield break;
                double t = ((p - s.A) * ab) / l2;
                if (In01(t)) yield return s.A + ab * t;
                break;
            case ArcPiece a:
                if (Geo.Dist(p, a.C) < 1e-9) yield break;
                double ang = Geo.AngleDeg(a.C, p);
                if (a.Contains(ang)) yield return Geo.Polar(a.C, a.R, ang);
                if (a.Contains(ang + 180)) yield return Geo.Polar(a.C, a.R, ang + 180);
                break;
        }
    }

    /// <summary>Допирните точки от p към окръжността/дъгата.</summary>
    public static IEnumerable<Point> TangentPoints(Point p, ArcPiece a)
    {
        double d = Geo.Dist(p, a.C);
        if (d <= a.R + 1e-9) yield break;
        double baseAng = Geo.AngleDeg(a.C, p);
        double off = Math.Acos(a.R / d) * 180 / Math.PI;
        foreach (var ang in new[] { baseAng + off, baseAng - off })
            if (a.Contains(ang)) yield return Geo.Polar(a.C, a.R, ang);
    }
}
