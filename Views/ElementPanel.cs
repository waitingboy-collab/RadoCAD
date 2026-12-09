using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// Раздел „Елемент“: избирате вид елемент, попълвате точни координати и размери
/// и натискате „Начертай“ (или Enter). Стойностите се помнят между чертанията.
/// </summary>
public class ElementPanel
{
    readonly StackPanel host;
    readonly ComboBox kindCombo;
    readonly StackPanel fieldsPanel = new();
    readonly TextBlock info = new() { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock error = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly Dictionary<string, TextBox> boxes = new();
    readonly Dictionary<string, CheckBox> checks = new();
    readonly Dictionary<string, string> memory = new();
    readonly Dictionary<string, bool> checkMemory = new();

    /// <summary>Извиква се с готовите 2D обекти и/или 3D тяло — MainWindow ги добавя.</summary>
    public event Action<List<Entity2D>, Solid3D?>? Create;

    record Field(string Key, string Label, string Default);

    public const string PlateKind = "Плоча с отвори";
    static readonly string[] Kinds = { "Линия", "Правоъгълник", PlateKind, "Окръжност", "Дъга", "Полилиния", "Текст" };

    static Field[] FieldsFor(string kind) => kind switch
    {
        PlateKind => new Field[]
        {
            new("x", "Позиция X (ляв долен ъгъл)", "0"), new("y", "Позиция Y (ляв долен ъгъл)", "0"),
            new("w", "Ширина (X)", "100"), new("h", "Височина (Y)", "100"),
            new("d", "Диаметър на отворите Ø", "10"),
            new("nx", "Брой отвори по X", "2"), new("ny", "Брой отвори по Y", "2"),
            new("ex", "Отстояние от ръба по X (до центъра)", "15"), new("ey", "Отстояние от ръба по Y (до центъра)", "15"),
            new("cd", "Централен отвор Ø (0 = няма)", "0"),
            new("t", "Дебелина (за 3D)", "10"),
        },
        "Линия" => new Field[] { new("x", "Начало X", "0"), new("y", "Начало Y", "0"), new("len", "Дължина", "50"), new("ang", "Ъгъл°", "0") },
        "Правоъгълник" => new Field[] { new("x", "Ъгъл X (или център)", "0"), new("y", "Ъгъл Y (или център)", "0"), new("w", "Ширина", "60"), new("h", "Височина", "40") },
        "Окръжност" => new Field[] { new("x", "Център X", "0"), new("y", "Център Y", "0"), new("r", "Радиус", "15") },
        "Дъга" => new Field[] { new("x", "Център X", "0"), new("y", "Център Y", "0"), new("r", "Радиус", "20"), new("a1", "Начален ъгъл°", "0"), new("a2", "Краен ъгъл°", "90") },
        "Текст" => new Field[] { new("x", "Позиция X", "0"), new("y", "Позиция Y", "0"), new("h", "Височина", "5"), new("txt", "Текст", "") },
        _ => Array.Empty<Field>(),
    };

    public ElementPanel(StackPanel hostPanel)
    {
        host = hostPanel;
        host.Children.Add(new TextBlock { Text = "Вид елемент", Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 2) });
        kindCombo = new ComboBox { ItemsSource = Kinds, SelectedIndex = 0 };
        kindCombo.SelectionChanged += (_, e) => { e.Handled = true; BuildFields(); };
        host.Children.Add(kindCombo);
        host.Children.Add(fieldsPanel);

        var draw = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Path
                    {
                        Data = (Geometry)Application.Current.FindResource("Icon.Sketch"),
                        Style = (Style)Application.Current.FindResource("RibbonIcon"),
                    },
                    new TextBlock
                    {
                        Text = "Начертай",
                        Style = (Style)Application.Current.FindResource("RibbonLabel"),
                    },
                },
            },
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(10, 6, 10, 6),
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8)),
            Foreground = Brushes.White,
            Cursor = Cursors.Hand,
        };
        draw.Click += (_, _) => Draw();
        host.Children.Add(draw);
        host.Children.Add(error);
        host.Children.Add(info);
        host.Children.Add(new TextBlock
        {
            Text = "Tab = следващо поле, Enter = начертай.\nЪглите са в градуси, обратно на часовника от оста X.\nЕлементът се слага в текущия слой.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0),
        });
        BuildFields();
    }

    string Kind => kindCombo.SelectedItem as string ?? Kinds[0];

    /// <summary>Избира вида елемент (напр. от бутона в 3D лентата).</summary>
    public void SelectKind(string kind) { if (Kinds.Contains(kind)) kindCombo.SelectedItem = kind; }

    void Remember()
    {
        foreach (var (k, tb) in boxes) memory[Kind + ":" + k] = tb.Text;
        foreach (var (k, cb) in checks) checkMemory[Kind + ":" + k] = cb.IsChecked == true;
    }

    void BuildFields()
    {
        fieldsPanel.Children.Clear();
        boxes.Clear();
        checks.Clear();
        error.Text = "";
        string kind = Kind;

        if (kind == "Полилиния")
        {
            fieldsPanel.Children.Add(new TextBlock
            {
                Text = "Точки — по една на ред:\n  x,y   абсолютно\n  @dx,dy   спрямо предишната\n  @дължина<ъгъл   полярно",
                Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 2),
            });
            var tb = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 120, FontFamily = new FontFamily("Consolas"),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(3, 2, 3, 2),
                Text = memory.GetValueOrDefault(kind + ":pts", "0,0\n@60,0\n@0,40\n@-60,0"),
            };
            tb.TextChanged += (_, _) => { Remember(); UpdateInfo(); };
            boxes["pts"] = tb;
            fieldsPanel.Children.Add(tb);
            AddCheck(kind, "closed", "Затворена (за екструдиране в 3D)", true);
            UpdateInfo();
            return;
        }

        foreach (var f in FieldsFor(kind))
        {
            fieldsPanel.Children.Add(new TextBlock { Text = f.Label, Foreground = Brushes.DimGray, Margin = new Thickness(0, 6, 0, 1) });
            var tb = new TextBox { Text = memory.GetValueOrDefault(kind + ":" + f.Key, f.Default), Padding = new Thickness(3, 2, 3, 2) };
            tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Draw(); e.Handled = true; } };
            tb.TextChanged += (_, _) => { Remember(); UpdateInfo(); };
            boxes[f.Key] = tb;
            fieldsPanel.Children.Add(tb);
        }
        if (kind == "Правоъгълник") AddCheck(kind, "center", "X, Y е центърът", false);
        if (kind == PlateKind)
        {
            AddCheck(kind, "center", "X, Y е центърът на плочата", false);
            AddCheck(kind, "perim", "Отвори само по края (без вътрешните)", false);
            AddCheck(kind, "annot", "Осови линии и размери (2D)", true);
            fieldsPanel.Children.Add(new TextBlock { Text = "Създай:", Foreground = Brushes.DimGray, Margin = new Thickness(0, 10, 0, 0) });
            AddCheck(kind, "do2d", "2D чертеж", true);
            AddCheck(kind, "do3d", "3D тяло (с дебелината)", true);
        }
        UpdateInfo();
    }

    void AddCheck(string kind, string key, string label, bool def)
    {
        var cb = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = checkMemory.GetValueOrDefault(kind + ":" + key, def), Margin = new Thickness(0, 8, 0, 0) };
        cb.Click += (_, _) => { Remember(); UpdateInfo(); };
        checks[key] = cb;
        fieldsPanel.Children.Add(cb);
    }

    bool Num(string key, out double v)
    {
        v = 0;
        return boxes.TryGetValue(key, out var tb) && Geo.TryNum(tb.Text.Replace(',', '.'), out v);
    }

    /// <summary>Подсказка под формата (напр. крайната точка на линията).</summary>
    void UpdateInfo()
    {
        info.Text = "";
        try
        {
            if (Kind == PlateKind)
            {
                if (!TryPlate(out var s, out var holes, out var pm)) error.Text = pm;
                else
                {
                    var parts = new List<string> { $"Отвори: {holes.Count}" };
                    if (s.HolesX > 1) parts.Add($"стъпка X: {Geo.F(Plate.Step(s.Width, s.EdgeX, s.HolesX))}");
                    if (s.HolesY > 1) parts.Add($"стъпка Y: {Geo.F(Plate.Step(s.Height, s.EdgeY, s.HolesY))}");
                    info.Text = string.Join(", ", parts);
                    error.Text = "";
                }
                return;
            }
            if (TryBuild(out var list, out _, out _) && list.Count == 1)
                info.Text = list[0] switch
                {
                    LineEntity l => $"Край: {Geo.F(l.P2.X)}, {Geo.F(l.P2.Y)}",
                    RectEntity r => $"От {Geo.F(Math.Min(r.P1.X, r.P2.X))}, {Geo.F(Math.Min(r.P1.Y, r.P2.Y))} до {Geo.F(Math.Max(r.P1.X, r.P2.X))}, {Geo.F(Math.Max(r.P1.Y, r.P2.Y))}",
                    CircleEntity c => $"Диаметър Ø{Geo.F(2 * c.Radius)}",
                    PolylineEntity p => $"Точки: {p.Points.Count}" + (p.Points.Count > 0 ? $", последна: {Geo.F(p.Points[^1].X)}, {Geo.F(p.Points[^1].Y)}" : ""),
                    _ => "",
                };
        }
        catch { }
    }

    bool Check(string key) => checks.TryGetValue(key, out var cb) && cb.IsChecked == true;

    bool TryPlate(out PlateSpec spec, out List<Plate.Hole> holes, out string message)
    {
        spec = new PlateSpec();
        holes = new();
        if (!Num("x", out spec.X) || !Num("y", out spec.Y) || !Num("w", out spec.Width) || !Num("h", out spec.Height) ||
            !Num("d", out spec.HoleDiameter) || !Num("nx", out var nx) || !Num("ny", out var ny) ||
            !Num("ex", out spec.EdgeX) || !Num("ey", out spec.EdgeY) || !Num("cd", out spec.CenterHoleDiameter) || !Num("t", out spec.Thickness))
        { message = "Въведете числа във всички полета."; return false; }
        if (nx != Math.Floor(nx) || ny != Math.Floor(ny)) { message = "Броят отвори трябва да е цяло число."; return false; }
        spec.HolesX = (int)nx;
        spec.HolesY = (int)ny;
        spec.Centered = Check("center");
        spec.PerimeterOnly = Check("perim");
        var err = Plate.Validate(spec, out holes);
        message = err ?? "";
        return err == null;
    }

    bool TryBuild(out List<Entity2D> entities, out Solid3D? solid, out string message)
    {
        entities = new();
        solid = null;
        if (Kind == PlateKind)
        {
            if (!TryPlate(out var spec, out var holes, out message)) return false;
            bool do2d = Check("do2d"), do3d = Check("do3d");
            if (!do2d && !do3d) { message = "Изберете поне едно: 2D чертеж или 3D тяло."; return false; }
            if (do3d && spec.Thickness <= 0) { message = "Дебелината трябва да е по-голяма от 0."; return false; }
            if (do2d) entities = Plate.To2D(spec, holes, Check("annot"));
            if (do3d) solid = Plate.To3D(spec, holes);
            return true;
        }
        bool ok = TryBuildSingle(out var e, out message);
        if (ok && e != null) entities.Add(e);
        return ok && e != null;
    }

    bool TryBuildSingle(out Entity2D? entity, out string message)
    {
        entity = null;
        message = "";
        switch (Kind)
        {
            case "Линия":
                if (!Num("x", out var lx) || !Num("y", out var ly) || !Num("len", out var len) || !Num("ang", out var ang))
                { message = "Въведете числа във всички полета."; return false; }
                if (len <= 0) { message = "Дължината трябва да е по-голяма от 0."; return false; }
                var p1 = new Point(lx, ly);
                entity = new LineEntity { P1 = p1, P2 = Geo.Polar(p1, len, ang) };
                return true;

            case "Правоъгълник":
                if (!Num("x", out var rx) || !Num("y", out var ry) || !Num("w", out var w) || !Num("h", out var h))
                { message = "Въведете числа във всички полета."; return false; }
                if (Math.Abs(w) < 1e-9 || Math.Abs(h) < 1e-9) { message = "Ширината и височината не може да са 0."; return false; }
                var c0 = new Point(rx, ry);
                if (checks.TryGetValue("center", out var cc) && cc.IsChecked == true) c0 -= new Vector(w / 2, h / 2);
                entity = new RectEntity { P1 = c0, P2 = c0 + new Vector(w, h) };
                return true;

            case "Окръжност":
                if (!Num("x", out var cx) || !Num("y", out var cy) || !Num("r", out var r))
                { message = "Въведете числа във всички полета."; return false; }
                if (r <= 0) { message = "Радиусът трябва да е по-голям от 0."; return false; }
                entity = new CircleEntity { Center = new Point(cx, cy), Radius = r };
                return true;

            case "Дъга":
                if (!Num("x", out var ax) || !Num("y", out var ay) || !Num("r", out var ar) || !Num("a1", out var a1) || !Num("a2", out var a2))
                { message = "Въведете числа във всички полета."; return false; }
                if (ar <= 0) { message = "Радиусът трябва да е по-голям от 0."; return false; }
                entity = new ArcEntity { Center = new Point(ax, ay), Radius = ar, StartAngle = a1, EndAngle = a2 };
                return true;

            case "Текст":
                if (!Num("x", out var tx) || !Num("y", out var ty) || !Num("h", out var th))
                { message = "Въведете числа за позиция и височина."; return false; }
                var txt = boxes["txt"].Text;
                if (string.IsNullOrWhiteSpace(txt)) { message = "Въведете текст."; return false; }
                entity = new TextEntity { Position = new Point(tx, ty), Height = th > 0 ? th : 5, Text = txt };
                return true;

            case "Полилиния":
                var pts = new List<Point>();
                int lineNo = 0;
                foreach (var raw in boxes["pts"].Text.Split('\n'))
                {
                    lineNo++;
                    var s = raw.Trim();
                    if (s.Length == 0) continue;
                    if (!Geo.TryParsePoint(s, pts.Count > 0 ? pts[^1] : null, out var p))
                    { message = $"Ред {lineNo}: „{s}“ не е точка (пример: 10,20 или @50,0 или @40<30)."; return false; }
                    pts.Add(p);
                }
                if (pts.Count < 2) { message = "Нужни са поне 2 точки."; return false; }
                bool closed = checks.TryGetValue("closed", out var cl) && cl.IsChecked == true && pts.Count >= 3;
                if (closed && Geo.Dist(pts[0], pts[^1]) < 1e-9) pts.RemoveAt(pts.Count - 1);
                entity = new PolylineEntity { Points = pts, Closed = closed && pts.Count >= 3 };
                return true;
        }
        message = "Непознат вид елемент.";
        return false;
    }

    void Draw()
    {
        Remember();
        if (!TryBuild(out var list, out var solid, out var msg)) { error.Text = msg; return; }
        error.Text = "";
        Create?.Invoke(list, solid);
    }
}
