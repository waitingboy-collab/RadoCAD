using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RadoCAD.Views;

/// <summary>
/// Завъртане на зъбната предавка: плъзгач за ъгъла на водещото колело, ▶/⏸ за непрекъснато въртене и
/// списък с ъглите (преместванията) на свързаните детайли. setAngle(ъгъл в °) връща текста за списъка.
/// </summary>
public class GearTurnWindow : Window
{
    readonly Func<double, int, double, string> setAngle;
    readonly ComboBox mode = new() { Width = 420, Margin = new Thickness(0, 2, 0, 8) };
    readonly TextBox rpm = new() { Text = "100", Width = 80, Margin = new Thickness(6, 0, 0, 0) };
    int curMode;
    readonly Slider slider = new() { Minimum = -720, Maximum = 720, Value = 0, TickFrequency = 90, IsSnapToTickEnabled = false, Width = 420 };
    readonly Slider speed = new() { Minimum = 1, Maximum = 30, Value = 6, Width = 160 };
    readonly TextBlock angle = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly Button play = new() { Content = "▶ Върти", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
    double current;

    /// <summary>true = остави завъртяното положение.</summary>
    public bool Keep { get; private set; }

    /// <summary>modes — режимите (null = само един); setAngle(ъгъл °, режим, входни об/мин) → текста за списъка.</summary>
    public GearTurnWindow(string title, string info, string[]? modes, Func<double, int, double, string> setAngle)
    {
        this.setAngle = setAngle;
        AppWindowIcon.Apply(this);
        Title = title;
        Width = 680; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        ResizeMode = ResizeMode.NoResize;

        var root = new StackPanel { Margin = new Thickness(14) };
        root.Children.Add(new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        if (modes != null && modes.Length > 1)
        {
            root.Children.Add(new TextBlock { Text = "Режим:", Foreground = Brushes.Gray });
            foreach (var m in modes) mode.Items.Add(m);
            mode.SelectedIndex = 0;
            root.Children.Add(mode);
        }
        var rp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        rp.Children.Add(new TextBlock { Text = "Обороти на входа (об/мин):", VerticalAlignment = VerticalAlignment.Center });
        rp.Children.Add(rpm);
        root.Children.Add(rp);
        root.Children.Add(new TextBlock { Text = "Ъгъл на входа — водещото колело (при „слънчевото стои“ — венецът), °:", Foreground = Brushes.Gray });
        root.Children.Add(slider);
        root.Children.Add(angle);
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        sp.Children.Add(play);
        var zero = new Button { Content = "↺ Нула", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(zero);
        sp.Children.Add(new TextBlock { Text = "Скорост:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        sp.Children.Add(speed);
        root.Children.Add(sp);
        root.Children.Add(new Border { Child = status, BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), BorderThickness = new Thickness(1), Padding = new Thickness(8), Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) });

        var keep = new Button { Content = "Остави така", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Детайлите остават в завъртяното положение (Ctrl+Z го връща)" };
        var back = new Button { Content = "Върни и затвори", Padding = new Thickness(12, 4, 12, 4), IsCancel = true, IsDefault = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(keep);
        buttons.Children.Add(back);
        root.Children.Add(buttons);
        Content = root;

        slider.ValueChanged += (_, e) => Apply(e.NewValue);
        mode.SelectionChanged += (_, _) =>
        {
            // връщане в нулата в стария режим, после новият
            timer.Stop(); play.Content = "▶ Върти";
            slider.Value = 0;
            Apply(0);
            curMode = Math.Max(0, mode.SelectedIndex);
            Apply(0);
        };
        rpm.TextChanged += (_, _) => Apply(current);
        play.Click += (_, _) =>
        {
            if (timer.IsEnabled) { timer.Stop(); play.Content = "▶ Върти"; }
            else { timer.Start(); play.Content = "⏸ Спри"; }
        };
        zero.Click += (_, _) => slider.Value = 0;
        timer.Tick += (_, _) =>
        {
            double v = current + speed.Value;
            if (v > slider.Maximum) v -= slider.Maximum - slider.Minimum;   // на кръг
            slider.Value = v;
        };
        keep.Click += (_, _) => { Keep = true; Close(); };
        Closed += (_, _) => timer.Stop();
        Loaded += (_, _) => Apply(0);
    }

    void Apply(double deg)
    {
        current = deg;
        angle.Text = $"{deg:0.#}°  ({deg / 360:0.###} об.)";
        double n = double.TryParse(rpm.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        status.Text = setAngle(deg, curMode, n);
    }
}
