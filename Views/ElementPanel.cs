using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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

    /// <summary>Извиква се с готовия обект — MainWindow го добавя в чертежа.</summary>
    public event Action<Entity2D>? Create;

    record Field(string Key, string Label, string Default);

    static readonly string[] Kinds = { "Линия", "Правоъгълник", "Окръжност", "Дъга", "Полилиния", "Текст" };

    static Field[] FieldsFor(string kind) => kind switch
    {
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
            Content = "✎ Начертай",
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
        UpdateInfo();
    }

    void AddCheck(string kind, string key, string label, bool def)
    {
        var cb = new CheckBox { Content = label, IsChecked = checkMemory.GetValueOrDefault(kind + ":" + key, def), Margin = new Thickness(0, 8, 0, 0) };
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
            if (TryBuild(out var e, out _) && e != null)
                info.Text = e switch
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

    bool TryBuild(out Entity2D? entity, out string message)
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
        if (!TryBuild(out var e, out var msg) || e == null) { error.Text = msg; return; }
        error.Text = "";
        Create?.Invoke(e);
    }
}
