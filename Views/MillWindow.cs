using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using RadoCAD.Model;
using Path = System.Windows.Shapes.Path;

namespace RadoCAD.Views;

/// <summary>2.5D фрезоване: пътят на фрезата отгоре (оцветен по дълбочина), проверката спрямо контурите и G-кодът.</summary>
public class MillWindow : Window
{
    readonly MillResult result;
    readonly Canvas plot = new() { Width = 540, Height = 420, Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)), ClipToBounds = true };
    readonly CheckBox showRapid = new() { Content = "Бързи ходове (G0)", IsChecked = true, Margin = new Thickness(0, 0, 14, 0) };
    readonly ComboBox level = new() { MinWidth = 150 };
    readonly List<double> levels;
    /// <summary>За всеки ход (до точка i) — индексът на нивото в levels, към което принадлежи; −1 за бързите ходове.</summary>
    readonly int[] segLevel;

    /// <summary>
    /// Причислява всеки работен ход към стъпката по дълбочина, за която е: наклоненото влизане — към нивото, до което слиза,
    /// мостчетата (фрезата се вдига над тях) — към нивото, на което е рязането в момента. Бързият ход започва нов проход.
    /// </summary>
    public static int[] SegmentLevels(IReadOnlyList<MillMove> mv, IReadOnlyList<double> levels)
    {
        var res = new int[mv.Count];
        int cur = -1;
        res[0] = -1;
        for (int i = 1; i < mv.Count; i++)
        {
            var b = mv[i];
            if (b.Kind == MillMoveKind.Rapid || levels.Count == 0) { cur = -1; res[i] = -1; continue; }
            double z = Math.Min(mv[i - 1].Z, b.Z);
            int li = 0;
            while (li < levels.Count - 1 && levels[li] > z + 1e-6) li++;   // най-плиткото ниво на или под z
            if (li > cur) cur = li;
            res[i] = cur;
        }
        return res;
    }

    static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
    static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
    static readonly Brush Contour = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
    static readonly Brush RapidBrush = new SolidColorBrush(Color.FromRgb(0xF9, 0x73, 0x16));

    public MillWindow(string title, string info, MillResult r, MillCheck check, string fileName)
    {
        result = r;
        levels = r.LevelZ.Count > 0 ? r.LevelZ.OrderByDescending(z => z).ToList()
            : r.Moves.Where(m => m.Kind != MillMoveKind.Rapid && m.Z < 0).Select(m => Math.Round(m.Z, 3)).Distinct().OrderByDescending(z => z).ToList();
        segLevel = SegmentLevels(r.Moves, levels);
        AppWindowIcon.Apply(this);
        Title = title;
        Width = 1180; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var text = new TextBox
        {
            Text = r.Code, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            AcceptsReturn = true, Padding = new Thickness(6),
        };
        var head = new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var warn = new TextBlock
        {
            Text = "Проверете нулата (Z0 = горната страна на заготовката), диаметъра на фрезата и закрепването с празен ход над детайла, преди да режете.",
            Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };
        var save = new Button { Content = "💾 Запиши .nc…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var copy = new Button { Content = "📋 Копирай", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Затвори", Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        string Crlf() => r.Code.Replace("\r\n", "\n").Replace("\n", "\r\n");
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "G-код (*.nc)|*.nc|G-код (*.tap)|*.tap|G-код (*.ngc)|*.ngc|Текст (*.txt)|*.txt|Всички файлове|*.*", FileName = fileName };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, Crlf(), Encoding.ASCII);
                head.Text = info + $"\nЗаписан: {dlg.FileName}";
            }
            catch (Exception ex) { MessageBox.Show(this, "Файлът не може да се запише: " + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        copy.Click += (_, _) => { try { Clipboard.SetText(Crlf()); } catch { } };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new[] { save, copy, close }) buttons.Children.Add(b);

        level.Items.Add("Всички нива");
        foreach (var z in levels) level.Items.Add($"Ниво Z{Geo.F(z)}");
        level.SelectedIndex = 0;
        level.SelectionChanged += (_, _) => Draw();
        showRapid.Checked += (_, _) => Draw();
        showRapid.Unchecked += (_, _) => Draw();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        bar.Children.Add(showRapid);
        bar.Children.Add(level);

        var legend = new TextBlock { FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        legend.Inlines.Add(new System.Windows.Documents.Run("━ контур  ") { Foreground = Contour });
        legend.Inlines.Add(new System.Windows.Documents.Run("━ рязане (по-тъмно = по-дълбоко)  ") { Foreground = Depth(1) });
        legend.Inlines.Add(new System.Windows.Documents.Run("┅ бърз ход") { Foreground = RapidBrush });

        var report = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var l in check.Lines)
        {
            report.Inlines.Add(new System.Windows.Documents.Run(l + "\n") { Foreground = l.StartsWith("✖") ? Bad : l.StartsWith("✔") ? Good : Brushes.Gray });
        }
        foreach (var w in r.Warnings)
            report.Inlines.Add(new System.Windows.Documents.Run("⚠ " + w + "\n") { Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)) });

        // отчетът заема мястото под чертежа (и се превърта), за да не се скриват предупрежденията под бутоните
        var right = new DockPanel { Margin = new Thickness(12, 0, 0, 0), Width = 542 };
        var plotBorder = new Border { Child = plot, BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), BorderThickness = new Thickness(1) };
        foreach (var top in new FrameworkElement[] { bar, plotBorder, legend }) { DockPanel.SetDock(top, Dock.Top); right.Children.Add(top); }
        right.Children.Add(new ScrollViewer { Content = report, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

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
        Loaded += (_, _) => Draw();
    }

    /// <summary>Синьо от светло (плитко) до тъмно (дълбоко), t от 0 до 1.</summary>
    static Brush Depth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        byte L(byte a, byte b) => (byte)(a + (b - a) * t);
        var b = new SolidColorBrush(Color.FromRgb(L(0x93, 0x1E), L(0xC5, 0x3A), L(0xFD, 0x8A)));
        b.Freeze();
        return b;
    }

    void Draw()
    {
        plot.Children.Clear();
        var mv = result.Moves;
        var pts = result.Contours.SelectMany(c => c).Concat(mv.Where(m => m.Kind != MillMoveKind.Rapid).Select(m => new Point(m.X, m.Y))).ToList();
        if (pts.Count == 0) return;
        double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
        const double margin = 16;
        double sc = Math.Min((plot.Width - 2 * margin) / Math.Max(1e-6, x1 - x0), (plot.Height - 2 * margin) / Math.Max(1e-6, y1 - y0));
        double ox = margin + ((plot.Width - 2 * margin) - (x1 - x0) * sc) / 2, oy = margin + ((plot.Height - 2 * margin) - (y1 - y0) * sc) / 2;
        Point P(double x, double y) => new(ox + (x - x0) * sc, plot.Height - (oy + (y - y0) * sc));

        // контурите
        foreach (var c in result.Contours)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(P(c[0].X, c[0].Y), false, true);
                ctx.PolyLineTo(c.Skip(1).Select(p => P(p.X, p.Y)).ToList(), true, false);
            }
            g.Freeze();
            plot.Children.Add(new Path { Data = g, Stroke = Contour, StrokeThickness = 1.2 });
        }

        int? only = level.SelectedIndex > 0 ? level.SelectedIndex - 1 : null;
        double minZ = levels.Count > 0 ? levels.Min() : -1;
        // рязането: отсечките на групи по дълбочина (до 8 нюанса), бързите — отделно
        var groups = new Dictionary<int, StreamGeometry>();
        var ctxs = new Dictionary<int, StreamGeometryContext>();
        var rapid = new StreamGeometry();
        using (var rc = rapid.Open())
        {
            for (int i = 1; i < mv.Count; i++)
            {
                var a = mv[i - 1]; var b = mv[i];
                if (Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9) continue;   // само по Z — не се вижда отгоре
                if (b.Kind == MillMoveKind.Rapid)
                {
                    if (showRapid.IsChecked != true) continue;
                    rc.BeginFigure(P(a.X, a.Y), false, false);
                    rc.LineTo(P(b.X, b.Y), true, false);
                    continue;
                }
                double z = Math.Min(a.Z, b.Z);
                if (only is { } li && segLevel[i] != li) continue;
                int bucket = (int)Math.Round(7 * Math.Clamp(z / minZ, 0, 1));
                if (!ctxs.TryGetValue(bucket, out var ctx))
                {
                    var g = new StreamGeometry();
                    groups[bucket] = g;
                    ctxs[bucket] = ctx = g.Open();
                }
                ctx.BeginFigure(P(a.X, a.Y), false, false);
                ctx.LineTo(P(b.X, b.Y), true, false);
            }
        }
        foreach (var c in ctxs.Values) ((IDisposable)c).Dispose();
        foreach (var (bucket, g) in groups.OrderBy(kv => kv.Key))
        {
            g.Freeze();
            plot.Children.Add(new Path { Data = g, Stroke = Depth(bucket / 7.0), StrokeThickness = 1.1 });
        }
        rapid.Freeze();
        plot.Children.Add(new Path { Data = rapid, Stroke = RapidBrush, StrokeThickness = 0.8, StrokeDashArray = new DoubleCollection { 4, 3 } });

        // нулата
        var o = P(0, 0);
        if (o.X >= 0 && o.X <= plot.Width && o.Y >= 0 && o.Y <= plot.Height)
        {
            plot.Children.Add(new Line { X1 = o.X, Y1 = o.Y, X2 = o.X + 18, Y2 = o.Y, Stroke = Bad, StrokeThickness = 1.5 });
            plot.Children.Add(new Line { X1 = o.X, Y1 = o.Y, X2 = o.X, Y2 = o.Y - 18, Stroke = Good, StrokeThickness = 1.5 });
            var t = new TextBlock { Text = "X0 Y0", FontSize = 10, Foreground = Brushes.Gray };
            Canvas.SetLeft(t, o.X + 3); Canvas.SetTop(t, o.Y + 1);
            plot.Children.Add(t);
        }
    }
}
