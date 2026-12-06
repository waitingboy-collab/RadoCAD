using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

public enum Tool { Select, Line, Polyline, Rect, Circle, Arc, Dimension, Text, Move, Copy }

/// <summary>2D чертожна площ: мрежа, привличане, орто, инструменти, избор, мащаб/преместване.</summary>
public class CadCanvas : FrameworkElement
{
    public CadDocument Doc { get; set; } = new();
    public ViewTransform Vt { get; } = new();
    public Tool Tool { get; private set; } = Tool.Select;
    public string CurrentLayer { get; set; } = "Контур";
    public bool OSnap { get; set; } = true;
    public bool Ortho { get; set; }
    public bool GridSnap { get; set; }
    public string Prompt { get; private set; } = "";
    public Point CursorWorld => cursor;

    public Func<string?>? AskText;
    public event Action? SelectionChanged;
    public event Action? StatusChanged;
    public event Action? BeforeModify;
    public event Action? AfterModify;

    readonly List<Point> clicks = new();
    Point cursor, mouseScreen;
    SnapPoint? snap;
    bool hasMouse, initialized, panning, windowSel;
    Point panStart, selStart, selEnd;
    double panOX, panOY;

    static readonly Brush SelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
    static readonly Pen PreviewPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))), 1.2) { DashStyle = new DashStyle(new double[] { 5, 3 }, 0) });
    static readonly Pen SnapPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0x58, 0x0C))), 2));
    static readonly Pen CrossPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF))), 1));
    static readonly Pen MinorPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0xF2, 0xF6))), 1));
    static readonly Pen MajorPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xDD, 0xE3, 0xEA))), 1));
    static readonly Pen AxisXPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xFC, 0xA5, 0xA5))), 1));
    static readonly Pen AxisYPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x86, 0xEF, 0xAC))), 1));

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public CadCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.None;
        SizeChanged += (_, _) =>
        {
            if (!initialized && ActualHeight > 0)
            {
                Vt.OffsetX = 80;
                Vt.OffsetY = ActualHeight - 80;
                initialized = true;
            }
            InvalidateVisual();
        };
        UpdatePrompt();
    }

    // ───────────────────────── Публични операции ─────────────────────────

    public List<Entity2D> Selected() => Doc.Entities.Where(e => e.Selected).ToList();

    public void SetTool(Tool t)
    {
        clicks.Clear();
        if ((t == Tool.Move || t == Tool.Copy) && Selected().Count == 0)
        {
            Tool = Tool.Select;
            UpdatePrompt("Първо изберете обекти, после „Премести“/„Копирай“.");
            InvalidateVisual();
            return;
        }
        if (t != Tool.Move && t != Tool.Copy && t != Tool.Select) ClearSelection();
        Tool = t;
        UpdatePrompt();
        InvalidateVisual();
    }

    public void Cancel()
    {
        if (Tool == Tool.Select && clicks.Count == 0) ClearSelection();
        clicks.Clear();
        Tool = Tool.Select;
        UpdatePrompt();
        InvalidateVisual();
    }

    /// <summary>Enter / десен бутон: завършва текущата команда.</summary>
    public void EnterOrRightClick()
    {
        if (Tool == Tool.Polyline && clicks.Count >= 2) { FinishPolyline(false); return; }
        if (Tool == Tool.Line && clicks.Count > 0) { clicks.Clear(); UpdatePrompt(); InvalidateVisual(); return; }
        if (Tool is Tool.Move or Tool.Copy) { clicks.Clear(); Tool = Tool.Select; UpdatePrompt(); InvalidateVisual(); return; }
        if (Tool != Tool.Select && clicks.Count == 0) { SetTool(Tool.Select); return; }
        clicks.Clear();
        UpdatePrompt();
        InvalidateVisual();
    }

    public void ClosePolyline()
    {
        if (Tool == Tool.Polyline && clicks.Count >= 3) FinishPolyline(true);
    }

    public void ShowMessage(string msg) => UpdatePrompt(msg);

    public void ClearSelection()
    {
        bool any = false;
        foreach (var e in Doc.Entities) if (e.Selected) { e.Selected = false; any = true; }
        if (any) SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void SelectAll()
    {
        foreach (var e in Doc.Entities) if (Doc.GetLayer(e.Layer).Visible) e.Selected = true;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void DeleteSelected()
    {
        if (!Doc.Entities.Any(e => e.Selected)) return;
        BeforeModify?.Invoke();
        Doc.Entities.RemoveAll(e => e.Selected);
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void ZoomExtents()
    {
        var r = Rect.Empty;
        foreach (var e in Doc.Entities) r.Union(e.Bounds());
        double w = Math.Max(ActualWidth, 100), h = Math.Max(ActualHeight, 100);
        if (r.IsEmpty) { Vt.Scale = 3; Vt.OffsetX = 80; Vt.OffsetY = h - 80; InvalidateVisual(); return; }
        double bw = Math.Max(r.Width, 10), bh = Math.Max(r.Height, 10);
        Vt.Scale = Math.Clamp(Math.Min(w / (bw * 1.2), h / (bh * 1.2)), 0.01, 5000);
        double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        Vt.OffsetX = w / 2 - cx * Vt.Scale;
        Vt.OffsetY = h / 2 + cy * Vt.Scale;
        InvalidateVisual();
    }

    /// <summary>Въвеждане от командния ред: „x,y“, „@dx,dy“, „@d&lt;ъгъл“ или само разстояние.</summary>
    public bool ApplyInput(string raw)
    {
        if (Tool == Tool.Select || Tool == Tool.Text && clicks.Count == 0 && !raw.Contains(',')) return false;
        var s = raw.Trim().Replace(" ", "");
        if (s.Length == 0) return false;
        Point? last = clicks.Count > 0 ? clicks[^1] : null;

        if (Geo.TryNum(s, out double d))
        {
            if (Tool == Tool.Circle && clicks.Count == 1) { AddPoint(clicks[0] + new Vector(Math.Abs(d), 0)); return true; }
            if (last is Point lp)
            {
                var dir = cursor - lp;
                if (dir.Length < 1e-9) dir = new Vector(1, 0);
                dir.Normalize();
                AddPoint(lp + dir * d);
                return true;
            }
            return false;
        }

        bool rel = s.StartsWith("@");
        if (rel) s = s[1..];
        var basePt = rel && last is Point b ? b : new Point(0, 0);

        if (s.Contains('<'))
        {
            var p = s.Split('<');
            if (p.Length == 2 && Geo.TryNum(p[0], out double r) && Geo.TryNum(p[1], out double a))
            { AddPoint(Geo.Polar(basePt, r, a)); return true; }
            return false;
        }
        var parts = s.Split(',', ';');
        if (parts.Length == 2 && Geo.TryNum(parts[0], out double x) && Geo.TryNum(parts[1], out double y))
        { AddPoint(new Point(basePt.X + x, basePt.Y + y)); return true; }
        return false;
    }

    // ───────────────────────── Логика на инструментите ─────────────────────────

    void AddPoint(Point p)
    {
        switch (Tool)
        {
            case Tool.Select:
                return;
            case Tool.Line:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    Commit(new LineEntity { P1 = clicks[0], P2 = clicks[1] });
                    var last = clicks[1];
                    clicks.Clear();
                    clicks.Add(last);
                }
                break;
            case Tool.Polyline:
                if (clicks.Count >= 3 && Vt.Len(Geo.Dist(p, clicks[0])) < 8) { FinishPolyline(true); return; }
                clicks.Add(p);
                break;
            case Tool.Rect:
                clicks.Add(p);
                if (clicks.Count == 2) { Commit(new RectEntity { P1 = clicks[0], P2 = clicks[1] }); clicks.Clear(); }
                break;
            case Tool.Circle:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    double r = Geo.Dist(clicks[0], clicks[1]);
                    if (r > 1e-9) Commit(new CircleEntity { Center = clicks[0], Radius = r });
                    clicks.Clear();
                }
                break;
            case Tool.Arc:
                clicks.Add(p);
                if (clicks.Count == 3)
                {
                    var c = clicks[0];
                    double r = Geo.Dist(c, clicks[1]);
                    if (r > 1e-9)
                        Commit(new ArcEntity { Center = c, Radius = r, StartAngle = Geo.AngleDeg(c, clicks[1]), EndAngle = Geo.AngleDeg(c, clicks[2]) });
                    clicks.Clear();
                }
                break;
            case Tool.Dimension:
                clicks.Add(p);
                if (clicks.Count == 3) { Commit(MakeDim(clicks[0], clicks[1], clicks[2])); clicks.Clear(); }
                break;
            case Tool.Text:
                var t = AskText?.Invoke();
                if (!string.IsNullOrWhiteSpace(t)) Commit(new TextEntity { Position = p, Text = t });
                break;
            case Tool.Move:
            case Tool.Copy:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    var v = clicks[1] - clicks[0];
                    var sel = Selected();
                    BeforeModify?.Invoke();
                    if (Tool == Tool.Copy)
                    {
                        foreach (var e in sel)
                        {
                            var c = CadDocument.Clone<Entity2D>(e);
                            c.Translate(v);
                            Doc.Entities.Add(c);
                        }
                        AfterModify?.Invoke();
                        clicks.RemoveAt(1); // многократно копиране от същата базова точка
                    }
                    else
                    {
                        foreach (var e in sel) e.Translate(v);
                        AfterModify?.Invoke();
                        clicks.Clear();
                        Tool = Tool.Select;
                    }
                }
                break;
        }
        UpdatePrompt();
        InvalidateVisual();
    }

    void FinishPolyline(bool closed)
    {
        if (clicks.Count >= 2)
            Commit(new PolylineEntity { Points = new List<Point>(clicks), Closed = closed && clicks.Count >= 3 });
        clicks.Clear();
        UpdatePrompt();
        InvalidateVisual();
    }

    void Commit(Entity2D e)
    {
        bool annot = e is DimensionEntity || e is TextEntity;
        if (!annot || CurrentLayer != "Контур") e.Layer = CurrentLayer;
        if (Doc.Layers.All(l => l.Name != e.Layer)) e.Layer = Doc.Layers[0].Name;
        BeforeModify?.Invoke();
        Doc.Entities.Add(e);
        AfterModify?.Invoke();
    }

    static DimensionEntity MakeDim(Point p1, Point p2, Point p3)
    {
        var u = p2 - p1;
        double off = 10;
        if (u.Length > 1e-9)
        {
            u.Normalize();
            off = (p3 - p1) * new Vector(-u.Y, u.X);
        }
        return new DimensionEntity { P1 = p1, P2 = p2, Offset = off };
    }

    void UpdatePrompt(string? message = null)
    {
        int n = clicks.Count;
        Prompt = message ?? Tool switch
        {
            Tool.Line => n == 0 ? "ЛИНИЯ — първа точка:" : "ЛИНИЯ — следваща точка (дължина, @dx,dy, @d<ъгъл; Enter = край):",
            Tool.Polyline => n == 0 ? "ПОЛИЛИНИЯ — първа точка:" : "ПОЛИЛИНИЯ — следваща точка (C = затвори, Enter = край):",
            Tool.Rect => n == 0 ? "ПРАВОЪГЪЛНИК — първи ъгъл:" : "ПРАВОЪГЪЛНИК — срещуположен ъгъл (или @ширина,височина):",
            Tool.Circle => n == 0 ? "ОКРЪЖНОСТ — център:" : "ОКРЪЖНОСТ — радиус (число) или точка:",
            Tool.Arc => n switch { 0 => "ДЪГА — център:", 1 => "ДЪГА — начална точка:", _ => "ДЪГА — крайна точка (обратно на часовника):" },
            Tool.Dimension => n switch { 0 => "РАЗМЕР — първа точка:", 1 => "РАЗМЕР — втора точка:", _ => "РАЗМЕР — позиция на размерната линия:" },
            Tool.Text => "ТЕКСТ — точка на вмъкване:",
            Tool.Move => n == 0 ? "ПРЕМЕСТИ — базова точка:" : "ПРЕМЕСТИ — нова позиция:",
            Tool.Copy => n == 0 ? "КОПИРАЙ — базова точка:" : "КОПИРАЙ — позиция на копието (Enter = край):",
            _ => "Команда (L, PL, REC, C, A, DIM, T, M, CO, E, Z, EXT, REV):",
        };
        StatusChanged?.Invoke();
    }

    // ───────────────────────── Привличане и курсор ─────────────────────────

    double GridSpacing()
    {
        double mag = 0.001;
        while (mag < 1e7)
        {
            foreach (var s in new[] { 1.0, 2.0, 5.0 })
                if (s * mag * Vt.Scale >= 12) return s * mag;
            mag *= 10;
        }
        return 1;
    }

    void UpdateCursor(Point screen)
    {
        mouseScreen = screen;
        var w = Vt.ToWorld(screen);
        snap = null;
        if (OSnap && Tool != Tool.Select)
        {
            double best = 12;
            foreach (var e in Doc.Entities)
            {
                if (!Doc.GetLayer(e.Layer).Visible) continue;
                foreach (var sp in e.Snaps())
                {
                    double d = (Vt.ToScreen(sp.P) - screen).Length;
                    if (d < best) { best = d; snap = sp; }
                }
            }
            if (Tool == Tool.Polyline && clicks.Count >= 3 && (Vt.ToScreen(clicks[0]) - screen).Length < best)
                snap = new SnapPoint(clicks[0], SnapKind.Endpoint);
        }
        if (snap is SnapPoint s) { cursor = s.P; return; }
        if (GridSnap)
        {
            double g = GridSpacing();
            w = new Point(Math.Round(w.X / g) * g, Math.Round(w.Y / g) * g);
        }
        if (Ortho && clicks.Count > 0 && Tool != Tool.Select)
        {
            var l = clicks[^1];
            var dv = w - l;
            w = Math.Abs(dv.X) >= Math.Abs(dv.Y) ? new Point(w.X, l.Y) : new Point(l.X, w.Y);
        }
        cursor = w;
    }

    Entity2D? HitTest(Point screen)
    {
        var w = Vt.ToWorld(screen);
        double tol = 6 / Vt.Scale;
        Entity2D? best = null;
        double bd = tol;
        foreach (var e in Doc.Entities)
        {
            if (!Doc.GetLayer(e.Layer).Visible) continue;
            double d = e.Distance(w);
            if (d <= bd) { bd = d; best = e; }
        }
        return best;
    }

    // ───────────────────────── Мишка ─────────────────────────

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        var sp = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle)
        {
            panning = true; panStart = sp; panOX = Vt.OffsetX; panOY = Vt.OffsetY;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton == MouseButton.Right) { EnterOrRightClick(); e.Handled = true; return; }
        if (e.ChangedButton != MouseButton.Left) return;

        UpdateCursor(sp);
        if (Tool == Tool.Select)
        {
            var hit = HitTest(sp);
            if (hit != null)
            {
                hit.Selected = !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                SelectionChanged?.Invoke();
                InvalidateVisual();
            }
            else
            {
                windowSel = true; selStart = sp; selEnd = sp;
                CaptureMouse();
            }
        }
        else AddPoint(cursor);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var sp = e.GetPosition(this);
        hasMouse = true;
        if (panning)
        {
            Vt.OffsetX = panOX + (sp.X - panStart.X);
            Vt.OffsetY = panOY + (sp.Y - panStart.Y);
        }
        if (windowSel) selEnd = sp;
        UpdateCursor(sp);
        StatusChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (panning && e.ChangedButton == MouseButton.Middle)
        {
            panning = false;
            ReleaseMouseCapture();
        }
        if (windowSel && e.ChangedButton == MouseButton.Left)
        {
            windowSel = false;
            ReleaseMouseCapture();
            if ((selEnd - selStart).Length > 3)
            {
                var r = new Rect(Vt.ToWorld(selStart), Vt.ToWorld(selEnd));
                bool crossing = selEnd.X < selStart.X;
                bool remove = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                foreach (var en in Doc.Entities)
                {
                    if (!Doc.GetLayer(en.Layer).Visible) continue;
                    var b = en.Bounds();
                    if (crossing ? r.IntersectsWith(b) : r.Contains(b)) en.Selected = !remove;
                }
                SelectionChanged?.Invoke();
            }
            else if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) ClearSelection();
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var sp = e.GetPosition(this);
        var w = Vt.ToWorld(sp);
        double f = e.Delta > 0 ? 1.2 : 1 / 1.2;
        Vt.Scale = Math.Clamp(Vt.Scale * f, 0.01, 5000);
        Vt.OffsetX = sp.X - w.X * Vt.Scale;
        Vt.OffsetY = sp.Y + w.Y * Vt.Scale;
        UpdateCursor(sp);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        hasMouse = false;
        InvalidateVisual();
    }

    // ───────────────────────── Рисуване ─────────────────────────

    static Brush BrushFrom(string hex)
    {
        try { return Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex))); }
        catch { return Brushes.Black; }
    }

    static Pen PenFor(Layer l, Brush b, double extra = 0)
    {
        var p = new Pen(b, l.Thickness + extra);
        p.DashStyle = l.LineType switch
        {
            "dashed" => new DashStyle(new double[] { 6, 3 }, 0),
            "center" => new DashStyle(new double[] { 14, 3, 2, 3 }, 0),
            _ => DashStyles.Solid,
        };
        p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
        DrawGrid(dc, w, h);
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var cache = new Dictionary<string, (Pen pen, Brush brush)>();
        foreach (var e in Doc.Entities)
        {
            var layer = Doc.GetLayer(e.Layer);
            if (!layer.Visible) continue;
            if (!cache.TryGetValue(layer.Name, out var pb))
            {
                var br = BrushFrom(layer.Color);
                pb = (PenFor(layer, br), br);
                cache[layer.Name] = pb;
            }
            var rc = e.Selected
                ? new RenderCtx(Vt, PenFor(layer, SelBrush, 1), SelBrush, dip)
                : new RenderCtx(Vt, pb.pen, pb.brush, dip);
            e.Render(dc, rc);
        }

        var prc = new RenderCtx(Vt, PreviewPen, PreviewPen.Brush, dip);
        foreach (var pe in BuildPreview()) pe.Render(dc, prc);

        if (windowSel && (selEnd - selStart).Length > 3)
        {
            bool crossing = selEnd.X < selStart.X;
            var fill = new SolidColorBrush(crossing ? Color.FromArgb(30, 0x16, 0xA3, 0x4A) : Color.FromArgb(30, 0x25, 0x63, 0xEB));
            var pen = new Pen(new SolidColorBrush(crossing ? Color.FromRgb(0x16, 0xA3, 0x4A) : Color.FromRgb(0x25, 0x63, 0xEB)), 1);
            if (crossing) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            dc.DrawRectangle(fill, pen, new Rect(selStart, selEnd));
        }

        if (snap is SnapPoint s) DrawSnapMarker(dc, Vt.ToScreen(s.P), s.Kind);

        if (hasMouse)
        {
            var m = mouseScreen;
            dc.DrawLine(CrossPen, new Point(0, m.Y), new Point(w, m.Y));
            dc.DrawLine(CrossPen, new Point(m.X, 0), new Point(m.X, h));
            if (Tool == Tool.Select) dc.DrawRectangle(null, CrossPen, new Rect(m.X - 5, m.Y - 5, 10, 10));
        }
    }

    void DrawGrid(DrawingContext dc, double w, double h)
    {
        double g = GridSpacing();
        var tl = Vt.ToWorld(new Point(0, 0));
        var br = Vt.ToWorld(new Point(w, h));
        long i0 = (long)Math.Floor(tl.X / g), i1 = (long)Math.Ceiling(br.X / g);
        long j0 = (long)Math.Floor(br.Y / g), j1 = (long)Math.Ceiling(tl.Y / g);
        if (i1 - i0 > 2000 || j1 - j0 > 2000) return;
        for (long i = i0; i <= i1; i++)
        {
            double x = Vt.ToScreen(new Point(i * g, 0)).X;
            dc.DrawLine(i % 5 == 0 ? MajorPen : MinorPen, new Point(x, 0), new Point(x, h));
        }
        for (long j = j0; j <= j1; j++)
        {
            double y = Vt.ToScreen(new Point(0, j * g)).Y;
            dc.DrawLine(j % 5 == 0 ? MajorPen : MinorPen, new Point(0, y), new Point(w, y));
        }
        var o = Vt.ToScreen(new Point(0, 0));
        dc.DrawLine(AxisXPen, new Point(0, o.Y), new Point(w, o.Y));
        dc.DrawLine(AxisYPen, new Point(o.X, 0), new Point(o.X, h));
    }

    static void DrawSnapMarker(DrawingContext dc, Point p, SnapKind k)
    {
        const double r = 6;
        switch (k)
        {
            case SnapKind.Endpoint:
                dc.DrawRectangle(null, SnapPen, new Rect(p.X - r, p.Y - r, 2 * r, 2 * r));
                break;
            case SnapKind.Midpoint:
                DrawPoly(dc, new[] { new Point(p.X, p.Y - r), new Point(p.X + r, p.Y + r), new Point(p.X - r, p.Y + r) });
                break;
            case SnapKind.Center:
                dc.DrawEllipse(null, SnapPen, p, r, r);
                break;
            case SnapKind.Quadrant:
                DrawPoly(dc, new[] { new Point(p.X, p.Y - r), new Point(p.X + r, p.Y), new Point(p.X, p.Y + r), new Point(p.X - r, p.Y) });
                break;
        }
    }

    static void DrawPoly(DrawingContext dc, Point[] pts)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], false, true);
            for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i], true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, SnapPen, g);
    }

    IEnumerable<Entity2D> BuildPreview()
    {
        if (clicks.Count == 0) yield break;
        var c = cursor;
        var c0 = clicks[0];
        switch (Tool)
        {
            case Tool.Line:
                yield return new LineEntity { P1 = clicks[^1], P2 = c };
                break;
            case Tool.Polyline:
                yield return new PolylineEntity { Points = new List<Point>(clicks) { c } };
                break;
            case Tool.Rect:
                yield return new RectEntity { P1 = c0, P2 = c };
                break;
            case Tool.Circle:
                yield return new CircleEntity { Center = c0, Radius = Geo.Dist(c0, c) };
                yield return new LineEntity { P1 = c0, P2 = c };
                break;
            case Tool.Arc:
                if (clicks.Count == 1) yield return new LineEntity { P1 = c0, P2 = c };
                else
                {
                    double r = Geo.Dist(c0, clicks[1]);
                    yield return new ArcEntity { Center = c0, Radius = r, StartAngle = Geo.AngleDeg(c0, clicks[1]), EndAngle = Geo.AngleDeg(c0, c) };
                    yield return new LineEntity { P1 = c0, P2 = c };
                }
                break;
            case Tool.Dimension:
                if (clicks.Count == 1) yield return new LineEntity { P1 = c0, P2 = c };
                else yield return MakeDim(c0, clicks[1], c);
                break;
            case Tool.Move:
            case Tool.Copy:
                var v = c - c0;
                foreach (var e in Selected())
                {
                    var cl = CadDocument.Clone<Entity2D>(e);
                    cl.Translate(v);
                    yield return cl;
                }
                yield return new LineEntity { P1 = c0, P2 = c };
                break;
        }
    }
}
