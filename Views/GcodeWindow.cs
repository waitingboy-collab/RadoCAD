using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>G-кодът за C ос: преглед, проверка спрямо модела (с графика C × положение), запис като .nc и копиране;
/// проверка и на чужд .nc файл.</summary>
public class GcodeWindow : Window
{
    readonly TextBox text;
    readonly TextBlock report = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Width = 330 };
    readonly Canvas plot = new() { Width = 330, Height = 260, Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)), ClipToBounds = true };
    readonly Func<string, GcodeReport> check;
    readonly TextBlock plotTitle = new() { Text = "Проверка спрямо модела (C × положение на реда)", Foreground = Brushes.Gray, FontSize = 11 };
    readonly System.Windows.Documents.Run wrongRun = new("● друга дълбочина  ") { Foreground = Depth };
    string code;

    static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
    static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
    static readonly Brush Depth = new SolidColorBrush(Color.FromRgb(0x93, 0x33, 0xEA));
    static readonly Brush Extra = new SolidColorBrush(Color.FromRgb(0xEA, 0x58, 0x0C));

    public GcodeWindow(string title, string info, string program, string fileName, Func<string, GcodeReport> check)
    {
        this.check = check;
        code = program;
        AppWindowIcon.Apply(this);
        Title = title;
        Width = 1120; Height = 740;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        text = new TextBox
        {
            Text = program, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            AcceptsReturn = true, Padding = new Thickness(6),
        };
        var head = new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var warn = new TextBlock
        {
            Text = "Проверете програмата на машината (нулата, посоката на пробиване и цикъла) с празен ход, преди да режете.",
            Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };
        var save = new Button { Content = "💾 Запиши .nc…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var copy = new Button { Content = "📋 Копирай", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var load = new Button { Content = "📂 Провери .nc файл…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0),
                                ToolTip = "Чете програма (и от друга CAM система) и я сравнява с отворите на матрицата при същите настройки и нула" };
        var close = new Button { Content = "Затвори", Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "G-код (*.nc)|*.nc|Текст (*.txt)|*.txt|Всички файлове|*.*", FileName = fileName };
            if (dlg.ShowDialog(this) != true) return;
            File.WriteAllText(dlg.FileName, code.Replace("\r\n", "\n").Replace("\n", "\r\n"), Encoding.ASCII);   // ASCII, CR LF
            head.Text = info + $"\nЗаписан: {dlg.FileName}";
        };
        copy.Click += (_, _) => { try { Clipboard.SetText(code.Replace("\r\n", "\n").Replace("\n", "\r\n")); } catch { } };
        load.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "G-код (*.nc;*.tap;*.txt;*.ngc;*.mpf)|*.nc;*.tap;*.txt;*.ngc;*.mpf|Всички файлове|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                code = File.ReadAllText(dlg.FileName, Encoding.Latin1);
                text.Text = code;
                head.Text = $"Проверка на файл: {dlg.FileName}";
                RunCheck();
            }
            catch (Exception ex) { MessageBox.Show(this, "Файлът не може да се прочете: " + ex.Message, "G-код", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new[] { save, copy, load, close }) buttons.Children.Add(b);

        var right = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        right.Children.Add(plotTitle);
        right.Children.Add(new Border { Child = plot, BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), BorderThickness = new Thickness(1) });
        var legend = new TextBlock { FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        legend.Inlines.Add(new System.Windows.Documents.Run("● съвпада  ") { Foreground = Good });
        legend.Inlines.Add(new System.Windows.Documents.Run("✕ липсва  ") { Foreground = Bad });
        legend.Inlines.Add(wrongRun);
        legend.Inlines.Add(new System.Windows.Documents.Run("● излишен") { Foreground = Extra });
        right.Children.Add(legend);
        right.Children.Add(report);

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(warn, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        root.Children.Add(head);
        root.Children.Add(warn);
        root.Children.Add(buttons);
        root.Children.Add(right);
        root.Children.Add(text);
        Content = root;
        Loaded += (_, _) => RunCheck();
    }

    void RunCheck()
    {
        GcodeReport rep;
        try { rep = check(code); }
        catch (Exception ex) { report.Text = "Програмата не може да се прочете: " + ex.Message; report.Foreground = Bad; plot.Children.Clear(); return; }
        report.Text = rep.Text();
        report.Foreground = rep.Ok ? Good : Bad;
        plotTitle.Text = rep.Unit == "отвора" ? "Проверка спрямо модела (C × положение на реда)" : $"Проверка спрямо модела ({rep.IndexName} × дълбочина)";
        wrongRun.Text = $"● {rep.Wrong}  ";
        Draw(rep);
    }

    void Draw(GcodeReport rep)
    {
        plot.Children.Clear();
        var all = rep.Hits.Concat(rep.MissingHoles).ToList();
        if (all.Count == 0) return;
        double pMin = all.Min(h => h.Place), pMax = all.Max(h => h.Place);
        if (pMax - pMin < 1e-6) { pMin -= 1; pMax += 1; }
        const double m = 12;
        double W = plot.Width - 2 * m, H = plot.Height - 2 * m;
        // делене: 0–360° или линейно (рейка) — от най-малкото до най-голямото
        double cMin = rep.LinearIndex ? all.Min(h => h.C) : 0, cMax = rep.LinearIndex ? all.Max(h => h.C) : 360;
        if (cMax - cMin < 1e-6) cMax = cMin + 1;
        Point P(HoleHit h) => new(m + (h.C - cMin) / (cMax - cMin) * W, m + (pMax - h.Place) / (pMax - pMin) * H);
        // рамка и деления на 90°
        for (int k = 0; k <= 4; k++)
        {
            double x = m + W * k / 4;
            plot.Children.Add(new Line { X1 = x, X2 = x, Y1 = m, Y2 = m + H, Stroke = Brushes.Gainsboro, StrokeThickness = 1 });
            var t = new TextBlock { Text = rep.LinearIndex ? Geo.F(Math.Round(cMin + (cMax - cMin) * k / 4, 1)) : $"{90 * k}°", FontSize = 9, Foreground = Brushes.Gray };
            Canvas.SetLeft(t, x - 8); Canvas.SetTop(t, m + H - 1);
            plot.Children.Add(t);
        }
        double r = Math.Clamp(Math.Sqrt(W * H / Math.Max(1, all.Count)) * 0.3, 1.2, 4);
        void Dot(HoleHit h, Brush b)
        {
            var p = P(h);
            var e = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = b, ToolTip = $"ред {h.Line}: {h.PlaceAxis}{Geo.F(h.Place)} {rep.IndexName}{Geo.F(h.C)} → {h.DrillAxis}{Geo.F(h.End)}" };
            Canvas.SetLeft(e, p.X - r); Canvas.SetTop(e, p.Y - r);
            plot.Children.Add(e);
        }
        foreach (var h in rep.Hits) if (rep.Good.Contains(h)) Dot(h, Good);
        foreach (var h in rep.DepthHoles) Dot(h, Depth);
        foreach (var h in rep.ExtraHoles) Dot(h, Extra);
        foreach (var h in rep.MissingHoles)
        {
            var p = P(h); double s = Math.Max(3, r * 1.5);
            plot.Children.Add(new Line { X1 = p.X - s, Y1 = p.Y - s, X2 = p.X + s, Y2 = p.Y + s, Stroke = Bad, StrokeThickness = 1.5 });
            plot.Children.Add(new Line { X1 = p.X - s, Y1 = p.Y + s, X2 = p.X + s, Y2 = p.Y - s, Stroke = Bad, StrokeThickness = 1.5 });
        }
    }
}
