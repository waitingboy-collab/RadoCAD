using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Диалог за масив: правоъгълен (редове × колони) или кръгов (брой, ъгъл).</summary>
public class ArrayDialog : Window
{
    readonly RadioButton rect = new() { Content = "Правоъгълен", IsChecked = true, Margin = new Thickness(0, 0, 16, 0) };
    readonly RadioButton polar = new() { Content = "Кръгов (около точка)" };
    readonly TextBox rows = Box("1"), cols = Box("4"), dy = Box("20"), dx = Box("20");
    readonly TextBox count = Box("6"), fill = Box("360");
    readonly CheckBox rotate = new() { Content = "Завъртай копията", IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
    readonly StackPanel rectPanel = new(), polarPanel = new();

    public bool IsPolar => polar.IsChecked == true;
    public int Rows, Cols, Count;
    public double Dx, Dy, Fill;
    public bool RotateItems => rotate.IsChecked == true;

    static TextBox Box(string v) => new() { Text = v, Width = 90, Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(0, 3, 0, 3) };

    public ArrayDialog(bool polarDefault, int polarCount, double polarFill)
    {
        AppWindowIcon.Apply(this);
        Title = "Масив";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        polar.IsChecked = polarDefault;
        rect.IsChecked = !polarDefault;
        count.Text = polarCount.ToString();
        fill.Text = Geo.F(polarFill);

        var root = new StackPanel { Margin = new Thickness(16) };
        var kind = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        kind.Children.Add(rect);
        kind.Children.Add(polar);
        root.Children.Add(kind);

        rectPanel.Children.Add(Row("Редове (по Y)", rows));
        rectPanel.Children.Add(Row("Колони (по X)", cols));
        rectPanel.Children.Add(Row("Разстояние между редовете", dy));
        rectPanel.Children.Add(Row("Разстояние между колоните", dx));
        rectPanel.Children.Add(Hint("Отрицателно разстояние = надолу / наляво."));
        polarPanel.Children.Add(Row("Брой (с оригинала)", count));
        polarPanel.Children.Add(Row("Общ ъгъл°", fill));
        polarPanel.Children.Add(rotate);
        polarPanel.Children.Add(Hint("След OK щракнете центъра на масива в чертежа."));
        root.Children.Add(rectPanel);
        root.Children.Add(polarPanel);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;

        void Sync() { rectPanel.Visibility = IsPolar ? Visibility.Collapsed : Visibility.Visible; polarPanel.Visibility = IsPolar ? Visibility.Visible : Visibility.Collapsed; }
        rect.Checked += (_, _) => Sync();
        polar.Checked += (_, _) => Sync();
        Sync();
    }

    static FrameworkElement Row(string label, TextBox tb)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(tb, 1);
        g.Children.Add(l);
        g.Children.Add(tb);
        return g;
    }

    static TextBlock Hint(string s) => new() { Text = s, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };

    static bool Num(TextBox b, out double v) => Geo.TryNum(b.Text.Replace(',', '.'), out v);

    void Accept()
    {
        if (IsPolar)
        {
            if (!Num(count, out var c) || c < 2 || !Num(fill, out var f) || Math.Abs(f) < 1e-9)
            { MessageBox.Show(this, "Брой ≥ 2 и ъгъл ≠ 0.", Title); return; }
            Count = (int)Math.Round(c); Fill = Math.Clamp(f, -360, 360);
        }
        else
        {
            if (!Num(rows, out var r) || !Num(cols, out var c) || r < 1 || c < 1 || r * c < 2 || !Num(dx, out Dx) || !Num(dy, out Dy))
            { MessageBox.Show(this, "Редове и колони ≥ 1 (общо поне 2), разстоянията — числа.", Title); return; }
            Rows = (int)Math.Round(r); Cols = (int)Math.Round(c);
            if (Rows * Cols > 10000) { MessageBox.Show(this, "Твърде много копия (над 10 000).", Title); return; }
        }
        DialogResult = true;
    }
}
