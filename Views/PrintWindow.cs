using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Печат по мащаб: формат, ориентация, мащаб, рамка и щампа, преглед преди печат.</summary>
public class PrintWindow : Window
{
    const double Mm = 96 / 25.4; // DIP на мм

    static readonly (string Name, double W, double H, PageMediaSizeName Media)[] Papers =
    {
        ("A4", 210, 297, PageMediaSizeName.ISOA4),
        ("A3", 297, 420, PageMediaSizeName.ISOA3),
        ("A2", 420, 594, PageMediaSizeName.ISOA2),
    };

    static readonly (string Label, double F)[] Scales =
    {
        ("1:1", 1), ("1:2", 0.5), ("1:2.5", 0.4), ("1:5", 0.2), ("1:10", 0.1), ("1:20", 0.05),
        ("2:1", 2), ("5:1", 5), ("10:1", 10), ("Вмести в листа", 0),
    };

    readonly CadDocument doc;
    readonly List<Entity2D> selection;
    readonly ComboBox paper = new(), orient = new(), scale = new(), range = new();
    readonly CheckBox mono = new() { Content = "Черно-бял печат", IsChecked = true };
    readonly CheckBox frame = new() { Content = "Рамка и щампа", IsChecked = true };
    readonly CheckBox bomChk = new() { Content = "Спецификация над щампата", IsChecked = true };
    readonly TextBox title = new(), author = new(), material = new(), number = new();
    readonly TextBlock info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    readonly Image preview = new() { Stretch = Stretch.Uniform };

    public PrintWindow(CadDocument doc, List<Entity2D> selection, string drawingName)
    {
        this.doc = doc;
        this.selection = selection;
        AppWindowIcon.Apply(this);
        Title = "Печат по мащаб";
        Width = 1000; Height = 700; MinWidth = 760; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("CadSurfaceBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        foreach (var p in Papers) paper.Items.Add(p.Name);
        paper.SelectedIndex = 0;
        orient.Items.Add("Пейзаж (хоризонтално)");
        orient.Items.Add("Портрет (вертикално)");
        orient.SelectedIndex = 0;
        foreach (var s in Scales) scale.Items.Add(s.Label);
        scale.SelectedIndex = 0;
        range.Items.Add("Целият чертеж");
        range.Items.Add($"Само избраното ({selection.Count})");
        range.SelectedIndex = selection.Count > 0 ? 1 : 0;
        if (selection.Count == 0) range.IsEnabled = false;
        title.Text = drawingName;
        author.Text = Environment.UserName;

        var left = new StackPanel { Margin = new Thickness(16), Width = 260 };
        void Row(string label, FrameworkElement el)
        {
            left.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 2) });
            left.Children.Add(el);
        }
        Row("Формат на листа", paper);
        Row("Ориентация", orient);
        Row("Мащаб", scale);
        Row("Какво да се печата", range);
        mono.Margin = new Thickness(0, 12, 0, 0);
        frame.Margin = new Thickness(0, 6, 0, 0);
        left.Children.Add(mono);
        left.Children.Add(frame);
        bomChk.Margin = new Thickness(0, 6, 0, 0);
        bomChk.IsEnabled = doc.Bom.Count > 0;
        if (doc.Bom.Count == 0) { bomChk.IsChecked = false; bomChk.Content = "Спецификация (празна — команда BOM)"; }
        left.Children.Add(bomChk);
        Row("Наименование", title);
        Row("Чертежен номер", number);
        Row("Чертал", author);
        Row("Материал", material);
        left.Children.Add(info);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var printContent = new StackPanel { Orientation = Orientation.Horizontal };
        printContent.Children.Add(new Path
        {
            Data = (Geometry)Application.Current.FindResource("Icon.Print"),
            Width = 17, Height = 17, Stretch = Stretch.Uniform, Fill = Brushes.Transparent,
            Stroke = Brushes.White, StrokeThickness = 1.5, Margin = new Thickness(0, 0, 6, 0),
        });
        printContent.Children.Add(new TextBlock { Text = "Печат…", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        var print = new Button { Content = printContent, Padding = new Thickness(14, 6, 14, 6), Background = (Brush)Application.Current.FindResource("CadAccentBrush"), Foreground = Brushes.White, IsDefault = true };
        var close = new Button { Content = "Затвори", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        print.Click += (_, _) => DoPrint();
        buttons.Children.Add(print);
        buttons.Children.Add(close);
        left.Children.Add(buttons);
        left.Children.Add(new TextBlock
        {
            Text = "За PDF изберете принтер „Microsoft Print to PDF“. Проверете в настройките на принтера, че е избрано „Действителен размер“ (100%), а не „Побери в страницата“.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 12, 0, 0),
        });

        var pageHost = new Border
        {
            Background = Brushes.White,
            Margin = new Thickness(24),
            Child = preview,
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.25 },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var right = new Border { Background = (Brush)Application.Current.FindResource("CadBorderBrush"), Child = pageHost };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var scroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        grid.Children.Add(scroll);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = grid;

        foreach (var c in new[] { paper, orient, scale, range }) c.SelectionChanged += (_, _) => UpdatePreview();
        foreach (var c in new[] { mono, frame, bomChk }) c.Click += (_, _) => UpdatePreview();
        foreach (var t in new[] { title, author, material, number }) t.TextChanged += (_, _) => UpdatePreview();
        Loaded += (_, _) => UpdatePreview();
    }

    bool Landscape => orient.SelectedIndex == 0;
    (string Name, double W, double H, PageMediaSizeName Media) Paper => Papers[Math.Max(0, paper.SelectedIndex)];

    (double W, double H) PageMm()
    {
        var p = Paper;
        return Landscape ? (Math.Max(p.W, p.H), Math.Min(p.W, p.H)) : (Math.Min(p.W, p.H), Math.Max(p.W, p.H));
    }

    static string ScaleLabel(double f) =>
        f >= 1 ? $"{f.ToString("0.##", CultureInfo.InvariantCulture)}:1"
               : $"1:{(1 / f).ToString("0.##", CultureInfo.InvariantCulture)}";

    void UpdatePreview()
    {
        if (!IsLoaded) return;
        preview.Source = new DrawingImage(BuildPage(out var msg, out bool fits));
        info.Text = msg;
        info.Foreground = fits ? new SolidColorBrush(Color.FromRgb(21, 128, 61)) : new SolidColorBrush(Color.FromRgb(185, 28, 28));
        var (w, h) = PageMm();
        double maxW = Math.Max(200, ActualWidth - 360), maxH = Math.Max(200, ActualHeight - 100);
        double k = Math.Min(maxW / w, maxH / h);
        preview.Width = w * k;
        preview.Height = h * k;
    }

    DrawingGroup BuildPage(out string message, out bool fits)
    {
        var (pw, ph) = PageMm();
        bool withFrame = frame.IsChecked == true;
        var frameMm = withFrame ? new Rect(20, 10, pw - 30, ph - 20) : new Rect(10, 10, pw - 20, ph - 20);
        const double tbW = 140, tbH = 27;
        bool withBom = bomChk.IsChecked == true && doc.Bom.Count > 0;
        double bomH = withBom ? BomRowH * (doc.Bom.Count + 1) : 0;
        var area = new Rect(frameMm.X + 4, frameMm.Y + 4, frameMm.Width - 8, frameMm.Height - 8 - (withFrame ? tbH : 0) - bomH);

        var ents = (range.SelectedIndex == 1 ? selection : doc.Entities).Leaves()
            .Where(e => doc.GetLayer(e.Layer).Visible).ToList();
        var b = Rect.Empty;
        foreach (var e in ents) b.Union(e.Bounds());

        double f = Scales[Math.Max(0, scale.SelectedIndex)].F;
        fits = true;
        if (b.IsEmpty)
        {
            message = "Няма какво да се печата.";
            fits = false;
            f = f <= 0 ? 1 : f;
        }
        else
        {
            if (f <= 0) f = Math.Min(area.Width / Math.Max(b.Width, 1e-6), area.Height / Math.Max(b.Height, 1e-6));
            double w = b.Width * f, h = b.Height * f;
            fits = w <= area.Width + 0.01 && h <= area.Height + 0.01;
            message = $"Мащаб {ScaleLabel(f)} — чертежът става {w:0} × {h:0} мм.\n" +
                      (fits ? "✓ Побира се в листа." : $"✗ Не се побира (свободно {area.Width:0} × {area.Height:0} мм). Изберете по-малък мащаб или по-голям лист.");
        }

        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, pw * Mm, ph * Mm));
            if (!b.IsEmpty)
            {
                double cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
                var vt = new ViewTransform
                {
                    Scale = f * Mm,
                    OffsetX = (area.X + area.Width / 2) * Mm - cx * f * Mm,
                    OffsetY = (area.Y + area.Height / 2) * Mm + cy * f * Mm,
                };
                dc.PushClip(new RectangleGeometry(new Rect(frameMm.X * Mm, frameMm.Y * Mm, frameMm.Width * Mm, frameMm.Height * Mm)));
                var cache = new Dictionary<string, RenderCtx>();
                foreach (var e in ents)
                {
                    var layer = doc.GetLayer(e.Layer);
                    if (!cache.TryGetValue(layer.Name, out var rc))
                    {
                        Brush br = Brushes.Black;
                        if (mono.IsChecked != true)
                        {
                            try { br = new SolidColorBrush((Color)ColorConverter.ConvertFromString(layer.Color)); } catch { }
                        }
                        // дебелини по БДС/ISO: основна 0.5 мм, тънка 0.25 мм
                        var pen = new Pen(br, Math.Max(0.18, layer.Thickness * 0.25) * Mm)
                        {
                            DashStyle = layer.LineType switch
                            {
                                "dashed" => new DashStyle(new double[] { 14, 4 }, 0),
                                "center" => new DashStyle(new double[] { 40, 6, 4, 6 }, 0),
                                _ => DashStyles.Solid,
                            },
                        };
                        rc = new RenderCtx(vt, pen, br, 1.0);
                        cache[layer.Name] = rc;
                    }
                    e.Render(dc, rc);
                }
                dc.Pop();
            }
            if (withFrame) DrawFrame(dc, frameMm, tbW, tbH, ScaleLabel(f));
            if (withBom) DrawBom(dc, frameMm.Right, frameMm.Bottom - (withFrame ? tbH : 0));
        }
        g.Freeze();
        return g;
    }

    const double BomRowH = 7;
    static readonly double[] BomCols = { 12, 70, 14, 44 }; // поз. / наименование / брой / материал (общо 140 мм)
    static readonly double[] BomColsMass = { 12, 60, 14, 36, 18 }; // + маса, кг (когато е посочена)

    /// <summary>Спецификация: заглавният ред е най-долу, позициите растат нагоре (ISO 7573).</summary>
    void DrawBom(DrawingContext dc, double right, double bottom)
    {
        var thick = new Pen(Brushes.Black, 0.7 * Mm);
        var thin = new Pen(Brushes.Black, 0.35 * Mm);
        bool mass = doc.Bom.Any(b => b.Mass > 0);
        var cols = mass ? BomColsMass : BomCols;
        double w = cols.Sum(), x0 = right - w;
        int rows = doc.Bom.Count + 1;
        double top = bottom - rows * BomRowH;
        void T(string s, double x, double y, double size, double maxW, bool bold = false, bool center = false)
        {
            var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                size * Mm, Brushes.Black, 1.0) { MaxTextWidth = maxW * Mm, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            if (center) ft.TextAlignment = TextAlignment.Center;
            dc.DrawText(ft, new Point(x * Mm, y * Mm));
        }
        dc.DrawRectangle(Brushes.White, thick, new Rect(x0 * Mm, top * Mm, w * Mm, rows * BomRowH * Mm));
        for (int i = 1; i < rows; i++)
        {
            double y = top + i * BomRowH;
            dc.DrawLine(i == rows - 1 ? thick : thin, new Point(x0 * Mm, y * Mm), new Point(right * Mm, y * Mm));
        }
        double cx = x0;
        for (int c = 0; c < cols.Length - 1; c++)
        {
            cx += cols[c];
            dc.DrawLine(thick, new Point(cx * Mm, top * Mm), new Point(cx * Mm, bottom * Mm));
        }
        string[] head = mass ? new[] { "Поз.", "Наименование", "Брой", "Материал", "Маса, кг" } : new[] { "Поз.", "Наименование", "Брой", "Материал" };
        var items = doc.Bom.OrderByDescending(b => b.Pos).ThenByDescending(b => b.Sub).ToList();
        for (int r = 0; r < rows; r++)
        {
            double y = top + r * BomRowH + 1.6;
            string[] cells = r == rows - 1 ? head
                : new[] { items[r].PosText, (items[r].Sub > 0 ? "   " : "") + items[r].Name, items[r].Qty.ToString(), items[r].Material,
                          items[r].Mass > 0 ? Geo.F(Math.Round(items[r].Mass, 3)) : "" };
            double x = x0;
            for (int c = 0; c < cols.Length; c++)
            {
                bool center = c is 0 or 2 or 4 || r == rows - 1;
                T(cells[c], x + 1, y, 3.0, cols[c] - 2, r == rows - 1, center);
                x += cols[c];
            }
        }
    }

    void DrawFrame(DrawingContext dc, Rect fr, double tbW, double tbH, string scaleText)
    {
        var thick = new Pen(Brushes.Black, 0.7 * Mm);
        var thin = new Pen(Brushes.Black, 0.35 * Mm);
        Rect R(double x, double y, double w, double h) => new(x * Mm, y * Mm, w * Mm, h * Mm);
        void L(double x1, double y1, double x2, double y2) => dc.DrawLine(thin, new Point(x1 * Mm, y1 * Mm), new Point(x2 * Mm, y2 * Mm));
        void T(string s, double x, double y, double size, bool bold = false, double maxW = 0)
        {
            var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                size * Mm, Brushes.Black, 1.0);
            if (maxW > 0) { ft.MaxTextWidth = maxW * Mm; ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; }
            dc.DrawText(ft, new Point(x * Mm, y * Mm));
        }

        dc.DrawRectangle(null, thick, R(fr.X, fr.Y, fr.Width, fr.Height));

        double x0 = fr.Right - tbW, y0 = fr.Bottom - tbH, rh = tbH / 3;
        dc.DrawRectangle(Brushes.White, thick, R(x0, y0, tbW, tbH));
        L(x0, y0 + rh, fr.Right, y0 + rh);
        L(x0, y0 + 2 * rh, fr.Right, y0 + 2 * rh);
        double c1 = x0 + 50, c2 = x0 + 95;
        L(c1, y0 + rh, c1, fr.Bottom);
        L(c2, y0 + rh, c2, fr.Bottom);

        T(string.IsNullOrWhiteSpace(title.Text) ? "Наименование" : title.Text, x0 + 2, y0 + 1.6, 5, true, tbW - 4);
        T("Чертежен №", x0 + 2, y0 + rh + 0.6, 2.2);
        T(number.Text, x0 + 2, y0 + rh + 3.6, 3.2, false, 46);
        T("Мащаб", c1 + 2, y0 + rh + 0.6, 2.2);
        T(scaleText, c1 + 2, y0 + rh + 3.6, 3.2, true);
        T("Формат / лист", c2 + 2, y0 + rh + 0.6, 2.2);
        T($"{Paper.Name}  •  1/1", c2 + 2, y0 + rh + 3.6, 3.2);
        T("Чертал", x0 + 2, y0 + 2 * rh + 0.6, 2.2);
        T(author.Text, x0 + 2, y0 + 2 * rh + 3.6, 3.2, false, 46);
        T("Дата", c1 + 2, y0 + 2 * rh + 0.6, 2.2);
        T(DateTime.Now.ToString("dd.MM.yyyy"), c1 + 2, y0 + 2 * rh + 3.6, 3.2);
        T("Материал", c2 + 2, y0 + 2 * rh + 0.6, 2.2);
        T(material.Text, c2 + 2, y0 + 2 * rh + 3.6, 3.2, false, 43);
        T("RadoCAD", fr.X + 1, fr.Bottom + 1.5, 2.2);
    }

    void DoPrint()
    {
        var pd = new PrintDialog();
        try
        {
            pd.PrintTicket.PageMediaSize = new PageMediaSize(Paper.Media);
            pd.PrintTicket.PageOrientation = Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        }
        catch { /* някои драйвери не поддържат задаване */ }
        if (pd.ShowDialog() != true) return;

        var page = BuildPage(out _, out _);
        double ox = 0, oy = 0;
        try
        {
            var area = pd.PrintQueue.GetPrintCapabilities(pd.PrintTicket).PageImageableArea;
            if (area != null) { ox = area.OriginWidth; oy = area.OriginHeight; }
        }
        catch { }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // принтерът започва от печатаемата зона — компенсираме, за да е рамката на точното място
            dc.PushTransform(new TranslateTransform(-ox, -oy));
            dc.DrawDrawing(page);
            dc.Pop();
        }
        pd.PrintVisual(visual, "RadoCAD — " + (string.IsNullOrWhiteSpace(title.Text) ? "чертеж" : title.Text));
    }
}
