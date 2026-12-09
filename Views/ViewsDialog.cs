using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Настройки за генериране на 2D изгледи от 3D модела.</summary>
public class ViewsDialog : Window
{
    readonly CheckBox front = new() { Content = "Изглед отпред (главен)", IsChecked = true };
    readonly CheckBox top = new() { Content = "Изглед отгоре (под главния)", IsChecked = true };
    readonly CheckBox left = new() { Content = "Изглед отляво (вдясно от главния)", IsChecked = true };
    readonly CheckBox section = new() { Content = "Разрез A–A (фронтален)", IsChecked = true };
    readonly CheckBox hidden = new() { Content = "Скрити ръбове (прекъсната линия)", IsChecked = true };
    readonly CheckBox labels = new() { Content = "Надписи под изгледите", IsChecked = true };
    readonly CheckBox onlySel = new() { Content = "Само избраното тяло" };
    readonly TextBox gap = new() { Text = "25" };
    readonly TextBox secY = new();
    readonly TextBox hatch = new() { Text = "3" };

    public bool WantFront => front.IsChecked == true;
    public bool WantTop => top.IsChecked == true;
    public bool WantLeft => left.IsChecked == true;
    public bool WantSection => section.IsChecked == true;
    public bool Hidden => hidden.IsChecked == true;
    public bool Labels => labels.IsChecked == true;
    public bool OnlySelected => onlySel.IsChecked == true;
    public double Gap { get; private set; } = 25;
    public double SectionY { get; private set; }
    public double HatchStep { get; private set; } = 3;

    public ViewsDialog(bool hasSelection, double defaultSectionY)
    {
        AppWindowIcon.Apply(this);
        Title = "2D изгледи от 3D модела";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        onlySel.IsEnabled = hasSelection;
        onlySel.IsChecked = hasSelection;
        secY.Text = Geo.F(defaultSectionY);

        var sp = new StackPanel { Margin = new Thickness(18), Width = 330 };
        sp.Children.Add(new TextBlock
        {
            Text = "Европейска проекция (метод E, БДС/ISO): изгледът отгоре е под главния, изгледът отляво — вдясно.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 10),
        });
        foreach (var c in new[] { front, top, left, section, hidden, labels, onlySel })
        {
            c.Margin = new Thickness(0, 3, 0, 3);
            sp.Children.Add(c);
        }
        void Row(string label, TextBox tb)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            tb.Padding = new Thickness(3, 2, 3, 2);
            Grid.SetColumn(tb, 1);
            g.Children.Add(l);
            g.Children.Add(tb);
            sp.Children.Add(g);
        }
        Row("Разстояние между изгледите (мм)", gap);
        Row("Равнина на разреза: Y =", secY);
        Row("Стъпка на щриховката (мм)", hatch);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "Генерирай", IsDefault = true, MinWidth = 100, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) =>
        {
            if (!Num(gap.Text, out var g) || !Num(secY.Text, out var y) || !Num(hatch.Text, out var h) || g < 0 || h <= 0)
            {
                MessageBox.Show(this, "Въведете валидни числа.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!(WantFront || WantTop || WantLeft || WantSection))
            {
                MessageBox.Show(this, "Изберете поне един изглед.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Gap = g; SectionY = y; HatchStep = h;
            DialogResult = true;
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        Content = sp;
    }

    static bool Num(string s, out double v) => Geo.TryNum(s.Replace(',', '.'), out v);
}
