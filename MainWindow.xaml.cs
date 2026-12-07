using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using RadoCAD.IO;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

public partial class MainWindow : Window
{
    CadDocument doc = new();
    readonly UndoStack undo = new();
    readonly Viewer3D viewer;
    string? filePath;
    bool dirty;
    Solid3D? sel3D;
    readonly ElementPanel elementPanel;

    static readonly Brush ActiveToolBrush = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE));

    public MainWindow()
    {
        InitializeComponent();
        viewer = new Viewer3D(Viewport, View3DHost);
        viewer.SelectionChanged += s => { sel3D = s; RefreshProps(); };

        Canvas2D.BeforeModify += () => undo.Push(doc);
        Canvas2D.AfterModify += () => { MarkDirty(); Canvas2D.InvalidateVisual(); };
        Canvas2D.SelectionChanged += RefreshProps;
        Canvas2D.StatusChanged += UpdateStatus;
        Canvas2D.AskText = (title, label, def) => ParamDialog.AskText(this, title, label, def);

        elementPanel = new ElementPanel(ElementHost);
        elementPanel.Create += (ents, solid) =>
        {
            if (ents.Count > 0)
            {
                Tabs.SelectedIndex = 0;
                Canvas2D.AddEntities(ents);
            }
            if (solid != null)
            {
                undo.Push(doc);
                doc.Solids.Add(solid);
                foreach (var s in doc.Solids) s.Selected = s == solid;
                sel3D = solid;
                MarkDirty();
                viewer.Rebuild();
                viewer.Fit();
                if (ents.Count == 0) { Tabs.SelectedIndex = 1; RefreshProps(); }
            }
            Canvas2D.ShowMessage(ents.Count > 0 && solid != null
                ? $"Начертано в 2D ({ents.Count} обекта) и добавено 3D тяло „{solid.Name}“ — вижте раздел „3D Модел“."
                : solid != null ? $"Добавено 3D тяло „{solid.Name}“."
                : ents.Count == 1 ? $"Начертан елемент: {ents[0].Kind()}." : $"Начертани обекти: {ents.Count}.");
        };

        PreviewKeyDown += Window_PreviewKeyDown;
        PreviewTextInput += Window_PreviewTextInput;
        Closing += Window_Closing;
        Loaded += (_, _) =>
        {
            Canvas2D.Focus();
            UpdateStatus();
            // Файл, подаден от командния ред (напр. двоен клик върху .rcad)
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && System.IO.File.Exists(args[1])) OpenPath(args[1]);
        };

        BuildSnapMenu(SnapMenu.Items, SnapMenu);
        var ctx = new ContextMenu();
        BuildSnapMenu(ctx.Items, ctx);
        OSnapBtn.ContextMenu = ctx;

        SetDoc(new CadDocument());
    }

    // ───────────────────────── Привличане (меню с отметки) ─────────────────────────

    static readonly (SnapMode Mode, string Name)[] SnapNames =
    {
        (SnapMode.Endpoint, "□  Крайна точка"), (SnapMode.Midpoint, "△  Среда"), (SnapMode.Center, "○  Център"),
        (SnapMode.Quadrant, "◇  Квадрант"), (SnapMode.Intersection, "✕  Пресичане"), (SnapMode.Perpendicular, "⊥  Перпендикуляр"),
        (SnapMode.Tangent, "◯  Допирателна"), (SnapMode.Nearest, "⧗  Най-близка точка"), (SnapMode.Extension, "┄  Удължение (задръжте над края на линия)"),
    };

    void BuildSnapMenu(ItemCollection items, FrameworkElement owner)
    {
        var master = new MenuItem { Header = "Привличане включено", InputGestureText = "F3", IsCheckable = true };
        master.Click += (_, _) => { Canvas2D.OSnap = master.IsChecked; UpdateStatus(); };
        items.Add(master);
        items.Add(new Separator());
        var modeItems = new List<(MenuItem Item, SnapMode Mode)>();
        foreach (var (mode, name) in SnapNames)
        {
            var mi = new MenuItem { Header = name, IsCheckable = true, StaysOpenOnClick = true };
            var m = mode;
            mi.Click += (_, _) =>
            {
                Canvas2D.SnapModes = mi.IsChecked ? Canvas2D.SnapModes | m : Canvas2D.SnapModes & ~m;
                if (mi.IsChecked) { Canvas2D.OSnap = true; master.IsChecked = true; }
                UpdateStatus();
            };
            items.Add(mi);
            modeItems.Add((mi, mode));
        }
        items.Add(new Separator());
        var all = new MenuItem { Header = "Включи всички" };
        all.Click += (_, _) => { Canvas2D.SnapModes = SnapNames.Aggregate(SnapMode.None, (a, x) => a | x.Mode); Canvas2D.OSnap = true; UpdateStatus(); };
        var def = new MenuItem { Header = "По подразбиране (без „Най-близка“)" };
        def.Click += (_, _) => { Canvas2D.SnapModes = SnapMode.Default; Canvas2D.OSnap = true; UpdateStatus(); };
        items.Add(all);
        items.Add(def);
        void Sync()
        {
            master.IsChecked = Canvas2D.OSnap;
            foreach (var (mi, m) in modeItems) mi.IsChecked = (Canvas2D.SnapModes & m) != 0;
        }
        if (owner is MenuItem om) om.SubmenuOpened += (_, _) => Sync();
        if (owner is ContextMenu cm) cm.Opened += (_, _) => Sync();
    }

    // ───────────────────────── Документ ─────────────────────────

    void SetDoc(CadDocument d)
    {
        doc = d;
        Canvas2D.Doc = d;
        viewer.Doc = d;
        sel3D = d.Solids.FirstOrDefault(s => s.Selected);
        viewer.Rebuild();
        RebuildLayers();
        RefreshProps();
        Canvas2D.InvalidateVisual();
        UpdateTitle();
    }

    void MarkDirty() { dirty = true; UpdateTitle(); }

    void UpdateTitle()
        => Title = $"RadoCAD — {(filePath == null ? "Без име" : System.IO.Path.GetFileName(filePath))}{(dirty ? " *" : "")}";

    void RebuildLayers()
    {
        var names = doc.Layers.Select(l => l.Name).ToList();
        LayerCombo.ItemsSource = names;
        LayerCombo.SelectedItem = names.Contains(Canvas2D.CurrentLayer) ? Canvas2D.CurrentLayer : names.FirstOrDefault();

        LayersPanel.Children.Clear();
        foreach (var l in doc.Layers)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var cb = new CheckBox { IsChecked = l.Visible, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Видим" };
            var layer = l;
            cb.Click += (_, _) => { layer.Visible = cb.IsChecked == true; Canvas2D.InvalidateVisual(); };
            Brush swatch;
            try { swatch = new SolidColorBrush((Color)ColorConverter.ConvertFromString(l.Color)); }
            catch { swatch = Brushes.Black; }
            row.Children.Add(cb);
            row.Children.Add(new Rectangle { Width = 14, Height = 14, Fill = swatch, Margin = new Thickness(6, 0, 6, 0), RadiusX = 2, RadiusY = 2 });
            string lt = l.LineType switch { "center" => "осова", "dashed" => "прекъсната", _ => "плътна" };
            row.Children.Add(new TextBlock { Text = $"{l.Name}  ", VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = lt, Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            LayersPanel.Children.Add(row);
        }
    }

    void RefreshProps()
    {
        object? obj = null;
        string? msg = null;
        if (Tabs.SelectedIndex == 0)
        {
            var sel = Canvas2D.Selected();
            if (sel.Count == 1) obj = sel[0];
            else if (sel.Count > 1) msg = $"Избрани обекти: {sel.Count}";
        }
        else
        {
            int n = doc.Solids.Count(s => s.Selected);
            if (n > 1) msg = $"Избрани тела: {n}\nНатиснете „∪ Слей телата“, за да ги слеете в едно.";
            else
            {
                obj = sel3D;
                if (obj == null) msg = "Кликнете върху тяло в 3D изгледа.\nCtrl+клик избира няколко тела.";
            }
        }
        PropertyPanel.Show(PropsPanel, obj, msg, doc.Layers.Select(l => l.Name).ToList(),
            before: () => undo.Push(doc),
            after: () => { MarkDirty(); Canvas2D.InvalidateVisual(); viewer.Rebuild(); });
    }

    void UpdateStatus()
    {
        PromptText.Text = Canvas2D.Prompt;
        var c = Canvas2D.CursorWorld;
        CoordText.Text = $"X: {Geo.F(c.X),10}   Y: {Geo.F(c.Y),10}   Мащаб: {Geo.F(Canvas2D.Vt.Scale)} px/мм";
        OSnapBtn.IsChecked = Canvas2D.OSnap;
        OrthoBtn.IsChecked = Canvas2D.Ortho;
        GridBtn.IsChecked = Canvas2D.GridSnap;
        DynBtn.IsChecked = Canvas2D.DynInput;
        foreach (var row in Tools2D.Children.OfType<Panel>())
            foreach (var b in row.Children.OfType<Button>())
                if (b.Tag is string tag && Enum.TryParse<Tool>(tag, out var t))
                    b.Background = t == Canvas2D.Tool ? ActiveToolBrush : Brushes.White;
    }

    // ───────────────────────── Клавиатура и команден ред ─────────────────────────

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var focused = Keyboard.FocusedElement as TextBox;
        bool inCmd = focused == CmdBox;
        bool inOther = focused != null && !inCmd;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z when !inOther: Undo(); e.Handled = true; break;
                case Key.Y when !inOther: Redo(); e.Handled = true; break;
                case Key.S: Save(); e.Handled = true; break;
                case Key.O: Open(); e.Handled = true; break;
                case Key.N: NewDoc(); e.Handled = true; break;
                case Key.P: OpenPrint(); e.Handled = true; break;
                case Key.A when !inOther && !(inCmd && CmdBox.Text.Length > 0): Canvas2D.SelectAll(); e.Handled = true; break;
            }
            return;
        }
        switch (e.Key)
        {
            case Key.F1: Help_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.F3: Canvas2D.OSnap = !Canvas2D.OSnap; UpdateStatus(); e.Handled = true; break;
            case Key.F8: Canvas2D.Ortho = !Canvas2D.Ortho; UpdateStatus(); e.Handled = true; break;
            case Key.F9: Canvas2D.GridSnap = !Canvas2D.GridSnap; UpdateStatus(); e.Handled = true; break;
            case Key.F12: Canvas2D.DynInput = !Canvas2D.DynInput; Canvas2D.InvalidateVisual(); UpdateStatus(); e.Handled = true; break;
            case Key.Tab or Key.Back when Canvas2D.IsKeyboardFocused && Tabs.SelectedIndex == 0:
                if (Canvas2D.DynKey(e.Key, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) e.Handled = true;
                break;
            case Key.Escape when !inOther:
                CmdBox.Clear();
                if (Tabs.SelectedIndex == 0) { if (!Canvas2D.DynClear()) Canvas2D.Cancel(); }
                else viewer.Select(null);
                e.Handled = true;
                break;
            case Key.Delete when !inOther && !(inCmd && CmdBox.Text.Length > 0):
                DeleteSelected();
                e.Handled = true;
                break;
            case Key.Enter when !inOther && !inCmd && Tabs.SelectedIndex == 0:
                if (!Canvas2D.DynAccept()) Canvas2D.EnterOrRightClick();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Като в AutoCAD: пишете директно — текстът отива в командния ред.</summary>
    void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Tabs.SelectedIndex != 0 || string.IsNullOrEmpty(e.Text)) return;
        if (e.Text == " ") { if (!Canvas2D.DynAccept()) Canvas2D.EnterOrRightClick(); e.Handled = true; return; }
        if (char.IsControl(e.Text[0])) return;
        // Числа отиват в полетата до курсора (динамично въвеждане), ако командният ред е празен
        if (CmdBox.Text.Length == 0 && Canvas2D.DynType(e.Text)) { e.Handled = true; return; }
        CmdBox.Focus();
        CmdBox.Text += e.Text;
        CmdBox.CaretIndex = CmdBox.Text.Length;
        e.Handled = true;
    }

    void CmdBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.Space)
        {
            ExecuteCommand(CmdBox.Text);
            e.Handled = true;
        }
    }

    void ExecuteCommand(string raw)
    {
        var s = raw.Trim();
        CmdBox.Clear();
        if (s.Length == 0) { Canvas2D.EnterOrRightClick(); return; }
        if (Tabs.SelectedIndex == 0 && Canvas2D.ApplyInput(s)) { Canvas2D.Focus(); return; }

        void T(Tool t) { Tabs.SelectedIndex = 0; StartTool(t); Canvas2D.Focus(); }

        switch (s.ToUpperInvariant())
        {
            case "L": case "LINE": case "Л": T(Tool.Line); break;
            case "PL": case "PLINE": case "ПЛ": T(Tool.Polyline); break;
            case "REC": case "RECT": case "RECTANG": case "ПР": T(Tool.Rect); break;
            case "C": case "С": case "CIRCLE": case "О":
                if (Canvas2D.Tool == Tool.Polyline) Canvas2D.ClosePolyline(); else T(Tool.Circle);
                break;
            case "CLOSE": case "З": Canvas2D.ClosePolyline(); break;
            case "A": case "А": case "ARC": case "Д": T(Tool.Arc); break;
            case "DIM": case "DAL": case "DIMALIGNED": case "Р": T(Tool.Dimension); break;
            case "DIMHOR": case "DHO": case "DLI": T(Tool.DimHor); break;
            case "DIMVER": case "DVE": T(Tool.DimVer); break;
            case "DIMDIA": case "DDI": case "DIMDIAMETER": T(Tool.DimDia); break;
            case "DIMRAD": case "DRA": case "DIMRADIUS": T(Tool.DimRad); break;
            case "DIMANG": case "DAN": case "DIMANGULAR": T(Tool.DimAng); break;
            case "DIMBASE": case "DBA": case "DIMBASELINE": T(Tool.DimBase); break;
            case "DIMCONT": case "DCO": case "DIMCONTINUE": T(Tool.DimCont); break;
            case "ROUGH": case "RA": case "ГРАПАВОСТ": T(Tool.Roughness); break;
            case "CENTERMARK": case "CM": case "DCE": T(Tool.CenterMark); break;
            case "H": case "HATCH": case "BH": case "ЩРИХОВКА": T(Tool.Hatch); break;
            case "TR": case "TRIM": case "ОТРЕЖИ": T(Tool.Trim); break;
            case "EX": case "EXTEND": case "УДЪЛЖИ": T(Tool.Extend); break;
            case "O": case "OFFSET": case "ОТМЕСТИ": T(Tool.Offset); break;
            case "F": case "FILLET": case "ЗАКРЪГЛИ": T(Tool.Fillet); break;
            case "CHA": case "CHAMFER": case "ФАСКА": T(Tool.Chamfer); break;
            case "MI": case "MIRROR": case "ОГЛЕДАЛНО": T(Tool.Mirror); break;
            case "RO": case "ROTATE": case "ЗАВЪРТИ": T(Tool.Rotate); break;
            case "SC": case "SCALE": case "МАЩАБ": T(Tool.Scale); break;
            case "S": case "STRETCH": case "РАЗТЕГНИ": T(Tool.Stretch); break;
            case "AR": case "ARRAY": case "МАСИВ": ArrayCmd(); break;
            case "X": case "EXPLODE": case "РАЗБИЙ": ExplodeCmd(); break;
            case "T": case "Т": case "TEXT": case "DT": T(Tool.Text); break;
            case "M": case "М": case "MOVE": T(Tool.Move); break;
            case "CO": case "CP": case "COPY": case "К": T(Tool.Copy); break;
            case "E": case "Е": case "ERASE": case "И": DeleteSelected(); break;
            case "U": case "UNDO": Undo(); break;
            case "REDO": Redo(); break;
            case "Z": case "ZE": case "ZOOM": Canvas2D.ZoomExtents(); break;
            case "EXT": case "EXTRUDE": case "ЕКС": Extrude(); break;
            case "REV": case "REVOLVE": Revolve(); break;
            case "J": case "JOIN": case "СЛЕЙ": case "СЛ": Join(); break;
            case "UNI": case "UNION": case "ОБЕДИНИ": Union(); break;
            case "SU": case "SUBTRACT": case "ИЗВАДИ": Boolean3D(Csg.Op.Subtract); break;
            case "IN": case "INTERSECT": case "СЕЧЕНИЕ": Boolean3D(Csg.Op.Intersect); break;
            case "PLATE": case "ПЛОЧА": ShowPlate(); break;
            case "PRINT": case "PLOT": case "ПЕЧАТ": OpenPrint(); break;
            case "VIEWS": case "VIEWBASE": case "ИЗГЛЕДИ": GenerateViews(); break;
            case "BOX": AddBox_Click(this, new RoutedEventArgs()); break;
            case "CYL": case "CYLINDER": AddCylinder_Click(this, new RoutedEventArgs()); break;
            case "CONE": AddCone_Click(this, new RoutedEventArgs()); break;
            case "SPHERE": AddSphere_Click(this, new RoutedEventArgs()); break;
            default: Canvas2D.ShowMessage($"Непозната команда: „{s}“. F1 = помощ."); break;
        }
    }

    // ───────────────────────── 2D ─────────────────────────

    void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<Tool>(tag, out var t)) StartTool(t);
        Canvas2D.Focus();
    }

    /// <summary>Стартира инструмент; някои първо питат за параметри.</summary>
    void StartTool(Tool t)
    {
        if (t == Tool.Hatch)
        {
            var v = ParamDialog.AskNumbers(this, "Щриховка", ("Ъгъл на линиите (°)", Canvas2D.HatchAngle), ("Стъпка (мм)", Canvas2D.HatchStep));
            if (v == null) return;
            if (v[1] <= 0) { MessageBox.Show(this, "Стъпката трябва да е положителна.", "Щриховка"); return; }
            Canvas2D.HatchAngle = v[0];
            Canvas2D.HatchStep = v[1];
            int n = Canvas2D.HatchSelected();
            if (n > 0) { Canvas2D.ShowMessage($"Щриховани избрани контури: {n}. Ъгъл и стъпка се сменят от „Свойства“."); return; }
        }
        Canvas2D.SetTool(t);
    }

    void ArrayCmd()
    {
        Tabs.SelectedIndex = 0;
        if (Canvas2D.Selected().Count == 0) { Canvas2D.ShowMessage("МАСИВ — първо изберете обекти, после „Масив“ (AR)."); return; }
        var dlg = new ArrayDialog(false, Canvas2D.PolarCount, Canvas2D.PolarFill) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        if (dlg.IsPolar)
        {
            Canvas2D.PolarCount = dlg.Count;
            Canvas2D.PolarFill = dlg.Fill;
            Canvas2D.PolarRotate = dlg.RotateItems;
            Canvas2D.SetTool(Tool.ArrayCenter);
        }
        else
        {
            int n = Canvas2D.RectArraySelected(dlg.Rows, dlg.Cols, dlg.Dx, dlg.Dy);
            Canvas2D.ShowMessage($"Правоъгълен масив {dlg.Rows}×{dlg.Cols}: добавени {n} обекта.");
        }
        Canvas2D.Focus();
    }

    void ExplodeCmd()
    {
        Tabs.SelectedIndex = 0;
        int n = Canvas2D.ExplodeSelected();
        Canvas2D.ShowMessage(n == 0 ? "РАЗБИЙ — изберете правоъгълници или полилинии." : $"Разбити обекти: {n} (вече са отделни линии).");
    }

    void Array_Click(object sender, RoutedEventArgs e) => ArrayCmd();
    void Explode_Click(object sender, RoutedEventArgs e) => ExplodeCmd();
    void Subtract_Click(object sender, RoutedEventArgs e) => Boolean3D(Csg.Op.Subtract);
    void Intersect_Click(object sender, RoutedEventArgs e) => Boolean3D(Csg.Op.Intersect);

    void Toggle_Click(object sender, RoutedEventArgs e)
    {
        Canvas2D.OSnap = OSnapBtn.IsChecked == true;
        Canvas2D.Ortho = OrthoBtn.IsChecked == true;
        Canvas2D.GridSnap = GridBtn.IsChecked == true;
        Canvas2D.DynInput = DynBtn.IsChecked == true;
        Canvas2D.InvalidateVisual();
        Canvas2D.Focus();
    }

    void LayerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LayerCombo.SelectedItem is string s) Canvas2D.CurrentLayer = s;
        e.Handled = true;
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs) return;
        RefreshProps();
        if (Tabs.SelectedIndex == 0) Canvas2D.Focus();
    }

    void DeleteSelected()
    {
        if (Tabs.SelectedIndex == 0) { Canvas2D.DeleteSelected(); return; }
        if (!doc.Solids.Any(s => s.Selected)) return;
        undo.Push(doc);
        doc.Solids.RemoveAll(s => s.Selected);
        sel3D = null;
        MarkDirty();
        viewer.Rebuild();
        RefreshProps();
    }

    /// <summary>Избраните затворени контури → 3D екструзия. Вътрешните контури стават отвори.</summary>
    void Extrude()
    {
        var contours = Canvas2D.Selected().Select(e => e.Outline()).Where(o => o != null && o.Count >= 3)
            .Select(o => o!).OrderByDescending(o => Math.Abs(Geo.SignedArea(o))).ToList();
        if (contours.Count == 0)
        {
            MessageBox.Show(this, "Изберете поне един затворен контур: правоъгълник, окръжност или затворена полилиния.\nКонтурите вътре в друг контур стават отвори.",
                "Екструдиране", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var v = ParamDialog.AskNumbers(this, "Екструдиране", ("Височина (мм)", 20));
        if (v == null || v[0] <= 0) return;

        var groups = new List<(List<Point> Outer, List<List<Point>> Holes)>();
        foreach (var c in contours)
        {
            var parent = groups.FirstOrDefault(g => Geo.PointInPolygon(c[0], g.Outer));
            if (parent.Outer != null) parent.Holes.Add(c);
            else groups.Add((c, new List<List<Point>>()));
        }

        undo.Push(doc);
        Solid3D? last = null;
        foreach (var (outer, holes) in groups)
        {
            var b = Geo.BoundsOf(outer);
            var shift = new Vector(-b.X, -b.Y);
            last = new ExtrudeSolid
            {
                Name = $"Екструзия {doc.Solids.Count + 1}",
                Outline = outer.Select(p => p + shift).ToList(),
                Holes = holes.Select(h => h.Select(p => p + shift).ToList()).ToList(),
                Height = v[0],
                X = b.X, Y = b.Y,
            };
            doc.Solids.Add(last);
        }
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Select(last);
        viewer.Fit();
    }

    /// <summary>Затворен профил, завъртян около избрана линия (или оста Y на чертежа).</summary>
    void Revolve()
    {
        var sel = Canvas2D.Selected();
        var profile = sel.Select(e => e.Outline()).FirstOrDefault(o => o != null && o.Count >= 3);
        if (profile == null)
        {
            MessageBox.Show(this, "Изберете затворен профил (напр. половината сечение на вал) и по желание линия, която да служи за ос.\nБез линия оста е вертикалната ос Y на чертежа.",
                "Завъртане", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var axis = sel.OfType<LineEntity>().FirstOrDefault();
        Point a = axis?.P1 ?? new Point(0, 0), b = axis?.P2 ?? new Point(0, 1);
        var u = b - a;
        if (u.Length < 1e-9) return;
        u.Normalize();

        var v = ParamDialog.AskNumbers(this, "Завъртане", ("Ъгъл (°)", 360), ("Сегменти", 64));
        if (v == null) return;

        var prof = profile.Select(p =>
        {
            var d = p - a;
            return new Point(Math.Abs(Vector.CrossProduct(u, d)), d * u);
        }).ToList();
        double minT = prof.Min(p => p.Y);

        undo.Push(doc);
        var s = new RevolveSolid
        {
            Name = $"Завъртане {doc.Solids.Count + 1}",
            Profile = prof.Select(p => new Point(p.X, p.Y - minT)).ToList(),
            Angle = Math.Clamp(v[0], 1, 360),
            Segments = (int)Math.Clamp(v[1], 8, 512),
        };
        doc.Solids.Add(s);
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Select(s);
        viewer.Fit();
    }

    /// <summary>Слива избраните линии/дъги/полилинии, които се допират, в полилинии.</summary>
    void Join()
    {
        Tabs.SelectedIndex = 0;
        var sel = Canvas2D.Selected();
        var r = Join2D.Join(sel);
        if (r.Created.Count == 0)
        {
            Canvas2D.ShowMessage(sel.Count == 0
                ? "СЛЕЙ — първо изберете линии, дъги или полилинии, които се допират в краищата."
                : "СЛЕЙ — избраните обекти не се допират в краищата си (допуск 0.01 мм).");
            return;
        }
        undo.Push(doc);
        foreach (var e in r.Consumed) doc.Entities.Remove(e);
        foreach (var e in doc.Entities) e.Selected = false;
        foreach (var p in r.Created) { p.Selected = true; doc.Entities.Add(p); }
        MarkDirty();
        Canvas2D.InvalidateVisual();
        RefreshProps();
        int closed = r.Created.Count(p => p.Closed);
        Canvas2D.ShowMessage($"Слети {r.Consumed.Count} обекта в {r.Created.Count} полилиния(и)" +
            (closed > 0 ? $", затворени: {closed} — готови за „Екструдирай“ / „Завърти“." : ". Контурът не е затворен."));
    }

    /// <summary>Слива избраните 3D тела в едно (булево обединение).</summary>
    void Union() => Boolean3D(Csg.Op.Union);

    /// <summary>Булева операция с избраните тела. При изваждане основното тяло е избраното първо.</summary>
    void Boolean3D(Csg.Op op)
    {
        string title = op switch { Csg.Op.Subtract => "Извади", Csg.Op.Intersect => "Сечение", _ => "Слей телата" };
        var sel = doc.Solids.Where(s => s.Selected).ToList();
        if (sel.Count < 2)
        {
            Tabs.SelectedIndex = 1;
            MessageBox.Show(this, op == Csg.Op.Subtract
                    ? "Изберете първо основното тяло (клик), после телата, които да се извадят от него (Ctrl+клик), и натиснете „Извади“.\n\nПример: кутия, после Ctrl+клик върху цилиндър → отвор."
                    : "Изберете поне две тела: клик върху първото, после Ctrl+клик върху останалите.",
                title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var first = viewer.SelectionOrder.FirstOrDefault(s => s.Selected && doc.Solids.Contains(s)) ?? sel[0];
        var ordered = new List<Solid3D> { first };
        ordered.AddRange(sel.Where(s => s != first));
        MeshSolid result;
        var old = Cursor;
        try
        {
            Cursor = Cursors.Wait;
            result = op switch
            {
                Csg.Op.Subtract => Csg.SubtractSolids(first, ordered.Skip(1).ToList()),
                Csg.Op.Intersect => Csg.IntersectSolids(ordered),
                _ => Csg.UnionSolids(ordered),
            };
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { Cursor = old; }

        undo.Push(doc);
        string baseName = op switch { Csg.Op.Subtract => "Изваждане", Csg.Op.Intersect => "Сечение", _ => "Сливане" };
        result.Name = $"{baseName} {doc.Solids.Count - sel.Count + 1}";
        result.Color = first.Color;
        int at = doc.Solids.IndexOf(first);
        doc.Solids.RemoveAll(s => s.Selected);
        doc.Solids.Insert(Math.Clamp(at, 0, doc.Solids.Count), result);
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Select(result);
    }

    /// <summary>Отваря раздел „Елемент“ с избрана „Плоча с отвори“.</summary>
    void ShowPlate()
    {
        elementPanel.SelectKind(ElementPanel.PlateKind);
        SideTabs.SelectedIndex = 1;
    }

    void Plate_Click(object sender, RoutedEventArgs e) => ShowPlate();
    void Join_Click(object sender, RoutedEventArgs e) => Join();
    void Union_Click(object sender, RoutedEventArgs e) => Union();
    void Extrude_Click(object sender, RoutedEventArgs e) => Extrude();
    void Print_Click(object sender, RoutedEventArgs e) => OpenPrint();
    void Views_Click(object sender, RoutedEventArgs e) => GenerateViews();

    void OpenPrint()
    {
        string name = filePath != null ? System.IO.Path.GetFileNameWithoutExtension(filePath) : "";
        new PrintWindow(doc, Canvas2D.Selected(), name) { Owner = this }.ShowDialog();
    }

    string LayerOr(string name) => doc.Layers.Any(l => l.Name == name) ? name : doc.Layers[0].Name;

    /// <summary>Генерира изгледи отпред/отгоре/отляво и разрез A–A от 3D телата в 2D чертежа.</summary>
    void GenerateViews()
    {
        if (doc.Solids.Count == 0)
        {
            MessageBox.Show(this, "Няма 3D тела. Първо създайте модел в раздел „3D Модел“.", "2D изгледи", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var allTris = ViewGenerator.CollectTriangles(doc.Solids);
        var b0 = ViewGenerator.Bounds(allTris);
        var dlg = new ViewsDialog(sel3D != null, b0.Y + b0.SizeY / 2) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var tris = dlg.OnlySelected && sel3D != null ? ViewGenerator.CollectTriangles(new[] { sel3D }) : allTris;
        if (tris.Count == 0) return;
        var bb = ViewGenerator.Bounds(tris);
        double size = Math.Max(bb.SizeX, Math.Max(bb.SizeY, bb.SizeZ));
        double gap = dlg.Gap, th = Math.Max(3.5, Math.Round(size / 40, 1));
        double lbl = dlg.Labels ? th * 2.2 : 0;

        ViewResult? front, top, left, section;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            front = dlg.WantFront ? ViewGenerator.MakeView(tris, ViewKind.Front, dlg.Hidden) : null;
            top = dlg.WantTop ? ViewGenerator.MakeView(tris, ViewKind.Top, dlg.Hidden) : null;
            left = dlg.WantLeft ? ViewGenerator.MakeView(tris, ViewKind.Left, dlg.Hidden) : null;
            section = null;
            if (dlg.WantSection)
            {
                if (dlg.SectionY <= bb.Y || dlg.SectionY >= bb.Y + bb.SizeY)
                    MessageBox.Show(this, $"Равнината Y = {Geo.F(dlg.SectionY)} не пресича модела (Y от {Geo.F(bb.Y)} до {Geo.F(bb.Y + bb.SizeY)}). Разрезът е пропуснат.",
                        "2D изгледи", MessageBoxButton.OK, MessageBoxImage.Warning);
                else section = ViewGenerator.MakeSection(tris, dlg.SectionY, dlg.HatchStep);
            }
        }
        finally { Mouse.OverrideCursor = null; }

        var existing = Rect.Empty;
        foreach (var en in doc.Entities) existing.Union(en.Bounds());
        double x0 = existing.IsEmpty ? 0 : existing.Right + 2 * gap;
        double y0 = (existing.IsEmpty ? 0 : existing.Y) + (top != null ? bb.SizeY + gap + lbl : 0);

        var added = new List<Entity2D>();
        string kontur = LayerOr("Контур"), skriti = LayerOr("Скрити"), tanki = LayerOr("Тънки"), osi = LayerOr("Оси"), razm = LayerOr("Размери");
        void Add(ViewResult v, double sx, double sy, string label, double minU, double minV)
        {
            var off = new Vector(sx, sy);
            foreach (var s in v.Lines) added.Add(new LineEntity { P1 = s.A + off, P2 = s.B + off, Layer = s.Hidden ? skriti : kontur });
            foreach (var (a, b) in v.Hatch) added.Add(new LineEntity { P1 = a + off, P2 = b + off, Layer = tanki });
            if (dlg.Labels) added.Add(new TextEntity { Position = new Point(minU + sx, minV + sy - th * 1.7), Text = label, Height = th, Layer = razm });
        }

        // главен ред: отпред | отляво | разрез — всички с Z нагоре
        double rowY = y0 - bb.Z;
        double cx = x0;
        double frontSx = x0 - bb.X;
        if (front != null) { Add(front, frontSx, rowY, "Изглед отпред", bb.X, bb.Z); cx += bb.SizeX + gap; }
        if (left != null)
        {
            double minU = -(bb.Y + bb.SizeY);
            Add(left, cx - minU, rowY, "Изглед отляво", minU, bb.Z);
            cx += bb.SizeY + gap;
        }
        if (section != null) Add(section, cx - bb.X, rowY, "Разрез A–A", bb.X, bb.Z);

        // изглед отгоре — под главния, подравнен по X
        if (top != null)
        {
            double topSy = (y0 - gap - lbl) - (bb.Y + bb.SizeY);
            Add(top, frontSx, topSy, "Изглед отгоре", bb.X, bb.Y);
            if (section != null)
            {
                double yy = dlg.SectionY + topSy, xa = bb.X + frontSx - 8, xb = bb.X + bb.SizeX + frontSx + 8;
                added.Add(new LineEntity { P1 = new Point(xa, yy), P2 = new Point(xb, yy), Layer = osi });
                added.Add(new LineEntity { P1 = new Point(xa, yy), P2 = new Point(xa + 5, yy), Layer = kontur });
                added.Add(new LineEntity { P1 = new Point(xb - 5, yy), P2 = new Point(xb, yy), Layer = kontur });
                added.Add(new TextEntity { Position = new Point(xa, yy + 1.5), Text = "A", Height = th, Layer = razm });
                added.Add(new TextEntity { Position = new Point(xb - th * 0.7, yy + 1.5), Text = "A", Height = th, Layer = razm });
            }
        }

        if (added.Count == 0) return;
        undo.Push(doc);
        doc.Entities.AddRange(added);
        MarkDirty();
        Tabs.SelectedIndex = 0;
        Canvas2D.ZoomExtents();
        Canvas2D.ShowMessage($"Генерирани изгледи: {added.Count} обекта. Добавете размери с DIM и печатайте с Ctrl+P.");
    }
    void Revolve_Click(object sender, RoutedEventArgs e) => Revolve();
    void ZoomExt_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 0; Canvas2D.ZoomExtents(); }
    void SelectAll_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 0; Canvas2D.SelectAll(); }
    void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    // ───────────────────────── 3D ─────────────────────────

    void AddSolid(Solid3D s)
    {
        undo.Push(doc);
        s.Name = $"{s.Kind()} {doc.Solids.Count + 1}";
        doc.Solids.Add(s);
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Select(s);
        if (doc.Solids.Count == 1) viewer.Fit();
    }

    void AddBox_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Кутия", ("Ширина X", 50), ("Дълбочина Y", 30), ("Височина Z", 20));
        if (v != null) AddSolid(new BoxSolid { Width = v[0], Depth = v[1], Height = v[2] });
    }

    void AddCylinder_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Цилиндър", ("Радиус", 15), ("Височина", 40));
        if (v != null) AddSolid(new CylinderSolid { Radius = v[0], Height = v[1] });
    }

    void AddCone_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Конус / пресечен конус", ("Долен радиус", 20), ("Горен радиус", 0), ("Височина", 40));
        if (v != null) AddSolid(new ConeSolid { BottomRadius = v[0], TopRadius = v[1], Height = v[2] });
    }

    void AddSphere_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Сфера", ("Радиус", 20));
        if (v != null) AddSolid(new SphereSolid { Radius = v[0] });
    }

    void Duplicate3D_Click(object sender, RoutedEventArgs e)
    {
        if (sel3D == null) return;
        var c = CadDocument.Clone<Solid3D>(sel3D);
        c.X += 20;
        undo.Push(doc);
        c.Name = sel3D.Name + " (копие)";
        doc.Solids.Add(c);
        MarkDirty();
        viewer.Select(c);
    }

    void View3D_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string v }) viewer.SetView(v);
    }

    void Fit3D_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 1; viewer.Fit(); }

    // ───────────────────────── Отмяна ─────────────────────────

    void Undo()
    {
        var d = undo.Undo(doc);
        if (d == null) { Canvas2D.ShowMessage("Няма какво да се отмени."); return; }
        SetDoc(d);
        MarkDirty();
    }

    void Redo()
    {
        var d = undo.Redo(doc);
        if (d == null) return;
        SetDoc(d);
        MarkDirty();
    }

    void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    // ───────────────────────── Файлове ─────────────────────────

    const string Filter = "RadoCAD чертеж (*.rcad)|*.rcad|Всички файлове|*.*";

    bool ConfirmDiscard()
    {
        if (!dirty) return true;
        var r = MessageBox.Show(this, "Има незаписани промени. Да ги запиша ли?", "RadoCAD",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return r switch { MessageBoxResult.Yes => Save(), MessageBoxResult.No => true, _ => false };
    }

    void NewDoc()
    {
        if (!ConfirmDiscard()) return;
        filePath = null;
        undo.Clear();
        dirty = false;
        SetDoc(new CadDocument());
    }

    void Open()
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = Filter };
        if (dlg.ShowDialog(this) != true) return;
        OpenPath(dlg.FileName);
    }

    void OpenPath(string path)
    {
        try
        {
            var d = CadDocument.FromJson(System.IO.File.ReadAllText(path));
            filePath = path;
            undo.Clear();
            dirty = false;
            SetDoc(d);
            Canvas2D.ZoomExtents();
            viewer.Fit();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Файлът не може да бъде отворен:\n" + ex.Message, "Грешка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    bool Save()
    {
        if (filePath == null) return SaveAs();
        System.IO.File.WriteAllText(filePath, doc.ToJson());
        dirty = false;
        UpdateTitle();
        return true;
    }

    bool SaveAs()
    {
        var dlg = new SaveFileDialog { Filter = Filter, FileName = filePath != null ? System.IO.Path.GetFileName(filePath) : "чертеж.rcad" };
        if (dlg.ShowDialog(this) != true) return false;
        filePath = dlg.FileName;
        return Save();
    }

    void New_Click(object sender, RoutedEventArgs e) => NewDoc();
    void Open_Click(object sender, RoutedEventArgs e) => Open();
    void Save_Click(object sender, RoutedEventArgs e) => Save();
    void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();
    void Exit_Click(object sender, RoutedEventArgs e) => Close();

    void ExportDxf_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "AutoCAD DXF (*.dxf)|*.dxf", FileName = "чертеж.dxf" };
        if (dlg.ShowDialog(this) != true) return;
        DxfExporter.Export(doc, dlg.FileName);
        Canvas2D.ShowMessage($"Записан DXF: {dlg.FileName}");
    }

    void ExportStl_Click(object sender, RoutedEventArgs e)
    {
        if (doc.Solids.Count == 0)
        {
            MessageBox.Show(this, "Няма 3D тела за експорт.", "STL", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new SaveFileDialog { Filter = "STL (*.stl)|*.stl", FileName = "модел.stl" };
        if (dlg.ShowDialog(this) != true) return;
        StlExporter.Export(doc.Solids, dlg.FileName);
        Canvas2D.ShowMessage($"Записан STL: {dlg.FileName}");
    }

    void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) e.Cancel = true;
    }

    void Help_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
@"КОМАНДИ (пишете направо, Enter/интервал = изпълни)
ЧЕРТАНЕ:  L линия · PL полилиния (C = затвори) · REC правоъгълник
          C окръжност · A дъга · T текст · PLATE плоча с отвори
РЕДАКЦИЯ: M премести · CO копирай · E изтрий · U отмени
  TR  отрежи — щракнете частта между пресичанията
  EX  удължи — щракнете близо до края на линия/дъга
  O   отмести — число = разстояние, обект, страна
  F   закръгли — число = радиус, две линии (P = всички ъгли)
  CHA фаска — число или d1,d2, две линии (P = всички ъгли)
  MI  огледално — две точки на оста, после Д/Н (изтрий оригинала)
  RO  завърти — база, ъгъл (число или мишка)
  SC  мащабирай — база, коефициент
  AR  масив — правоъгълен или кръгов (диалог)
  S   разтегни — рамка около точките, база, нова позиция
  X   разбий правоъгълник/полилиния на линии
  J   слей линии/дъги в полилиния
ОЗНАЧЕНИЯ: DIM подравнен · DIMHOR хоризонтален · DIMVER вертикален
  DIMDIA Ø · DIMRAD R · DIMANG ъглов (две линии)
  DIMBASE базови · DIMCONT верижни (от последния размер)
  ROUGH грапавост · CM осови линии · H щриховка
  Допуск (±, отклонения, H7/g6), префикс/суфикс → „Свойства“
3D: EXT екструдиране · REV завъртане · BOX/CYL/CONE/SPHERE
  UNI слей · SU извади (първо основното тяло, Ctrl+клик
  останалите) · IN сечение · VIEWS 2D изгледи · PRINT печат

ПРИВЛИЧАНЕ: F3 вкл./изкл.; меню „Привличане“ или десен бутон
върху „ПРИВЛИЧАНЕ“ = видове: крайна точка, среда, център,
квадрант, пресичане, перпендикуляр, допирателна, най-близка,
удължение (задръжте курсора над края на линия, после вървете
по продължението ѝ).

ДИНАМИЧНО ВЪВЕЖДАНЕ (F12): число, Tab = следващо поле, Enter.
КООРДИНАТИ: 10,20 · @50,0 · @40<30 · 25 (по посока на мишката)
КЛАВИШИ: F8 орто · F9 мрежа · Esc отказ · Del изтрий
Ctrl+Z/Y отмени/върни · колело = мащаб · среден бутон = местене
Десен бутон = Enter · Рамка надясно = изцяло вътре, наляво =
пресичащи · Shift + клик = махни от избора",
            "RadoCAD — помощ", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
