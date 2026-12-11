using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

// Рисуването на 2D обектите с WPF. Отделено от Model/, за да може геометрията
// да се компилира и тества без WPF (вкл. на Linux).

public sealed class RenderCtx
{
    public RenderCtx(ViewTransform vt, Pen pen, Brush brush, double dip)
    { Vt = vt; Pen = pen; Brush = brush; Dip = dip; }
    public ViewTransform Vt { get; }
    public Pen Pen { get; }
    public Brush Brush { get; }
    public double Dip { get; }
}

public static class EntityRenderer
{
    static readonly Typeface Face = new("Segoe UI");

    /// <summary>Точното измерване на текста с шрифта на екрана (Segoe UI).</summary>
    [ModuleInitializer]
    internal static void InitTextMetrics()
    {
        TextMetrics.Measurer = s =>
        {
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 100, Brushes.Black, 1.0);
            return ft.WidthIncludingTrailingWhitespace / 100;
        };
        TextMetrics.Outliner = s =>
        {
            const double size = 100;
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, Brushes.Black, 1.0);
            var geo = ft.BuildGeometry(new Point(0, 0)).GetFlattenedPathGeometry(0.15, ToleranceType.Absolute);
            double baseY = ft.Baseline;
            var res = new List<List<Point>>();
            foreach (var fig in geo.Figures)
            {
                var pts = new List<Point> { fig.StartPoint };
                foreach (var seg in fig.Segments)
                {
                    if (seg is LineSegment ls) pts.Add(ls.Point);
                    else if (seg is PolyLineSegment pl) pts.AddRange(pl.Points);
                }
                var l = pts.Select(p => new Point(p.X / size, (baseY - p.Y) / size)).ToList();
                if (l.Count >= 3) res.Add(l);
            }
            return res;
        };
    }

    public static void Render(this Entity2D e, DrawingContext dc, RenderCtx rc)
    {
        var vt = rc.Vt;
        switch (e)
        {
            case LineEntity l:
                dc.DrawLine(rc.Pen, vt.ToScreen(l.P1), vt.ToScreen(l.P2));
                break;
            case CircleEntity c:
            {
                double r = vt.Len(c.Radius);
                dc.DrawEllipse(null, rc.Pen, vt.ToScreen(c.Center), r, r);
                break;
            }
            case ArcEntity a:
                DrawArc(dc, rc, a.Center, a.Radius, a.StartAngle, a.Sweep());
                break;
            case RectEntity r:
                DrawPoly(dc, rc, r.Corners(), true);
                break;
            case PolylineEntity p:
                DrawPoly(dc, rc, p.Points, p.Closed);
                break;
            case TextEntity t:
                DrawText(dc, rc, t.Position, t.Height * 1.3, t.Angle, t.Text);
                break;
            case GroupEntity g:
                foreach (var c in g.Children) c.Render(dc, rc);
                break;
            case PrimEntity pe:
                RenderPrims(dc, rc, pe.Prims());
                break;
        }
    }

    static void DrawPoly(DrawingContext dc, RenderCtx rc, IList<Point> pts, bool closed)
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

    static void DrawArc(DrawingContext dc, RenderCtx rc, Point center, double radius, double start, double sweep)
    {
        var vt = rc.Vt;
        double r = vt.Len(radius);
        if (sweep >= 359.999) { dc.DrawEllipse(null, rc.Pen, vt.ToScreen(center), r, r); return; }
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(vt.ToScreen(Geo.Polar(center, radius, start)), false, false);
            c.ArcTo(vt.ToScreen(Geo.Polar(center, radius, start + sweep)), new Size(r, r), 0, sweep > 180,
                SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, rc.Pen, g);
    }

    /// <summary>Текст: p е долу вляво на базовата линия; em = размер на шрифта в мм.</summary>
    static void DrawText(DrawingContext dc, RenderCtx rc, Point p, double emMm, double angle, string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        double em = rc.Vt.Len(emMm);
        if (em < 0.5) return;
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Math.Max(1, em), rc.Brush, rc.Dip);
        var sp = rc.Vt.ToScreen(p);
        dc.PushTransform(new RotateTransform(-angle, sp.X, sp.Y));
        dc.DrawText(ft, new Point(sp.X, sp.Y - ft.Baseline));
        dc.Pop();
    }

    public static void RenderPrims(DrawingContext dc, RenderCtx rc, IEnumerable<Prim> prims)
    {
        var vt = rc.Vt;
        StreamGeometry? lines = null;
        StreamGeometryContext? lc = null;
        foreach (var p in prims)
        {
            switch (p)
            {
                case PLine l:
                    if (lc == null) { lines = new StreamGeometry(); lc = lines.Open(); }
                    lc.BeginFigure(vt.ToScreen(l.A), false, false);
                    lc.LineTo(vt.ToScreen(l.B), true, false);
                    break;
                case PArc a:
                    DrawArc(dc, rc, a.C, a.R, a.Start, a.Sweep);
                    break;
                case PTri t:
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(vt.ToScreen(t.A), true, true);
                        c.LineTo(vt.ToScreen(t.B), true, false);
                        c.LineTo(vt.ToScreen(t.C), true, false);
                    }
                    g.Freeze();
                    dc.DrawGeometry(rc.Brush, null, g);
                    break;
                }
                case PDisk d:
                {
                    double r = Math.Max(1.5, vt.Len(d.R));
                    dc.DrawEllipse(rc.Brush, null, vt.ToScreen(d.C), r, r);
                    break;
                }
                case PText t:
                    DrawText(dc, rc, t.P, t.H * TextMetrics.EmPerHeight, t.Angle, t.S);
                    break;
            }
        }
        if (lc != null)
        {
            lc.Close();
            lines!.Freeze();
            dc.DrawGeometry(null, rc.Pen, lines);
        }
    }
}
