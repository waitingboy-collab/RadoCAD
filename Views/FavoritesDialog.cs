using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// 0.48 — „Настрой Любими“ (FAV): вляво всички команди от лентите с отметка и търсене,
/// вдясно избраните по ред (▲ ▼ ✕). OK записва, „По подразбиране“ връща първоначалния избор.
/// </summary>
public class FavoritesDialog : Window
{
    readonly IReadOnlyList<(CommandEntry Entry, Geometry? Icon)> all;
    readonly Dictionary<string, (CommandEntry Entry, Geometry? Icon)> byKey;
    public List<string> Result { get; private set; }

    readonly TextBox search = new() { Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0, 0, 0, 6) };
    readonly StackPanel left = new(), right = new();
    readonly TextBlock count = new() { Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };

    public FavoritesDialog(IReadOnlyList<(CommandEntry Entry, Geometry? Icon)> catalog, IEnumerable<string> current)
    {
        AppWindowIcon.Apply(this);
        all = catalog;
        byKey = catalog.ToDictionary(c => c.Entry.Key);
        Result = current.Where(byKey.ContainsKey).ToList();

        Title = "Любими — бърз достъп (FAV)";
        Width = 820; Height = Math.Min(640, SystemParameters.WorkArea.Height - 60);
        MinWidth = 600; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var root = new DockPanel { Margin = new Thickness(14) };
        var hint = new TextBlock
        {
            Text = "Отбележете командите, които искате винаги подръка — те стоят в лентата под менюто и пускат командата в нейния раздел (2D, 3D или Сглобка). " +
                   "Бързо добавяне и без този прозорец: ☆ в падащите списъци на лентите или десен бутон върху бутон.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 10),
        };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var reset = new Button { Content = "По подразбиране", Padding = new Thickness(10, 4, 10, 4) };
        reset.Click += (_, _) => { Result = Favorites.Normalize(null, byKey.Keys.ToHashSet()); Fill(); };
        var clear = new Button { Content = "Изчисти", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
        clear.Click += (_, _) => { Result.Clear(); Fill(); };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        var okPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        okPanel.Children.Add(ok); okPanel.Children.Add(cancel);
        DockPanel.SetDock(okPanel, Dock.Right);
        buttons.Children.Add(okPanel);
        var lp = new StackPanel { Orientation = Orientation.Horizontal };
        lp.Children.Add(reset); lp.Children.Add(clear);
        buttons.Children.Add(lp);
        root.Children.Add(buttons);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });

        var lcol = new DockPanel();
        var ltitle = new TextBlock { Text = "Всички команди", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(ltitle, Dock.Top); lcol.Children.Add(ltitle);
        var sl = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        var slbl = new TextBlock { Text = "Търси:", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 6, 0) };
        DockPanel.SetDock(slbl, Dock.Left);
        sl.Children.Add(slbl); sl.Children.Add(search);
        DockPanel.SetDock(sl, Dock.Top); lcol.Children.Add(sl);
        lcol.Children.Add(Framed(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));
        grid.Children.Add(lcol);

        var rcol = new DockPanel();
        Grid.SetColumn(rcol, 2);
        var rtitle = new TextBlock { Text = "В лентата „Любими“ (по ред)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(rtitle, Dock.Top); rcol.Children.Add(rtitle);
        DockPanel.SetDock(count, Dock.Bottom); rcol.Children.Add(count);
        rcol.Children.Add(Framed(new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));
        grid.Children.Add(rcol);
        root.Children.Add(grid);

        Content = root;
        search.TextChanged += (_, _) => FillLeft();
        Loaded += (_, _) => search.Focus();
        Fill();
    }

    static Border Framed(UIElement child) => new()
    {
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = child,
    };

    void Fill() { FillLeft(); FillRight(); }

    static Path CmdIcon(Geometry? g) => new()
    {
        Data = g, Width = 16, Height = 16, Stretch = Stretch.Uniform, Stroke = Brushes.DimGray, StrokeThickness = 1.4,
        Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    void FillLeft()
    {
        left.Children.Clear();
        string? lastGroup = null;
        foreach (var (e, icon) in Favorites.Grouped(Favorites.Filter(all.Select(a => a.Entry), search.Text)).Select(x => byKey[x.Key]))
        {
            if (e.Group != lastGroup)
            {
                left.Children.Add(new TextBlock { Text = e.Group, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.SlateGray, Margin = new Thickness(6, lastGroup == null ? 4 : 10, 0, 2) });
                lastGroup = e.Group;
            }
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(CmdIcon(icon));
            sp.Children.Add(new TextBlock { Text = e.Name, MinWidth = 200, VerticalAlignment = VerticalAlignment.Center });
            if (e.Cmd.Length > 0) sp.Children.Add(new TextBlock { Text = e.Cmd, Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            var cb = new CheckBox { Content = sp, IsChecked = Result.Contains(e.Key), Margin = new Thickness(6, 2, 6, 2), VerticalContentAlignment = VerticalAlignment.Center };
            var key = e.Key;
            cb.Click += (_, _) =>
            {
                if (cb.IsChecked == true)
                {
                    if (!Result.Contains(key))
                    {
                        if (Result.Count >= Favorites.Max) { cb.IsChecked = false; MessageBox.Show(this, $"Най-много {Favorites.Max} команди.", "Любими"); return; }
                        Result.Add(key);
                    }
                }
                else Result.Remove(key);
                FillRight();
            };
            left.Children.Add(cb);
        }
        if (left.Children.Count == 0)
            left.Children.Add(new TextBlock { Text = "Няма такава команда.", Foreground = Brushes.Gray, Margin = new Thickness(8) });
    }

    void FillRight()
    {
        right.Children.Clear();
        for (int i = 0; i < Result.Count; i++)
        {
            var (e, icon) = byKey[Result[i]];
            var row = new DockPanel { Margin = new Thickness(6, 2, 4, 2) };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(tools, Dock.Right);
            var key = e.Key;
            tools.Children.Add(Small("▲", "Наляво (по-напред)", i > 0, () => Favorites.Move(Result, key, -1)));
            tools.Children.Add(Small("▼", "Надясно (по-назад)", i < Result.Count - 1, () => Favorites.Move(Result, key, +1)));
            tools.Children.Add(Small("✕", "Махни", true, () => Result.Remove(key)));
            row.Children.Add(tools);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(CmdIcon(icon));
            sp.Children.Add(new TextBlock { Text = e.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(new TextBlock { Text = "  " + Favorites.TabNames[e.Tab], Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(sp);
            right.Children.Add(row);
        }
        if (Result.Count == 0)
            right.Children.Add(new TextBlock { Text = "Празно — отбележете команди вляво.", Foreground = Brushes.Gray, Margin = new Thickness(8) });
        count.Text = $"{Result.Count} от най-много {Favorites.Max}";
    }

    Button Small(string text, string tip, bool enabled, Action act)
    {
        var b = new Button { Content = text, ToolTip = tip, IsEnabled = enabled, Width = 26, Height = 24, Margin = new Thickness(2, 0, 0, 0), Padding = new Thickness(0) };
        b.Click += (_, _) => { act(); Fill(); };
        return b;
    }
}
