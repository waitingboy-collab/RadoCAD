using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(LineEntity), "line")]
[JsonDerivedType(typeof(CircleEntity), "circle")]
[JsonDerivedType(typeof(ArcEntity), "arc")]
[JsonDerivedType(typeof(RectEntity), "rect")]
[JsonDerivedType(typeof(PolylineEntity), "polyline")]
[JsonDerivedType(typeof(DimensionEntity), "dim")]
[JsonDerivedType(typeof(TextEntity), "text")]
public abstract class Entity2D
{
    [DisplayName("Слой")] public string Layer { get; set; } = "Контур";
    [JsonIgnore, Browsable(false)] public bool Selected { get; set; }

    public abstract string Kind();
    public abstract void Render(DrawingContext dc, RenderCtx rc);
    public abstract double Distance(Point p);
    public abstract IEnumerable<SnapPoint> Snaps();
    public abstract void Translate(Vector v);
    public abstract Rect Bounds();
    /// <summary>Затворен контур (за екструдиране/завъртане) или null.</summary>
    public virtual List<Point>? Outline() => null;

    protected static void DrawPoly(DrawingContext dc, RenderCtx rc, IList<Point> pts, bool closed)
    {
        if (pts.Count < 2) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(rc.Vt.ToScreen(pts[0]), false, closed);
            for (int i = 1; i < pts.Count; i++) c.LineTo(rc.Vt.ToScreen(pts[i]), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, rc.Pen, g);
    }

    protected static double DistToPoly(Point p, IList<Point> pts, bool closed)
    {
        double best = double.MaxValue;
        int n = closed ? pts.Count : pts.Count - 1;
        for (int i = 0; i < n; i++)
            best = Math.Min(best, Geo.DistToSegment(p, pts[i], pts[(i + 1) % pts.Count]));
        return best;
    }
}

public class LineEntity : Entity2D
{
    [DisplayName("Начало")] public Point P1 { get; set; }
    [DisplayName("Край")] public Point P2 { get; set; }

    public override string Kind() => "Линия";
    public override void Render(DrawingContext dc, RenderCtx rc)
        => dc.DrawLine(rc.Pen, rc.Vt.ToScreen(P1), rc.Vt.ToScreen(P2));
    public override double Distance(Point p) => Geo.DistToSegment(p, P1, P2);
    public override IEnumerable<SnapPoint> Snaps()
    {
        yield return new(P1, SnapKind.Endpoint);
        yield return new(P2, SnapKind.Endpoint);
        yield return new(Geo.Mid(P1, P2), SnapKind.Midpoint);
    }
    public override void Translate(Vector v) { P1 += v; P2 += v; }
    public override Rect Bounds() => new(P1, P2);
}

public class CircleEntity : Entity2D
{
    [DisplayName("Център")] public Point Center { get; set; }
    [DisplayName("Радиус")] public double Radius { get; set; }

    public override string Kind() => "Окръжност";
    public override void Render(DrawingContext dc, RenderCtx rc)
    {
        double r = rc.Vt.Len(Radius);
        dc.DrawEllipse(null, rc.Pen, rc.Vt.ToScreen(Center), r, r);
    }
    public override double Distance(Point p) => Math.Abs(Geo.Dist(p, Center) - Radius);
    public override IEnumerable<SnapPoint> Snaps()
    {
        yield return new(Center, SnapKind.Center);
        for (int a = 0; a < 360; a += 90) yield return new(Geo.Polar(Center, Radius, a), SnapKind.Quadrant);
    }
    public override void Translate(Vector v) => Center += v;
    public override Rect Bounds() => new(Center.X - Radius, Center.Y - Radius, 2 * Radius, 2 * Radius);
    public override List<Point>? Outline() => Radius > 0 ? Geo.CirclePoints(Center, Radius) : null;
}

public class ArcEntity : Entity2D
{
    [DisplayName("Център")] public Point Center { get; set; }
    [DisplayName("Радиус")] public double Radius { get; set; }
    [DisplayName("Начален ъгъл°")] public double StartAngle { get; set; }
    [DisplayName("Краен ъгъл°")] public double EndAngle { get; set; }

    public double Sweep()
    {
        double s = Geo.NormDeg(EndAngle - StartAngle);
        return s < 1e-9 ? 360 : s;
    }
    bool Contains(double angle) => Geo.NormDeg(angle - StartAngle) <= Sweep();
    Point StartPt => Geo.Polar(Center, Radius, StartAngle);
    Point EndPt => Geo.Polar(Center, Radius, EndAngle);

    public override string Kind() => "Дъга";
    public override void Render(DrawingContext dc, RenderCtx rc)
    {
        double r = rc.Vt.Len(Radius);
        if (Sweep() >= 359.999) { dc.DrawEllipse(null, rc.Pen, rc.Vt.ToScreen(Center), r, r); return; }
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(rc.Vt.ToScreen(StartPt), false, false);
            c.ArcTo(rc.Vt.ToScreen(EndPt), new Size(r, r), 0, Sweep() > 180,
                SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, rc.Pen, g);
    }
    public override double Distance(Point p)
    {
        if (Contains(Geo.AngleDeg(Center, p))) return Math.Abs(Geo.Dist(p, Center) - Radius);
        return Math.Min(Geo.Dist(p, StartPt), Geo.Dist(p, EndPt));
    }
    public override IEnumerable<SnapPoint> Snaps()
    {
        yield return new(Center, SnapKind.Center);
        yield return new(StartPt, SnapKind.Endpoint);
        yield return new(EndPt, SnapKind.Endpoint);
        yield return new(Geo.Polar(Center, Radius, StartAngle + Sweep() / 2), SnapKind.Midpoint);
    }
    public override void Translate(Vector v) => Center += v;
    public override Rect Bounds()
    {
        var pts = new List<Point> { StartPt, EndPt };
        for (int a = 0; a < 360; a += 90) if (Contains(a)) pts.Add(Geo.Polar(Center, Radius, a));
        return Geo.BoundsOf(pts);
    }
    public List<Point> ToPoints(int segPerCircle = 72)
    {
        int n = Math.Max(2, (int)Math.Ceiling(Sweep() / 360 * segPerCircle));
        var l = new List<Point>();
        for (int i = 0; i <= n; i++) l.Add(Geo.Polar(Center, Radius, StartAngle + Sweep() * i / n));
        return l;
    }
}

public class RectEntity : Entity2D
{
    [DisplayName("Ъгъл 1")] public Point P1 { get; set; }
    [DisplayName("Ъгъл 2")] public Point P2 { get; set; }

    public List<Point> Corners()
    {
        double x0 = Math.Min(P1.X, P2.X), x1 = Math.Max(P1.X, P2.X);
        double y0 = Math.Min(P1.Y, P2.Y), y1 = Math.Max(P1.Y, P2.Y);
        return new() { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) };
    }

    public override string Kind() => "Правоъгълник";
    public override void Render(DrawingContext dc, RenderCtx rc) => DrawPoly(dc, rc, Corners(), true);
    public override double Distance(Point p) => DistToPoly(p, Corners(), true);
    public override IEnumerable<SnapPoint> Snaps()
    {
        var c = Corners();
        for (int i = 0; i < 4; i++)
        {
            yield return new(c[i], SnapKind.Endpoint);
            yield return new(Geo.Mid(c[i], c[(i + 1) % 4]), SnapKind.Midpoint);
        }
        yield return new(Geo.Mid(c[0], c[2]), SnapKind.Center);
    }
    public override void Translate(Vector v) { P1 += v; P2 += v; }
    public override Rect Bounds() => new(P1, P2);
    public override List<Point>? Outline()
        => Math.Abs(P1.X - P2.X) > 1e-9 && Math.Abs(P1.Y - P2.Y) > 1e-9 ? Corners() : null;
}

public class PolylineEntity : Entity2D
{
    [Browsable(false)] public List<Point> Points { get; set; } = new();
    [DisplayName("Затворена")] public bool Closed { get; set; }

    public override string Kind() => "Полилиния";
    public override void Render(DrawingContext dc, RenderCtx rc) => DrawPoly(dc, rc, Points, Closed);
    public override double Distance(Point p) => Points.Count < 2 ? double.MaxValue : DistToPoly(p, Points, Closed);
    public override IEnumerable<SnapPoint> Snaps()
    {
        int n = Points.Count;
        for (int i = 0; i < n; i++)
        {
            yield return new(Points[i], SnapKind.Endpoint);
            if (i < n - 1 || Closed) yield return new(Geo.Mid(Points[i], Points[(i + 1) % n]), SnapKind.Midpoint);
        }
    }
    public override void Translate(Vector v)
    {
        for (int i = 0; i < Points.Count; i++) Points[i] += v;
    }
    public override Rect Bounds() => Geo.BoundsOf(Points);
    public override List<Point>? Outline() => Closed && Points.Count >= 3 ? new List<Point>(Points) : null;
}

public class DimensionEntity : Entity2D
{
    [DisplayName("Точка 1")] public Point P1 { get; set; }
    [DisplayName("Точка 2")] public Point P2 { get; set; }
    [DisplayName("Отстояние")] public double Offset { get; set; } = 10;
    [DisplayName("Височина текст")] public double TextHeight { get; set; } = 3.5;
    [DisplayName("Текст (празно = авто)")] public string TextOverride { get; set; } = "";

    public DimensionEntity() { Layer = "Размери"; }

    public double Value() => Geo.Dist(P1, P2);
    public string Label() => string.IsNullOrWhiteSpace(TextOverride) ? Geo.F(Value()) : TextOverride;

    /// <summary>Геометрия на размера: линии (вкл. стрелки), позиция и ъгъл на текста.</summary>
    public (List<(Point A, Point B)> Lines, List<Point[]> Arrows, Point TextPos, double TextAngle) Geometry()
    {
        var lines = new List<(Point, Point)>();
        var arrows = new List<Point[]>();
        var u = P2 - P1;
        double len = u.Length;
        if (len < 1e-9) return (lines, arrows, P1, 0);
        u /= len;
        var n = new Vector(-u.Y, u.X);
        double sg = Offset >= 0 ? 1 : -1;
        var d1 = P1 + n * Offset;
        var d2 = P2 + n * Offset;
        double gap = 1, ext = 2, a = TextHeight * 0.9, w = a * 0.3;
        if (Math.Abs(Offset) > gap) lines.Add((P1 + n * sg * gap, d1 + n * sg * ext));
        if (Math.Abs(Offset) > gap) lines.Add((P2 + n * sg * gap, d2 + n * sg * ext));
        lines.Add((d1, d2));
        arrows.Add(new[] { d1, d1 + u * a + n * w, d1 + u * a - n * w });
        arrows.Add(new[] { d2, d2 - u * a + n * w, d2 - u * a - n * w });
        double ang = Math.Atan2(u.Y, u.X) * 180 / Math.PI;
        if (ang > 90.001 || ang <= -90) ang += 180;
        ang = Geo.NormDeg(ang);
        if (ang > 180) ang -= 360;
        return (lines, arrows, Geo.Mid(d1, d2), ang);
    }

    public override string Kind() => "Размер";
    public override void Render(DrawingContext dc, RenderCtx rc)
    {
        var (lines, arrows, tp, ang) = Geometry();
        foreach (var (a, b) in lines) dc.DrawLine(rc.Pen, rc.Vt.ToScreen(a), rc.Vt.ToScreen(b));
        foreach (var tri in arrows)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(rc.Vt.ToScreen(tri[0]), true, true);
                c.LineTo(rc.Vt.ToScreen(tri[1]), true, false);
                c.LineTo(rc.Vt.ToScreen(tri[2]), true, false);
            }
            g.Freeze();
            dc.DrawGeometry(rc.Brush, null, g);
        }
        double em = Math.Max(1, rc.Vt.Len(TextHeight));
        var ft = new FormattedText(Label(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), em, rc.Brush, rc.Dip);
        var sp = rc.Vt.ToScreen(tp);
        dc.PushTransform(new RotateTransform(-ang, sp.X, sp.Y));
        dc.DrawText(ft, new Point(sp.X - ft.Width / 2, sp.Y - ft.Height - 1));
        dc.Pop();
    }
    public override double Distance(Point p)
    {
        var (lines, _, tp, _) = Geometry();
        double best = Geo.Dist(p, tp);
        foreach (var (a, b) in lines) best = Math.Min(best, Geo.DistToSegment(p, a, b));
        return best;
    }
    public override IEnumerable<SnapPoint> Snaps()
    {
        yield return new(P1, SnapKind.Endpoint);
        yield return new(P2, SnapKind.Endpoint);
    }
    public override void Translate(Vector v) { P1 += v; P2 += v; }
    public override Rect Bounds()
    {
        var (lines, _, tp, _) = Geometry();
        var pts = new List<Point> { P1, P2, tp };
        foreach (var (a, b) in lines) { pts.Add(a); pts.Add(b); }
        return Geo.BoundsOf(pts);
    }
}

public class TextEntity : Entity2D
{
    [DisplayName("Позиция")] public Point Position { get; set; }
    [DisplayName("Текст")] public string Text { get; set; } = "";
    [DisplayName("Височина")] public double Height { get; set; } = 5;
    [DisplayName("Ъгъл°")] public double Angle { get; set; }

    public TextEntity() { Layer = "Размери"; }

    double Width() => Height * 0.6 * Math.Max(1, Text.Length);

    public override string Kind() => "Текст";
    public override void Render(DrawingContext dc, RenderCtx rc)
    {
        double em = Math.Max(1, rc.Vt.Len(Height) * 1.3);
        var ft = new FormattedText(Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), em, rc.Brush, rc.Dip);
        var sp = rc.Vt.ToScreen(Position);
        dc.PushTransform(new RotateTransform(-Angle, sp.X, sp.Y));
        dc.DrawText(ft, new Point(sp.X, sp.Y - ft.Baseline));
        dc.Pop();
    }
    Point Local(Point p)
    {
        double a = -Angle * Math.PI / 180;
        var d = p - Position;
        return new(d.X * Math.Cos(a) - d.Y * Math.Sin(a), d.X * Math.Sin(a) + d.Y * Math.Cos(a));
    }
    public override double Distance(Point p)
    {
        var l = Local(p);
        double dx = Math.Max(Math.Max(-l.X, 0), l.X - Width());
        double dy = Math.Max(Math.Max(-l.Y, 0), l.Y - Height);
        return Math.Sqrt(dx * dx + dy * dy);
    }
    public override IEnumerable<SnapPoint> Snaps() { yield return new(Position, SnapKind.Endpoint); }
    public override void Translate(Vector v) => Position += v;
    public override Rect Bounds()
    {
        double a = Angle * Math.PI / 180;
        var ux = new Vector(Math.Cos(a), Math.Sin(a));
        var uy = new Vector(-Math.Sin(a), Math.Cos(a));
        return Geo.BoundsOf(new[] { Position, Position + ux * Width(), Position + uy * Height, Position + ux * Width() + uy * Height });
    }
}
