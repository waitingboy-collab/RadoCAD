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
[JsonDerivedType(typeof(DiameterDimEntity), "dimdia")]
[JsonDerivedType(typeof(RadiusDimEntity), "dimrad")]
[JsonDerivedType(typeof(AngularDimEntity), "dimang")]
[JsonDerivedType(typeof(RoughnessEntity), "rough")]
[JsonDerivedType(typeof(CenterMarkEntity), "centermark")]
[JsonDerivedType(typeof(HatchEntity), "hatch")]
[JsonDerivedType(typeof(GroupEntity), "group")]
[JsonDerivedType(typeof(BalloonEntity), "balloon")]
public abstract class Entity2D
{
    [DisplayName("Слой")] public string Layer { get; set; } = "Контур";
    [JsonIgnore, Browsable(false)] public bool Selected { get; set; }

    public abstract string Kind();
    public abstract void Render(DrawingContext dc, RenderCtx rc);
    public abstract double Distance(Point p);
    public abstract IEnumerable<SnapPoint> Snaps();
    public abstract void Translate(Vector v);
    /// <summary>Преобразуване с подобие (завъртане, мащаб, огледало, преместване).</summary>
    public abstract void Transform(Matrix m);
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
    public override void Transform(Matrix m) { P1 = m.Transform(P1); P2 = m.Transform(P2); }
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
    public override void Transform(Matrix m) { Center = m.Transform(Center); Radius *= Geo.MatScale(m); }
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
    public override void Transform(Matrix m)
    {
        Center = m.Transform(Center);
        Radius *= Geo.MatScale(m);
        double s = Geo.MapAngle(m, StartAngle), e = Geo.MapAngle(m, EndAngle);
        if (m.Determinant < 0) (s, e) = (e, s);
        StartAngle = s; EndAngle = e;
    }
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
    /// <summary>Само за завъртане на 0/90/180/270° (иначе Edit2D го превръща в полилиния).</summary>
    public override void Transform(Matrix m) { P1 = m.Transform(P1); P2 = m.Transform(P2); }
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
    public override void Transform(Matrix m)
    {
        for (int i = 0; i < Points.Count; i++) Points[i] = m.Transform(Points[i]);
    }
    public override Rect Bounds() => Geo.BoundsOf(Points);
    public override List<Point>? Outline() => Closed && Points.Count >= 3 ? new List<Point>(Points) : null;
}

public class TextEntity : Entity2D
{
    [DisplayName("Позиция")] public Point Position { get; set; }
    [DisplayName("Текст")] public string Text { get; set; } = "";
    [DisplayName("Височина")] public double Height { get; set; } = 5;
    [DisplayName("Ъгъл°")] public double Angle { get; set; }

    public TextEntity() { Layer = "Размери"; }

    public double Width() => Height * 0.6 * Math.Max(1, Text.Length);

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
    public override void Transform(Matrix m)
    {
        double a = Angle * Math.PI / 180;
        var end = Position + new Vector(Math.Cos(a), Math.Sin(a)) * Width();
        Point p0 = m.Transform(Position), p1 = m.Transform(end);
        double na = Geo.NormDeg(Geo.AngleDeg(p0, p1));
        // текстът остава четим (като MIRRTEXT = 0 в AutoCAD)
        if (m.Determinant < 0 && na > 90.001 && na <= 270.001) { p0 = p1; na = Geo.NormDeg(na - 180); }
        Position = p0;
        Angle = na > 180 ? na - 360 : na;
        Height *= Geo.MatScale(m);
    }
    public override Rect Bounds()
    {
        double a = Angle * Math.PI / 180;
        var ux = new Vector(Math.Cos(a), Math.Sin(a));
        var uy = new Vector(-Math.Sin(a), Math.Cos(a));
        return Geo.BoundsOf(new[] { Position, Position + ux * Width(), Position + uy * Height, Position + ux * Width() + uy * Height });
    }
}
