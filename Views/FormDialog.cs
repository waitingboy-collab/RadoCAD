using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// Диалог, който редактира избрани свойства на обект (числа, цели числа, отметки, изброявания)
/// — напр. параметрите на нова операция. Промените се прилагат само при OK.
/// </summary>
public class FormDialog : Window
{
    readonly List<Func<bool>> apply = new();

    FormDialog(string title, object obj, string[] names, string? note)
    {
        AppWindowIcon.Apply(this);
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        int row = 0;
        Control? first = null;
        if (note != null)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var tb = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 420 };
            Grid.SetColumnSpan(tb, 2);
            grid.Children.Add(tb);
            row++;
        }
        foreach (var name in names)
        {
            var p = obj.GetType().GetProperty(name);
            if (p == null) continue;
            string label = p.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? p.Name;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Control ctl;
            var t = p.PropertyType;
            if (t == typeof(bool))
            {
                // дълъг текст се пренася на нов ред, вместо да се отрязва в колоната от 240
                var cb = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = (bool)p.GetValue(obj)!, Margin = new Thickness(0, 6, 0, 6) };
                apply.Add(() => { p.SetValue(obj, cb.IsChecked == true); return true; });
                Grid.SetColumn(cb, 1);
                ctl = cb;
            }
            else
            {
                var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
                Grid.SetRow(lbl, row);
                grid.Children.Add(lbl);
                if (t.IsEnum)
                {
                    var values = Enum.GetValues(t).Cast<object>().ToList();
                    string Name(object v) => t.GetField(v.ToString()!)?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? v.ToString()!;
                    var combo = new ComboBox { ItemsSource = values.Select(Name).ToList(), SelectedIndex = values.IndexOf(p.GetValue(obj)!), Margin = new Thickness(0, 4, 0, 4) };
                    // дългите имена се отрязват в колоната — целият текст е в подсказката
                    combo.ToolTip = combo.SelectedItem;
                    combo.SelectionChanged += (_, _) => combo.ToolTip = combo.SelectedItem;
                    apply.Add(() => { if (combo.SelectedIndex >= 0) p.SetValue(obj, values[combo.SelectedIndex]); return true; });
                    ctl = combo;
                }
                else
                {
                    string text = t == typeof(double) ? Geo.F((double)p.GetValue(obj)!) : p.GetValue(obj)?.ToString() ?? "";
                    var tb = new TextBox { Text = text, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(4, 3, 4, 3) };
                    apply.Add(() =>
                    {
                        var s = tb.Text.Trim().Replace(',', '.');
                        if (t == typeof(double)) { if (!Geo.TryNum(s, out var v)) return false; p.SetValue(obj, v); }
                        else if (t == typeof(int)) { if (!int.TryParse(s, out var v)) return false; p.SetValue(obj, v); }
                        else if (t == typeof(string)) p.SetValue(obj, tb.Text);
                        return true;
                    });
                    ctl = tb;
                }
                Grid.SetColumn(ctl, 1);
            }
            Grid.SetRow(ctl, row);
            grid.Children.Add(ctl);
            first ??= ctl;
            row++;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 10, 16, 16) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) =>
        {
            if (apply.All(a => a())) DialogResult = true;
            else MessageBox.Show(this, "Въведете валидни числа.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        // дълга форма (напр. фрезоването) не бива да излиза извън екрана: полетата се превъртат, бутоните остават видими
        grid.Margin = new Thickness(16, 16, 16 + SystemParameters.VerticalScrollBarWidth, 0);
        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(scroll);
        Content = root;
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            if (Top + ActualHeight > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - ActualHeight);
            if (Top < wa.Top) Top = wa.Top;
            first?.Focus(); if (first is TextBox b) b.SelectAll();
        };
    }

    /// <summary>Редактира свойствата names на obj. Връща false при отказ (obj не се променя).</summary>
    public static bool Edit(Window owner, string title, object obj, string? note, params string[] names)
        => new FormDialog(title, obj, names, note) { Owner = owner }.ShowDialog() == true;

    /// <summary>Избор от няколко бутона; −1 при отказ.</summary>
    public static int Choose(Window owner, string title, string prompt, params string[] options)
    {
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Owner = owner,
            Background = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = 13,
        };
        int result = -1;
        var sp = new StackPanel { Margin = new Thickness(16), MinWidth = 300 };
        sp.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), MaxWidth = 420 });
        for (int i = 0; i < options.Length; i++)
        {
            int k = i;
            var b = new Button { Content = options[i], Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 2, 0, 2), HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.White };
            b.Click += (_, _) => { result = k; w.DialogResult = true; };
            sp.Children.Add(b);
        }
        var cancel = new Button { Content = "Отказ", IsCancel = true, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 80 };
        sp.Children.Add(cancel);
        w.Content = sp;
        w.Loaded += (_, _) => (sp.Children[1] as Button)?.Focus();
        return w.ShowDialog() == true ? result : -1;
    }
}
