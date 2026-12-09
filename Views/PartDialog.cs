using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Библиотека със стандартни детайли: вид, размер, дължина, изглед и ъгъл, с преглед.</summary>
public class PartDialog : Window
{
    static readonly string[] Kinds = { "Болт с шестостенна глава (ISO 4014 / 4017)", "Гайка шестостенна (ISO 4032)", "Шайба (ISO 7089)", "Сачмен лагер 62xx (ISO 15)", "Сачмен лагер 63xx (ISO 15)" };
    static int lastKind, lastSize = 5, lastView;   // M10
    /// <summary>Видът, избран предварително при следващото отваряне (0 болт, 1 гайка, 2 шайба, 3 лагер 62xx, 4 лагер 63xx).</summary>
    public static int? Preselect;
    static double lastLen = 40, lastAngle;
    static bool lastFull;

    readonly ComboBox kind = new() { Width = 300 }, size = new() { Width = 120 }, view = new() { Width = 160 };
    readonly TextBox length = new() { Width = 80, Padding = new Thickness(4, 2, 4, 2) }, angle = new() { Width = 80, Padding = new Thickness(4, 2, 4, 2) };
    readonly CheckBox full = new() { Content = "Резба по цялата дължина (ISO 4017)", Margin = new Thickness(0, 4, 0, 0) };
    readonly Image preview = new() { Width = 300, Height = 220, Stretch = Stretch.Uniform };
    readonly TextBlock info = new() { Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Width = 300, Margin = new Thickness(0, 6, 0, 0) };
    readonly FrameworkElement lenRow, fullRow;

    public GroupEntity? Result { get; private set; }

    public PartDialog()
    {
        AppWindowIcon.Apply(this);
        Title = "Стандартни детайли";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("CadSurfaceBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        foreach (var k in Kinds) kind.Items.Add(k);
        view.Items.Add("Отстрани / сечение");
        view.Items.Add("Отгоре (по оста)");
        length.Text = Geo.F(lastLen);
        angle.Text = Geo.F(lastAngle);
        full.IsChecked = lastFull;

        var left = new StackPanel { Margin = new Thickness(16) };
        left.Children.Add(Row("Детайл", kind));
        left.Children.Add(Row("Размер", size));
        lenRow = Row("Дължина (мм)", length);
        left.Children.Add(lenRow);
        fullRow = full;
        left.Children.Add(full);
        left.Children.Add(Row("Изглед", view));
        left.Children.Add(Row("Ъгъл (°)", angle));
        left.Children.Add(new TextBlock
        {
            Text = "След OK щракнете точката на вмъкване. Детайлът е група — мести се като едно цяло (X = разбий).",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Width = 300, Margin = new Thickness(0, 10, 0, 0),
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "Вмъкни", IsDefault = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        left.Children.Add(buttons);

        var right = new StackPanel { Margin = new Thickness(0, 16, 16, 16) };
        right.Children.Add(new Border { Child = preview, BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), BorderThickness = new Thickness(1), Padding = new Thickness(6) });
        right.Children.Add(info);

        var root = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        kind.SelectionChanged += (_, _) => { FillSizes(); Update(); };
        size.SelectionChanged += (_, _) => Update();
        view.SelectionChanged += (_, _) => Update();
        length.TextChanged += (_, _) => Update();
        angle.TextChanged += (_, _) => Update();
        full.Click += (_, _) => Update();
        kind.SelectedIndex = Preselect ?? lastKind;
        Preselect = null;
        view.SelectedIndex = lastView;
        FillSizes();
        if (lastSize < size.Items.Count) size.SelectedIndex = lastSize;
        Update();
    }

    static FrameworkElement Row(string label, FrameworkElement el)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        el.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(el, 1);
        g.Children.Add(el);
        return g;
    }

    bool IsBearing => kind.SelectedIndex >= 3;

    void FillSizes()
    {
        int keep = size.SelectedIndex;
        size.Items.Clear();
        if (IsBearing)
            foreach (var b in kind.SelectedIndex == 3 ? StdParts.Bearings62 : StdParts.Bearings63) size.Items.Add($"{b.Name}  ({Geo.F(b.d)}×{Geo.F(b.D)}×{Geo.F(b.B)})");
        else
            foreach (var m in StdParts.Sizes) size.Items.Add(m.Name);
        size.SelectedIndex = Math.Clamp(keep, 0, size.Items.Count - 1);
        lenRow.Visibility = kind.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        fullRow.Visibility = kind.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    GroupEntity? Build(out string err)
    {
        err = "";
        if (kind.SelectedIndex < 0 || size.SelectedIndex < 0) return null;
        var v = view.SelectedIndex == 1 ? StdParts.View.Top : StdParts.View.Side;
        if (!Geo.TryNum(angle.Text.Replace(',', '.'), out var ang)) { err = "Ъгълът трябва да е число."; return null; }
        GroupEntity g;
        switch (kind.SelectedIndex)
        {
            case 0:
                if (!Geo.TryNum(length.Text.Replace(',', '.'), out var len) || len <= 0) { err = "Дължината трябва да е положително число."; return null; }
                var m = StdParts.Sizes[size.SelectedIndex];
                if (len < 2 * m.P) { err = "Дължината е твърде малка."; return null; }
                g = StdParts.Bolt(m, len, full.IsChecked == true, v);
                break;
            case 1: g = StdParts.Nut(StdParts.Sizes[size.SelectedIndex], v); break;
            case 2: g = StdParts.Washer(StdParts.Sizes[size.SelectedIndex], v); break;
            default:
                var b = (kind.SelectedIndex == 3 ? StdParts.Bearings62 : StdParts.Bearings63)[size.SelectedIndex];
                g = StdParts.BearingPart(b, v);
                break;
        }
        return StdParts.Rotated(g, ang);
    }

    void Update()
    {
        if (!IsInitialized && preview == null) return;
        var g = Build(out var err);
        if (g == null) { info.Text = err; preview.Source = null; return; }
        info.Text = g.Name;
        if (kind.SelectedIndex <= 2 && size.SelectedIndex >= 0)
        {
            var m = StdParts.Sizes[size.SelectedIndex];
            info.Text += $"\nd = {Geo.F(m.D)}, P = {Geo.F(m.P)}, s = {Geo.F(m.S)}, k = {Geo.F(m.K)}, m = {Geo.F(m.M)}, шайба {Geo.F(m.Wd1)}/{Geo.F(m.Wd2)}×{Geo.F(m.Wh)}";
        }
        preview.Source = Render(g);
    }

    /// <summary>Рисува групата в картинка за прегледа (цветовете на стандартните слоеве).</summary>
    static ImageSource Render(GroupEntity g)
    {
        var layers = Layer.Defaults();
        var b = g.Bounds();
        double size = Math.Max(b.Width, b.Height);
        double k = 280 / Math.Max(size, 1e-6);
        var vt = new ViewTransform { Scale = k, OffsetX = 150 - (b.X + b.Width / 2) * k, OffsetY = 110 + (b.Y + b.Height / 2) * k };
        var dg = new DrawingGroup();
        using (var dc = dg.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 300, 220));
            foreach (var e in new[] { g }.Leaves())
            {
                var l = layers.FirstOrDefault(x => x.Name == e.Layer) ?? layers[0];
                var br = new SolidColorBrush((Color)ColorConverter.ConvertFromString(l.Color));
                var pen = new Pen(br, l.Thickness * 0.7)
                {
                    DashStyle = l.LineType switch { "dashed" => new DashStyle(new double[] { 6, 3 }, 0), "center" => new DashStyle(new double[] { 12, 3, 2, 3 }, 0), _ => DashStyles.Solid },
                };
                e.Render(dc, new RenderCtx(vt, pen, br, 1.0));
            }
        }
        dg.Freeze();
        return new DrawingImage(dg);
    }

    void Accept()
    {
        var g = Build(out var err);
        if (g == null) { MessageBox.Show(this, err, Title); return; }
        lastKind = kind.SelectedIndex; lastSize = size.SelectedIndex; lastView = view.SelectedIndex;
        if (Geo.TryNum(length.Text.Replace(',', '.'), out var len)) lastLen = len;
        if (Geo.TryNum(angle.Text.Replace(',', '.'), out var a)) lastAngle = a;
        lastFull = full.IsChecked == true;
        Result = g;
        DialogResult = true;
    }
}
