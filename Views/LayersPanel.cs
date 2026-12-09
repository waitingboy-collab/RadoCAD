using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Панел „Слоеве“: видимост, заключване, цвят, тип и дебелина на линията,
/// нов слой, преименуване, изтриване на празен слой и текущ слой.</summary>
public class LayersPanel
{
    readonly StackPanel host;
    readonly Func<CadDocument> doc;
    readonly Func<string> getCurrent;
    readonly Action<string> setCurrent;
    readonly Action before, after;
    string? selected;

    public static readonly string[] Palette =
    {
        "#111827", "#DC2626", "#EA580C", "#CA8A04", "#16A34A", "#059669", "#0891B2", "#2563EB", "#7C3AED", "#DB2777", "#6B7280", "#9CA3AF",
    };
    public static readonly double[] Weights = { 0.13, 0.18, 0.25, 0.35, 0.5, 0.7, 1.0 };
    static readonly (string Key, string Name)[] LineTypes = { ("solid", "плътна"), ("dashed", "прекъсната"), ("center", "осова (щрихпунктир)") };

    /// <param name="before">Вика се преди всяка промяна (undo.Push).</param>
    /// <param name="after">Вика се след всяка промяна (обновява чертежа и списъка).</param>
    public LayersPanel(StackPanel host, Func<CadDocument> doc, Func<string> getCurrent, Action<string> setCurrent, Action before, Action after)
    {
        this.host = host; this.doc = doc; this.getCurrent = getCurrent; this.setCurrent = setCurrent; this.before = before; this.after = after;
    }

    static Brush BrushOf(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { return Brushes.Black; }
    }

    static Path IconPath(string key, string style = "SmallIcon") => new()
    {
        Data = (Geometry)Application.Current.FindResource(key),
        Style = (Style)Application.Current.FindResource(style),
    };

    void Change(Action a) { before(); a(); after(); }

    public void Refresh()
    {
        var d = doc();
        host.Children.Clear();
        if (selected == null || d.Layers.All(l => l.Name != selected)) selected = getCurrent();
        string cur = getCurrent();

        host.Children.Add(new TextBlock
        {
            Text = "Отметка — видимост; катинар — заключване; точка — текущ слой.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
        });

        foreach (var l in d.Layers)
        {
            var layer = l;
            bool isSel = l.Name == selected;
            var row = new DockPanel { LastChildFill = true };
            var vis = new CheckBox { IsChecked = l.Visible, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Видим", Margin = new Thickness(0, 0, 4, 0) };
            vis.Click += (_, _) => Change(() => layer.Visible = vis.IsChecked == true);
            var lk = new ToggleButton
            {
                Content = IconPath(l.Locked ? "Icon.Lock" : "Icon.Unlock", "StatusIcon"), IsChecked = l.Locked, Padding = new Thickness(2, 0, 2, 0), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = l.Locked ? "Заключен — щракнете за отключване" : "Отключен — щракнете за заключване", Focusable = false,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            };
            lk.Click += (_, _) => Change(() => layer.Locked = lk.IsChecked == true);
            var sw = new Rectangle { Width = 14, Height = 14, Fill = BrushOf(l.Color), RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            int n = d.CountOn(l.Name);
            var count = new TextBlock { Text = n.ToString(), Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Брой обекти" };
            DockPanel.SetDock(vis, Dock.Left); DockPanel.SetDock(lk, Dock.Left); DockPanel.SetDock(sw, Dock.Left); DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(vis); row.Children.Add(lk); row.Children.Add(sw); row.Children.Add(count);
            if (l.Name == cur)
            {
                row.Children.Add(new Path
                {
                    Data = (Geometry)Application.Current.FindResource("Icon.Current"),
                    Width = 8, Height = 8, Stretch = Stretch.Uniform,
                    Fill = (Brush)Application.Current.FindResource("CadAccentBrush"),
                    Margin = new Thickness(2, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
                });
            }
            row.Children.Add(new TextBlock
            {
                Text = l.Name,
                FontWeight = l.Name == cur ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var border = new Border
            {
                Child = row, Padding = new Thickness(4, 3, 4, 3), CornerRadius = new CornerRadius(3),
                Background = isSel ? new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE)) : Brushes.Transparent,
                Cursor = Cursors.Hand, ToolTip = "Щракнете за редакция; двоен клик = направи текущ",
            };
            border.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { setCurrent(layer.Name); selected = layer.Name; after(); }
                else { selected = layer.Name; Refresh(); }
            };
            host.Children.Add(border);
        }

        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Btn(string icon, string text, string tip, Action click)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(IconPath(icon, "RibbonIcon"));
            content.Children.Add(new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("RibbonLabel") });
            var b = new Button { Content = content, ToolTip = tip, Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 0, 4, 4), Background = Brushes.White };
            b.Click += (_, _) => click();
            bar.Children.Add(b);
            return b;
        }
        Btn("Icon.New", "Нов", "Нов слой", AddLayer);
        Btn("Icon.Current", "Текущ", "Направи избрания слой текущ (новите обекти отиват в него)", () => { if (selected != null) { setCurrent(selected); after(); } });
        var del = Btn("Icon.Delete", "Изтрий", "Изтрива избрания слой (само ако е празен)", DeleteLayer);
        host.Children.Add(bar);

        var sel = d.Layers.FirstOrDefault(l => l.Name == selected);
        if (sel == null) return;
        del.IsEnabled = d.CountOn(sel.Name) == 0 && d.Layers.Count > 1;
        if (!del.IsEnabled) del.ToolTip = d.Layers.Count <= 1 ? "Трябва да остане поне един слой" : "Слоят не е празен — преместете или изтрийте обектите му";

        host.Children.Add(new TextBlock { Text = $"Слой „{sel.Name}“", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });

        // име
        host.Children.Add(Label("Име (Enter = преименувай)"));
        var name = new TextBox { Text = sel.Name, Padding = new Thickness(3, 2, 3, 2) };
        void DoRename()
        {
            var nn = name.Text.Trim();
            if (nn.Length == 0 || nn == sel.Name) { name.Text = sel.Name; return; }
            if (d.Layers.Any(l => l.Name == nn)) { MessageBox.Show($"Вече има слой „{nn}“.", "Слоеве"); name.Text = sel.Name; return; }
            string old = sel.Name;
            Change(() =>
            {
                foreach (var e in d.Entities.Leaves()) if (e.Layer == old) e.Layer = nn;
                foreach (var g in d.Entities.OfType<GroupEntity>()) if (g.Layer == old) g.Layer = nn;
                var target = d.Layers.First(l => l.Name == old);
                target.Name = nn;
                if (getCurrent() == old) setCurrent(nn);
                selected = nn;
            });
        }
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { DoRename(); e.Handled = true; } };
        name.LostFocus += (_, _) => { if (name.Text.Trim() != sel.Name && name.IsLoaded) DoRename(); };
        host.Children.Add(name);

        // цвят
        host.Children.Add(Label("Цвят"));
        var pal = new WrapPanel();
        foreach (var hex in Palette)
        {
            var h = hex;
            var b = new Border
            {
                Width = 18, Height = 18, Margin = new Thickness(0, 0, 3, 3), Background = BrushOf(h), CornerRadius = new CornerRadius(2), Cursor = Cursors.Hand,
                BorderBrush = string.Equals(h, sel.Color, StringComparison.OrdinalIgnoreCase) ? Brushes.Orange : Brushes.LightGray,
                BorderThickness = new Thickness(string.Equals(h, sel.Color, StringComparison.OrdinalIgnoreCase) ? 2 : 1), ToolTip = h,
            };
            b.MouseLeftButtonDown += (_, _) => Change(() => sel.Color = h);
            pal.Children.Add(b);
        }
        host.Children.Add(pal);
        var hexBox = new TextBox { Text = sel.Color, Padding = new Thickness(3, 2, 3, 2), ToolTip = "#RRGGBB, Enter = приеми" };
        hexBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var t = hexBox.Text.Trim();
            if (!t.StartsWith('#')) t = "#" + t;
            try { ColorConverter.ConvertFromString(t); }
            catch { MessageBox.Show("Невалиден цвят. Пример: #2563EB", "Слоеве"); return; }
            Change(() => sel.Color = t.ToUpperInvariant());
        };
        host.Children.Add(hexBox);

        // тип линия
        host.Children.Add(Label("Тип на линията"));
        var lt = new ComboBox { ItemsSource = LineTypes.Select(x => x.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(LineTypes, x => x.Key == sel.LineType)) };
        lt.SelectionChanged += (_, _) =>
        {
            var key = LineTypes[Math.Max(0, lt.SelectedIndex)].Key;
            if (key != sel.LineType) Change(() => sel.LineType = key);
        };
        host.Children.Add(lt);

        // дебелина
        host.Children.Add(Label("Дебелина на линията (при печат)"));
        double mm = sel.Thickness * 0.25;
        int wi = Array.IndexOf(Weights, Weights.OrderBy(w => Math.Abs(w - mm)).First());
        var lw = new ComboBox { ItemsSource = Weights.Select(w => $"{w:0.00} мм").ToList(), SelectedIndex = wi };
        lw.SelectionChanged += (_, _) =>
        {
            double t = Weights[Math.Max(0, lw.SelectedIndex)] / 0.25;
            if (Math.Abs(t - sel.Thickness) > 1e-9) Change(() => sel.Thickness = t);
        };
        host.Children.Add(lw);
    }

    static TextBlock Label(string s) => new() { Text = s, Foreground = Brushes.DimGray, Margin = new Thickness(0, 6, 0, 2) };

    void AddLayer()
    {
        var d = doc();
        int i = 1;
        while (d.Layers.Any(l => l.Name == $"Слой {i}")) i++;
        var nl = new Layer { Name = $"Слой {i}", Color = Palette[(d.Layers.Count + 3) % Palette.Length], Thickness = 1, LineType = "solid" };
        Change(() => { d.Layers.Add(nl); selected = nl.Name; });
    }

    void DeleteLayer()
    {
        var d = doc();
        var sel = d.Layers.FirstOrDefault(l => l.Name == selected);
        if (sel == null) return;
        if (d.CountOn(sel.Name) > 0) { MessageBox.Show("Слоят не е празен.", "Слоеве"); return; }
        if (d.Layers.Count <= 1) return;
        Change(() =>
        {
            d.Layers.Remove(sel);
            if (getCurrent() == sel.Name) setCurrent(d.Layers[0].Name);
            selected = getCurrent();
        });
    }
}
