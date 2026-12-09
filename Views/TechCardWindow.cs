using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// Технологична карта (0.15): страница A4 с данните на детайла, картинка в 3D и операциите
/// с празни колони за машина и подпис; печат, запис като картинка, копиране като текст.
/// </summary>
public class TechCardWindow : Window
{
    const double PageW = 794, PageH = 1123;   // A4 при 96 dpi
    readonly Solid3D solid;
    readonly TextBox qty = new() { Width = 60, Padding = new Thickness(4, 2, 4, 2), Text = "1", VerticalContentAlignment = VerticalAlignment.Center };
    readonly Border pageHost = new();
    readonly BitmapSource? picture;
    TechCard card;
    FrameworkElement page = null!;

    public TechCard Card => card;
    public FrameworkElement Page => page;

    public TechCardWindow(Solid3D s)
    {
        solid = s;
        card = TechCard.For(s);
        AppWindowIcon.Apply(this);
        Title = "Технологична карта — " + s.Name;
        Width = 900; Height = 960;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        try { picture = Snapshot(s, 420, 300); } catch { picture = null; }

        var bar = new WrapPanel { Margin = new Thickness(10, 8, 10, 8) };
        bar.Children.Add(new TextBlock { Text = "Брой детайли:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        bar.Children.Add(qty);
        bar.Children.Add(Btn("🖨 Печат", (_, _) => Print(), true));
        bar.Children.Add(Btn("💾 Запази картинка", (_, _) => SavePng()));
        bar.Children.Add(Btn("📋 Копирай текст", (_, _) => { try { Clipboard.SetText(card.Text()); } catch { } }));
        bar.Children.Add(Btn("Затвори", (_, _) => Close()));
        qty.TextChanged += (_, _) =>
        {
            bool ok = int.TryParse(qty.Text.Trim(), out var n) && n >= 1 && n <= 100000;
            qty.Background = ok ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xFE, 0xE2, 0xE2));
            if (ok) { card.Quantity = n; Rebuild(); }
        };

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        pageHost.LayoutTransform = new ScaleTransform(0.8, 0.8);
        pageHost.Margin = new Thickness(20, 0, 20, 20);
        pageHost.HorizontalAlignment = HorizontalAlignment.Center;
        pageHost.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.25 };
        dock.Children.Add(new ScrollViewer { Content = pageHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = dock;
        Rebuild();
    }

    static Button Btn(string text, RoutedEventHandler click, bool accent = false)
    {
        var b = new Button
        {
            Content = text, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3),
            Background = accent ? new SolidColorBrush(Color.FromRgb(37, 99, 235)) : Brushes.White,
            Foreground = accent ? Brushes.White : Brushes.Black,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD1, 0xD5, 0xDB)),
        };
        b.Click += click;
        return b;
    }

    void Rebuild()
    {
        page = BuildPage(card, picture);
        pageHost.Child = page;
    }

    // ───────────── Страницата ─────────────

    static readonly Brush Line = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
    static readonly Brush Head = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));

    static TextBlock T(string s, double size = 13, bool bold = false, Brush? fg = null) => new()
    {
        Text = s, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
        Foreground = fg ?? Brushes.Black, VerticalAlignment = VerticalAlignment.Center,
    };

    static Border Cell(UIElement child, bool head = false, double minH = 26) => new()
    {
        Child = child, BorderBrush = Line, BorderThickness = new Thickness(0.5), Padding = new Thickness(6, 3, 6, 3),
        Background = head ? Head : Brushes.White, MinHeight = minH,
    };

    /// <summary>Страницата A4 (без мащаб) — за прозореца, печата и картинката.</summary>
    public static FrameworkElement BuildPage(TechCard c, BitmapSource? picture)
    {
        var root = new StackPanel { Margin = new Thickness(40, 36, 40, 30) };
        var title = new DockPanel();
        var date = T(c.Date.ToString("dd.MM.yyyy"), 12, false, Brushes.DimGray);
        DockPanel.SetDock(date, Dock.Right);
        title.Children.Add(date);
        title.Children.Add(T("ТЕХНОЛОГИЧНА КАРТА", 22, true));
        root.Children.Add(title);
        root.Children.Add(T(c.Part, 17, true, new SolidColorBrush(Color.FromRgb(29, 78, 216))));

        // данни вляво, картинка вдясно
        var info = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var rows = new Grid();
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var data = new (string, string)[]
        {
            ("Детайл", c.Part),
            ("Материал", c.Material),
            ("Габарит", c.Size),
            ("Брой", c.Quantity.ToString()),
            ("Маса", $"{Geo.F(Math.Round(c.MassKg, 3))} кг/бр." + (c.Quantity > 1 ? $"  ·  {Geo.F(Math.Round(c.TotalMassKg, 2))} кг общо" : "")),
            ("Обем", $"{Geo.F(Math.Round(c.VolumeCm3, 2))} см³/бр."),
        };
        for (int i = 0; i < data.Length; i++)
        {
            rows.RowDefinitions.Add(new RowDefinition());
            var k = Cell(T(data[i].Item1, 12, true), true); Grid.SetRow(k, i);
            var v = Cell(T(data[i].Item2, 13)); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
            rows.Children.Add(k); rows.Children.Add(v);
        }
        info.Children.Add(rows);
        if (picture != null)
        {
            var img = new Border
            {
                Child = new Image { Source = picture, Width = 300, Height = 214, Stretch = Stretch.Uniform },
                BorderBrush = Line, BorderThickness = new Thickness(0.5), Margin = new Thickness(12, 0, 0, 0), Background = Brushes.White,
            };
            Grid.SetColumn(img, 1);
            info.Children.Add(img);
        }
        root.Children.Add(info);

        // операциите
        root.Children.Add(T("Операции", 15, true).WithMargin(new Thickness(0, 18, 0, 6)));
        var ops = new Grid();
        foreach (var w in new[] { 36.0, 170, -1, 110, 80 })
            ops.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
        void Row(int r, bool head, params string[] cells)
        {
            ops.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < 5; i++)
            {
                var cell = Cell(T(i < cells.Length ? cells[i] : "", head ? 12 : 13, head), head, head ? 26 : 34);
                Grid.SetRow(cell, r); Grid.SetColumn(cell, i);
                ops.Children.Add(cell);
            }
        }
        Row(0, true, "№", "Операция", "Описание", "Машина", "Подпис");
        for (int i = 0; i < c.Steps.Count; i++)
            Row(i + 1, false, c.Steps[i].No.ToString(), c.Steps[i].Operation, c.Steps[i].Detail);
        root.Children.Add(ops);
        foreach (var w in c.Warnings)
            root.Children.Add(T("⚠ " + w, 12, false, Brushes.Firebrick).WithMargin(new Thickness(0, 6, 0, 0)));

        root.Children.Add(T("Бележки:", 12, true).WithMargin(new Thickness(0, 18, 0, 0)));
        for (int i = 0; i < 3; i++) root.Children.Add(new Border { Height = 26, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 0.5) });

        var sign = new UniformGrid { Columns = 3, Margin = new Thickness(0, 26, 0, 0) };
        foreach (var s in new[] { "Изготвил: ____________", "Проверил: ____________", "Приел: ____________" }) sign.Children.Add(T(s, 12));
        root.Children.Add(sign);

        var page = new Grid { Width = PageW, Height = PageH, Background = Brushes.White };
        page.Children.Add(root);
        page.Children.Add(new TextBlock
        {
            Text = "RadoCAD", FontSize = 10, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 40, 18),
        });
        page.Measure(new Size(PageW, PageH));
        page.Arrange(new Rect(0, 0, PageW, PageH));
        page.UpdateLayout();
        return page;
    }

    // ───────────── 3D картинка ─────────────

    /// <summary>Изометрична картинка на тялото (без прозорец).</summary>
    public static BitmapSource Snapshot(Solid3D s, int w, int h)
    {
        var mesh = s.BuildMesh().ToWpf();
        var tr = s.GetTransform().ToWpf();
        var mat = new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(127, 167, 217))));
        mat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 40));
        var g = new Model3DGroup();
        g.Children.Add(new AmbientLight(Color.FromRgb(90, 92, 100)));
        g.Children.Add(new DirectionalLight(Color.FromRgb(210, 210, 210), new Vector3D(-0.5, -0.8, -1)));
        g.Children.Add(new DirectionalLight(Color.FromRgb(110, 112, 120), new Vector3D(0.7, 0.5, -0.2)));
        g.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = tr });
        var b = tr.TransformBounds(mesh.Bounds);
        var cam = new PerspectiveCamera { FieldOfView = 35, NearPlaneDistance = 0.5, FarPlaneDistance = 1e6, UpDirection = new Vector3D(0, 0, 1) };
        if (!b.IsEmpty)
        {
            var c = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            double r = Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ) / 2;
            double half = Math.Atan(Math.Tan(cam.FieldOfView / 2 * Math.PI / 180) * Math.Min(1.0, (double)h / w));
            var dir = new Vector3D(Math.Cos(0.55) * Math.Cos(-0.96), Math.Cos(0.55) * Math.Sin(-0.96), Math.Sin(0.55));
            double dist = r / Math.Sin(half) * 1.02 + 2;
            cam.Position = c + dir * dist;
            cam.LookDirection = -dir * dist;
        }
        var vp = new Viewport3D { Width = w, Height = h, Camera = cam };
        vp.Children.Add(new ModelVisual3D { Content = g });
        var host = new Grid { Width = w, Height = h, Background = Brushes.White };
        host.Children.Add(vp);
        host.Measure(new Size(w, h));
        host.Arrange(new Rect(0, 0, w, h));
        host.UpdateLayout();
        var bmp = new RenderTargetBitmap(w * 2, h * 2, 192, 192, PixelFormats.Pbgra32);
        bmp.Render(host);
        bmp.Freeze();
        return bmp;
    }

    // ───────────── Печат и запис ─────────────

    public static RenderTargetBitmap RenderPage(FrameworkElement page, double dpi = 150)
    {
        var bmp = new RenderTargetBitmap((int)(PageW * dpi / 96), (int)(PageH * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        bmp.Render(page);
        return bmp;
    }

    void Print()
    {
        var pd = new PrintDialog();
        if (pd.ShowDialog() != true) return;
        double sc = Math.Min(pd.PrintableAreaWidth / PageW, pd.PrintableAreaHeight / PageH);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(sc, sc));
            dc.DrawRectangle(new VisualBrush(page), null, new Rect(0, 0, PageW, PageH));
            dc.Pop();
        }
        pd.PrintVisual(dv, "RadoCAD — технологична карта " + card.Part);
    }

    void SavePng()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Запази картата като картинка", Filter = "PNG картинка (*.png)|*.png",
            FileName = "Технологична карта " + string.Concat(card.Part.Split(Path.GetInvalidFileNameChars())) + ".png",
        };
        if (dlg.ShowDialog(this) != true) return;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(RenderPage(page)));
        using var fs = File.Create(dlg.FileName);
        enc.Save(fs);
    }
}

static class TechCardExt
{
    public static T WithMargin<T>(this T e, Thickness m) where T : FrameworkElement { e.Margin = m; return e; }
}
