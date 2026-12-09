using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Малък диалог с полета за въвеждане.</summary>
public class ParamDialog : Window
{
    readonly List<TextBox> boxes = new();
    public string[] Values => boxes.Select(b => b.Text).ToArray();

    public ParamDialog(string title, params (string Label, string Value)[] fields)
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
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        for (int i = 0; i < fields.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock { Text = fields[i].Label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            var tb = new TextBox { Text = fields[i].Value, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(4, 3, 4, 3) };
            Grid.SetRow(lbl, i); Grid.SetRow(tb, i); Grid.SetColumn(tb, 1);
            grid.Children.Add(lbl); grid.Children.Add(tb);
            boxes.Add(tb);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        Grid.SetRow(buttons, fields.Length); Grid.SetColumnSpan(buttons, 2);
        grid.Children.Add(buttons);
        Content = grid;
        Loaded += (_, _) => { if (boxes.Count > 0) { boxes[0].Focus(); boxes[0].SelectAll(); } };
    }

    public static double[]? AskNumbers(Window owner, string title, params (string Label, double Value)[] fields)
    {
        while (true)
        {
            var dlg = new ParamDialog(title, fields.Select(f => (f.Label, Geo.F(f.Value))).ToArray()) { Owner = owner };
            if (dlg.ShowDialog() != true) return null;
            var vals = new double[fields.Length];
            bool ok = true;
            for (int i = 0; i < fields.Length; i++)
            {
                if (!Geo.TryNum(dlg.Values[i].Replace(',', '.'), out vals[i])) { ok = false; break; }
                fields[i].Value = vals[i];
            }
            if (ok) return vals;
            MessageBox.Show(owner, "Въведете валидни числа.", title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static string? AskText(Window owner, string title, string label, string value)
    {
        var dlg = new ParamDialog(title, (label, value)) { Owner = owner };
        return dlg.ShowDialog() == true ? dlg.Values[0] : null;
    }
}
