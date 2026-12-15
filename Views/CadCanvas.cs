using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

public enum Tool
{
    Select, Line, Polyline, Rect, Circle, Arc, Dimension, Text, Move, Copy,
    Trim, Extend, Offset, Fillet, Chamfer, Mirror, Rotate, Scale, Stretch, ArrayCenter,
    DimHor, DimVer, DimDia, DimRad, DimAng, DimBase, DimCont, Roughness, CenterMark, Hatch,
    InsertPart, Balloon,
}

/// <summary>2D чертожна площ: мрежа, привличане, орто, инструменти, избор, мащаб/преместване.</summary>
public class CadCanvas : FrameworkElement
{
    public CadDocument Doc { get; set; } = new();
    public ViewTransform Vt { get; } = new();
    public Tool Tool { get; private set; } = Tool.Select;
    public string CurrentLayer { get; set; } = "Контур";
    public bool OSnap { get; set; } = true;
    /// <summary>Кои видове привличане са включени (F3 включва/изключва всички).</summary>
    public SnapMode SnapModes { get; set; } = SnapMode.Default;
    public bool Ortho { get; set; }
    public bool GridSnap { get; set; }
    /// <summary>Динамично въвеждане: полета до курсора (Tab = следващо поле).</summary>
    public bool DynInput { get; set; } = true;
    public string Prompt { get; private set; } = "";
    public Point CursorWorld => cursor;

    // Параметри на командите (помнят се между командите)
    public double OffsetDist { get; set; } = 10;
    public double FilletR { get; set; } = 5;
    public double ChamferD1 { get; set; } = 2;
    public double ChamferD2 { get; set; } = 2;
    public double HatchAngle { get; set; } = 45;
    public double HatchStep { get; set; } = 3;
    public string RoughText { get; set; } = "Ra 3.2";
    public int PolarCount { get; set; } = 6;
    public double PolarFill { get; set; } = 360;
    public bool PolarRotate { get; set; } = true;
    /// <summary>Детайлът за вмъкване (група с начало в (0,0)).</summary>
    public GroupEntity? PendingPart { get; set; }
    /// <summary>0.17: вмъкване веднъж (шаблон) — щракването вика това с преместването, вместо да добавя групата.</summary>
    public Action<Vector>? PendingPlace { get; set; }
    /// <summary>Преместването при Enter без щракване (вдясно от чертежа).</summary>
    public Vector? PendingDefault { get; set; }
    /// <summary>Номер за следващото балонче (null = автоматично: най-големият + 1).</summary>
    public string? BalloonNumber { get; set; }

    /// <summary>Пита за текст: (заглавие, етикет, стойност по подразбиране) → текст или null.</summary>
    public Func<string, string, string, string?>? AskText;
    public event Action? SelectionChanged;
    public event Action? StatusChanged;
    public event Action? BeforeModify;
    public event Action? AfterModify;

    readonly List<Point> clicks = new();
    readonly List<(Entity2D E, Point P)> picks = new();
    Point cursor, mouseScreen;
    SnapPoint? snap;
    (Point From, Point To)? extGuide;
    readonly List<(Point A, Point B)> acquired = new();
    Entity2D? hover;
    bool hasMouse, initialized, panning, windowSel, mirrorAsk, filletPoly;
    Point panStart, selStart, selEnd;
    double panOX, panOY;
    // Базови/верижни размери
    DimensionEntity? chainDim;
    Point chainBase, chainLast;

    // Динамично въвеждане
    enum DynMode { None, XY, Polar, Size, Radius, Angle, Rot, Factor }
    readonly string[] dynText = { "", "" };
    int dynActive;

    static readonly Brush SelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
    static readonly Pen PreviewPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))), 1.2) { DashStyle = new DashStyle(new double[] { 5, 3 }, 0) });
    static readonly Pen HoverPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(150, 0xF5, 0x9E, 0x0B))), 4));
    static readonly Pen SnapPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0x58, 0x0C))), 2));
    static readonly Pen GuidePen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0x58, 0x0C))), 1) { DashStyle = new DashStyle(new double[] { 2, 3 }, 0) });
    static readonly Pen CrossPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF))), 1));
    static readonly Pen IssuePen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26))), 2));
    static readonly Brush IssueFill = Freeze(new SolidColorBrush(Color.FromArgb(40, 0xDC, 0x26, 0x26)));

    /// <summary>0.76: червените маркери на „Проверка за лазер“ (в мм от чертежа); махат се при следваща команда или Esc.</summary>
    public List<Point> IssueMarks { get; } = new();

    /// <summary>Маха маркерите на проверката за лазер.</summary>
    public void ClearIssueMarks()
    {
        if (IssueMarks.Count == 0) return;
        IssueMarks.Clear();
        InvalidateVisual();
    }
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

    static bool NeedsSelection(Tool t) => t is Tool.Move or Tool.Copy or Tool.Mirror or Tool.Rotate or Tool.Scale or Tool.ArrayCenter;

    static string ToolName(Tool t) => t switch
    {
        Tool.Move => "Премести", Tool.Copy => "Копирай", Tool.Mirror => "Огледално", Tool.Rotate => "Завърти",
        Tool.Scale => "Мащабирай", Tool.ArrayCenter => "Масив", _ => t.ToString(),
    };

    public void SetTool(Tool t)
    {
        IssueMarks.Clear();
        if (t != Tool.InsertPart) { PendingPlace = null; PendingDefault = null; }
        clicks.Clear();
        picks.Clear();
        acquired.Clear();
        mirrorAsk = false;
        filletPoly = false;
        hover = null;
        if (NeedsSelection(t) && Selected().Count == 0)
        {
            Tool = Tool.Select;
            UpdatePrompt($"Първо изберете обекти, после „{ToolName(t)}“.");
            InvalidateVisual();
            return;
        }
        if (t is Tool.DimBase or Tool.DimCont)
        {
            // Избран размер → продължаваме от него; иначе от последния начертан.
            var selDim = Selected().OfType<DimensionEntity>().FirstOrDefault();
            if (selDim != null) { chainDim = selDim; chainBase = selDim.P1; chainLast = selDim.P2; }
            if (chainDim != null && !Doc.Entities.Contains(chainDim)) chainDim = null;
        }
        if (!NeedsSelection(t) && t != Tool.Select) ClearSelection();
        Tool = t;
        UpdatePrompt();
        InvalidateVisual();
    }

    public void Cancel()
    {
        IssueMarks.Clear();
        if (Tool == Tool.Select && clicks.Count == 0) ClearSelection();
        clicks.Clear();
        picks.Clear();
        mirrorAsk = false;
        filletPoly = false;
        hover = null;
        Tool = Tool.Select;
        UpdatePrompt();
        InvalidateVisual();
    }

    /// <summary>0.50: десен бутон без започната команда — главният прозорец показва меню.</summary>
    public event Action? ContextRequested;

    /// <summary>Enter / десен бутон: завършва текущата команда.</summary>
    public void EnterOrRightClick()
    {
        if (Tool == Tool.InsertPart && PendingPlace != null && PendingDefault is Vector dv)
        {
            var cb = PendingPlace;
            SetTool(Tool.Select);
            cb(dv);
            return;
        }
        if (mirrorAsk) { FinishMirror(false); return; }
        if (Tool == Tool.Polyline && clicks.Count >= 2) { FinishPolyline(false); return; }
        if (Tool == Tool.Line && clicks.Count > 0) { clicks.Clear(); UpdatePrompt(); InvalidateVisual(); return; }
        if (Tool is Tool.Move or Tool.Copy) { clicks.Clear(); Tool = Tool.Select; UpdatePrompt(); InvalidateVisual(); return; }
        if (picks.Count > 0 || filletPoly) { picks.Clear(); filletPoly = false; UpdatePrompt(); InvalidateVisual(); return; }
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

    /// <summary>Добавя готов обект (напр. от панела „Елемент“) и го избира.</summary>
    public void AddEntity(Entity2D e) => AddEntities(new[] { e });

    /// <summary>Добавя няколко обекта като една стъпка за отмяна и ги избира.
    /// Обекти в слой „Контур“ отиват в текущия слой; оси и размери запазват своя.</summary>
    public void AddEntities(IList<Entity2D> list)
    {
        if (list.Count == 0) return;
        foreach (var x in Doc.Entities) x.Selected = false;
        BeforeModify?.Invoke();
        var b = Rect.Empty;
        foreach (var e in list)
        {
            bool annot = e is PrimEntity || e is TextEntity || e is GroupEntity;
            if (!annot && e.Layer == "Контур") e.Layer = CurrentLayer;
            if (Doc.Layers.All(l => l.Name != e.Layer)) e.Layer = Doc.Layers[0].Name;
            e.Selected = true;
            Doc.Entities.Add(e);
            b.Union(e.Bounds());
        }
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
        var view = new Rect(Vt.ToWorld(new Point(0, 0)), Vt.ToWorld(new Point(ActualWidth, ActualHeight)));
        if (!view.Contains(b)) ZoomExtents();
        InvalidateVisual();
    }

    /// <summary>Разбива избраните правоъгълници и полилинии на линии.</summary>
    public int ExplodeSelected()
    {
        var sel = Selected();
        var pairs = sel.Select(e => (E: e, R: Edit2D.Explode(e))).Where(x => x.R != null).ToList();
        if (pairs.Count == 0) return 0;
        BeforeModify?.Invoke();
        foreach (var (e, r) in pairs)
        {
            int i = Doc.Entities.IndexOf(e);
            Doc.Entities.RemoveAt(i);
            foreach (var n in r!) n.Selected = true;
            Doc.Entities.InsertRange(i, r!);
        }
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
        return pairs.Count;
    }

    /// <summary>Обединява избраните обекти в група (местят се като едно цяло). Връща групата или null.</summary>
    public GroupEntity? GroupSelected(string name)
    {
        var sel = Selected();
        if (sel.Count < 2) return null;
        BeforeModify?.Invoke();
        int at = sel.Select(e => Doc.Entities.IndexOf(e)).Min();
        foreach (var e in sel) { Doc.Entities.Remove(e); e.Selected = false; }
        var g = new GroupEntity { Name = name, Children = sel, Layer = sel[0].Layer, Selected = true };
        Doc.Entities.Insert(Math.Min(at, Doc.Entities.Count), g);
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
        return g;
    }

    /// <summary>Следващият свободен номер на позиция.</summary>
    public string NextBalloonNumber()
    {
        int max = Doc.Entities.OfType<BalloonEntity>().Select(b => int.TryParse(b.Number, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return (max + 1).ToString();
    }

    /// <summary>Правоъгълен масив от избраните обекти.</summary>
    public int RectArraySelected(int rows, int cols, double dx, double dy)
    {
        var sel = Selected();
        var copies = Edit2D.RectArray(sel, rows, cols, dx, dy);
        AddRaw(copies);
        return copies.Count;
    }

    /// <summary>Щриховка на избраните затворени контури (външен + отвори). Връща броя щриховки.</summary>
    public int HatchSelected()
    {
        var contours = Selected().Select(e => e.Outline()).Where(o => o != null && o.Count >= 3).Select(o => o!).ToList();
        if (contours.Count == 0) return 0;
        var hatches = Edit2D.GroupContours(contours)
            .Select(g => (Entity2D)new HatchEntity { Boundaries = g, Angle = HatchAngle, Step = HatchStep }).ToList();
        foreach (var x in Doc.Entities) x.Selected = false;
        BeforeModify?.Invoke();
        foreach (var h in hatches) { FixLayer(h); Doc.Entities.Add(h); }
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
        return hatches.Count;
    }

    // ───────────────────────── Динамично въвеждане ─────────────────────────

    DynMode Mode()
    {
        if (!DynInput || Tool == Tool.Select || IsPickStage() || mirrorAsk) return DynMode.None;
        if (Tool is Tool.Offset or Tool.DimDia or Tool.DimRad or Tool.DimAng or Tool.Hatch or Tool.InsertPart) return DynMode.None;
        if (Tool == Tool.Balloon && clicks.Count == 0) return DynMode.None;
        if (clicks.Count == 0) return DynMode.XY;
        return Tool switch
        {
            Tool.Line or Tool.Polyline or Tool.Move or Tool.Copy or Tool.Mirror => DynMode.Polar,
            Tool.Rect => DynMode.Size,
            Tool.Circle => DynMode.Radius,
            Tool.Arc => clicks.Count == 1 ? DynMode.Polar : DynMode.Angle,
            Tool.Dimension or Tool.DimHor or Tool.DimVer => clicks.Count == 1 ? DynMode.Polar : DynMode.XY,
            Tool.Rotate => DynMode.Rot,
            Tool.Scale => DynMode.Factor,
            Tool.Stretch => clicks.Count == 1 ? DynMode.Size : clicks.Count == 2 ? DynMode.XY : DynMode.Polar,
            _ => DynMode.XY,
        };
    }

    string[] DynLabels() => Mode() switch
    {
        DynMode.XY => new[] { "X", "Y" },
        DynMode.Polar => new[] { Tool == Tool.Arc ? "Радиус" : "Дължина", "Ъгъл°" },
        DynMode.Size => new[] { "Ширина", "Височина" },
        DynMode.Radius => new[] { "Радиус" },
        DynMode.Angle => new[] { "Краен ъгъл°" },
        DynMode.Rot => new[] { "Ъгъл°" },
        DynMode.Factor => new[] { "Мащаб" },
        _ => Array.Empty<string>(),
    };

    double? Typed(int i)
        => i < dynText.Length && dynText[i].Length > 0 && Geo.TryNum(dynText[i], out var v) ? v : null;

    bool DynHasTyped => Mode() != DynMode.None && (Typed(0) != null || Typed(1) != null);

    /// <summary>Стойностите, които следват мишката (показват се, докато полето е празно).</summary>
    double[] DynCurrent(Point c)
    {
        switch (Mode())
        {
            case DynMode.XY: return new[] { c.X, c.Y };
            case DynMode.Polar:
                var b = clicks[^1];
                return new[] { Geo.Dist(b, c), Geo.Dist(b, c) < 1e-9 ? 0 : Geo.AngleDeg(b, c) };
            case DynMode.Size: return new[] { c.X - clicks[0].X, c.Y - clicks[0].Y };
            case DynMode.Radius: return new[] { Geo.Dist(clicks[0], c) };
            case DynMode.Angle: return new[] { Geo.AngleDeg(clicks[0], c) };
            case DynMode.Rot: return new[] { Geo.Dist(clicks[0], c) < 1e-9 ? 0 : Geo.AngleDeg(clicks[0], c) };
            case DynMode.Factor: return new[] { Geo.Dist(clicks[0], c) };
            default: return Array.Empty<double>();
        }
    }

    /// <summary>Точката от въведените стойности; непопълнените полета следват мишката.</summary>
    Point DynPoint(Point c)
    {
        var cur = DynCurrent(c);
        double? t0 = Typed(0), t1 = Typed(1);
        switch (Mode())
        {
            case DynMode.XY: return new Point(t0 ?? cur[0], t1 ?? cur[1]);
            case DynMode.Polar: return Geo.Polar(clicks[^1], t0 ?? cur[0], t1 ?? cur[1]);
            case DynMode.Size:
                // Положително число върви към страната на мишката; отрицателно — изрично.
                double w = t0 is double tw ? (tw > 0 && cur[0] < 0 ? -tw : tw) : cur[0];
                double h = t1 is double th ? (th > 0 && cur[1] < 0 ? -th : th) : cur[1];
                return clicks[0] + new Vector(w, h);
            case DynMode.Radius:
                double ang = cur[0] < 1e-9 ? 0 : Geo.AngleDeg(clicks[0], c);
                return Geo.Polar(clicks[0], t0 ?? cur[0], ang);
            case DynMode.Angle:
                return Geo.Polar(clicks[0], Geo.Dist(clicks[0], clicks[1]), t0 ?? cur[0]);
            case DynMode.Rot:
                return Geo.Polar(clicks[0], Math.Max(Geo.Dist(clicks[0], c), 10 / Vt.Scale), t0 ?? cur[0]);
            case DynMode.Factor:
                return clicks[0] + new Vector(t0 ?? cur[0], 0);
            default: return c;
        }
    }

    /// <summary>Курсорът с приложени въведени стойности — за преглед и клик.</summary>
    Point Effective => DynHasTyped ? DynPoint(cursor) : cursor;

    void DynReset() { dynText[0] = dynText[1] = ""; dynActive = 0; }

    /// <summary>Символ от клавиатурата: цифри отиват в активното поле, „,“ и „&lt;“ минават на следващото.</summary>
    public bool DynType(string text)
    {
        // Само когато мишката е върху чертежа (полетата се виждат до курсора);
        // иначе текстът отива в командния ред както досега.
        if (!hasMouse || Mode() == DynMode.None || string.IsNullOrEmpty(text)) return false;
        char ch = text[0];
        int n = DynLabels().Length;
        if (char.IsDigit(ch) || ch == '.' || ch == '-' || ch == '+')
        {
            if (dynActive >= n) dynActive = 0;
            dynText[dynActive] += ch;
        }
        else if ((ch == ',' || ch == '<' || ch == ';') && n > 1 && dynText[dynActive].Length > 0)
            dynActive = (dynActive + 1) % n;
        else return false;
        InvalidateVisual();
        StatusChanged?.Invoke();
        return true;
    }

    /// <summary>Tab / Shift+Tab / Backspace в динамичното въвеждане.</summary>
    public bool DynKey(Key key, bool shift)
    {
        if (Mode() == DynMode.None) return false;
        int n = DynLabels().Length;
        switch (key)
        {
            case Key.Tab:
                if (n > 1) dynActive = (dynActive + (shift ? n - 1 : 1)) % n;
                InvalidateVisual();
                return true; // поглъщаме Tab, за да не мести фокуса
            case Key.Back:
                if (dynText[dynActive].Length == 0) return false;
                dynText[dynActive] = dynText[dynActive][..^1];
                InvalidateVisual();
                return true;
        }
        return false;
    }

    /// <summary>Enter: приема въведените стойности като точка. false, ако няма въведено.</summary>
    public bool DynAccept()
    {
        if (!DynHasTyped) return false;
        AddPoint(DynPoint(cursor));
        return true;
    }

    /// <summary>Esc: изчиства въведените стойности. false, ако няма какво да се изчисти.</summary>
    public bool DynClear()
    {
        if (dynText[0].Length == 0 && dynText[1].Length == 0) return false;
        DynReset();
        InvalidateVisual();
        return true;
    }

    public void ClearSelection()
    {
        bool any = false;
        foreach (var e in Doc.Entities) if (e.Selected) { e.Selected = false; any = true; }
        if (any) SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void SelectAll()
    {
        foreach (var e in Doc.Entities) if (Doc.Editable(e)) e.Selected = true;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void DeleteSelected()
    {
        if (!Doc.Entities.Any(e => e.Selected)) return;
        BeforeModify?.Invoke();
        Doc.Entities.RemoveAll(e => e.Selected);
        Doc.SyncAssociativeDimensions();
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

    /// <summary>Въвеждане от командния ред: опции на командата, „x,y“, „@dx,dy“, „@d&lt;ъгъл“ или само разстояние.</summary>
    public bool ApplyInput(string raw)
    {
        var s = raw.Trim().Replace(" ", "");
        if (s.Length == 0) return false;
        if (ApplyOption(s)) return true;
        if (IsPickStage() || mirrorAsk) return false;
        if (Tool == Tool.Select || Tool == Tool.Text && clicks.Count == 0 && !raw.Contains(',')) return false;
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

    /// <summary>Опции на текущата команда, въведени в командния ред (радиус, разстояние, Д/Н…).</summary>
    bool ApplyOption(string s)
    {
        var up = s.ToUpperInvariant();
        bool num = Geo.TryNum(s, out double d);
        bool yes = up is "Y" or "YES" or "Д" or "ДА";
        bool no = up is "N" or "NO" or "Н" or "НЕ";
        bool polyOpt = up is "P" or "П" or "POLYLINE";
        switch (Tool)
        {
            case Tool.Offset when picks.Count == 0:
                if (num && d > 0) { OffsetDist = d; UpdatePrompt(); return true; }
                break;
            case Tool.Fillet:
                if (num && d >= 0) { FilletR = d; picks.Clear(); UpdatePrompt(); return true; }
                if (polyOpt) { filletPoly = true; picks.Clear(); UpdatePrompt(); InvalidateVisual(); return true; }
                break;
            case Tool.Chamfer:
                if (num && d >= 0) { ChamferD1 = ChamferD2 = d; picks.Clear(); UpdatePrompt(); return true; }
                var pp = s.Split(',', ';');
                if (pp.Length == 2 && Geo.TryNum(pp[0], out double a1) && Geo.TryNum(pp[1], out double a2) && a1 >= 0 && a2 >= 0)
                { ChamferD1 = a1; ChamferD2 = a2; picks.Clear(); UpdatePrompt(); return true; }
                if (polyOpt) { filletPoly = true; picks.Clear(); UpdatePrompt(); InvalidateVisual(); return true; }
                break;
            case Tool.Mirror when mirrorAsk:
                if (yes) { FinishMirror(true); return true; }
                if (no) { FinishMirror(false); return true; }
                break;
            case Tool.Rotate when clicks.Count == 1 && num:
                TransformSelection(Edit2D.RotateAt(clicks[0], d), $"Завъртяно на {Geo.F(d)}°.");
                return true;
            case Tool.Scale when clicks.Count == 1 && num:
                if (d <= 0) { UpdatePrompt("Коефициентът трябва да е положителен."); return true; }
                TransformSelection(Edit2D.ScaleAt(clicks[0], d), $"Мащабирано ×{Geo.F(d)}.");
                return true;
            case Tool.Hatch when num && d > 0:
                HatchStep = d; UpdatePrompt(); return true;
            case Tool.Balloon when clicks.Count == 0 && !s.Contains(','):
                BalloonNumber = s; UpdatePrompt(); InvalidateVisual(); return true;
            case Tool.InsertPart when num && PendingPart != null && PendingPlace == null:
                PendingPart = StdParts.Rotated(PendingPart, d); UpdatePrompt($"ДЕТАЙЛ — завъртян на {Geo.F(d)}°. Точка на вмъкване:"); InvalidateVisual(); return true;
        }
        return false;
    }

    // ───────────────────────── Логика на инструментите ─────────────────────────

    /// <summary>Дали следващото щракване избира обект (а не задава точка).</summary>
    bool IsPickStage() => Tool switch
    {
        Tool.Trim or Tool.Extend or Tool.CenterMark or Tool.Fillet or Tool.Chamfer => true,
        Tool.Offset or Tool.DimDia or Tool.DimRad => picks.Count == 0,
        Tool.DimAng => picks.Count < 2,
        Tool.DimBase or Tool.DimCont => chainDim == null,
        _ => false,
    };

    bool PickFilter(Entity2D e) => Tool switch
    {
        Tool.Trim => e is not GroupEntity && Curves.Pieces(e).Count > 0,
        Tool.Extend => e is LineEntity or ArcEntity || e is PolylineEntity { Closed: false },
        Tool.Offset => e is LineEntity or CircleEntity or ArcEntity or RectEntity or PolylineEntity,
        Tool.Fillet or Tool.Chamfer => filletPoly ? e is RectEntity or PolylineEntity : e is LineEntity or RectEntity or PolylineEntity,
        Tool.DimDia or Tool.DimRad or Tool.CenterMark => e is CircleEntity or ArcEntity,
        Tool.DimAng => e is LineEntity or RectEntity or PolylineEntity,
        Tool.DimBase or Tool.DimCont => e is DimensionEntity,
        _ => true,
    };

    IEnumerable<Entity2D> VisibleOthers(Entity2D except)
        => Doc.Entities.Where(x => !ReferenceEquals(x, except) && Doc.Shown(x)).Leaves();

    void HandlePick(Point w, Entity2D? e)
    {
        if (e == null) { UpdatePrompt(); UpdatePrompt(Prompt.TrimEnd(':') + " (тук няма подходящ обект):"); return; }
        switch (Tool)
        {
            case Tool.Trim:
            {
                var res = Edit2D.Trim(e, w, VisibleOthers(e));
                if (res == null) { UpdatePrompt("ОТРЕЖИ — няма пресичане от двете страни на тази част. Щракнете друга част (Enter = край):"); return; }
                Replace(new[] { e }, res);
                break;
            }
            case Tool.Extend:
            {
                var res = Edit2D.Extend(e, w, VisibleOthers(e));
                if (res == null) { UpdatePrompt("УДЪЛЖИ — по посоката на този край няма обект. Щракнете друг край (Enter = край):"); return; }
                Replace(new[] { e }, new[] { res });
                break;
            }
            case Tool.Fillet:
            case Tool.Chamfer:
                if (DoFilletPick(e, w)) return;
                break;
            case Tool.CenterMark:
            {
                var (c, r) = e is CircleEntity ci ? (ci.Center, ci.Radius) : (((ArcEntity)e).Center, ((ArcEntity)e).Radius);
                Commit(new CenterMarkEntity { Center = c, Radius = r, Extension = Math.Max(2, Math.Min(5, r * 0.2)) });
                break;
            }
            case Tool.DimBase:
            case Tool.DimCont:
            {
                var d = (DimensionEntity)e;
                bool nearP1 = Geo.Dist(w, d.P1) <= Geo.Dist(w, d.P2);
                chainDim = d;
                chainBase = nearP1 ? d.P1 : d.P2;
                chainLast = nearP1 ? d.P1 : d.P2;
                break;
            }
            default:
                picks.Add((e, w));
                break;
        }
        UpdatePrompt();
        InvalidateVisual();
    }

    /// <summary>Закръгление/фаска. true = вече е показано съобщение.</summary>
    bool DoFilletPick(Entity2D e, Point w)
    {
        bool ch = Tool == Tool.Chamfer;
        string what = ch ? "ФАСКА" : "ЗАКРЪГЛЕНИЕ";
        if (filletPoly)
        {
            filletPoly = false;
            var pl = e is RectEntity r ? Edit2D.RectToPolyline(r) : CadDocument.Clone((PolylineEntity)e);
            int n = Edit2D.FilletAllVertices(pl, ch, FilletR, ChamferD1, ChamferD2);
            if (n == 0) { UpdatePrompt($"{what} — нито един ъгъл не може да се обработи (размерът е твърде голям?)."); return true; }
            Replace(new[] { e }, new[] { pl });
            UpdatePrompt($"{what} — обработени ъгли: {n}. Изберете следваща линия (Enter = край).");
            return true;
        }
        picks.Add((e, w));
        if (picks.Count < 2) return false;
        var (e1, w1) = picks[0];
        var (e2, w2) = picks[1];
        picks.Clear();
        string? err;
        if (ReferenceEquals(e1, e2))
        {
            if (e1 is LineEntity) { UpdatePrompt($"{what} — изберете две различни линии."); return true; }
            var pl = e1 is RectEntity r ? Edit2D.RectToPolyline(r) : CadDocument.Clone((PolylineEntity)e1);
            var path = Edit2D.ToPath(pl)!;
            int i1 = Edit2D.NearestSegment(path, w1), i2 = Edit2D.NearestSegment(path, w2);
            int n = path.SegCount, vertex;
            if (Math.Abs(i1 - i2) == 1) vertex = Math.Max(i1, i2);
            else if (pl.Closed && Math.Abs(i1 - i2) == n - 1) vertex = 0;
            else { UpdatePrompt($"{what} — изберете два съседни сегмента на полилинията (или P за всички ъгли)."); return true; }
            err = Edit2D.FilletPolylineVertex(pl, vertex, ch, FilletR, ChamferD1, ChamferD2);
            if (err == null) Replace(new[] { e1 }, new[] { pl });
        }
        else if (e1 is LineEntity l1 && e2 is LineEntity l2)
        {
            err = Edit2D.FilletLines(l1, w1, l2, w2, ch, FilletR, ChamferD1, ChamferD2, out var res);
            if (err == null) Replace(new[] { e1, e2 }, res);
        }
        else err = "работи между две линии или два съседни сегмента на една полилиния/правоъгълник.";
        if (err != null) { UpdatePrompt($"{what} — {err}"); return true; }
        return false;
    }

    /// <summary>Заменя обекти с нови на същото място в списъка (една стъпка за отмяна).</summary>
    void Replace(IList<Entity2D> old, IList<Entity2D> news)
    {
        BeforeModify?.Invoke();
        int at = old.Select(o => Doc.Entities.IndexOf(o)).Where(i => i >= 0).DefaultIfEmpty(Doc.Entities.Count).Min();
        var used = new HashSet<Entity2D>();
        foreach (var o in old)
        {
            var n = news.Where(x => !used.Contains(x) && x.GetType() == o.GetType())
                .OrderBy(x => Geo.Dist(Center(x.Bounds()), Center(o.Bounds())))
                .FirstOrDefault();
            if (n != null) { n.Id = o.Id; used.Add(n); }
        }
        foreach (var o in old) Doc.Entities.Remove(o);
        at = Math.Min(at, Doc.Entities.Count);
        Doc.Entities.InsertRange(at, news);
        Doc.SyncAssociativeDimensions();
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
    }

    static Point Center(Rect r) => r.IsEmpty ? new Point(0, 0) : new Point(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>Добавя обекти, като запазва слоя им (резултат от редакция).</summary>
    void AddRaw(IList<Entity2D> list)
    {
        if (list.Count == 0) return;
        BeforeModify?.Invoke();
        foreach (var e in list) { FixLayer(e); Doc.Entities.Add(e); }
        Doc.SyncAssociativeDimensions();
        AfterModify?.Invoke();
        InvalidateVisual();
    }

    void FixLayer(Entity2D e)
    {
        if (Doc.Layers.All(l => l.Name != e.Layer)) e.Layer = Doc.Layers[0].Name;
    }

    /// <summary>Преобразува избраните обекти (на място) и излиза от командата.</summary>
    void TransformSelection(Matrix m, string msg, bool copy = false)
    {
        var sel = Selected();
        BeforeModify?.Invoke();
        foreach (var e in sel)
        {
            var t = Edit2D.Transformed(e, m);
            if (copy) { Doc.Entities.Add(t); continue; }
            int i = Doc.Entities.IndexOf(e);
            t.Selected = true;
            Doc.Entities[i] = t;
        }
        Doc.SyncAssociativeDimensions();
        AfterModify?.Invoke();
        SelectionChanged?.Invoke();
        clicks.Clear();
        mirrorAsk = false;
        Tool = Tool.Select;
        UpdatePrompt(msg);
        InvalidateVisual();
    }

    void FinishMirror(bool eraseSource)
    {
        if (clicks.Count < 2) { mirrorAsk = false; return; }
        var m = Geo.MirrorMatrix(clicks[0], clicks[1]);
        TransformSelection(m, eraseSource ? "Огледано (оригиналът е изтрит)." : "Огледано копие (оригиналът е запазен).", copy: !eraseSource);
    }

    void AddPoint(Point p)
    {
        acquired.Clear();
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
            case Tool.DimHor:
            case Tool.DimVer:
                clicks.Add(p);
                if (clicks.Count == 3)
                {
                    var d = MakeDim(clicks[0], clicks[1], clicks[2], Orient());
                    Commit(d);
                    chainDim = d; chainBase = d.P1; chainLast = d.P2;
                    clicks.Clear();
                }
                break;
            case Tool.Text:
                var t = AskText?.Invoke("Текст", "Текст:", "");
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
                        Doc.SyncAssociativeDimensions();
                        AfterModify?.Invoke();
                        clicks.Clear();
                        Tool = Tool.Select;
                    }
                }
                break;
            case Tool.Offset:
                if (picks.Count == 1)
                {
                    var res = Edit2D.Offset(picks[0].E, OffsetDist, p);
                    picks.Clear();
                    if (res == null) { UpdatePrompt("ОТМЕСТВАНЕ — не може (разстоянието е по-голямо от размера?). Изберете обект:"); InvalidateVisual(); return; }
                    AddRaw(new[] { res });
                }
                break;
            case Tool.Mirror:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    if (Geo.Dist(clicks[0], clicks[1]) < 1e-9) { clicks.RemoveAt(1); break; }
                    mirrorAsk = true;
                }
                break;
            case Tool.Rotate:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    double ang = Geo.AngleDeg(clicks[0], clicks[1]);
                    TransformSelection(Edit2D.RotateAt(clicks[0], ang), $"Завъртяно на {Geo.F(Math.Round(ang, 3))}°.");
                    return;
                }
                break;
            case Tool.Scale:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    double f = Geo.Dist(clicks[0], clicks[1]);
                    if (f < 1e-9) { clicks.RemoveAt(1); break; }
                    TransformSelection(Edit2D.ScaleAt(clicks[0], f), $"Мащабирано ×{Geo.F(Math.Round(f, 4))}.");
                    return;
                }
                break;
            case Tool.Stretch:
                clicks.Add(p);
                if (clicks.Count == 2 && !Doc.Entities.Any(e => Edit2D.Stretch(e, StretchWindow(), new Vector(1, 0)) != null))
                {
                    clicks.Clear();
                    UpdatePrompt("РАЗТЕГНИ — в рамката няма точки на обекти. Първи ъгъл на рамката:");
                    InvalidateVisual();
                    return;
                }
                if (clicks.Count == 4) { DoStretch(clicks[3] - clicks[2]); return; }
                break;
            case Tool.ArrayCenter:
            {
                var copies = Edit2D.PolarArray(Selected(), p, PolarCount, PolarFill, PolarRotate);
                AddRaw(copies);
                Tool = Tool.Select;
                UpdatePrompt($"Кръгов масив: добавени {copies.Count} обекта.");
                InvalidateVisual();
                return;
            }
            case Tool.DimDia:
            case Tool.DimRad:
                if (picks.Count == 1)
                {
                    Commit(MakeRadial(picks[0].E, p)!);
                    picks.Clear();
                }
                break;
            case Tool.DimAng:
                if (picks.Count == 2)
                {
                    var ad = MakeAngular(p, out var err);
                    picks.Clear();
                    if (ad == null) { UpdatePrompt("ЪГЛОВ РАЗМЕР — " + err); InvalidateVisual(); return; }
                    Commit(ad);
                }
                break;
            case Tool.DimBase:
            case Tool.DimCont:
                if (chainDim != null)
                {
                    var nd = MakeChained(p);
                    Commit(nd);
                    chainDim = nd;
                    if (Tool == Tool.DimCont) chainLast = p;
                }
                break;
            case Tool.Roughness:
            {
                var txt = AskText?.Invoke("Грапавост", "Текст (напр. Ra 3.2, Ra 1.6):", RoughText);
                if (txt != null)
                {
                    RoughText = txt;
                    Commit(new RoughnessEntity { Position = p, Text = txt });
                }
                break;
            }
            case Tool.InsertPart:
            {
                if (PendingPart == null) { SetTool(Tool.Select); return; }
                if (PendingPlace != null)
                {
                    var cb = PendingPlace;
                    SetTool(Tool.Select);
                    cb(p - new Point(0, 0));
                    return;
                }
                var g = CadDocument.Clone(PendingPart);
                g.Translate(p - new Point(0, 0));
                foreach (var x in Doc.Entities) x.Selected = false;
                g.Selected = true;
                Commit(g);
                SelectionChanged?.Invoke();
                UpdatePrompt($"Вмъкнат: {g.Name}. Следваща точка на вмъкване (Enter = край):");
                InvalidateVisual();
                return;
            }
            case Tool.Balloon:
                clicks.Add(p);
                if (clicks.Count == 2)
                {
                    var bn = new BalloonEntity { Number = BalloonNumber ?? NextBalloonNumber(), Target = clicks[0], Position = clicks[1] };
                    BalloonNumber = null;
                    Commit(bn);
                    clicks.Clear();
                }
                break;
            case Tool.Hatch:
            {
                var b = Edit2D.HatchBoundaryAt(Doc.Entities.Where(e => Doc.Shown(e)).Leaves().Where(e => Doc.GetLayer(e.Layer).Visible), p);
                if (b == null) { UpdatePrompt("ЩРИХОВКА — точката не е в затворен контур (правоъгълник, окръжност, затворена полилиния). Опитайте пак:"); InvalidateVisual(); return; }
                Commit(new HatchEntity { Boundaries = b, Angle = HatchAngle, Step = HatchStep });
                UpdatePrompt($"ЩРИХОВКА — готово (отвори вътре: {b.Count - 1}). Следващ контур (Enter = край):");
                InvalidateVisual();
                return;
            }
        }
        UpdatePrompt();
        InvalidateVisual();
    }

    DimOrient Orient() => Tool switch { Tool.DimHor => DimOrient.Horizontal, Tool.DimVer => DimOrient.Vertical, _ => DimOrient.Aligned };

    Rect StretchWindow() => new(clicks[0], clicks[1]);

    void DoStretch(Vector v)
    {
        var win = StretchWindow();
        var changes = Doc.Entities.Where(e => Doc.Editable(e))
            .Select(e => (E: e, N: Edit2D.Stretch(e, win, v))).Where(x => x.N != null).ToList();
        clicks.Clear();
        if (changes.Count > 0)
        {
            BeforeModify?.Invoke();
            foreach (var (e, n) in changes)
            {
                n!.Id = e.Id;
                Doc.Entities[Doc.Entities.IndexOf(e)] = n;
            }
            Doc.SyncAssociativeDimensions();
            AfterModify?.Invoke();
        }
        Tool = Tool.Select;
        UpdatePrompt($"Разтегнати/преместени обекти: {changes.Count}.");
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
        bool annot = e is PrimEntity || e is TextEntity;
        if (e is GroupEntity) { }
        else if (!annot || CurrentLayer != "Контур") e.Layer = CurrentLayer;
        FixLayer(e);
        BeforeModify?.Invoke();
        Doc.Entities.Add(e);
        Doc.SyncAssociativeDimensions();
        AfterModify?.Invoke();
    }

    static double Dot(Point p, Vector n) => p.X * n.X + p.Y * n.Y;

    DimensionEntity MakeDim(Point p1, Point p2, Point p3, DimOrient o)
    {
        var d = new DimensionEntity
        {
            P1 = p1,
            P2 = p2,
            P1Ref = RefForPoint(p1),
            P2Ref = RefForPoint(p2),
            Orientation = o,
        };
        if (o == DimOrient.Aligned && Geo.Dist(p1, p2) < 1e-9) { d.Offset = 10; return d; }
        d.SetLineThrough(p3);
        return d;
    }

    DimensionReference? RefForPoint(Point p)
    {
        foreach (var e in Doc.Entities.Leaves())
        {
            switch (e)
            {
                case LineEntity l:
                    if (Geo.Dist(p, l.P1) < 0.01) return new DimensionReference { EntityId = e.Id, Role = "start", Point = l.P1 };
                    if (Geo.Dist(p, l.P2) < 0.01) return new DimensionReference { EntityId = e.Id, Role = "end", Point = l.P2 };
                    break;
                case RectEntity r:
                    var c = r.Corners();
                    for (int i = 0; i < c.Count; i++)
                        if (Geo.Dist(p, c[i]) < 0.01) return new DimensionReference { EntityId = e.Id, Role = "point", Index = i, Point = c[i] };
                    break;
                case PolylineEntity q:
                    for (int i = 0; i < q.Points.Count; i++)
                        if (Geo.Dist(p, q.Points[i]) < 0.01) return new DimensionReference { EntityId = e.Id, Role = "point", Index = i, Point = q.Points[i] };
                    break;
                case CircleEntity ci:
                    if (Geo.Dist(p, ci.Center) < 0.01) return new DimensionReference { EntityId = e.Id, Role = "center", Point = ci.Center };
                    break;
                case ArcEntity a:
                    if (Geo.Dist(p, a.Center) < 0.01) return new DimensionReference { EntityId = e.Id, Role = "center", Point = a.Center };
                    break;
            }
        }
        return null;
    }

    DimBase? MakeRadial(Entity2D e, Point leader)
    {
        var (c, r) = e switch
        {
            CircleEntity ci => (ci.Center, ci.Radius),
            ArcEntity a => (a.Center, a.Radius),
            _ => (default(Point), 0.0),
        };
        if (r <= 0) return null;
        return Tool == Tool.DimDia
            ? new DiameterDimEntity { Center = c, Radius = r, Leader = leader, CircleRef = new DimensionReference { EntityId = e.Id, Role = "circle", Point = c } }
            : new RadiusDimEntity { Center = c, Radius = r, Leader = leader, CircleRef = new DimensionReference { EntityId = e.Id, Role = "circle", Point = c } };
    }

    static (Point A, Point B) SegOf(Entity2D e, Point w)
    {
        if (e is LineEntity l) return (l.P1, l.P2);
        var path = Edit2D.ToPath(e)!;
        int i = Edit2D.NearestSegment(path, w);
        return (path.A(i), path.B(i));
    }

    AngularDimEntity? MakeAngular(Point p, out string err)
    {
        err = "";
        var (a1, b1) = SegOf(picks[0].E, picks[0].P);
        var (a2, b2) = SegOf(picks[1].E, picks[1].P);
        var x = Curves.LineLine(a1, b1, a2, b2);
        if (x == null) { err = "линиите са успоредни."; return null; }
        var X = a1 + (b1 - a1) * x.Value.t;
        double r = Geo.Dist(X, p);
        if (r < 1e-6) { err = "щракнете встрани от върха."; return null; }
        double ac = Geo.AngleDeg(X, p);
        var d1 = Geo.Unit(b1 - a1); var d2 = Geo.Unit(b2 - a2);
        var rays = new List<(double Ang, Vector Dir, Point A, Point B)>
        {
            (Geo.AngleDeg(X, X + d1), d1, a1, b1), (Geo.AngleDeg(X, X - d1), -d1, a1, b1),
            (Geo.AngleDeg(X, X + d2), d2, a2, b2), (Geo.AngleDeg(X, X - d2), -d2, a2, b2),
        };
        var start = rays.OrderBy(q => Geo.NormDeg(ac - q.Ang)).First();
        var end = rays.OrderBy(q => Geo.NormDeg(q.Ang - ac)).First();
        Point Ext((double Ang, Vector Dir, Point A, Point B) q)
        {
            double t = Math.Max((q.A - X) * q.Dir, (q.B - X) * q.Dir);
            return X + q.Dir * Math.Max(0, t);
        }
        return new AngularDimEntity
        {
            Center = X, Radius = r, StartAngle = start.Ang, EndAngle = end.Ang,
            Ext1 = Ext(start), Ext2 = Ext(end),
            Target1 = new DimensionReference { EntityId = picks[0].E.Id, Role = "line", Index = SegIndex(picks[0].E, picks[0].P) },
            Target2 = new DimensionReference { EntityId = picks[1].E.Id, Role = "line", Index = SegIndex(picks[1].E, picks[1].P) },
        };
    }

    static int SegIndex(Entity2D e, Point w)
    {
        if (e is LineEntity) return 0;
        var path = Edit2D.ToPath(e);
        return path == null ? -1 : Edit2D.NearestSegment(path, w);
    }

    DimensionEntity MakeChained(Point p)
    {
        var prev = chainDim!;
        var d = new DimensionEntity { Orientation = prev.Orientation, TextHeight = prev.TextHeight, Layer = prev.Layer };
        double spacing = Math.Max(prev.TextHeight * 2.2, 7);
        if (Tool == Tool.DimBase)
        {
            d.P1 = chainBase; d.P2 = p;
            if (d.Orientation == DimOrient.Aligned) d.Offset = prev.Offset + (prev.Offset >= 0 ? spacing : -spacing);
            else
            {
                var n = d.N();
                double lp = prev.LineCoord(), mid = (Dot(prev.P1, n) + Dot(prev.P2, n)) / 2;
                double sg = lp >= mid ? 1 : -1;
                d.Offset = lp + sg * spacing - Dot(d.P1, n);
            }
        }
        else
        {
            d.P1 = chainLast; d.P2 = p;
            if (d.Orientation == DimOrient.Aligned) d.Offset = prev.Offset;
            else d.Offset = prev.LineCoord() - Dot(d.P1, d.N());
        }
        return d;
    }

    void UpdatePrompt(string? message = null)
    {
        if (message == null) DynReset();
        int n = clicks.Count;
        string F(double v) => Geo.F(v);
        Prompt = message ?? Tool switch
        {
            Tool.Line => n == 0 ? "ЛИНИЯ — първа точка:" : "ЛИНИЯ — следваща точка (дължина, @dx,dy, @d<ъгъл; Enter = край):",
            Tool.Polyline => n == 0 ? "ПОЛИЛИНИЯ — първа точка:" : "ПОЛИЛИНИЯ — следваща точка (C = затвори, Enter = край):",
            Tool.Rect => n == 0 ? "ПРАВОЪГЪЛНИК — първи ъгъл:" : "ПРАВОЪГЪЛНИК — срещуположен ъгъл (или @ширина,височина):",
            Tool.Circle => n == 0 ? "ОКРЪЖНОСТ — център:" : "ОКРЪЖНОСТ — радиус (число) или точка:",
            Tool.Arc => n switch { 0 => "ДЪГА — център:", 1 => "ДЪГА — начална точка:", _ => "ДЪГА — крайна точка (обратно на часовника):" },
            Tool.Dimension => n switch { 0 => "РАЗМЕР — първа точка:", 1 => "РАЗМЕР — втора точка:", _ => "РАЗМЕР — позиция на размерната линия:" },
            Tool.DimHor => n switch { 0 => "ХОРИЗОНТАЛЕН РАЗМЕР — първа точка:", 1 => "ХОРИЗОНТАЛЕН РАЗМЕР — втора точка:", _ => "ХОРИЗОНТАЛЕН РАЗМЕР — позиция на размерната линия:" },
            Tool.DimVer => n switch { 0 => "ВЕРТИКАЛЕН РАЗМЕР — първа точка:", 1 => "ВЕРТИКАЛЕН РАЗМЕР — втора точка:", _ => "ВЕРТИКАЛЕН РАЗМЕР — позиция на размерната линия:" },
            Tool.Text => "ТЕКСТ — точка на вмъкване:",
            Tool.Move => n == 0 ? "ПРЕМЕСТИ — базова точка:" : "ПРЕМЕСТИ — нова позиция:",
            Tool.Copy => n == 0 ? "КОПИРАЙ — базова точка:" : "КОПИРАЙ — позиция на копието (Enter = край):",
            Tool.Trim => "ОТРЕЖИ — щракнете върху частта за отрязване (режещи ръбове = всички обекти; Enter = край):",
            Tool.Extend => "УДЪЛЖИ — щракнете близо до края, който да се удължи до най-близкия обект (Enter = край):",
            Tool.Offset => picks.Count == 0
                ? $"ОТМЕСТВАНЕ на {F(OffsetDist)} мм (число = ново разстояние) — изберете линия, окръжност, дъга, правоъгълник или полилиния:"
                : "ОТМЕСТВАНЕ — щракнете от коя страна да е копието:",
            Tool.Fillet => filletPoly
                ? $"ЗАКРЪГЛЕНИЕ R{F(FilletR)} — изберете полилиния или правоъгълник (всички ъгли):"
                : picks.Count == 0
                    ? $"ЗАКРЪГЛЕНИЕ R{F(FilletR)} (число = нов радиус, P = всички ъгли на полилиния) — първа линия:"
                    : "ЗАКРЪГЛЕНИЕ — втора линия (страната на щракване остава):",
            Tool.Chamfer => filletPoly
                ? $"ФАСКА {F(ChamferD1)}×{F(ChamferD2)} — изберете полилиния или правоъгълник (всички ъгли):"
                : picks.Count == 0
                    ? $"ФАСКА {F(ChamferD1)}×{F(ChamferD2)} (число или d1,d2 = нови разстояния, P = всички ъгли) — първа линия:"
                    : "ФАСКА — втора линия:",
            Tool.Mirror => mirrorAsk ? "ОГЛЕДАЛНО — да се изтрие ли оригиналът? [Д = да / Н = не] <Н>:"
                : n == 0 ? "ОГЛЕДАЛНО — първа точка на огледалната линия:" : "ОГЛЕДАЛНО — втора точка на огледалната линия:",
            Tool.Rotate => n == 0 ? "ЗАВЪРТИ — базова точка:" : "ЗАВЪРТИ — ъгъл (число в градуси или посока с мишката):",
            Tool.Scale => n == 0 ? "МАЩАБИРАЙ — базова точка:" : "МАЩАБИРАЙ — коефициент (число, напр. 2 или 0.5; с мишката = разстояние):",
            Tool.Stretch => n switch
            {
                0 => "РАЗТЕГНИ — първи ъгъл на рамката (обхванете точките, които да се преместят):",
                1 => "РАЗТЕГНИ — втори ъгъл на рамката:",
                2 => "РАЗТЕГНИ — базова точка:",
                _ => "РАЗТЕГНИ — нова позиция (@dx,dy или дължина):",
            },
            Tool.ArrayCenter => $"КРЪГОВ МАСИВ ({PolarCount} бр. в {F(PolarFill)}°) — център на масива:",
            Tool.DimDia => picks.Count == 0 ? "РАЗМЕР Ø — изберете окръжност или дъга:" : "РАЗМЕР Ø — позиция на текста:",
            Tool.DimRad => picks.Count == 0 ? "РАЗМЕР R — изберете дъга или окръжност:" : "РАЗМЕР R — позиция на текста:",
            Tool.DimAng => picks.Count switch
            {
                0 => "ЪГЛОВ РАЗМЕР — първа линия:",
                1 => "ЪГЛОВ РАЗМЕР — втора линия:",
                _ => "ЪГЛОВ РАЗМЕР — позиция на дъгата (определя кой ъгъл се измерва):",
            },
            Tool.DimBase => chainDim == null ? "БАЗОВ РАЗМЕР — изберете размер (до изводната линия, която е база):" : "БАЗОВ РАЗМЕР — следваща точка (Enter = край):",
            Tool.DimCont => chainDim == null ? "ВЕРИЖЕН РАЗМЕР — изберете размер (до изводната линия, от която продължава):" : "ВЕРИЖЕН РАЗМЕР — следваща точка (Enter = край):",
            Tool.Roughness => "ГРАПАВОСТ — връх на знака (точка върху повърхността):",
            Tool.CenterMark => "ЦЕНТРАЛЕН МАРКЕР — щракнете върху окръжност или дъга (Enter = край):",
            Tool.InsertPart when PendingPlace != null => $"{PendingPart?.Name} — щракнете мястото на долния ляв ъгъл (Enter = вдясно от чертежа; Esc = отказ):",
            Tool.InsertPart => $"ДЕТАЙЛ {PendingPart?.Name} — точка на вмъкване (число = завъртане в °; Enter = край):",
            Tool.Balloon => n == 0
                ? $"ПОЗИЦИЯ № {BalloonNumber ?? NextBalloonNumber()} (въведете друг номер) — точка върху детайла:"
                : "ПОЗИЦИЯ — място на балончето:",
            Tool.Hatch => $"ЩРИХОВКА (ъгъл {F(HatchAngle)}°, стъпка {F(HatchStep)}; число = нова стъпка) — щракнете вътре в затворен контур (Enter = край):",
            _ => "Команда (L, PL, REC, C, A, DIM, T, M, CO, TR, EX, O, F, CHA, MI, RO, SC, AR, S, X, G, H, PART, POS, BOM, LA, DXFIN, RECENT, E, J, Z, F1 = помощ):",
        };
        if (message == null && Mode() != DynMode.None && DynLabels().Length > 1)
            Prompt += "   [числа до курсора: Tab = следващо поле, Enter = приеми]";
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

    static SnapMode ModeOf(SnapKind k) => k switch
    {
        SnapKind.Endpoint => SnapMode.Endpoint, SnapKind.Midpoint => SnapMode.Midpoint, SnapKind.Center => SnapMode.Center,
        SnapKind.Quadrant => SnapMode.Quadrant, SnapKind.Intersection => SnapMode.Intersection,
        SnapKind.Perpendicular => SnapMode.Perpendicular, SnapKind.Tangent => SnapMode.Tangent,
        SnapKind.Nearest => SnapMode.Nearest, SnapKind.Extension => SnapMode.Extension, _ => SnapMode.None,
    };

    bool On(SnapMode m) => (SnapModes & m) != 0;

    SnapPoint? FindSnap(Point screen, Point w)
    {
        const double R = 12;
        double tolW = R / Vt.Scale;
        SnapPoint? best = null;
        double bd = R;
        void Consider(Point p, SnapKind k)
        {
            double d = (Vt.ToScreen(p) - screen).Length;
            if (d < bd) { bd = d; best = new SnapPoint(p, k); }
        }

        var near = new List<Entity2D>();
        foreach (var e in Doc.Entities)
        {
            if (!Doc.Shown(e) || e is HatchEntity) continue;
            foreach (var sp in e.Snaps())
                if (On(ModeOf(sp.Kind))) Consider(sp.P, sp.Kind);
            if (e.Distance(w) <= tolW) near.Add(e);
            // „Улавяне“ на край на линия за привличане по удължение
            if (On(SnapMode.Extension) && e is LineEntity l)
            {
                if ((Vt.ToScreen(l.P2) - screen).Length < 8) Acquire(l.P1, l.P2);
                else if ((Vt.ToScreen(l.P1) - screen).Length < 8) Acquire(l.P2, l.P1);
            }
        }
        if (Tool == Tool.Polyline && clicks.Count >= 3 && (Vt.ToScreen(clicks[0]) - screen).Length < bd)
            best = new SnapPoint(clicks[0], SnapKind.Endpoint);

        var pieces = near.Select(Curves.Pieces).ToList();
        if (On(SnapMode.Intersection))
            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 1; j < pieces.Count; j++)
                    foreach (var p in pieces[i])
                        foreach (var q in pieces[j])
                            foreach (var x in Curves.Intersect(p, q)) Consider(x, SnapKind.Intersection);

        Point? from = clicks.Count > 0 ? clicks[^1] : null;
        if (from is Point f)
        {
            foreach (var pl in pieces)
                foreach (var p in pl)
                {
                    if (On(SnapMode.Perpendicular))
                        foreach (var x in Curves.PerpendicularFeet(f, p))
                            if (Geo.Dist(x, f) > 1e-9) Consider(x, SnapKind.Perpendicular);
                    if (On(SnapMode.Tangent) && p is ArcPiece a)
                        foreach (var x in Curves.TangentPoints(f, a)) Consider(x, SnapKind.Tangent);
                }
        }
        if (best != null) return best;

        if (On(SnapMode.Extension))
        {
            double eb = 8;
            foreach (var (a, b) in acquired)
            {
                var ab = b - a;
                double l2 = ab.LengthSquared;
                if (l2 < 1e-18) continue;
                double t = ((w - a) * ab) / l2;
                if (t <= 1) continue;
                var q = a + ab * t;
                double d = (Vt.ToScreen(q) - screen).Length;
                if (d < eb) { eb = d; best = new SnapPoint(q, SnapKind.Extension); extGuide = (b, q); }
            }
            if (best != null) return best;
        }

        if (On(SnapMode.Nearest))
            foreach (var pl in pieces)
                foreach (var p in pl) Consider(p.Nearest(w), SnapKind.Nearest);
        return best;
    }

    void Acquire(Point a, Point b)
    {
        if (acquired.Any(x => Geo.Dist(x.B, b) < 1e-9 && Geo.Dist(x.A, a) < 1e-9)) return;
        acquired.Add((a, b));
        if (acquired.Count > 3) acquired.RemoveAt(0);
    }

    void UpdateCursor(Point screen)
    {
        mouseScreen = screen;
        var w = Vt.ToWorld(screen);
        snap = null;
        extGuide = null;
        bool pick = IsPickStage();
        hover = pick && Tool != Tool.Select ? HitTest(screen, PickFilter) : null;
        if (OSnap && Tool != Tool.Select && !pick && !mirrorAsk) snap = FindSnap(screen, w);
        if (snap is SnapPoint s) { cursor = s.P; return; }
        if (GridSnap)
        {
            double g = GridSpacing();
            w = new Point(Math.Round(w.X / g) * g, Math.Round(w.Y / g) * g);
        }
        if (Ortho && clicks.Count > 0 && Tool != Tool.Select && !(Tool == Tool.Stretch && clicks.Count == 1))
        {
            var l = clicks[^1];
            var dv = w - l;
            w = Math.Abs(dv.X) >= Math.Abs(dv.Y) ? new Point(w.X, l.Y) : new Point(l.X, w.Y);
        }
        cursor = w;
    }

    Entity2D? HitTest(Point screen, Func<Entity2D, bool>? filter = null)
    {
        var w = Vt.ToWorld(screen);
        double tol = 6 / Vt.Scale;
        Entity2D? best = null;
        double bd = tol;
        foreach (var e in Doc.Entities)
        {
            if (!Doc.Editable(e)) continue;
            if (filter != null && !filter(e)) continue;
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
        if (e.ChangedButton == MouseButton.Right)
        {
            // 0.50: без започната команда — меню според избраното (като в AutoCAD); иначе десният бутон е Enter
            if (Tool == Tool.Select && clicks.Count == 0 && picks.Count == 0 && !mirrorAsk && !filletPoly && ContextRequested != null)
            {
                if (!Doc.Entities.Any(x => x.Selected) && HitTest(sp) is Entity2D hit) { hit.Selected = true; SelectionChanged?.Invoke(); InvalidateVisual(); }
                ContextRequested();
            }
            else EnterOrRightClick();
            e.Handled = true;
            return;
        }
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
        else if (mirrorAsk) { }
        else if (IsPickStage()) HandlePick(Vt.ToWorld(sp), HitTest(sp, PickFilter));
        else AddPoint(Effective);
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
                    if (!Doc.Editable(en)) continue;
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
        foreach (var top in Doc.Entities)
        {
            bool hl = top.Selected || picks.Any(p => ReferenceEquals(p.E, top));
            foreach (var e in top is GroupEntity g ? g.Children.Leaves() : new[] { top })
            {
                var layer = Doc.GetLayer(e.Layer);
                if (!layer.Visible) continue;
                if (!cache.TryGetValue(layer.Name, out var pb))
                {
                    var br = BrushFrom(layer.Color);
                    pb = (PenFor(layer, br), br);
                    cache[layer.Name] = pb;
                }
                var rc = hl
                    ? new RenderCtx(Vt, PenFor(layer, SelBrush, 1), SelBrush, dip)
                    : new RenderCtx(Vt, pb.pen, pb.brush, dip);
                if (layer.Locked) dc.PushOpacity(0.45);
                e.Render(dc, rc);
                if (layer.Locked) dc.Pop();
            }
        }

        if (hover != null && Doc.Entities.Contains(hover))
            hover.Render(dc, new RenderCtx(Vt, HoverPen, HoverPen.Brush, dip));

        var prc = new RenderCtx(Vt, PreviewPen, PreviewPen.Brush, dip);
        foreach (var pe in BuildPreview())
            if (pe != null) pe.Render(dc, prc);

        if (windowSel && (selEnd - selStart).Length > 3)
        {
            bool crossing = selEnd.X < selStart.X;
            var fill = new SolidColorBrush(crossing ? Color.FromArgb(30, 0x16, 0xA3, 0x4A) : Color.FromArgb(30, 0x25, 0x63, 0xEB));
            var pen = new Pen(new SolidColorBrush(crossing ? Color.FromRgb(0x16, 0xA3, 0x4A) : Color.FromRgb(0x25, 0x63, 0xEB)), 1);
            if (crossing) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            dc.DrawRectangle(fill, pen, new Rect(selStart, selEnd));
        }

        if (extGuide is { } eg) dc.DrawLine(GuidePen, Vt.ToScreen(eg.From), Vt.ToScreen(eg.To));
        if (snap is SnapPoint s) DrawSnapMarker(dc, Vt.ToScreen(s.P), s.Kind);

        // 0.76: проблемите за лазер — червени кръгчета с постоянен размер на екрана
        foreach (var ip in IssueMarks)
        {
            var sp = Vt.ToScreen(ip);
            dc.DrawEllipse(IssueFill, IssuePen, sp, 9, 9);
            dc.DrawEllipse(null, IssuePen, sp, 2, 2);
        }

        if (hasMouse)
        {
            var m = mouseScreen;
            dc.DrawLine(CrossPen, new Point(0, m.Y), new Point(w, m.Y));
            dc.DrawLine(CrossPen, new Point(m.X, 0), new Point(m.X, h));
            if (Tool == Tool.Select || IsPickStage()) dc.DrawRectangle(null, CrossPen, new Rect(m.X - 5, m.Y - 5, 10, 10));
            DrawDynFields(dc, dip);
        }
    }

    static readonly Brush DynBg = Freeze(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)));
    static readonly Pen DynBorder = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1))), 1));
    static readonly Pen DynActivePen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))), 1.6));
    static readonly Brush DynLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)));
    static readonly Brush DynTypedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)));
    static readonly Brush DynLiveBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)));

    void DrawDynFields(DrawingContext dc, double dip)
    {
        var labels = DynLabels();
        if (labels.Length == 0) return;
        var cur = DynCurrent(cursor);
        var tf = new Typeface("Segoe UI");
        var tfMono = new Typeface("Consolas");
        double x = mouseScreen.X + 18, y = mouseScreen.Y + 20;
        const double boxW = 78, boxH = 20, gap = 6;
        double totalW = labels.Sum(l => new FormattedText(l, Geo.Inv, FlowDirection.LeftToRight, tf, 11, DynLabelBrush, dip).Width + 4 + boxW + gap);
        if (x + totalW > ActualWidth) x = Math.Max(4, mouseScreen.X - 18 - totalW);
        if (y + boxH > ActualHeight) y = mouseScreen.Y - 20 - boxH;

        for (int i = 0; i < labels.Length; i++)
        {
            var lbl = new FormattedText(labels[i], Geo.Inv, FlowDirection.LeftToRight, tf, 11, DynLabelBrush, dip);
            dc.DrawText(lbl, new Point(x, y + (boxH - lbl.Height) / 2));
            x += lbl.Width + 4;
            var box = new Rect(x, y, boxW, boxH);
            bool typed = dynText[i].Length > 0;
            dc.DrawRoundedRectangle(DynBg, i == dynActive ? DynActivePen : DynBorder, box, 3, 3);
            string val = typed ? dynText[i] : (i < cur.Length ? Geo.F(Math.Round(cur[i], 3)) : "");
            var ft = new FormattedText(val + (typed && i == dynActive ? "|" : ""), Geo.Inv, FlowDirection.LeftToRight,
                tfMono, 12, typed ? DynTypedBrush : DynLiveBrush, dip);
            if (typed) ft.SetFontWeight(FontWeights.SemiBold);
            dc.DrawText(ft, new Point(x + 5, y + (boxH - ft.Height) / 2));
            if (typed && i != dynActive)
            {
                var lk = new FormattedText("✓", Geo.Inv, FlowDirection.LeftToRight, tf, 11, DynActivePen.Brush, dip);
                dc.DrawText(lk, new Point(box.Right - lk.Width - 4, y + (boxH - lk.Height) / 2));
            }
            x += boxW + gap;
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
        void L(double x1, double y1, double x2, double y2) => dc.DrawLine(SnapPen, new Point(p.X + x1, p.Y + y1), new Point(p.X + x2, p.Y + y2));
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
            case SnapKind.Intersection:
                L(-r, -r, r, r); L(-r, r, r, -r);
                break;
            case SnapKind.Perpendicular:
                L(-r, r, r, r); L(-r, -r, -r, r); L(-r, 0, 0, 0); L(0, 0, 0, r);
                break;
            case SnapKind.Tangent:
                dc.DrawEllipse(null, SnapPen, new Point(p.X, p.Y + 1), r * 0.75, r * 0.75);
                L(-r, -r + 1.5, r, -r + 1.5);
                break;
            case SnapKind.Nearest:
                DrawPoly(dc, new[] { new Point(p.X - r, p.Y - r), new Point(p.X + r, p.Y - r), new Point(p.X - r, p.Y + r), new Point(p.X + r, p.Y + r) });
                break;
            case SnapKind.Extension:
                L(-r, 0, r, 0); L(0, -r, 0, r);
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

    IEnumerable<Entity2D?> BuildPreview()
    {
        var c = Effective;
        switch (Tool)
        {
            case Tool.Offset when picks.Count == 1 && hasMouse:
                yield return Edit2D.Offset(picks[0].E, OffsetDist, cursor);
                yield break;
            case Tool.DimDia or Tool.DimRad when picks.Count == 1 && hasMouse:
                yield return MakeRadial(picks[0].E, c);
                yield break;
            case Tool.DimAng when picks.Count == 2 && hasMouse:
                yield return MakeAngular(c, out _);
                yield break;
            case Tool.DimBase or Tool.DimCont when chainDim != null && hasMouse:
                yield return MakeChained(c);
                yield break;
            case Tool.Roughness when hasMouse:
                yield return new RoughnessEntity { Position = c, Text = RoughText };
                yield break;
            case Tool.InsertPart when hasMouse && PendingPart != null:
            {
                var g = CadDocument.Clone(PendingPart);
                g.Translate(c - new Point(0, 0));
                yield return g;
                yield break;
            }
            case Tool.Balloon when clicks.Count == 1 && hasMouse:
                yield return new BalloonEntity { Number = BalloonNumber ?? NextBalloonNumber(), Target = clicks[0], Position = c };
                yield break;
            case Tool.ArrayCenter when hasMouse:
                foreach (var e in Edit2D.PolarArray(Selected(), c, PolarCount, PolarFill, PolarRotate)) yield return e;
                yield break;
            case Tool.Mirror when mirrorAsk:
                foreach (var e in Selected()) yield return Edit2D.Transformed(e, Geo.MirrorMatrix(clicks[0], clicks[1]));
                yield return new LineEntity { P1 = clicks[0], P2 = clicks[1] };
                yield break;
        }
        if (clicks.Count == 0) yield break;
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
            case Tool.DimHor:
            case Tool.DimVer:
                if (clicks.Count == 1) yield return new LineEntity { P1 = c0, P2 = c };
                else yield return MakeDim(c0, clicks[1], c, Orient());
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
            case Tool.Mirror:
                if (Geo.Dist(c0, c) > 1e-9)
                    foreach (var e in Selected()) yield return Edit2D.Transformed(e, Geo.MirrorMatrix(c0, c));
                yield return new LineEntity { P1 = c0, P2 = c };
                break;
            case Tool.Rotate:
                if (Geo.Dist(c0, c) > 1e-9)
                {
                    var m = Edit2D.RotateAt(c0, Geo.AngleDeg(c0, c));
                    foreach (var e in Selected()) yield return Edit2D.Transformed(e, m);
                }
                yield return new LineEntity { P1 = c0, P2 = c };
                break;
            case Tool.Scale:
                double f = Geo.Dist(c0, c);
                if (f > 1e-6)
                {
                    var m = Edit2D.ScaleAt(c0, f);
                    foreach (var e in Selected()) yield return Edit2D.Transformed(e, m);
                }
                yield return new LineEntity { P1 = c0, P2 = c };
                break;
            case Tool.Stretch:
                if (clicks.Count == 1) { yield return new RectEntity { P1 = c0, P2 = c }; break; }
                yield return new RectEntity { P1 = c0, P2 = clicks[1] };
                if (clicks.Count == 3)
                {
                    var sv = c - clicks[2];
                    var win = StretchWindow();
                    foreach (var e in Doc.Entities)
                        if (Doc.Editable(e)) yield return Edit2D.Stretch(e, win, sv);
                    yield return new LineEntity { P1 = clicks[2], P2 = c };
                }
                break;
        }
    }
}
