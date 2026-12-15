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
    readonly LayersPanel layersPanel;
    readonly AppSettings settings = AppSettings.Load();
    readonly AutoSaveStore autoSave = new();
    readonly System.Windows.Threading.DispatcherTimer autoSaveTimer = new();
    bool autoSaveStale; // има промени след последното автоматично копие


    public MainWindow()
    {
        HookFavoriteStars();
        InitializeComponent();
        AppWindowIcon.Apply(this);
        viewer = new Viewer3D(Viewport, View3DHost);
        viewer.SelectionChanged += s => { sel3D = s; OnSel3D(s); RefreshProps(); };
        InitAssembly();
        InitFeatures();
        InitEasyMode();
        InitFavorites();
        InitSearch();
        InitContextMenus();
        InitShop();
        InitAbout();

        Canvas2D.BeforeModify += PushUndo;
        Canvas2D.AfterModify += () => { MarkDirty(); Canvas2D.InvalidateVisual(); };
        Canvas2D.SelectionChanged += RefreshProps;
        Canvas2D.StatusChanged += UpdateStatus;
        Canvas2D.AskText = (title, label, def) => ParamDialog.AskText(this, title, label, def);

        layersPanel = new LayersPanel(LayersHost, () => doc, () => Canvas2D.CurrentLayer, n => Canvas2D.CurrentLayer = n,
            before: () => undo.Push(doc),
            after: () => { MarkDirty(); RebuildLayers(); Canvas2D.InvalidateVisual(); });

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
            // след изрисуване на прозореца: въпрос за възстановяване след срив, после файла от командния ред
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                bool recovered = OfferRecovery();
                if (!recovered && args.Length > 1 && System.IO.File.Exists(args[1])) OpenPath(args[1]);
                StartAutoSave();
                if (settings.CheckUpdatesOnStart) _ = CheckForUpdates(this, silent: true); // 0.51: тихо, съобщава само при нова версия
                _ = StartupLicense(); // 0.60: тиха проверка на заявката; без лиценз — предлага активиране
            });
        };

        BuildSnapMenu(SnapMenu.Items, SnapMenu);
        var ctx = new ContextMenu();
        BuildSnapMenu(ctx.Items, ctx);
        OSnapBtn.ContextMenu = ctx;

        SetDoc(new CadDocument());
    }

    // ───────────────────────── Привличане (меню с отметки) ─────────────────────────

    static readonly (SnapMode Mode, string Name, string IconKey)[] SnapNames =
    {
        (SnapMode.Endpoint, "Крайна точка", "Icon.Current"), (SnapMode.Midpoint, "Среда", "Icon.Center"), (SnapMode.Center, "Център", "Icon.Center"),
        (SnapMode.Quadrant, "Квадрант", "Icon.Circle"), (SnapMode.Intersection, "Пресичане", "Icon.Intersect"), (SnapMode.Perpendicular, "Перпендикуляр", "Icon.Ortho"),
        (SnapMode.Tangent, "Допирателна", "Icon.Circle"), (SnapMode.Nearest, "Най-близка точка", "Icon.Select"), (SnapMode.Extension, "Удължение (задръжте над края на линия)", "Icon.Extend"),
    };

    void SetMenuIcon(MenuItem item, string key) =>
        item.Icon = new Path { Data = (Geometry)FindResource(key), Style = (Style)FindResource("MenuIcon") };

    void BuildSnapMenu(ItemCollection items, FrameworkElement owner)
    {
        var master = new MenuItem { Header = "Привличане включено", InputGestureText = "F3", IsCheckable = true };
        SetMenuIcon(master, "Icon.Snap");
        master.Click += (_, _) => { Canvas2D.OSnap = master.IsChecked; UpdateStatus(); };
        items.Add(master);
        items.Add(new Separator());
        var modeItems = new List<(MenuItem Item, SnapMode Mode)>();
        foreach (var (mode, name, iconKey) in SnapNames)
        {
            var mi = new MenuItem { Header = name, IsCheckable = true, StaysOpenOnClick = true };
            SetMenuIcon(mi, iconKey);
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
        SetMenuIcon(all, "Icon.Solve");
        all.Click += (_, _) => { Canvas2D.SnapModes = SnapNames.Aggregate(SnapMode.None, (a, x) => a | x.Mode); Canvas2D.OSnap = true; UpdateStatus(); };
        var def = new MenuItem { Header = "По подразбиране (без „Най-близка“)" };
        SetMenuIcon(def, "Icon.Gear");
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
        if (sketch != null) { sketch = null; SketchBar.Visibility = Visibility.Collapsed; ApplyEasyVisibility(); }
        EndPlace(null);
        CancelPick();
        doc = d;
        Canvas2D.Doc = d;
        viewer.Doc = d;
        sel3D = d.Solids.FirstOrDefault(s => s.Selected);
        viewer.Rebuild();
        OnSel3D(sel3D);
        AsmSetDoc();
        RebuildLayers();
        RefreshProps();
        Canvas2D.InvalidateVisual();
        UpdateTitle();
    }

    void MarkDirty()
    {
        dirty = true; autoSaveStale = true; UpdateTitle();
        // 0.28: свързаните зъбни колела следват водещото и след ръчно преместване/завъртане
        if (doc.Solids.Count > 1 && Templates.FollowAll(doc).Count > 0) viewer?.UpdateTransforms();
    }

    // внесен DXF/DWG без запис: името на чужия файл остава в заглавието и след следващите промени
    string? importedName;

    void UpdateTitle()
        => Title = $"RadoCAD — {(filePath != null ? System.IO.Path.GetFileName(filePath) : importedName != null ? $"{importedName} (внесен)" : "Без име")}{(dirty ? " *" : "")}{(licensed ? "" : " — неактивиран")}";

    void RebuildLayers()
    {
        var names = doc.Layers.Select(l => l.Name).ToList();
        LayerCombo.ItemsSource = names;
        LayerCombo.SelectedItem = names.Contains(Canvas2D.CurrentLayer) ? Canvas2D.CurrentLayer : names.FirstOrDefault();

        if (!names.Contains(Canvas2D.CurrentLayer) && names.Count > 0) Canvas2D.CurrentLayer = names[0];
        layersPanel.Refresh();
    }

    void RefreshProps()
    {
        if (InAsm) { RefreshAsmProps(); return; }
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
                if (RefreshFeatureProps()) return;
                obj = sel3D;
                if (obj == null) msg = "Кликнете върху тяло в 3D изгледа.\nCtrl+клик избира няколко тела.";
            }
        }
        PropertyPanel.Show(PropsPanel, obj, msg, doc.Layers.Select(l => l.Name).ToList(),
            before: PushUndo,
            after: () => { doc.SyncAssociativeDimensions(); MarkDirty(); Canvas2D.InvalidateVisual(); viewer.Rebuild(); if (obj is Solid3D) history.Refresh(); });
        if (obj is Solid3D s3 && Tabs.SelectedIndex == 1) AppendMassInfo(s3);
    }

    void UpdateStatus()
    {
        PromptText.Text = InAsm ? asmPrompt : Tabs.SelectedIndex == 1 && featPrompt != null ? featPrompt : Canvas2D.Prompt;
        var c = Canvas2D.CursorWorld;
        var coordinates = $"X: {Geo.F(c.X),10}   Y: {Geo.F(c.Y),10}   Мащаб: {Geo.F(Canvas2D.Vt.Scale)} px/мм";
        CoordText.Text = coordinates;
        CoordText.ToolTip = coordinates;
        OSnapBtn.IsChecked = Canvas2D.OSnap;
        OrthoBtn.IsChecked = Canvas2D.Ortho;
        GridBtn.IsChecked = Canvas2D.GridSnap;
        DynBtn.IsChecked = Canvas2D.DynInput;
        var back = (Brush)FindResource("CadAccentLightBrush");
        var fore = (Brush)FindResource("CadAccentBrush");
        bool Active(System.Windows.Controls.Primitives.ButtonBase b) => b.Tag is string tag && Enum.TryParse<Tool>(tag, out var t) && t == Canvas2D.Tool;
        foreach (var el in Tools2D.Children)
        {
            if (el is ToolFlyout fly) { fly.Highlight(Active, back, fore); continue; }
            if (el is not Button b || b.Tag is not string) continue;
            if (Active(b)) { b.Background = back; b.Foreground = fore; }
            else { b.ClearValue(BackgroundProperty); b.ClearValue(ForegroundProperty); }
        }
    }

    // ───────────────────────── Клавиатура и команден ред ─────────────────────────

    /// <summary>Клавиатурата е в отворено меню (Enter/Esc/стрелки трябва да стигнат до него).</summary>
    static bool InMenu() => Keyboard.FocusedElement is MenuItem;

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (InMenu()) return;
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
                case Key.E when !inOther: SetEasyMode(!easyMode); e.Handled = true; break;
                case Key.P: OpenPrint(); e.Handled = true; break;
                case Key.K or Key.F: FocusSearch(); e.Handled = true; break;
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
                if (place != null) PlaceEscape();
                else if (Tabs.SelectedIndex == 0) { if (!Canvas2D.DynClear()) Canvas2D.Cancel(); }
                else if (InAsm) AsmEscape();
                else if (pick3D != Pick3D.None) { CancelPick(); FeatMessage("Отказано."); }
                else viewer.Select(null);
                e.Handled = true;
                break;
            case Key.Delete when !inOther && !(inCmd && CmdBox.Text.Length > 0):
                DeleteSelected();
                e.Handled = true;
                break;
            case Key.Enter when !inOther && !inCmd && place != null:
                PlaceEnter();
                e.Handled = true;
                break;
            case Key.Enter when !inOther && !inCmd && Tabs.SelectedIndex == 0:
                if (!Canvas2D.DynAccept()) Canvas2D.EnterOrRightClick();
                e.Handled = true;
                break;
            case Key.Enter when !inOther && !inCmd && Tabs.SelectedIndex == 1 && pick3D != Pick3D.None:
                FinishPick();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Като в AutoCAD: пишете директно — текстът отива в командния ред.</summary>
    void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || InMenu() || string.IsNullOrEmpty(e.Text)) return;
        if (InAsm || Tabs.SelectedIndex == 1)
        {
            // в сглобката и в 3D буквите отиват в командния ред (MATE, CONC, INTERFERE…)
            if (e.Text == " " || char.IsControl(e.Text[0])) return;
            // поставяне: „О“ обръща веднага (без Enter)
            if (place != null && CmdBox.Text.Length == 0 && e.Text.ToUpperInvariant() is "О" or "O")
            {
                PlaceTyped("О");
                e.Handled = true;
                return;
            }
            CmdBox.Focus();
            CmdBox.Text += e.Text;
            CmdBox.CaretIndex = CmdBox.Text.Length;
            e.Handled = true;
            return;
        }
        if (Tabs.SelectedIndex != 0) return;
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
        if (s.Length > 0) Canvas2D.ClearIssueMarks();   // 0.76: маркерите на проверката за лазер — до следващата команда
        if (place != null && PlaceTyped(s)) return;
        if (s.Length == 0)
        {
            if (pick3D != Pick3D.None) FinishPick();
            else Canvas2D.EnterOrRightClick();
            return;
        }
        if (PushTypedNumber(s)) return;
        if (Tabs.SelectedIndex == 0 && Canvas2D.ApplyInput(s)) { Canvas2D.Focus(); return; }

        void T(Tool t) { Tabs.SelectedIndex = 0; StartTool(t); Canvas2D.Focus(); }
        if (FeatureCommand(s.ToUpperInvariant())) return;
        if (AsmCommand(s.ToUpperInvariant())) return;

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
            case "EASY": case "ЛЕСЕН": SetEasyMode(true); break;
            case "FULL": case "ПЪЛЕН": SetEasyMode(false); break;
            case "DXFIN": case "DXFOPEN": OpenDxf(); break;
            case "STLIN": case "STLIMPORT": case "STLOPEN": ImportStl(); break;
            case "DWGIN": case "DWGOPEN": OpenDwg(); break;
            case "LASERCHECK": case "LASER": case "ЛАЗЕР": case "ПРОВЕРКА ЗА ЛАЗЕР": LaserCheckCmd(); break;
            case "DXFOUT": case "DXFEXPORT": ExportDxf_Click(this, new RoutedEventArgs()); break;
            case "STEPOUT": case "STEPEXPORT": case "STPOUT": ExportStep_Click(this, new RoutedEventArgs()); break;
            case "RECENT": case "MRU": case "ПОСЛЕДНИ": ShowRecentPopup(RecentBtn); Canvas2D.ShowMessage("Последни файлове: изберете от списъка (Esc = отказ)."); break;
            case "LA": case "LAYER": case "СЛОЕВЕ": ShowLayers(); break;
            case "G": case "GROUP": case "ГРУПА": GroupCmd(); break;
            case "PART": case "LIB": case "ДЕТАЙЛ": PartCmd(); break;
            case "BALLOON": case "POS": case "ПОЗИЦИЯ": T(Tool.Balloon); break;
            case "BOM": case "СПЕЦИФИКАЦИЯ": BomCmd(); break;
            case "PRINT": case "PLOT": case "ПЕЧАТ": OpenPrint(); break;
            case "VIEWS": case "VIEWBASE": case "ИЗГЛЕДИ": GenerateViews(); break;
            case "BOX": AddBox_Click(this, new RoutedEventArgs()); break;
            case "CYL": case "CYLINDER": AddCylinder_Click(this, new RoutedEventArgs()); break;
            case "CONE": AddCone_Click(this, new RoutedEventArgs()); break;
            case "SPHERE": AddSphere_Click(this, new RoutedEventArgs()); break;
            case "FAV": case "FAVORITES": case "ЛЮБИМИ": EditFavorites(); break;
            case "FIND": case "SEARCH": case "ТЪРСИ": FocusSearch(); break;
            case "ABOUT": case "ЗА": ShowAbout(); break;
            case "UPDATE": case "ОБНОВИ": _ = CheckForUpdates(this, silent: false); break;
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
        Canvas2D.ShowMessage(n == 0 ? "РАЗБИЙ — изберете правоъгълници, полилинии или групи." : $"Разбити обекти: {n}.");
    }

    void ShowLayers()
    {
        SideTabs.SelectedItem = LayersTab;
        layersPanel.Refresh();
    }

    void GroupCmd()
    {
        Tabs.SelectedIndex = 0;
        if (Canvas2D.Selected().Count < 2) { Canvas2D.ShowMessage("ГРУПА — първо изберете поне два обекта, после G."); return; }
        var name = ParamDialog.AskText(this, "Група", "Име на групата (за спецификацията):", $"Група {doc.Entities.OfType<GroupEntity>().Count() + 1}");
        if (name == null) return;
        var g = Canvas2D.GroupSelected(string.IsNullOrWhiteSpace(name) ? "Група" : name.Trim());
        if (g != null) Canvas2D.ShowMessage($"Група „{g.Name}“: {g.Children.Count} обекта. Мести се като едно цяло; X = разбий.");
        RefreshProps();
    }

    void PartCmd()
    {
        // 0.17: в „3D Модел“ детайлът се поставя направо в 3D, в сглобката — като компонент
        if (Tabs.SelectedIndex == 1) { Part3DCmd(); return; }
        if (InAsm) { AsmPart(); return; }
        Tabs.SelectedIndex = 0;
        var dlg = new PartDialog { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        Canvas2D.PendingPart = dlg.Result;
        Canvas2D.SetTool(Tool.InsertPart);
        Canvas2D.Focus();
    }

    void BomCmd()
    {
        var dlg = new BomDialog(doc) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        undo.Push(doc);
        doc.Bom = dlg.Result;
        MarkDirty();
        Canvas2D.ShowMessage($"Спецификация: {doc.Bom.Count} реда. Печата се над щампата (Ctrl+P).");
    }

    void Layers_Click(object sender, RoutedEventArgs e) => ShowLayers();
    void Group_Click(object sender, RoutedEventArgs e) => GroupCmd();
    void Part_Click(object sender, RoutedEventArgs e) => PartCmd();
    void Bom_Click(object sender, RoutedEventArgs e) => BomCmd();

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
        if (LayerCombo.SelectedItem is string s && s != Canvas2D.CurrentLayer) { Canvas2D.CurrentLayer = s; layersPanel.Refresh(); }
        e.Handled = true;
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs) return;
        if (place != null && (place.InAsm ? !InAsm : Tabs.SelectedIndex != 1))
            EndPlace(place.Count > 0 ? $"Поставени: {place.Count}." : "Поставянето е отказано (сменен раздел).");
        EasyGuardHiddenTab();
        if (InAsm) EnterAssemblyTab();
        else
        {
            if (SideTabs.SelectedItem == AsmTab) SideTabs.SelectedIndex = 0;
            if (mateTool != null) CancelAsmTool();
        }
        UpdateStatus();
        RefreshProps();
        if (Tabs.SelectedIndex == 0) Canvas2D.Focus();
    }

    void DeleteSelected()
    {
        if (Tabs.SelectedIndex == 0) { Canvas2D.DeleteSelected(); return; }
        if (InAsm) { AsmDeleteSelected(); return; }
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
        var sel = Canvas2D.Selected();
        // стандартните детайли (болт, гайка, шайба, лагер) стават готови 3D тела
        var parts = sel.OfType<GroupEntity>().Select(g => (G: g, Spec: StdParts.PartSpec(g))).Where(x => x.Spec != null).ToList();
        var rest = sel.Where(e => !parts.Any(p => p.G == e)).ToList();
        var contours = ExtrudeContours.Build(rest, doc.GetLayer);
        if (contours.IsEmpty && parts.Count == 0)
        {
            MessageBox.Show(this, "Изберете поне един затворен контур: правоъгълник, окръжност или затворена полилиния.\nКонтурите вътре в друг контур стават отвори.\nСтандартен детайл (болт, гайка, шайба, лагер) става директно 3D тяло.",
                "Екструдиране", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var partSolids = new List<Solid3D>();
        var old = Cursor;
        try
        {
            Cursor = Cursors.Wait;
            foreach (var (g, spec) in parts)
            {
                var s = StdParts.BuildSolid(spec!, g.Name);
                if (s == null) continue;
                var b = g.Bounds();
                s.X += b.X + b.Width / 2;
                s.Y += b.Y + b.Height / 2;
                partSolids.Add(s);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Екструдиране", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { Cursor = old; }

        if (contours.IsEmpty)
        {
            if (partSolids.Count == 0) return;
            undo.Push(doc);
            doc.Solids.AddRange(partSolids);
            MarkDirty();
            Tabs.SelectedIndex = 1;
            viewer.Select(partSolids[^1]);
            viewer.Fit();
            return;
        }

        var v = ParamDialog.AskNumbers(this, "Екструдиране", ("Височина (мм)", 20));
        if (v == null || v[0] <= 0) return;

        undo.Push(doc);
        doc.Solids.AddRange(partSolids);
        Solid3D? last = partSolids.LastOrDefault();
        foreach (var (outer, holes) in contours.Groups)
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
        var notes = new List<string>();
        if (contours.Stepped > 0)
            notes.Add(contours.Stepped == 1 ? "1 отвор с два диаметъра — екструдиран е по-малкият (проходният)"
                                            : $"{contours.Stepped} отвора с два диаметъра — екструдиран е по-малкият (проходният)");
        if (contours.Construction > 0)
            notes.Add(contours.Construction == 1 ? "1 контур от оси или скрити линии е пропуснат"
                                                 : $"{contours.Construction} контура от оси или скрити линии са пропуснати");
        if (contours.Duplicates > 0)
            notes.Add(contours.Duplicates == 1 ? "1 двойно начертан контур е пропуснат"
                                               : $"{contours.Duplicates} двойно начертани контура са пропуснати");
        if (contours.Open > 0)
            notes.Add(contours.Open == 1 ? "1 незатворена линия не е контур и е пропусната"
                                         : $"{contours.Open} незатворени линии не са контури и са пропуснати");
        if (notes.Count > 0) Canvas2D.ShowMessage("Екструдиране: " + string.Join("; ", notes) + ".");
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
        SideTabs.SelectedItem = ElementTab;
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
        if (!RequireLicense("Печат")) return;
        new PrintWindow(doc, Canvas2D.Selected(), name) { Owner = this }.ShowDialog();
    }

    string LayerOr(string name) => doc.Layers.Any(l => l.Name == name) ? name : doc.Layers[0].Name;

    /// <summary>Генерира изгледи отпред/отгоре/отляво и разрез A–A от 3D телата в 2D чертежа.</summary>
    void GenerateViews()
    {
        // в раздел „Сглобка“ (или ако има само сглобка) изгледите са на сглобката, с балончета
        bool asmMode = doc.Assembly.Components.Any(c => c.Visible) && (InAsm || doc.Solids.Count == 0);
        if (doc.Solids.Count == 0 && !asmMode)
        {
            MessageBox.Show(this, "Няма 3D тела. Първо създайте модел в раздел „3D Модел“ или сглобка в раздел „Сглобка“.", "2D изгледи", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var asmSel = asmMode ? asmViewer.Selected : null;
        var allTris = asmMode ? AssemblyOps.CollectTriangles(doc.Assembly) : ViewGenerator.CollectTriangles(doc.Solids);
        var b0 = ViewGenerator.Bounds(allTris);
        var dlg = new ViewsDialog(asmMode ? asmSel != null : sel3D != null, b0.Y + b0.SizeY / 2) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var onlyComps = asmMode && dlg.OnlySelected && asmSel != null ? new[] { asmSel } : null;
        var tris = asmMode
            ? (onlyComps != null ? AssemblyOps.CollectTriangles(doc.Assembly, onlyComps) : allTris)
            : dlg.OnlySelected && sel3D != null ? ViewGenerator.CollectTriangles(new[] { sel3D }) : allTris;
        if (tris.Count == 0) return;
        var bb = ViewGenerator.Bounds(tris);
        double size = Math.Max(bb.SizeX, Math.Max(bb.SizeY, bb.SizeZ));
        double gap = dlg.Gap, th = Math.Max(3.5, Math.Round(size / 40, 1));
        double lbl = dlg.Labels ? th * 2.2 : 0;

        ViewResult? front, top, left, section;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            // 0.55: кръговите ръбове (отвори, валове), гледани по оста — истински окръжности и дъги
            var circ = ViewGenerator.Circles3D(tris);
            front = dlg.WantFront ? ViewGenerator.MakeView(tris, ViewKind.Front, dlg.Hidden, circ) : null;
            top = dlg.WantTop ? ViewGenerator.MakeView(tris, ViewKind.Top, dlg.Hidden, circ) : null;
            left = dlg.WantLeft ? ViewGenerator.MakeView(tris, ViewKind.Left, dlg.Hidden, circ) : null;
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
            foreach (var a in v.Arcs)
                added.Add(a.Full
                    ? new CircleEntity { Center = a.C + off, Radius = a.R, Layer = a.Hidden ? skriti : kontur }
                    : new ArcEntity { Center = a.C + off, Radius = a.R, StartAngle = a.Start, EndAngle = Geo.NormDeg(a.Start + a.Sweep), Layer = a.Hidden ? skriti : kontur });
            foreach (var (a, b) in v.Hatch) added.Add(new LineEntity { P1 = a + off, P2 = b + off, Layer = tanki });
            if (dlg.Labels) added.Add(new TextEntity { Position = new Point(minU + sx, minV + sy - th * 1.7), Text = label, Height = th, Layer = razm });
        }

        // козметични резби (отвори с резба): ¾ окръжност по оста, скрити линии отстрани
        var threads = asmMode
            ? doc.Assembly.Components.Where(c => c.Visible && (onlyComps == null || onlyComps.Contains(c)))
                .SelectMany(c => doc.Assembly.PartOf(c) is PartDef pd ? ViewGenerator.WorldThreads(pd.Solids, c.Pose()) : new List<CosmeticThread>()).ToList()
            : ViewGenerator.WorldThreads(dlg.OnlySelected && sel3D != null ? new[] { sel3D } : doc.Solids);
        void Threads(ViewKind k, double sx, double sy)
        {
            if (threads.Count > 0) added.AddRange(ViewGenerator.ThreadMarks(threads, k, new Vector(sx, sy), tanki, skriti));
        }

        // главен ред: отпред | отляво | разрез — всички с Z нагоре
        double rowY = y0 - bb.Z;
        double cx = x0;
        double frontSx = x0 - bb.X;
        if (front != null) { Add(front, frontSx, rowY, "Изглед отпред", bb.X, bb.Z); Threads(ViewKind.Front, frontSx, rowY); cx += bb.SizeX + gap; }
        if (left != null)
        {
            double minU = -(bb.Y + bb.SizeY);
            Add(left, cx - minU, rowY, "Изглед отляво", minU, bb.Z);
            Threads(ViewKind.Left, cx - minU, rowY);
            cx += bb.SizeY + gap;
        }
        if (section != null) Add(section, cx - bb.X, rowY, "Разрез A–A", bb.X, bb.Z);

        // сглобка: балончета с позициите (същите номера като в ASMBOM) над изгледа отпред
        int balloons = 0;
        if (asmMode && front != null)
        {
            var targets = AssemblyOps.BalloonTargets(doc.Assembly, onlyComps)
                .Select(t => (t.Pos, new Point(t.Target.X + frontSx, t.Target.Y + rowY))).ToList();
            var viewRect = new Rect(bb.X + frontSx, bb.Z + rowY, bb.SizeX, bb.SizeZ);
            var bl = AssemblyOps.PlaceBalloons(targets, viewRect, th, razm);
            added.AddRange(bl);
            balloons = bl.Count;
        }

        // изглед отгоре — под главния, подравнен по X
        if (top != null)
        {
            double topSy = (y0 - gap - lbl) - (bb.Y + bb.SizeY);
            Add(top, frontSx, topSy, "Изглед отгоре", bb.X, bb.Y);
            Threads(ViewKind.Top, frontSx, topSy);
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
        Canvas2D.ShowMessage(balloons > 0
            ? $"Изгледи на сглобката: {added.Count} обекта, балончета: {balloons}. ASMBOM попълва спецификацията със същите позиции."
            : $"Генерирани изгледи: {added.Count} обекта. Добавете размери с DIM и печатайте с Ctrl+P.");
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
        if (v != null) PlaceNewSolid(new BoxSolid { Width = v[0], Depth = v[1], Height = v[2] });
    }

    void AddCylinder_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Цилиндър", ("Радиус", 15), ("Височина", 40));
        if (v != null) PlaceNewSolid(new CylinderSolid { Radius = v[0], Height = v[1] });
    }

    void AddCone_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Конус / пресечен конус", ("Долен радиус", 20), ("Горен радиус", 0), ("Височина", 40));
        if (v != null) PlaceNewSolid(new ConeSolid { BottomRadius = v[0], TopRadius = v[1], Height = v[2] });
    }

    void AddSphere_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Сфера", ("Радиус", 20));
        if (v != null) PlaceNewSolid(new SphereSolid { Radius = v[0] });
    }

    void Duplicate3D_Click(object sender, RoutedEventArgs e)
    {
        if (sel3D == null) { FeatMessage("⧉ Дублирай — първо изберете тяло."); return; }
        PlaceDuplicate(sel3D);
    }

    void View3D_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string v }) viewer.SetView(v);
    }

    void Fit3D_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 1; viewer.Fit(); }

    // ───────────────────────── Отмяна ─────────────────────────

    void Undo()
    {
        if (sketch != null)
        {
            var sd = sketch.Undo.Undo(sketch.Doc);
            if (sd == null) { Canvas2D.ShowMessage("Няма какво да се отмени в скицата (✕ Откажи = без скицата)."); return; }
            sketch.Doc = sd; Canvas2D.Doc = sd; Canvas2D.InvalidateVisual(); RefreshProps();
            return;
        }
        int sel = sel3D != null ? doc.Solids.IndexOf(sel3D) : -1;
        string? fid = selFeature?.Id;
        var d = undo.Undo(doc);
        if (d == null) { Canvas2D.ShowMessage("Няма какво да се отмени."); return; }
        SetDoc(d);
        Reselect(sel, fid);
        MarkDirty();
    }

    void Redo()
    {
        if (sketch != null)
        {
            var sd = sketch.Undo.Redo(sketch.Doc);
            if (sd == null) return;
            sketch.Doc = sd; Canvas2D.Doc = sd; Canvas2D.InvalidateVisual(); RefreshProps();
            return;
        }
        int sel = sel3D != null ? doc.Solids.IndexOf(sel3D) : -1;
        string? fid = selFeature?.Id;
        var d = undo.Redo(doc);
        if (d == null) return;
        SetDoc(d);
        Reselect(sel, fid);
        MarkDirty();
    }

    /// <summary>След отмяна: същото тяло (по номер) и същата операция (по Id) остават избрани.</summary>
    void Reselect(int index, string? featureId)
    {
        if (index < 0 || index >= doc.Solids.Count) return;
        var s = doc.Solids[index];
        s.Selected = true;
        sel3D = s;
        selFeature = (s as FeaturePart)?.Features.FirstOrDefault(f => f.Id == featureId);
        viewer.Rebuild();
        OnSel3D(s);
        RefreshProps();
    }

    void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    // ───────────────────────── Файлове ─────────────────────────

    const string Filter = "RadoCAD чертеж (*.rcad)|*.rcad|Всички файлове|*.*";

    bool ConfirmDiscard()
    {
        if (!dirty) return true;
        RefreshLicense();
        if (!licensed) // 0.60: без активиране записът е спрян — не заключваме потребителя в „Да ги запиша ли?“
            return MessageBox.Show(this, "Има незаписани промени, но записът изисква активиран RadoCAD.\n\nДа продължа без запис?",
                "RadoCAD", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        var r = MessageBox.Show(this, "Има незаписани промени. Да ги запиша ли?", "RadoCAD",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return r switch { MessageBoxResult.Yes => Save(), MessageBoxResult.No => true, _ => false };
    }

    void NewDoc()
    {
        if (!ConfirmDiscard()) return;
        filePath = null; importedName = null;
        undo.Clear();
        dirty = false;
        SetDoc(new CadDocument());
        ResetAutoSave();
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
            var res = FileSniffer.TryOpen(System.IO.File.ReadAllBytes(path), path);
            if (!res.Ok)
            {
                if (res.OfferDxfImport)
                {
                    var ans = MessageBox.Show(this, res.Message + "\n\nДа го отворя ли с вноса на DXF?", "Отвори",
                        MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (ans == MessageBoxResult.Yes)
                    {
                        dirty = false;   // ConfirmDiscard вече е минал
                        ImportDxfPath(path, System.IO.Path.GetFileName(path));
                    }
                }
                else if (res.OfferStlImport)
                {
                    var ans = MessageBox.Show(this, res.Message + "\n\nДа го внеса ли като тяло в текущия документ?", "Отвори",
                        MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (ans == MessageBoxResult.Yes) ImportStlPath(path);
                }
                else MessageBox.Show(this, res.Message, "Отвори", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var d = res.Doc!;
            filePath = path; importedName = null;
            undo.Clear();
            dirty = false;
            SetDoc(d);
            Canvas2D.ZoomExtents();
            viewer.Fit();
            asmViewer.Fit();
            fittedOnce = false;
            ResetAutoSave();
            AddRecent(path);
            if (d.Assembly.Parts.Any(p => p.Source == PartSource.File)) CheckAssemblyLinks();
            if (d.Assembly.SubAsms.Any(s => s.Source == AsmDefSource.File)) CheckNodeLinks();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Файлът не може да бъде отворен:\n" + ex.Message, "Грешка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    bool Save()
    {
        if (!RequireLicense("Запиши")) return false;
        if (filePath == null) return SaveAs();
        doc.Assembly.UpdateRelPaths(filePath);
        try { System.IO.File.WriteAllText(filePath, doc.ToJson()); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Файлът не може да бъде записан:\n" + ex.Message, "Грешка", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        dirty = false;
        UpdateTitle();
        ResetAutoSave();
        AddRecent(filePath);
        return true;
    }

    bool SaveAs()
    {
        if (!RequireLicense("Запиши като")) return false;
        var dlg = new SaveFileDialog { Filter = Filter, FileName = filePath != null ? System.IO.Path.GetFileName(filePath) : "чертеж.rcad" };
        if (dlg.ShowDialog(this) != true) return false;
        filePath = dlg.FileName; importedName = null;
        return Save();
    }

    /// <summary>Внася DXF като нов документ.</summary>
    void ImportDxfPath(string dxfPath, string displayName)
    {
        DxfImportResult r;
        var old = Mouse.OverrideCursor;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            r = DxfImporter.Import(dxfPath);
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = old;
            MessageBox.Show(this, "DXF файлът не може да бъде прочетен:\n" + ex.Message, "Внос на DXF", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { Mouse.OverrideCursor = old; }
        filePath = null;
        undo.Clear();
        SetDoc(r.Doc);
        dirty = true;
        autoSaveStale = true;
        importedName = displayName;
        UpdateTitle();
        Tabs.SelectedIndex = 0;
        Canvas2D.ZoomExtents();
        Canvas2D.ShowMessage(r.Summary().Replace("\n", "  "));
        if (r.SkippedTotal > 0)
            MessageBox.Show(this, r.Summary(), "Внос на DXF", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void OpenDxf()
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = "AutoCAD DXF (*.dxf)|*.dxf|Всички файлове|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        ImportDxfPath(dlg.FileName, System.IO.Path.GetFileName(dlg.FileName));
    }

    void OpenDwg()
    {
        var exe = OdaConverter.Find(settings.OdaPath);
        if (exe == null)
        {
            var r = MessageBox.Show(this, OdaConverter.InstallHelp, "Отвори DWG", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (r != MessageBoxResult.Yes) return;
            var pick = new OpenFileDialog { Filter = "ODAFileConverter.exe|ODAFileConverter.exe|Програми (*.exe)|*.exe", Title = "Посочете ODAFileConverter.exe" };
            if (pick.ShowDialog(this) != true) return;
            exe = pick.FileName;
            settings.OdaPath = exe;
            settings.Save();
        }
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = "AutoCAD DWG (*.dwg)|*.dwg|Всички файлове|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        string dxf;
        var old = Mouse.OverrideCursor;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            Canvas2D.ShowMessage("Превръщане на DWG в DXF с ODA File Converter…");
            dxf = OdaConverter.ConvertToDxf(exe, dlg.FileName);
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = old;
            MessageBox.Show(this, "DWG файлът не може да бъде превърнат:\n" + ex.Message, "Отвори DWG", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { Mouse.OverrideCursor = old; }
        dirty = false;
        ImportDxfPath(dxf, System.IO.Path.GetFileName(dlg.FileName));
        var outDir = System.IO.Path.GetDirectoryName(dxf)!;
        try { System.IO.Directory.Delete(outDir, true); } catch { }
        if (outDir.EndsWith("_out")) try { System.IO.Directory.Delete(outDir[..^4], true); } catch { }
    }

    void OpenDxf_Click(object sender, RoutedEventArgs e) => OpenDxf();
    void OpenDwg_Click(object sender, RoutedEventArgs e) => OpenDwg();
    void Import_Click(object sender, RoutedEventArgs e)
    {
        var m = new ContextMenu();
        var a = new MenuItem { Header = "Отвори DXF… (DXFIN)" }; a.Click += (_, _) => OpenDxf();
        var b = new MenuItem { Header = "Отвори DWG… (DWGIN)" }; b.Click += (_, _) => OpenDwg();
        var c = new MenuItem { Header = "Внос на STL… (STLIN)" }; c.Click += (_, _) => ImportStl();
        m.Items.Add(a); m.Items.Add(b); m.Items.Add(c);
        m.PlacementTarget = sender as UIElement;
        m.IsOpen = true;
    }

    void New_Click(object sender, RoutedEventArgs e) => NewDoc();
    void Open_Click(object sender, RoutedEventArgs e) => Open();
    void Save_Click(object sender, RoutedEventArgs e) => Save();
    void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();
    void Exit_Click(object sender, RoutedEventArgs e) => Close();

    void ExportDxf_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireLicense("Експорт DXF")) return;
        var o = settings.DxfExport ?? new DxfExportOptions();
        var opt = new DxfExportOptions { TextAsLines = o.TextAsLines, SplitCutEngrave = o.SplitCutEngrave, JoinContours = o.JoinContours };
        if (!FormDialog.Edit(this, "Експорт DXF", opt,
                "Мярка: мм. Правоъгълниците и затворените полилинии излизат като затворени полилинии, окръжностите — като CIRCLE.\n" +
                "За лазер: „Текст като линии“ изнася буквите като контури; „Раздели рязане/гравиране“ слага контурите " +
                $"на слой {DxfExportOptions.CutLayer}, а текст, оси и щриховки — на {DxfExportOptions.EngraveLayer}.",
                nameof(DxfExportOptions.TextAsLines), nameof(DxfExportOptions.SplitCutEngrave), nameof(DxfExportOptions.JoinContours)))
            return;
        settings.DxfExport = opt;
        settings.Save();
        if (!LaserBeforeDxf(opt)) return;
        var dlg = new SaveFileDialog { Filter = "AutoCAD DXF (*.dxf)|*.dxf", FileName = "чертеж.dxf" };
        if (dlg.ShowDialog(this) != true) return;
        DxfExportReport rep;
        try { rep = DxfExporter.Export(doc, dlg.FileName, opt); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "DXF файлът не може да бъде записан:\n" + ex.Message, "Експорт DXF", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        Canvas2D.ShowMessage($"Записан DXF: {dlg.FileName}  ({rep.Summary()})");
    }

    void ExportStl_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireLicense("Експорт STL")) return;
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

    void ExportStep_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireLicense("Експорт STEP")) return;
        if (doc.Solids.Count == 0)
        {
            MessageBox.Show(this, "Няма 3D тела за експорт.", "STEP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var (ok, bad) = StepExport.Build(doc.Solids);
        if (bad.Count > 0)
        {
            var list = string.Join("\n", bad.Take(8).Select(b => $"• „{b.Name}“: {b.Why}"));
            if (bad.Count > 8) list += $"\n… и още {bad.Count - 8}";
            var r = MessageBox.Show(this,
                "STEP не се поддържа за тези тела — формата им не може да се опише точно с равнини, цилиндри, конуси, сфери и торове " +
                "(поддържат се кутия, цилиндър, конус, сфера, екструзия, въртене и детайл с отвори, зенкери, джобове и издатини от скица, масиви и закръглени ъгли):\n\n" + list +
                "\n\nДа запиша ли модела като STL (мрежа от триъгълници) вместо това?",
                "STEP", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r == MessageBoxResult.Yes) ExportStl_Click(sender, e);
            return;
        }
        var dlg = new SaveFileDialog { Filter = "STEP AP214 (*.step;*.stp)|*.step;*.stp", FileName = "модел.step" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            System.IO.File.WriteAllText(dlg.FileName, StepWriter.Write(ok, System.IO.Path.GetFileNameWithoutExtension(dlg.FileName), System.IO.Path.GetFileName(dlg.FileName), $"RadoCAD {AppInfo.Version}"), new System.Text.UTF8Encoding(false));
            Canvas2D.ShowMessage($"Записан STEP ({(ok.Count == 1 ? "1 тяло" : $"{ok.Count} тела")}, точни повърхнини): {dlg.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "STEP не можа да се запише:\n" + ex.Message, "STEP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        autoSaveTimer.Stop();
        autoSave.Dispose(); // нормално затваряне → копието се изтрива
    }

    // ───────────────────────── Автоматичен запис и възстановяване ─────────────────────────

    void StartAutoSave()
    {
        int sec = AutoSaveStore.DefaultIntervalSeconds;
        // само за проверка: RADOCAD_AUTOSAVE_SECONDS=10 скъсява интервала
        if (int.TryParse(Environment.GetEnvironmentVariable("RADOCAD_AUTOSAVE_SECONDS"), out var s) && s >= 5) sec = s;
        autoSaveTimer.Interval = TimeSpan.FromSeconds(sec);
        autoSaveTimer.Tick += (_, _) => AutoSaveNow();
        autoSaveTimer.Start();
    }

    void AutoSaveNow()
    {
        if (!dirty || !autoSaveStale) return;
        if (autoSave.Write(doc.ToJson(), filePath))
        {
            autoSaveStale = false;
            Canvas2D.ShowMessage($"Автоматичен запис ({DateTime.Now:HH:mm}).");
        }
    }

    /// <summary>След нормален запис / нов / отворен чертеж копието вече не трябва.</summary>
    void ResetAutoSave()
    {
        autoSave.Clear();
        autoSaveStale = false;
    }

    /// <summary>При стартиране: копия от сесия, която не е затворена нормално (срив).</summary>
    bool OfferRecovery()
    {
        bool opened = false;
        foreach (var e in autoSave.FindRecoverable())
        {
            if (opened) { autoSave.Discard(e); continue; }
            var where = e.OriginalPath != null ? $"„{e.DisplayName}“\n({e.OriginalPath})" : "нов чертеж (без име)";
            var r = MessageBox.Show(this,
                $"RadoCAD не беше затворен нормално.\n\nНамерено е автоматично записано копие на {where}\nот {e.SavedAt:dd.MM.yyyy HH:mm}.\n\nДа го възстановя ли?",
                "Възстановяване след срив", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes)
            {
                try
                {
                    var d = CadDocument.FromJson(System.IO.File.ReadAllText(e.File));
                    filePath = e.OriginalPath; importedName = null;
                    undo.Clear();
                    SetDoc(d);
                    dirty = true;
                    autoSaveStale = true;
                    Title = $"RadoCAD — {e.DisplayName} (възстановен) *";
                    Canvas2D.ZoomExtents();
                    viewer.Fit();
                    Canvas2D.ShowMessage("Чертежът е възстановен от автоматичния запис — запишете го (Ctrl+S).");
                    opened = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Копието не може да бъде отворено:\n" + ex.Message, "Възстановяване", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            autoSave.Discard(e);
        }
        return opened;
    }

    // ───────────────────────── Последни файлове ─────────────────────────

    void AddRecent(string path)
    {
        RecentFiles.Add(settings.RecentFiles, path);
        settings.Save();
    }

    /// <summary>Попълва меню с последните файлове (Файл → Последни файлове, бутон „Последни“, RECENT).</summary>
    void FillRecent(ItemCollection items)
    {
        items.Clear();
        if (settings.RecentFiles.Count == 0)
        {
            items.Add(new MenuItem { Header = "(няма)", IsEnabled = false });
            return;
        }
        int n = 0;
        foreach (var p in settings.RecentFiles.ToList())
        {
            n++;
            var dir = System.IO.Path.GetDirectoryName(p);
            var mi = new MenuItem
            {
                Header = $"_{(n % 10)}  {System.IO.Path.GetFileName(p)}",
                InputGestureText = dir,
                ToolTip = p,
            };
            SetMenuIcon(mi, "Icon.Open");
            var path = p;
            mi.Click += (_, _) => OpenRecent(path);
            items.Add(mi);
        }
        items.Add(new Separator());
        var clr = new MenuItem { Header = "Изчисти списъка" };
        SetMenuIcon(clr, "Icon.Delete");
        clr.Click += (_, _) => { settings.RecentFiles.Clear(); settings.Save(); };
        items.Add(clr);
    }

    void OpenRecent(string path)
    {
        if (!System.IO.File.Exists(path))
        {
            MessageBox.Show(this, $"Файлът не съществува:\n{path}\n\nПремахвам го от списъка.", "Последни файлове", MessageBoxButton.OK, MessageBoxImage.Warning);
            RecentFiles.Remove(settings.RecentFiles, path);
            settings.Save();
            return;
        }
        if (!ConfirmDiscard()) return;
        OpenPath(path);
    }

    // списъкът се попълва при отваряне на „Файл“, за да работи и навигацията с клавиатура
    void FileMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource == FileMenu) FillRecent(RecentMenu.Items);
    }

    void Recent_Click(object sender, RoutedEventArgs e) => ShowRecentPopup(sender as UIElement ?? Canvas2D);

    void ShowRecentPopup(UIElement target)
    {
        var m = new ContextMenu();
        FillRecent(m.Items);
        m.PlacementTarget = target;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    void Help_Click(object sender, RoutedEventArgs e)
    {
        ShowHelp(
@"ЛЕСЕН РЕЖИМ (Ctrl+E, EASY; бутон „☐ Лесен режим“ горе или Изглед →
  Лесен режим): горе само големи бутони — Кутия, Плоча с отвори,
  Шаблони, Издърпай, Отвор, Фаска, 2D изгледи, Печат, Размери,
  Карта, Стъпка по стъпка. Слоевете, сглобката и сложните операции
  се скриват; „⚙ Пълен режим“ (FULL) връща всичко. Изборът се помни
  (%APPDATA%\RadoCAD\settings.json).

ЛЮБИМИ (FAV, ЛЮБИМИ; ★ под менюто; Изглед → Настрой „Любими“):
  лента под менюто във всеки раздел — Запиши, Отмени, Върни и
  избраните команди; бутон оттам отваря раздела на командата и я
  пуска. Добавяне: ☆ в падащите списъци или десен бутон върху бутон
  от лентата. Десен бутон в „Любими“ = наляво/надясно/махни.
  Изглед → Лента „Любими“ = скрий/покажи. До 20 команди.

ЗА ПРОГРАМАТА (ABOUT, ЗА; Помощ → За програмата): версия, автор,
  лиценз и контакти; бутон „Провери за обновяване“.
ОБНОВЯВАНЕ (UPDATE, ОБНОВИ; Помощ → Провери за обновяване): пита
  публичното репо radocad-releases за последната версия (5 s);
  при по-нова — бележките и „Свали и инсталирай“ (0.74: сваля .msi,
  проверява SHA-256, пита за незаписаното, затваря RadoCAD, инсталира
  и го отваря отново) или „В браузъра“ (само линкът). Помощ → „Проверявай
  при стартиране“ = тиха проверка при пускане (изкл. по подразб.).

ТЪРСЕНЕ (Ctrl+K, Ctrl+F, FIND, ТЪРСИ; поле „Търси команда…“ горе
  вдясно): име, латинска команда или описание — „отвор“, „болт“,
  HOLE, L. ↑↓ избор, Enter пуска, Esc затваря; празно поле =
  последно ползваните; без резултат Enter = като командния ред.

ДЕСЕН БУТОН = МЕНЮ (0.50): в 2D без започната команда (иначе е
  Enter) — чертане или редакция на избраното; в 3D и в сглобката —
  щракване без влачене: за стената под курсора „Издърпай тази
  стена“, „Отвор тук“, „Скица върху тази стена“, „Резба тук“,
  „Измери оттук“; за детайла — операции, маса, карта, изгледи;
  за компонента — фиксирай, копие, ограничения, възел.

ЗА ЦЕХА (0.15):
  GUIDE (ВОДАЧ, 🧭 Стъпка по стъпка; Помощ → водач) — жълта лента горе:
    стъпка N от M, какво да направите, „▶ Направи“ пуска командата,
    „Напред ▶“ / „◀ Назад“; водачът продължава сам, когато стъпката
    е направена (детайл, издърпване, отвор, фаска, чертеж).
  DIMS3D (РАЗМЕРИ, 📐 Размери) — върху детайла в 3D: дължина ×
    ширина × височина и диаметрите на отворите/валовете (Ø); на
    избрания детайл, без избор — на всички; още веднъж = скрий.
  EDITDIMS (СМЕНИРАЗМЕР, ✎ Смени размер; включено) — при избран
    детайл водещите му размери (от операциите: дължина/ширина/
    височина, дълбочина на екструзия, Ø и дълбочина на отвор, R на
    закръгление, фаска, издърпване, стена, параметри на шаблона) са
    в оранжево. Двоен клик → ново число → Enter: детайлът се
    преизчислява веднага (Esc = откажи, Ctrl+Z = върни). Отворът
    приема и M3…M24. В сглобката — същото: детайлът, всичките му
    копия и ограниченията се обновяват (капакът следва базата).
    От 0.78 ограничението намира своето лице и при голяма промяна
    (по прилика: място, лице, съседни стени; отворът — и при нов
    диаметър), и при смяна на стандартен детайл или файл.
    Слети/внесени тела (STL…) показват 🔒 — нямат размери.
  HOLE (ОТВОР, ◎ Отвор) — щракнете плоска стена → малък диалог:
    M3…M24, с резба (козметична ISO), глава (цилиндричен или
    конусен зенкер), през стената или на дълбочина, подредба
    (където щракнах / 4 в ъглите с отстояние / 1 в центъра).
    Ctrl+щракване = няколко центъра, после Enter. Редакция — двоен
    клик в „🌳 История“ (същият диалог) или върху размера (M6, Ø).
  THREAD (РЕЗБА, ≋ Резба) — щракнете отвор или вал: козметична
    резба ISO M3…M24, вътрешна/външна, дължина (0 = цялата);
    размерът се предлага по диаметъра. Отвор от „Отвор“ просто
    става „с резба“ (същата операция).
  RIB (РЕБРО, ◺ Ребро) — щракнете вътрешния ъгъл (ръба между
    две стени, напр. дъно и стена): триъгълно ребро — рамена,
    дебелина, брой (равномерно по ръба).
  ADD (ДОБАВИ, ➕ Добави ▾; меню „Добави“ горе) — операция на
    детайла (екструзия, джоб, ребро, отвор, резба, закръгление,
    фаска) или стандартен детайл в сглобката (болт, гайка,
    шайба, лагер). Всичко се отменя с Ctrl+Z.
  CARD (КАРТА, 📋 Технологична карта) — A4 за цеха: детайл, материал,
    габарит, брой, маса, картинка, операциите от историята с колони
    „Машина“ и „Подпис“; 🖨 Печат, 💾 Запази картинка, 📋 Копирай текст.

КОМАНДИ (пишете направо, Enter/интервал = изпълни)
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
  G   група — избраните обекти се местят като едно цяло (X = разбий)
ОЗНАЧЕНИЯ: DIM подравнен · DIMHOR хоризонтален · DIMVER вертикален
  DIMDIA Ø · DIMRAD R · DIMANG ъглов (две линии)
  DIMBASE базови · DIMCONT верижни (от последния размер)
  ROUGH грапавост · CM осови линии · H щриховка
  Допуск (±, отклонения, H7/g6), префикс/суфикс → „Свойства“
ДЕТАЙЛИ: PART (LIB) болт M6–M24, гайка, шайба, лагер 62xx/63xx
  — размер, изглед, ъгъл; после точка на вмъкване (число = ъгъл)
  BALLOON (POS) позиция — точка върху детайла, после балончето
  (число в командния ред = друг номер) · BOM спецификация
СЛОЕВЕ: LA — видим, заключен, цвят, тип и дебелина на линията,
  нов, преименуване, изтриване (само празен), текущ (двоен клик)
ФАЙЛ: DXFIN внос на DXF (SPLINE и HATCH с дъги, елипси и сплайни — като точни криви до 0.01 мм) · DWGIN внос на DWG (ODA File Converter) · STLIN внос на STL (ASCII/binary) · LASERCHECK проверка за лазер (двойни и застъпени линии, процепи, отворени контури, микро обекти; поправка и маркери; пуска се и преди DXFOUT) · DXFOUT експорт DXF (текст като линии, слоеве рязане/гравиране за лазер) · STEPOUT експорт STEP (точни равнини, цилиндри, конуси, сфери, торове и елипси; огъната ламарина, закръгления и фаски, канали на вал, слети, извадени и сечени тела, корпус, простите шаблони и правите зъбни колела)
      STLIN: внесеното тяло е мрежа (🔒) — мести се, завърта се, сглобява се и се разрязва с CSG (UNI/SU/IN), но няма размери за редакция
      RECENT последни файлове (до 10; също Файл → Последни файлове)
      Автоматичен запис на всеки 5 мин.; след срив копието се предлага при стартиране
3D: EXT екструдиране · REV завъртане · BOX/CYL/CONE/SPHERE
ПОСТАВЯНЕ С ЩРАКВАНЕ (0.17): новото тяло, шаблон, стандартен детайл,
  копие (DUP3D) или компонент на сглобката виси под курсора и ляга
  върху стената (по нормалата ѝ, през 0.5 мм); до кръгъл отвор —
  в центъра му (зелен пръстен); извън телата — на пода.
  Щракване = постави · число = завъртане около нормалата ·
  О = обърни · Enter = старото място (или край) · Esc = отказ
  PART3D (⚙ Стандартен детайл в „3D Модел“) болт/гайка/шайба/лагер
  направо в 3D — болтът сяда с главата, стеблото влиза в отвора;
  в сглобката болт в отвор получава сам съосност + лице към лице
  UNI слей · SU извади (първо основното тяло, Ctrl+клик
  останалите) · IN сечение · VIEWS 2D изгледи · PRINT печат
СГЛОБКА (ASM): ASMBODY тяло от 3D · ASMPART стандартен детайл
  ASMFILE детайл от .rcad (пита за обновяване при промяна)
  ASMCOPY още копие · FIX фиксирай · Del изтрий · ASMSOLVE реши
  MATE лице към лице · FLUSH подравни · CONC съосност
  MDIST разстояние · MANGLE ъгъл — лице на 1-вия, после на 2-рия
  Стрелки = местене по ос, кръгове = завъртане, влачене на
  избрания = свободно; привлича върхове, ръбове, центрове на отвори
  INTERFERE застъпване · EXPLODE3D разглобен изглед (плъзгач)
  ASMBOM спецификация · VIEWS в „Сглобка“ = изгледи с балончета
ВЪЗЛИ (под-сглобки, 0.43):
  SUBASM (ВЪЗЕЛ, ▣ Възел от файл…) друга сглобка .rcad като ЕДИН
    компонент — с детайлите и ограниченията си; мести се и се
    завърта като едно цяло; пита за обновяване при промяна на файла
  GROUPASM (ГРУПИРАЙ, Направи възел) избраните компоненти
    (Ctrl+клик в изгледа или дървото) → един възел
  UNGROUPASM (РАЗГРУПИРАЙ) възелът → компонентите му на място
  Дървото: ▣ възел се разгъва (детайли, вътрешни ограничения);
    видим/фиксиран/преименуване/изтрий — за целия възел
  MATE/CONC към възел — по лицата и осите на детайлите в него
  ASMBOM: възелът е един ред с брой + под-редове 2.1, 2.2…
  EXPLODE3D при избран възел — разглобява само него
ДЕТАЙЛ С ИСТОРИЯ (раздел „3D Модел“, панел „🌳 История“):
  SKETCH (SK) скица върху XY/XZ/YZ с отместване или стена;
    рисува се с 2D инструментите; ос за завъртане = линия на слой „Оси“
    FINISH (✔) завърши → екструдирай / изрежи / завърти / по път
    SKCANCEL (✕) откажи · PARTNEW нов детайл
  Екструдиране: на дълбочина · до следващата стена · през всичко
    · напред / обратно / в двете посоки
  HOLE отвор: щракнете стени, Enter — прост, със зенкер, с конус
    90°, с резба (козметична); M3–M24 по ISO
  FILLET3D (F3D) закръгление · CHAMFER3D (CHA3D) фаска — щракнете
    ръбове (прави между равнини, кръгови на отвори/цилиндри), Enter
  PATTERN3D (PAT3D) масив · MIRROR3D (MIR3D) огледало — на
    операцията, избрана в „История“
  SWEEP прът/тръба по път · LOFT преход между две скици
  SHELL черупка с дебелина (екструзия, кутия, цилиндър)
  BEND (ОГЪНИ) огъване на тяло около линия: дължина по ос, дебелина по ос, място на линията,
    ъгъл (± страна), вътрешен R, неутрален слой K; огъва и внесено STL; редакция — в „🌳 История“
  SHEET (ЛАМАРИНА, SM) ламарина: без избор — профил от ВЪНШНИ размери на рамената („50; 30“),
    ъгли („90; -90“, + = нагоре), ширина, t, R, K (0 = DIN 6935) → развивката се смята;
    в 2D с избрана развивка (контур + отвори + линии на слой „Огъване“) → огънат детайл;
    кутия/тава (кръст с линии по ръбовете на дъното) → ъглови изрязвания сами (0.64, със зазор; от 0.69 и кръгли)
  SHEETFLAT (РАЗВИВКА) развивката в 2D: контур + линии и надписи на огъване (слой „Огъване“
    не се реже и не се гравира) + отворите (HOLE, масиви) и изрязванията от скица,
    направени след огъването (0.61) → Файл → Експорт DXF за лазера
  PUSH (PULL, PP, ⇕ Издърпай) издърпай/натисни плоска стена:
    щракнете стената и влачете по нормалата — навън добавя материал,
    навътре изрязва; числото е до курсора; привлича към нивата на
    другите ръбове (◆); число + Enter = точно навън (−число = навътре);
    Без бутони (0.17): влачете ПО стената = правоъгълник (с Shift =
    кръг) от точката на натискане, после разстоянието;
    „▭ Само част от стената“ = два ъгъла на правоъгълник (джоб,
    стъпало, издатина), после влачене; „◯ Кръг от стената“ =
    център + точка от окръжността; „∠ Наклон“ = наклонени стени
    (+ стеснява към края, − разширява). Вал или отвор (цял
    цилиндър): влачене навън/навътре сменя диаметъра (Ø20 → Ø30).
    Сфера и закръгление — не (съобщение).
    Разстоянието се сменя после в „Свойства“ на операцията.
  TEMPLATE (TPL, ★ Шаблони) готови детайли с преглед:
    кутия/корпус (кух с дебелина на стената, отворен/затворен,
    по желание капак, с фалц), Г-скоба (рамена, ширина, дебелина,
    R вътре, отвори), фланец (Ø, централен отвор, болтови отвори
    на окръжност, дебелина), Г/П/Т профил (B×H×t, дължина),
    стъпален вал (30×40; 40×60; …, фаска), втулка (Ø вън/вътре,
    дължина, яка), ребро/косинка (основа, височина, дебелина,
    отсечен край, изрез за шева);
    2D чертеж с размери и/или 3D детайл с история — размерите
    се сменят после в „Свойства“ на шаблона („🌳 История“);
    2D чертежът се обновява сам (на мястото, където е), а
    капакът следва кутията (размери, стена, височина).
  CORPUS (КОРПУС, ▣ Корпус) кутия с капак — два детайла
    „Корпус-база“ и „Корпус-капак“: размери външни/вътрешни,
    стена, височина на капака, борд на базата + жлеб в капака
    (хлабина), 4 колонки в ъглите за M3/M4 (резба в базата,
    минаващ отвор в капака, дължина на винта), изрези на стена
    (ширина, височина, отместване, брой, стъпка), прорези на
    капака или страните; 2D и 3D; „Сглоби“ — капакът ляга върху
    базата (съосни колонки + лице върху ръба). Смяна на размер в
    едната част (Свойства) сменя и другата.
  Машинни шаблони (0.20) в „★ Шаблони“:
    зъбно колело — право или косозъбо (β), еволвентно: модул,
    брой зъби, α, изместване x, ширина, отвор + шпонка DIN 6885;
    таблица на колелото (d, da, df, мерителен размер W);
    матрица за пелети — пръстеновидна (радиални отвори в редове,
    шахматно) или плоска (концентрични редове); отвор: вход-конус,
    работна част Ø d, разширение; компресия 1:L/d, отворена площ.
  GCODE (NC, ⚙ G-код C ос) програма за пробиване на матрицата:
    ред по Z (пръстен) или X (диск), отвор = завъртане по C +
    G83/G81/G73 или явни G0/G1; струг (X в диаметър, T0101);
    операции: отвор, разширение, вход; запис .nc / копирай.
  MILL (ФРЕЗА, PROFILE, ⚙ Фрезоване по контур) и POCKET (ДЖОБ) —
    0.59: G-код за CNC фреза по избраните затворени 2D контури:
    изрязване на детайла (контурът отвън, отворите отвътре), джоб
    (вътрешните контури са острови), контур отвътре/отвън, по
    линията; Ø фреза, дълбочина на стъпки, стъпка встрани (до 50 %),
    припуск + довършващ ход, climb/conventional, наклонено
    влизане (винтово), мостчета, нула в ъгъла, дъги G2/G3;
    прозорец с пътя (по нива), проверка за врязване и неизчистено.
  0.21: профилът на зъба е от зъборезна рейка (преходна крива
    в петата, подрязване при малко зъби); главина Ø × дължина,
    от едната или двете страни; пръстеновидната матрица — отвори
    за закрепване по челото (брой, Ø, дълбочина, окръжност, едно
    или двете чела); G-код: G87 (радиално на струг), операция за
    челото (по Z), Z на пръстена към −Z, време за обработка.
  0.22: GCODE пита за машината (струг Fanuc с C ос, фреза с 4-та
    ос / въртяща маса, явни G0/G1) и има начални/крайни кодове и
    M-код на шпиндела; прозорецът проверява програмата спрямо
    модела (графика C × положение: съвпада/липсва/друга
    дълбочина/излишен), „📂 Провери .nc файл“ — и чужда програма.
  GEARPAIR (GPAIR, ⚙⚙ Зъбна двойка) второ колело за избраното:
    z₂, x₂, ширина, отвор, главина; на междуосието, зацепено;
    i, a, αw, εα.
  0.23: GEARPAIR — второ колело или зъбна рейка; двойката е
    свързана (смяна на първото колело мести и променя второто,
    и по веригата); „Посока от водещото колело (°)“ — 0 = по X,
    във верига — направо. Шаблон „Зъбна рейка“ (m, α, зъби,
    височина, ширина). GCODE: „Подпрограми (M98/M99)“ —
    еднаквите редове стават подпрограма; проверката ги чете.
  GEARCUT (GCUT, ⚙ Зъби с делене) програма за фрезоване на
    зъбите с дискова модулна фреза: делене по A/C (рейка — по
    X със стъпка πm), минавания по дълбочина, косозъбо — с
    въртене по време на хода; № на фрезата (1…8) по zv;
    проверка спрямо модела (всяка впадина на пълна дълбочина).
    GCODE при избрано колело/рейка прави същото. Таблицата на
    колелото има и размер през ролки/сачми M (DIN 3960).
  0.25: шаблон „Вътрешно зъбно колело (венец)“ — зъби навътре,
    външен Ø, отвори за закрепване, размер между ролки Mi;
    от 0.75 — изместване на профила x (+ навън, от оста).
    GEARPAIR → „Венец“: малкото колело вътре, свързано (i, a, εα;
    z₂ − z₁ ≥ 10 при α 20°). PLANET (PLANETARY, ☀ Планетарна):
    слънчево (избраното или ново), сателити на равни ъгли и венец
    zr = zs + 2·zp; проверка (zs + zr)/n цяло и съседство;
    i = 1 + zr/zs при неподвижен венец.
  0.26: GEARTURN (GTURN, ⟳ Завърти предавката) — плъзгач/▶ за
    водещото колело; свързаните се движат по зацепването, ъгли
    на всеки детайл; „Остави така“ (Ctrl+Z) или „Върни“.
    PLANET прави и водило (диск + щифтове в сателитите, следва
    слънчевото); венецът сменя zr = zs + 2·zp сам. Шаблон
    „Водило на планетарна предавка“.
  0.27: GEARTURN — обороти на водещото → i, n (об/мин) и посока
    за всеки детайл, v (мм/мин) за рейката; при планетарна —
    режим „венецът стои, водилото се върти“ (редуктор,
    i = 1 + zr/zs). Смяна на зъбите (ширината, отвора) на един
    сателит сменя всички, водилото и венеца.
  0.28: преместване/завъртане на водещото колело (от „Свойства“,
    поставяне и др.) мести цялата свързана предавка; следващо
    колело, преместено на ръка, се връща на мястото си. GEARTURN
    при планетарна — и режим „слънчевото стои“ (вход венецът,
    изход водилото, i = 1 + zs/zr).
  GEARLOAD (GLOAD, ⚖ Сили и моменти) — P (kW), n, η, допустимо σF:
    момент/обороти/мощност на всеки детайл, Ft/Fr/Fa и v във
    всяко зацепване, огъване по Луис ✔/✖; планетарна — по
    режим, сателитите поравно; отчет за копиране/запис .txt.
  0.30: GEARPAIR → „Червяк“: колелото става червячно (β = γ,
    m·cos γ), червякът (заходи z₁, q, α, L, вал) е на
    междуосието и зацепва; i = z₂/z₁, η, самоспиране. Шаблон
    „Червяк“. GEARTURN върти колелото и червяка; GEARLOAD —
    входът е червякът, η от μ, сили и огъване на колелото.
  0.31: GEARPAIR → „Конично колело“: оси под 90°, общ връх на
    конусите, tg δ₁ = z₁/z₂; колелото става конично (прави зъби,
    профил по Тредголд, b ≤ Re/3). „Конично — зъби на насрещното“
    в „Свойства“ (0 = цилиндрично). GEARTURN и GEARLOAD (Ft на
    средния Ø, Fr/Fa по δ) работят и за коничната двойка.
  0.32: Зъбно колело → „Отвори за олекотяване“ (брой; Ø и Ø на
    окръжността — 0 = автоматично, най-големите, които се побират):
    венец ≥ max(2,5·m; 3) под петите, мост ≥ max(3; m); в чертежа —
    отворите, окръжността и ред в таблицата.
  0.33: Пръстеновидна матрица → „Фаска по вътрешните ръбове“
    (мм × 45°, вход на суровината; не стига до отворите). Двете
    матрици → „Разширение — ъгъл на върха“ (0 = плоско дъно,
    118° = конус от свредлото): работната дължина и компресията
    се смятат до върха, G-кодът пробива до върха на свредлото.
  DIEINFO (DINFO, 📋 Матрица — отчет) — желана компресия L/d (0 =
    без промяна; сменя дълбочината на разширението, Ctrl+Z връща) и
    отчет: отвори, профил, L, отворена площ, най-тесни мостове (⚠ под
    1,5 мм), маса, пробиване по инструменти и време; запис .txt.
  DIEDXF (Матрица от DXF шарка, „Матрици“) — внася лицето на плоска
    матрица от DXF: най-голямата окръжност = външен контур, най-малката
    концентрична = централен отвор, останалите окръжности (CIRCLE и
    кръгли затворени полилинии) = отвори; концентричните около отвор
    = вход. Групира отворите по радиус в редове (толеранс). Профилът на
    отвора се задава в диалог; GCODE и проверката работят с
    центровете от DXF (неравномерна стъпка — ъглите поотделно).
  0.35: Пръстеновидна матрица → „Фланец (яка)“: Ø, дължина, от
    едната (Z0) или двете страни; не закрива изходите на отворите;
    отворите по челото могат да са във фланеца. G-кодът минава над
    фланеца (NAD FLANECA), после слиза до R при реда.
  0.36: Червяк → „Лява резба“: колелото става с ляв наклон
    (β = −γ), червякът се върти в обратна посока; i и η — същите.
  0.37: GEARPAIR → „Колело на същия вал“: второ колело на вала на
    избраното (модул и зъби — свободни, отстояние по оста), върти се
    заедно с него; изберете го и пак GEARPAIR — следващо стъпало
    (и след конично или червячно колело). GEARTURN — общото i;
    GEARLOAD — валът предава момента без загуби, η само в зацепванията.
  SHAFT (ВАЛ, ⌀ Вал за предавката) — избрано колело с отвор: вал през
    него и колелата на същия вал — шийки за лагери, седалка Ø отвора,
    шпонкови канали (DIN 6885) под колелата; върти се с колелото.
    Стъпален вал → „Шпонкови канали: от-до“ (мм от левия край).
    Колело на същия вал → „Отстояние по оста“ е и в „Свойства“.
  История: отметка = изключи временно, клик = параметри в
    „Свойства“, ✎ редакция (скица), ▲▼ ред, ✕ изтрий; грешките са в червено
  MEASURE (MEA) разстояние, ъгъл, площ, Ø · MASSPROP (MASS) обем,
    маса, център на тежестта; материал/плътност в „Свойства“
    (стомана 7850, неръждаема 7900, алуминий 2700, месинг 8500 kg/m³)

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
пресичащи · Shift + клик = махни от избора");
    }

    /// <summary>Помощта в прозорец с плъзгач (текстът е по-дълъг от екрана).</summary>
    void ShowHelp(string text)
    {
        var tb = new TextBox
        {
            Text = text, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12),
        };
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right };
        var dp = new DockPanel();
        DockPanel.SetDock(ok, Dock.Bottom);
        dp.Children.Add(ok);
        dp.Children.Add(tb);
        var w = new Window
        {
            Title = "RadoCAD — помощ (F1)", Owner = this, Width = 640, Height = Math.Min(860, SystemParameters.WorkArea.Height - 40),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = dp, Background = Brushes.White, ShowInTaskbar = false,
        };
        ok.Click += (_, _) => w.Close();
        w.ShowDialog();
    }
}
