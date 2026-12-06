using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

public enum SnapKind { None, Endpoint, Midpoint, Center, Quadrant }

public readonly record struct SnapPoint(Point P, SnapKind Kind);

/// <summary>Световни координати (мм, Y нагоре) ↔ екранни пиксели.</summary>
public class ViewTransform
{
    public double Scale = 3;      // пиксела на мм
    public double OffsetX = 80;   // екранна позиция на началото (0,0)
    public double OffsetY = 500;

    public Point ToScreen(Point w) => new(OffsetX + w.X * Scale, OffsetY - w.Y * Scale);
    public Point ToWorld(Point s) => new((s.X - OffsetX) / Scale, (OffsetY - s.Y) / Scale);
    public double Len(double worldLen) => worldLen * Scale;
}

public sealed class RenderCtx
{
    public RenderCtx(ViewTransform vt, Pen pen, Brush brush, double dip)
    { Vt = vt; Pen = pen; Brush = brush; Dip = dip; }
    public ViewTransform Vt { get; }
    public Pen Pen { get; }
    public Brush Brush { get; }
    public double Dip { get; }
}

public static class Geo
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static double Dist(Point a, Point b) => (a - b).Length;

    public static Point Mid(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    public static double DistToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        double l2 = ab.LengthSquared;
        if (l2 < 1e-12) return (p - a).Length;
        double t = Math.Clamp(((p - a) * ab) / l2, 0, 1);
        return (p - (a + ab * t)).Length;
    }

    public static double NormDeg(double a)
    {
        a %= 360;
        if (a < 0) a += 360;
        return a;
    }

    public static Point Polar(Point c, double r, double deg)
        => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));

    public static double AngleDeg(Point c, Point p)
        => NormDeg(Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI);

    public static double SignedArea(IList<Point> pts)
    {
        double a = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i]; var q = pts[(i + 1) % pts.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a / 2;
    }

    public static bool PointInPolygon(Point p, IList<Point> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) &&
                p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    public static Rect BoundsOf(IEnumerable<Point> pts)
    {
        var r = Rect.Empty;
        foreach (var p in pts) r.Union(p);
        return r;
    }

    public static string F(double v) => v.ToString("0.###", Inv);

    public static bool TryNum(string s, out double v)
        => double.TryParse(s.Trim(), NumberStyles.Float, Inv, out v);

    /// <summary>Разчита „x,y“, „@dx,dy“ или „@дължина&lt;ъгъл“ (спрямо last).</summary>
    public static bool TryParsePoint(string raw, Point? last, out Point p)
    {
        p = default;
        var s = raw.Trim().Replace(" ", "");
        if (s.Length == 0) return false;
        bool rel = s.StartsWith("@");
        if (rel) s = s[1..];
        var b = rel && last is Point l ? l : new Point(0, 0);
        if (s.Contains('<'))
        {
            var q = s.Split('<');
            if (q.Length == 2 && TryNum(q[0], out double r) && TryNum(q[1], out double a)) { p = Polar(b, r, a); return true; }
            return false;
        }
        var parts = s.Split(',', ';');
        if (parts.Length == 2 && TryNum(parts[0], out double x) && TryNum(parts[1], out double y))
        { p = new Point(b.X + x, b.Y + y); return true; }
        return false;
    }

    public static List<Point> CirclePoints(Point c, double r, int seg = 72)
    {
        var l = new List<Point>(seg);
        for (int i = 0; i < seg; i++) l.Add(Polar(c, r, 360.0 * i / seg));
        return l;
    }
}
