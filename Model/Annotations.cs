using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

// ─────────────────────────── Примитиви ───────────────────────────
// Анотациите (размери, грапавост, осови маркери, щриховка) се описват с прости
// примитиви. От тях се рисува на екрана, при печат и се записва в DXF.

public abstract record Prim;
public sealed record PLine(Point A, Point B) : Prim;
/// <summary>Дъга обратно на часовника от Start (°) със Sweep (°).</summary>
public sealed record PArc(Point C, double R, double Start, double Sweep) : Prim;
/// <summary>Запълнен триъгълник (стрелка).</summary>
public sealed record PTri(Point A, Point B, Point C) : Prim;
/// <summary>Запълнен кръг (точка в края на изводна линия).</summary>
public sealed record PDisk(Point C, double R) : Prim;
/// <summary>Текст: P е долу вляво на базовата линия, H = височина на главните букви.</summary>
public sealed record PText(Point P, double H, double Angle, string S) : Prim;

public static class TextMetrics
{
    /// <summary>Шрифт размер (em) спрямо височината на главните букви.</summary>
    public const double EmPerHeight = 1.3;
    static readonly Typeface Face = new("Segoe UI");
    static readonly Dictionary<string, double> Cache = new();

    /// <summary>Ширина на текста в мм при височина h.</summary>
    public static double Width(string s, double h)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        if (!Cache.TryGetValue(s, out double w100))
        {
            try
            {
                var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 100 * EmPerHeight, Brushes.Black, 1.0);
                w100 = ft.WidthIncludingTrailingWhitespace;
            }
            catch { w100 = 100 * 0.62 * s.Length; }
            if (Cache.Count > 5000) Cache.Clear();
            Cache[s] = w100;
        }
        return w100 / 100 * h;
    }
}

public abstract class PrimEntity : Entity2D
{
    public abstract List<Prim> Prims();

    public override void Render(DrawingContext dc, RenderCtx rc) => RenderPrims(dc, rc, Prims());

    static readonly Typeface Face = new("Segoe UI");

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
                {
                    double r = vt.Len(a.R);
                    if (a.Sweep >= 359.999) { dc.DrawEllipse(null, rc.Pen, vt.ToScreen(a.C), r, r); break; }
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(vt.ToScreen(Geo.Polar(a.C, a.R, a.Start)), false, false);
                        c.ArcTo(vt.ToScreen(Geo.Polar(a.C, a.R, a.Start + a.Sweep)), new Size(r, r), 0, a.Sweep > 180,
                            SweepDirection.Counterclockwise, true, false);
                    }
                    g.Freeze();
                    dc.DrawGeometry(null, rc.Pen, g);
                    break;
                }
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
                {
                    if (string.IsNullOrEmpty(t.S)) break;
                    double em = vt.Len(t.H * TextMetrics.EmPerHeight);
                    if (em < 0.5) break;
                    var ft = new FormattedText(t.S, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Math.Max(1, em), rc.Brush, rc.Dip);
                    var sp = vt.ToScreen(t.P);
                    dc.PushTransform(new RotateTransform(-t.Angle, sp.X, sp.Y));
                    dc.DrawText(ft, new Point(sp.X, sp.Y - ft.Baseline));
                    dc.Pop();
                    break;
                }
            }
        }
        if (lc != null)
        {
            lc.Close();
            lines!.Freeze();
            dc.DrawGeometry(null, rc.Pen, lines);
        }
    }

    public override double Distance(Point p)
    {
        double best = double.MaxValue;
        foreach (var pr in Prims())
        {
            double d = pr switch
            {
                PLine l => Geo.DistToSegment(p, l.A, l.B),
                PArc a => new ArcPiece(a.C, a.R, a.Start, a.Sweep).Nearest(p) is var q ? Geo.Dist(p, q) : 0,
                PTri t => Math.Min(Geo.DistToSegment(p, t.A, t.B), Geo.DistToSegment(p, t.A, t.C)),
                PText t => TextDist(p, t),
                PDisk dk => Math.Max(0, Geo.Dist(p, dk.C) - dk.R),
                _ => double.MaxValue,
            };
            best = Math.Min(best, d);
        }
        return best;
    }

    static double TextDist(Point p, PText t)
    {
        double a = -t.Angle * Math.PI / 180;
        var d = p - t.P;
        double lx = d.X * Math.Cos(a) - d.Y * Math.Sin(a), ly = d.X * Math.Sin(a) + d.Y * Math.Cos(a);
        double w = TextMetrics.Width(t.S, t.H);
        double dx = Math.Max(Math.Max(-lx, 0), lx - w);
        double dy = Math.Max(Math.Max(-ly - t.H * 0.25, 0), ly - t.H);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public override IEnumerable<SnapPoint> Snaps() { yield break; }

    public override Rect Bounds()
    {
        var r = Rect.Empty;
        foreach (var pr in Prims())
        {
            switch (pr)
            {
                case PLine l: r.Union(l.A); r.Union(l.B); break;
                case PArc a: r.Union(new Rect(a.C.X - a.R, a.C.Y - a.R, 2 * a.R, 2 * a.R)); break;
                case PTri t: r.Union(t.A); r.Union(t.B); r.Union(t.C); break;
                case PDisk d: r.Union(new Rect(d.C.X - d.R, d.C.Y - d.R, 2 * d.R, 2 * d.R)); break;
                case PText t:
                    double ang = t.Angle * Math.PI / 180, w = TextMetrics.Width(t.S, t.H);
                    var ux = new Vector(Math.Cos(ang), Math.Sin(ang)); var uy = new Vector(-Math.Sin(ang), Math.Cos(ang));
                    r.Union(t.P); r.Union(t.P + ux * w); r.Union(t.P + uy * t.H); r.Union(t.P + ux * w + uy * t.H);
                    break;
            }
        }
        return r;
    }

    // ── помощни ──
    protected static double Dot(Point p, Vector n) => p.X * n.X + p.Y * n.Y;
    protected static Vector Dir(double deg) => new(Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180));

    /// <summary>Стрелка с връх tip, насочена обратно на dir (dir сочи от върха към линията).</summary>
    protected static PTri Arrow(Point tip, Vector dir, double len)
    {
        var n = new Vector(-dir.Y, dir.X) * (len * 0.3);
        var b = tip + dir * len;
        return new PTri(tip, b + n, b - n);
    }
}

// ─────────────────────────── Размери ───────────────────────────

public enum TolMode
{
    [Description("без допуск")] None,
    [Description("± симетричен")] Symmetric,
    [Description("горно / долно отклонение")] Deviation,
    [Description("поле (H7, g6, H7/g6)")] Fit,
}

public enum DimOrient
{
    [Description("подравнен")] Aligned,
    [Description("хоризонтален")] Horizontal,
    [Description("вертикален")] Vertical,
}

/// <summary>Общо за всички размери: текст, префикс/суфикс и допуск.</summary>
public abstract class DimBase : PrimEntity
{
    [DisplayName("Височина текст")] public double TextHeight { get; set; } = 3.5;
    [DisplayName("Текст (празно = авто)")] public string TextOverride { get; set; } = "";
    [DisplayName("Префикс (напр. 4x, M)")] public string Prefix { get; set; } = "";
    [DisplayName("Суфикс")] public string Suffix { get; set; } = "";
    [DisplayName("Знак Ø / R")] public bool AutoSymbol { get; set; } = true;
    [DisplayName("Допуск")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TolMode Tol { get; set; } = TolMode.None;
    [DisplayName("Горно откл. / ± стойност")] public double TolUpper { get; set; }
    [DisplayName("Долно отклонение")] public double TolLower { get; set; }
    [DisplayName("Поле на допуска")] public string TolFit { get; set; } = "";

    protected DimBase() { Layer = "Размери"; }

    public abstract double Value();
    protected virtual string Symbol => "";
    protected virtual string FormatValue(double v) => Geo.F(Math.Round(v, 3));

    protected double ArrowLen => TextHeight * 0.9;

    static string Dev(double v) => Math.Abs(v) < 1e-12 ? "0" : (v > 0 ? "+" : "") + Geo.F(v);

    /// <summary>Основният текст на размера (без отклоненията на два реда).</summary>
    public string Label()
    {
        string core = string.IsNullOrWhiteSpace(TextOverride)
            ? (AutoSymbol ? Symbol : "") + FormatValue(Value())
            : TextOverride;
        string s = Prefix + core + Suffix;
        if (Tol == TolMode.Symmetric) s += "±" + Geo.F(Math.Abs(TolUpper));
        if (Tol == TolMode.Fit && !string.IsNullOrWhiteSpace(TolFit)) s += TolFit.Trim();
        return s;
    }

    public double LabelWidth()
    {
        double w = TextMetrics.Width(Label(), TextHeight);
        if (Tol == TolMode.Deviation)
        {
            double h2 = TextHeight * 0.7;
            w += TextHeight * 0.3 + Math.Max(TextMetrics.Width(Dev(TolUpper), h2), TextMetrics.Width(Dev(TolLower), h2));
        }
        return w;
    }

    /// <summary>Текстът (и отклоненията) с начало start на базовата линия, под ъгъл angle.</summary>
    protected void AddLabel(List<Prim> l, Point start, double angle)
    {
        var d = Dir(angle);
        var up = new Vector(-d.Y, d.X);
        string main = Label();
        l.Add(new PText(start, TextHeight, angle, main));
        if (Tol == TolMode.Deviation)
        {
            double h2 = TextHeight * 0.7;
            var x = start + d * (TextMetrics.Width(main, TextHeight) + TextHeight * 0.3);
            l.Add(new PText(x + up * (TextHeight * 0.55), h2, angle, Dev(TolUpper)));
            l.Add(new PText(x - up * (TextHeight * 0.15), h2, angle, Dev(TolLower)));
        }
    }

    /// <summary>Текст, центриран над точка mid (на разстояние gap над линията).</summary>
    protected void AddLabelCentered(List<Prim> l, Point mid, double angle, double gap = 0.8)
    {
        var d = Dir(angle);
        var up = new Vector(-d.Y, d.X);
        AddLabel(l, mid + up * gap - d * (LabelWidth() / 2), angle);
    }

    /// <summary>Хоризонтална „полица“ от точка p и текст върху нея (за Ø и R отвън).</summary>
    protected void AddShoulder(List<Prim> l, Point p, bool toRight)
    {
        double w = LabelWidth() + 1.0;
        var end = p + new Vector(toRight ? w : -w, 0);
        l.Add(new PLine(p, end));
        double x0 = Math.Min(p.X, end.X) + 0.5;
        AddLabel(l, new Point(x0, p.Y + 0.8), 0);
    }
}

/// <summary>Линеен размер: подравнен, хоризонтален или вертикален.</summary>
public class DimensionEntity : DimBase
{
    [DisplayName("Точка 1")] public Point P1 { get; set; }
    [DisplayName("Точка 2")] public Point P2 { get; set; }
    [DisplayName("Отстояние")] public double Offset { get; set; } = 10;
    [DisplayName("Вид")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DimOrient Orientation { get; set; } = DimOrient.Aligned;

    public Vector U() => Orientation switch
    {
        DimOrient.Horizontal => new Vector(1, 0),
        DimOrient.Vertical => new Vector(0, 1),
        _ => Geo.Dist(P1, P2) > 1e-9 ? Geo.Unit(P2 - P1) : new Vector(1, 0),
    };
    public Vector N() { var u = U(); return new Vector(-u.Y, u.X); }

    /// <summary>Координатата на размерната линия по нормалата.</summary>
    public double LineCoord() => Dot(P1, N()) + Offset;

    public (Point D1, Point D2) DimPoints()
    {
        var n = N();
        double L = LineCoord();
        return (P1 + n * (L - Dot(P1, n)), P2 + n * (L - Dot(P2, n)));
    }

    /// <summary>Отстоянието, при което размерната линия минава през точка p.</summary>
    public void SetLineThrough(Point p) { var n = N(); Offset = Dot(p, n) - Dot(P1, n); }

    public override double Value() => Math.Abs((P2 - P1) * U());
    public override string Kind() => Orientation switch
    {
        DimOrient.Horizontal => "Размер (хоризонтален)",
        DimOrient.Vertical => "Размер (вертикален)",
        _ => "Размер",
    };

    public override List<Prim> Prims()
    {
        var l = new List<Prim>();
        if (Orientation == DimOrient.Aligned && Geo.Dist(P1, P2) < 1e-9) return l;
        var n = N();
        double L = LineCoord();
        var (d1, d2) = DimPoints();
        const double gap = 1, ext = 2;
        foreach (var (p, d) in new[] { (P1, d1), (P2, d2) })
        {
            double off = L - Dot(p, n);
            if (Math.Abs(off) > gap)
            {
                double sg = Math.Sign(off);
                l.Add(new PLine(p + n * sg * gap, d + n * sg * ext));
            }
        }
        l.Add(new PLine(d1, d2));
        double len = Geo.Dist(d1, d2);
        if (len > 1e-9)
        {
            var dir = (d2 - d1) / len;
            l.Add(Arrow(d1, dir, ArrowLen));
            l.Add(Arrow(d2, -dir, ArrowLen));
        }
        var u = U();
        double ang = Geo.ReadableAngle(Math.Atan2(u.Y, u.X) * 180 / Math.PI);
        AddLabelCentered(l, Geo.Mid(d1, d2), ang);
        return l;
    }

    public override IEnumerable<SnapPoint> Snaps()
    {
        yield return new(P1, SnapKind.Endpoint);
        yield return new(P2, SnapKind.Endpoint);
    }
    public override void Translate(Vector v) { P1 += v; P2 += v; }
    public override void Transform(Matrix m)
    {
        var (d1, _) = DimPoints();
        P1 = m.Transform(P1); P2 = m.Transform(P2);
        var dp = m.Transform(d1);
        if (Orientation != DimOrient.Aligned)
        {
            double rot = Geo.MapAngle(m, 0);
            double q = Math.Round(rot / 90);
            if (Math.Abs(rot - q * 90) > 1e-6) Orientation = DimOrient.Aligned;
            else if (((int)q & 1) == 1) Orientation = Orientation == DimOrient.Horizontal ? DimOrient.Vertical : DimOrient.Horizontal;
        }
        SetLineThrough(dp);
    }
}

/// <summary>Размер на диаметър Ø.</summary>
public class DiameterDimEntity : DimBase
{
    [DisplayName("Център")] public Point Center { get; set; }
    [DisplayName("Радиус")] public double Radius { get; set; }
    [DisplayName("Позиция на текста")] public Point Leader { get; set; }

    public override double Value() => 2 * Radius;
    protected override string Symbol => "Ø";
    public override string Kind() => "Размер Ø";

    public override List<Prim> Prims()
    {
        var l = new List<Prim>();
        var dir = Geo.Dist(Leader, Center) > 1e-9 ? Geo.Unit(Leader - Center) : new Vector(1, 0);
        Point a = Center + dir * Radius, b = Center - dir * Radius;
        l.Add(Arrow(a, -dir, ArrowLen));
        l.Add(Arrow(b, dir, ArrowLen));
        double dist = Geo.Dist(Leader, Center);
        if (dist > Radius + 0.5)
        {
            l.Add(new PLine(b, Leader));
            AddShoulder(l, Leader, dir.X >= 0);
        }
        else
        {
            l.Add(new PLine(b, a));
            double ang = Geo.ReadableAngle(Math.Atan2(dir.Y, dir.X) * 180 / Math.PI);
            AddLabelCentered(l, Center + dir * ((Leader - Center) * dir), ang);
        }
        return l;
    }

    public override IEnumerable<SnapPoint> Snaps() { yield return new(Center, SnapKind.Center); }
    public override void Translate(Vector v) { Center += v; Leader += v; }
    public override void Transform(Matrix m) { Center = m.Transform(Center); Leader = m.Transform(Leader); Radius *= Geo.MatScale(m); }
}

/// <summary>Размер на радиус R.</summary>
public class RadiusDimEntity : DimBase
{
    [DisplayName("Център")] public Point Center { get; set; }
    [DisplayName("Радиус")] public double Radius { get; set; }
    [DisplayName("Позиция на текста")] public Point Leader { get; set; }

    public override double Value() => Radius;
    protected override string Symbol => "R";
    public override string Kind() => "Размер R";

    public override List<Prim> Prims()
    {
        var l = new List<Prim>();
        var dir = Geo.Dist(Leader, Center) > 1e-9 ? Geo.Unit(Leader - Center) : new Vector(1, 0);
        Point a = Center + dir * Radius;
        l.Add(Arrow(a, -dir, ArrowLen));
        double dist = Geo.Dist(Leader, Center);
        if (dist > Radius + 0.5)
        {
            l.Add(new PLine(Center, Leader));
            AddShoulder(l, Leader, dir.X >= 0);
        }
        else
        {
            l.Add(new PLine(Center, a));
            double ang = Geo.ReadableAngle(Math.Atan2(dir.Y, dir.X) * 180 / Math.PI);
            AddLabelCentered(l, Center + dir * (Radius / 2), ang);
        }
        return l;
    }

    public override IEnumerable<SnapPoint> Snaps() { yield return new(Center, SnapKind.Center); }
    public override void Translate(Vector v) { Center += v; Leader += v; }
    public override void Transform(Matrix m) { Center = m.Transform(Center); Leader = m.Transform(Leader); Radius *= Geo.MatScale(m); }
}

/// <summary>Ъглов размер между две линии.</summary>
public class AngularDimEntity : DimBase
{
    [DisplayName("Връх")] public Point Center { get; set; }
    [DisplayName("Радиус на дъгата")] public double Radius { get; set; } = 20;
    [DisplayName("Начален ъгъл°")] public double StartAngle { get; set; }
    [DisplayName("Краен ъгъл°")] public double EndAngle { get; set; } = 90;
    [Browsable(false)] public Point Ext1 { get; set; }
    [Browsable(false)] public Point Ext2 { get; set; }

    public double Sweep() { double s = Geo.NormDeg(EndAngle - StartAngle); return s < 1e-9 ? 360 : s; }
    public override double Value() => Sweep();
    protected override string FormatValue(double v) => Geo.F(Math.Round(v, 2)) + "°";
    public override string Kind() => "Ъглов размер";

    public override List<Prim> Prims()
    {
        var l = new List<Prim>();
        if (Radius <= 1e-9) return l;
        double sw = Sweep();
        l.Add(new PArc(Center, Radius, StartAngle, sw));
        Point ps = Geo.Polar(Center, Radius, StartAngle), pe = Geo.Polar(Center, Radius, EndAngle);
        var ts = Dir(StartAngle + 90); var te = Dir(EndAngle + 90);
        l.Add(Arrow(ps, ts, ArrowLen));
        l.Add(Arrow(pe, -te, ArrowLen));
        const double gap = 1, ext = 2;
        foreach (var (e, ang) in new[] { (Ext1, StartAngle), (Ext2, EndAngle) })
        {
            double de = Geo.Dist(Center, e);
            if (de < Radius - gap) l.Add(new PLine(Geo.Polar(Center, de + gap, ang), Geo.Polar(Center, Radius + ext, ang)));
        }
        double mid = StartAngle + sw / 2;
        double tang = Geo.ReadableAngle(mid - 90);
        var up = Dir(tang + 90);
        bool outward = up * Dir(mid) > 0;
        var anchor = Geo.Polar(Center, Radius + (outward ? 0 : TextHeight + 1.6), mid);
        AddLabelCentered(l, anchor, tang);
        return l;
    }

    public override IEnumerable<SnapPoint> Snaps() { yield return new(Center, SnapKind.Endpoint); }
    public override void Translate(Vector v) { Center += v; Ext1 += v; Ext2 += v; }
    public override void Transform(Matrix m)
    {
        Center = m.Transform(Center); Ext1 = m.Transform(Ext1); Ext2 = m.Transform(Ext2);
        Radius *= Geo.MatScale(m);
        double s = Geo.MapAngle(m, StartAngle), e = Geo.MapAngle(m, EndAngle);
        if (m.Determinant < 0) (s, e) = (e, s);
        StartAngle = s; EndAngle = e;
    }
}

// ─────────────────────────── Грапавост ───────────────────────────

public enum RoughKind
{
    [Description("основен знак")] Any,
    [Description("с отнемане на материал")] Removal,
    [Description("без отнемане на материал")] NoRemoval,
}

/// <summary>Знак за грапавост по ISO 1302 (напр. Ra 3.2).</summary>
public class RoughnessEntity : PrimEntity
{
    [DisplayName("Връх (точка на повърхността)")] public Point Position { get; set; }
    [DisplayName("Текст")] public string Text { get; set; } = "Ra 3.2";
    [DisplayName("Вид")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RoughKind Process { get; set; } = RoughKind.Removal;
    [DisplayName("Ъгъл°")] public double Angle { get; set; }
    [DisplayName("Височина текст")] public double TextHeight { get; set; } = 3.5;

    public RoughnessEntity() { Layer = "Размери"; }
    public override string Kind() => "Грапавост";

    public override List<Prim> Prims()
    {
        var l = new List<Prim>();
        double h = TextHeight, h1 = 1.4 * h, h2 = 3 * h, k = Math.Tan(Math.PI / 6);
        var ux = Dir(Angle); var uy = Dir(Angle + 90);
        Point L(double x, double y) => Position + ux * x + uy * y;
        var right = L(k * h2, h2);
        l.Add(new PLine(Position, L(-k * h1, h1)));
        l.Add(new PLine(Position, right));
        if (Process == RoughKind.Removal) l.Add(new PLine(L(-k * h1, h1), L(k * h1, h1)));
        if (Process == RoughKind.NoRemoval) l.Add(new PArc(L(0, h1 * 2 / 3), h1 / 3, 0, 360));
        if (!string.IsNullOrWhiteSpace(Text))
        {
            double tx = k * h2 + 0.25 * h;
            double w = TextMetrics.Width(Text, h);
            l.Add(new PLine(right, L(tx + w + 0.5 * h, h2)));
            l.Add(new PText(L(tx, h2 - 1.35 * h), h, Angle, Text));
        }
        return l;
    }

    public override IEnumerable<SnapPoint> Snaps() { yield return new(Position, SnapKind.Endpoint); }
    public override void Translate(Vector v) => Position += v;
    public override void Transform(Matrix m)
    {
        Position = m.Transform(Position);
        Angle = Geo.ReadableAngle(Geo.MapAngle(m, Angle));
    }
}

// ─────────────────────────── Централен маркер ───────────────────────────

/// <summary>Осови линии на окръжност или дъга.</summary>
public class CenterMarkEntity : PrimEntity
{
    [DisplayName("Център")] public Point Center { get; set; }
    [DisplayName("Радиус")] public double Radius { get; set; }
    [DisplayName("Излизане извън окръжността")] public double Extension { get; set; } = 3;
    [DisplayName("Ъгъл°")] public double Angle { get; set; }

    public CenterMarkEntity() { Layer = "Оси"; }
    public override string Kind() => "Централен маркер";

    public override List<Prim> Prims()
    {
        double r = Radius + Extension;
        var a = Dir(Angle) * r; var b = Dir(Angle + 90) * r;
        return new List<Prim> { new PLine(Center - a, Center + a), new PLine(Center - b, Center + b) };
    }

    public override IEnumerable<SnapPoint> Snaps() { yield return new(Center, SnapKind.Center); }
    public override void Translate(Vector v) => Center += v;
    public override void Transform(Matrix m)
    {
        Center = m.Transform(Center);
        double s = Geo.MatScale(m);
        Radius *= s; Extension *= s;
        Angle = Geo.NormDeg(Geo.MapAngle(m, Angle)) % 90;
    }
}

// ─────────────────────────── Щриховка ───────────────────────────

/// <summary>Щриховка в затворен контур; вътрешните контури (отвори) остават празни.</summary>
public class HatchEntity : PrimEntity
{
    [Browsable(false)] public List<List<Point>> Boundaries { get; set; } = new();
    [DisplayName("Ъгъл°")] public double Angle { get; set; } = 45;
    [DisplayName("Стъпка")] public double Step { get; set; } = 3;

    public HatchEntity() { Layer = "Тънки"; }
    public override string Kind() => "Щриховка";

    string? cacheKey;
    List<Prim>? cache;

    public List<(Point A, Point B)> BoundarySegments()
    {
        var segs = new List<(Point, Point)>();
        foreach (var b in Boundaries)
            for (int i = 0; i < b.Count; i++) segs.Add((b[i], b[(i + 1) % b.Count]));
        return segs;
    }

    public override List<Prim> Prims()
    {
        double sum = 0; int n = 0;
        foreach (var b in Boundaries) foreach (var p in b) { sum += p.X * 1.37 + p.Y; n++; }
        string key = $"{Angle}|{Step}|{n}|{sum:R}";
        if (cache != null && key == cacheKey) return cache;
        var res = new List<Prim>();
        if (Step > 1e-6)
            foreach (var (a, b) in ViewGenerator.Hatch(BoundarySegments(), Step, Angle)) res.Add(new PLine(a, b));
        cacheKey = key;
        cache = res;
        return res;
    }

    public override Rect Bounds()
    {
        var r = Rect.Empty;
        foreach (var b in Boundaries) foreach (var p in b) r.Union(p);
        return r;
    }

    public override void Translate(Vector v)
    {
        foreach (var b in Boundaries) for (int i = 0; i < b.Count; i++) b[i] += v;
    }
    public override void Transform(Matrix m)
    {
        foreach (var b in Boundaries) for (int i = 0; i < b.Count; i++) b[i] = m.Transform(b[i]);
        Angle = Geo.MapAngle(m, Angle) % 180;
        Step *= Geo.MatScale(m);
    }
}
