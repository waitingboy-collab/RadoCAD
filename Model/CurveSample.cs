using System.Windows;

namespace RadoCAD.Model;

/// <summary>
/// 0.77 — точни криви за вноса на DXF: NURBS (SPLINE и сплайн-ръбове на HATCH), сплайн през точки (fit points),
/// дъги, елипси и „издутини“ (bulge). Всичко се разбива на точки така, че отклонението от кривата е под Tol.
/// </summary>
public static class CurveSample
{
    /// <summary>Най-голямото отклонение на начупената линия от кривата (мм).</summary>
    public const double Tol = 0.01;

    // ───────────── NURBS ─────────────

    /// <summary>Точка от NURBS кривата при параметър u (алгоритъм на de Boor, с тегла).</summary>
    public static Point Eval(int p, IReadOnlyList<double> U, IReadOnlyList<Point> P, IReadOnlyList<double>? w, double u)
    {
        int n = P.Count;
        int k = p;
        if (u >= U[n]) k = n - 1;
        else while (k < n - 1 && U[k + 1] <= u) k++;
        var x = new double[p + 1]; var y = new double[p + 1]; var h = new double[p + 1];
        for (int j = 0; j <= p; j++)
        {
            double wj = w?[j + k - p] ?? 1;
            x[j] = P[j + k - p].X * wj; y[j] = P[j + k - p].Y * wj; h[j] = wj;
        }
        for (int r = 1; r <= p; r++)
            for (int j = p; j >= r; j--)
            {
                double den = U[j + 1 + k - r] - U[j + k - p];
                double a = den == 0 ? 0 : (u - U[j + k - p]) / den;
                x[j] = (1 - a) * x[j - 1] + a * x[j];
                y[j] = (1 - a) * y[j - 1] + a * y[j];
                h[j] = (1 - a) * h[j - 1] + a * h[j];
            }
        return new Point(x[p] / h[p], y[p] / h[p]);
    }

    /// <summary>Равномерен затегнат (clamped) възлов вектор за n точки и степен p.</summary>
    public static List<double> ClampedKnots(int n, int p)
    {
        var U = new List<double>();
        for (int i = 0; i <= p; i++) U.Add(0);
        int inner = n - p - 1;
        for (int i = 1; i <= inner; i++) U.Add((double)i / (inner + 1));
        for (int i = 0; i <= p; i++) U.Add(1);
        return U;
    }

    /// <summary>
    /// NURBS → точки. Неправилен възлов вектор (брой ≠ n + p + 1 или намаляващ) се заменя със затегнат равномерен;
    /// тегла с друг брой или ≤ 0 не се ползват; степента се смъква до n − 1.
    /// </summary>
    public static List<Point> Nurbs(int degree, IReadOnlyList<double>? knots, IReadOnlyList<Point> ctrl, IReadOnlyList<double>? weights, double tol = Tol)
    {
        int n = ctrl.Count;
        if (n < 2) return ctrl.ToList();
        int p = Math.Clamp(degree, 1, n - 1);
        IReadOnlyList<double> U = knots != null && knots.Count == n + p + 1 && Increasing(knots) && knots[n] > knots[p] ? knots : ClampedKnots(n, p);
        var w = weights != null && weights.Count == n && weights.All(x => x > 0) ? weights : null;
        if (p == 1 && w == null) return ctrl.ToList();   // степен 1 — самата начупена линия
        var breaks = new List<double>();
        for (int i = p; i <= n; i++) if (breaks.Count == 0 || U[i] > breaks[^1]) breaks.Add(U[i]);
        return Sample(u => Eval(p, U, ctrl, w, u), breaks, tol, p == 1 ? 1 : 4);
    }

    static bool Increasing(IReadOnlyList<double> U)
    {
        for (int i = 1; i < U.Count; i++) if (U[i] < U[i - 1] - 1e-12) return false;
        return true;
    }

    // ───────────── Сплайн през точки ─────────────

    /// <summary>
    /// Кубичен сплайн през точките (fit points), параметър по дължината на хордите. С дадени допирателни в краищата —
    /// затегнат, иначе естествен (втората производна в краищата е 0); затворен — периодичен.
    /// </summary>
    public static List<Point> Interpolate(IReadOnlyList<Point> fit, Vector? startTan = null, Vector? endTan = null, bool closed = false, double tol = Tol)
    {
        var pts = new List<Point>();
        foreach (var q in fit) if (pts.Count == 0 || Geo.Dist(pts[^1], q) > 1e-9) pts.Add(q);
        if (closed && pts.Count > 2 && Geo.Dist(pts[0], pts[^1]) <= 1e-9) pts.RemoveAt(pts.Count - 1);
        if (pts.Count < 3 && !(pts.Count == 2 && (startTan != null || endTan != null))) return pts;
        if (closed)
        {
            // периодичен: три точки отпред и отзад, естествен сплайн, после средната част
            int m = pts.Count, pad = Math.Min(3, m);
            var ext = new List<Point>();
            for (int i = m - pad; i < m; i++) ext.Add(pts[i]);
            ext.AddRange(pts);
            for (int i = 0; i <= pad; i++) ext.Add(pts[i % m]);
            var (tt, sx, sy) = Cubic(ext, null, null);
            var res = Sample(t => new Point(sx(t), sy(t)), tt.Skip(pad).Take(m + 1).ToList(), tol, 4);
            if (res.Count > 1 && Geo.Dist(res[0], res[^1]) < 1e-9) res.RemoveAt(res.Count - 1);
            return res;
        }
        var (ts, fx, fy) = Cubic(pts, Unit(startTan), Unit(endTan));
        return Sample(t => new Point(fx(t), fy(t)), ts, tol, 4);
    }

    static Vector? Unit(Vector? v) => v is { } x && x.Length > 1e-12 ? x / x.Length : null;

    /// <summary>Кубичен сплайн по координати; t — натрупаната дължина на хордите.</summary>
    static (List<double> T, Func<double, double> X, Func<double, double> Y) Cubic(List<Point> p, Vector? d0, Vector? d1)
    {
        var t = new List<double> { 0 };
        for (int i = 1; i < p.Count; i++) t.Add(t[^1] + Geo.Dist(p[i - 1], p[i]));
        var X = Spline1(t, p.Select(q => q.X).ToList(), d0?.X, d1?.X);
        var Y = Spline1(t, p.Select(q => q.Y).ToList(), d0?.Y, d1?.Y);
        return (t, X, Y);
    }

    /// <summary>Едномерен кубичен сплайн (втори производни M по метода на прогонката).</summary>
    static Func<double, double> Spline1(List<double> t, List<double> y, double? d0, double? d1)
    {
        int n = t.Count;
        var a = new double[n]; var b = new double[n]; var c = new double[n]; var r = new double[n];
        for (int i = 1; i < n - 1; i++)
        {
            double h0 = t[i] - t[i - 1], h1 = t[i + 1] - t[i];
            a[i] = h0 / 6; b[i] = (h0 + h1) / 3; c[i] = h1 / 6;
            r[i] = (y[i + 1] - y[i]) / h1 - (y[i] - y[i - 1]) / h0;
        }
        double hs = t[1] - t[0], he = t[n - 1] - t[n - 2];
        if (d0 is { } s) { b[0] = hs / 3; c[0] = hs / 6; r[0] = (y[1] - y[0]) / hs - s; } else { b[0] = 1; c[0] = 0; r[0] = 0; }
        if (d1 is { } e) { a[n - 1] = he / 6; b[n - 1] = he / 3; r[n - 1] = e - (y[n - 1] - y[n - 2]) / he; } else { a[n - 1] = 0; b[n - 1] = 1; r[n - 1] = 0; }
        // прогонка
        for (int i = 1; i < n; i++)
        {
            double f = a[i] / b[i - 1];
            b[i] -= f * c[i - 1];
            r[i] -= f * r[i - 1];
        }
        var M = new double[n];
        M[n - 1] = r[n - 1] / b[n - 1];
        for (int i = n - 2; i >= 0; i--) M[i] = (r[i] - c[i] * M[i + 1]) / b[i];
        return x =>
        {
            int i = 0;
            while (i < n - 2 && x > t[i + 1]) i++;
            double h = t[i + 1] - t[i], A = (t[i + 1] - x) / h, B = (x - t[i]) / h;
            return A * y[i] + B * y[i + 1] + ((A * A * A - A) * M[i] + (B * B * B - B) * M[i + 1]) * h * h / 6;
        };
    }

    // ───────────── Дъги и елипси ─────────────

    /// <summary>Брой отсечки за дъга с радиус r и ъгъл sweep (рад), така че отклонението е под tol.</summary>
    public static int ArcSegments(double r, double sweep, double tol = Tol)
    {
        if (r <= tol) return Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2)));
        double step = 2 * Math.Acos(1 - tol / r);
        return Math.Clamp((int)Math.Ceiling(Math.Abs(sweep) / step), 1, 4096);
    }

    /// <summary>Дъга от ъгъл a0 (рад) с ъгъл sweep (рад, + = обратно на часовника), с двата края.</summary>
    public static List<Point> Arc(Point c, double r, double a0, double sweep, double tol = Tol)
    {
        int k = ArcSegments(r, sweep, tol);
        var res = new List<Point>(k + 1);
        for (int j = 0; j <= k; j++)
        {
            double a = a0 + sweep * j / k;
            res.Add(new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
        }
        return res;
    }

    /// <summary>Елиптична дъга: център, полуос (вектор), отношение на осите, параметри t0 → t0 + sweep (рад).</summary>
    public static List<Point> Ellipse(Point c, Vector major, double ratio, double t0, double sweep, double tol = Tol)
    {
        var minor = new Vector(-major.Y, major.X) * ratio;
        int k = ArcSegments(major.Length, sweep, tol);
        var res = new List<Point>(k + 1);
        for (int j = 0; j <= k; j++)
        {
            double t = t0 + sweep * j / k;
            res.Add(c + major * Math.Cos(t) + minor * Math.Sin(t));
        }
        return res;
    }

    /// <summary>Отсечка с „издутина“ (bulge = tg(ъгъл/4)) от a до b: точките след a до b включително.</summary>
    public static List<Point> Bulge(Point a, Point b, double bulge, double tol = Tol)
    {
        double d = Geo.Dist(a, b);
        if (Math.Abs(bulge) < 1e-9 || d < 1e-12) return new() { b };
        double th = 4 * Math.Atan(bulge);
        var u = (b - a) / d;
        var nrm = new Vector(-u.Y, u.X);
        var c = Geo.Mid(a, b) + nrm * (d * (1 - bulge * bulge) / (4 * bulge));
        double r = Geo.Dist(c, a), a0 = Math.Atan2(a.Y - c.Y, a.X - c.X);
        var pts = Arc(c, r, a0, th, tol);
        pts.RemoveAt(0);
        pts[^1] = b;
        return pts;
    }

    // ───────────── Разбиване ─────────────

    /// <summary>
    /// Точки по параметрична крива: всеки интервал между прекъсванията се дели на start части, после се разполовява,
    /// докато средата е на под tol от хордата (до 2¹⁴ части).
    /// </summary>
    public static List<Point> Sample(Func<double, Point> f, IReadOnlyList<double> breaks, double tol = Tol, int start = 4)
    {
        var res = new List<Point> { f(breaks[0]) };
        void Rec(double a, Point pa, double b, Point pb, int depth)
        {
            double m = (a + b) / 2;
            var pm = f(m);
            if (depth < 14 && (DistToSeg(pm, pa, pb) > tol || depth < 1 && Geo.Dist(pa, pb) > 0 && DistToSeg(f(a + (b - a) / 4), pa, pb) > tol))
            {
                Rec(a, pa, m, pm, depth + 1);
                Rec(m, pm, b, pb, depth + 1);
            }
            else res.Add(pb);
        }
        for (int i = 0; i + 1 < breaks.Count; i++)
        {
            double a = breaks[i], b = breaks[i + 1];
            var pa = res[^1];
            for (int j = 1; j <= start; j++)
            {
                double x = a + (b - a) * j / start, x0 = a + (b - a) * (j - 1) / start;
                var pb = f(x);
                Rec(x0, pa, x, pb, 0);
                pa = pb;
            }
        }
        return res;
    }

    public static double DistToSeg(Point p, Point a, Point b)
    {
        var d = b - a;
        double l2 = d.LengthSquared;
        if (l2 < 1e-24) return Geo.Dist(p, a);
        double t = Math.Clamp((p - a) * d / l2, 0, 1);
        return Geo.Dist(p, a + d * t);
    }
}
