using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// CORPUS (0.42): корпус — кутия с капак. Размери, стена, захлупване (борд/жлеб), колонки за винтове,
/// изрези и вентилация; преглед в 3D (базата и повдигнатият капак) и 2D. Резултатът са два детайла.
/// </summary>
public class CorpusDialog : Window
{
    static CorpusTemplate? last;
    static bool last2D = true, last3D = true, lastAsm = true;

    readonly CorpusTemplate t;
    readonly StackPanel fields = new();
    readonly CheckBox do2d = new() { Content = "2D чертеж (изгледи с размери)", Margin = new Thickness(0, 8, 0, 0) };
    readonly CheckBox do3d = new() { Content = "3D тела (два детайла с история)", Margin = new Thickness(0, 4, 0, 0) };
    readonly CheckBox doAsm = new() { Content = "Сглоби в „Сглобка“ (капакът ляга върху базата)", Margin = new Thickness(0, 4, 0, 0) };
    readonly Viewport3D view3d = new() { Width = 340, Height = 240 };
    readonly ModelVisual3D model = new();
    readonly PerspectiveCamera cam = new() { FieldOfView = 40, NearPlaneDistance = 0.5, FarPlaneDistance = 1e6 };
    readonly Image preview = new() { Width = 340, Height = 210, Stretch = Stretch.Uniform };
    readonly TextBlock info = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Width = 340, Margin = new Thickness(0, 6, 0, 0) };
    readonly Button ok;
    readonly HashSet<string> badFields = new();

    public CorpusTemplate? Result { get; private set; }
    public bool Make2D => do2d.IsChecked == true;
    public bool Make3D => do3d.IsChecked == true;
    public bool Assemble => Make3D && doAsm.IsChecked == true;

    public CorpusDialog()
    {
        AppWindowIcon.Apply(this);
        Title = "Корпус — кутия с капак";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("CadSurfaceBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        t = last != null ? (CorpusTemplate)last.Copy() : new CorpusTemplate();
        t.Piece = CorpusPiece.Base; t.PairLink = null; t.Link = null;
        do2d.IsChecked = last2D; do3d.IsChecked = last3D; doAsm.IsChecked = lastAsm;

        var left = new StackPanel { Margin = new Thickness(16), Width = 380 };
        left.Children.Add(new ScrollViewer { Content = fields, MaxHeight = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) });
        left.Children.Add(new Border { Height = 1, Background = (Brush)Application.Current.FindResource("CadBorderBrush"), Margin = new Thickness(0, 8, 0, 2) });
        left.Children.Add(do2d);
        left.Children.Add(do3d);
        left.Children.Add(doAsm);
        left.Children.Add(new TextBlock
        {
            Text = "Получават се два детайла — „Корпус-база“ и „Корпус-капак“. Размерите се сменят после в „Свойства“ на всеки от тях (изберете шаблона в „🌳 История“) — другата част ги следва. В „Сглобка“ капакът е свързан с базата: съосни колонки + лице върху ръба.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        ok = new Button { Content = "Създай", IsDefault = true, MinWidth = 90, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        left.Children.Add(buttons);

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(90, 92, 100)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(210, 210, 210), new Vector3D(-0.5, -0.8, -1)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(110, 112, 120), new Vector3D(0.7, 0.5, -0.2)));
        view3d.Children.Add(new ModelVisual3D { Content = lights });
        view3d.Children.Add(model);
        view3d.Camera = cam;
        var border = (Brush)Application.Current.FindResource("CadBorderBrush");
        var right = new StackPanel { Margin = new Thickness(0, 16, 16, 16) };
        right.Children.Add(new TextBlock { Text = "3D (капакът е повдигнат)", Foreground = Brushes.Gray, FontSize = 11 });
        right.Children.Add(new Border { Child = view3d, BorderBrush = border, BorderThickness = new Thickness(1), Background = (Brush)Application.Current.FindResource("CadBackgroundBrush") });
        right.Children.Add(new TextBlock { Text = "2D чертеж", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(new Border { Child = preview, BorderBrush = border, BorderThickness = new Thickness(1), Padding = new Thickness(4) });
        right.Children.Add(info);

        var root = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        do3d.Click += (_, _) => doAsm.IsEnabled = Make3D;
        doAsm.IsEnabled = Make3D;
        BuildFields();
        Update();
    }

    static FrameworkElement Row(string label, FrameworkElement el, double w = 230)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        el.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(el, 1);
        g.Children.Add(el);
        return g;
    }

    static TextBlock Header(string s) => new() { Text = s, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2), Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A)) };

    /// <summary>Групи от полета (по името на свойството).</summary>
    static readonly (string Title, string[] Props)[] Groups =
    {
        ("Размери", new[] { "Length", "Width", "Height", "Outer", "Wall" }),
        ("Капак и захлупване", new[] { "LidHeight", "Joint", "LipHeight", "Clearance" }),
        ("Монтажни колонки", new[] { "Bosses", "Screw" }),
        ("Изрези за конектори", new[] { "CutWall", "CutW", "CutH", "CutX", "CutZ", "CutCount", "CutStep" }),
        ("Вентилационни прорези", new[] { "Vents", "VentCount", "VentWidth", "VentLength" }),
    };

    /// <summary>Полетата — от свойствата на шаблона; скритите (Shows) се показват при смяна на избора.</summary>
    void BuildFields()
    {
        fields.Children.Clear();
        badFields.Clear();
        foreach (var (title, props) in Groups)
        {
            fields.Children.Add(Header(title));
            foreach (var name in props)
            {
                var p = typeof(CorpusTemplate).GetProperty(name)!;
                if (!t.Shows(name)) continue;
                string label = p.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? name;
                var pt = p.PropertyType;
                if (pt == typeof(double) || pt == typeof(int))
                {
                    var tb = new TextBox { Width = 80, Padding = new Thickness(4, 2, 4, 2), Text = pt == typeof(int) ? p.GetValue(t)!.ToString() : Geo.F((double)p.GetValue(t)!) };
                    tb.TextChanged += (_, _) =>
                    {
                        var s = (tb.Text ?? "").Replace(',', '.').Trim();
                        bool good;
                        if (pt == typeof(int)) { good = int.TryParse(s, out var iv); if (good) p.SetValue(t, iv); }
                        else { good = Geo.TryNum(s, out var dv); if (good) p.SetValue(t, dv); }
                        tb.Background = good ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xFE, 0xE2, 0xE2));
                        if (good) badFields.Remove(label); else badFields.Add(label);
                        // броят изрези показва/скрива стъпката
                        if (good && name == nameof(CorpusTemplate.CutCount) && (t.CutCount > 1) != fields.Children.OfType<Grid>().Any(g => g.Tag as string == nameof(CorpusTemplate.CutStep)))
                            Dispatcher.BeginInvoke(() => { BuildFields(); Update(); });
                        Update();
                    };
                    var row = Row(label, tb);
                    row.Tag = name;
                    fields.Children.Add(row);
                }
                else if (pt == typeof(bool))
                {
                    var cb = new CheckBox { Content = label, IsChecked = (bool)p.GetValue(t)!, Margin = new Thickness(0, 4, 0, 4) };
                    cb.Click += (_, _) => { p.SetValue(t, cb.IsChecked == true); BuildFields(); Update(); };
                    fields.Children.Add(cb);
                }
                else if (pt.IsEnum)
                {
                    var cb = new ComboBox { Width = 200 };
                    var values = Enum.GetValues(pt).Cast<object>().ToList();
                    foreach (var v in values) cb.Items.Add(pt.GetField(v.ToString()!)?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? v.ToString());
                    cb.SelectedIndex = values.IndexOf(p.GetValue(t)!);
                    cb.SelectionChanged += (_, _) =>
                    {
                        if (cb.SelectedIndex < 0) return;
                        p.SetValue(t, values[cb.SelectedIndex]);
                        Dispatcher.BeginInvoke(() => { BuildFields(); Update(); });
                    };
                    fields.Children.Add(Row(label, cb, 150));
                }
            }
        }
    }

    void Update()
    {
        var err = badFields.Count > 0 ? $"„{badFields.First()}“: въведете число." : t.Validate();
        ok.IsEnabled = err == null;
        if (err != null)
        {
            info.Text = "Грешка: " + err;
            info.Foreground = Brushes.Firebrick;
            return;
        }
        info.Foreground = Brushes.DimGray;
        try
        {
            var copy = (CorpusTemplate)t.Copy();
            copy.PairLink = null; copy.Link = null;
            var (b, l) = Corpus.Parts(copy);
            Show3D(new() { b, l });
            var drawing = copy.Drawing();
            drawing.AddRange(((CorpusTemplate)l.Features[0]).Drawing());
            preview.Source = TemplateDialog.Render(drawing);
            var mb = MassCalc.Of(b); var ml = MassCalc.Of(l);
            info.Text = $"Външно {Geo.F(t.L)}×{Geo.F(t.W)}×{Geo.F(t.H)} мм, вътре {Geo.F(t.L - 2 * t.Wall)}×{Geo.F(t.W - 2 * t.Wall)}×{Geo.F(t.H - 2 * t.Wall)}; база {Geo.F(t.BaseHeight)} + капак {Geo.F(t.LidHeight)}" +
                        (t.Bosses ? $"\n4 колонки Ø{Geo.F(t.BossD)}: в базата отвор Ø{Geo.F(t.TapD)} (резба {t.ScrewName}), в капака Ø{Geo.F(t.ClearD)}; винт {t.ScrewName}×{Geo.F(t.ScrewLength())}" : "") +
                        $"\nОбем: база {Geo.F(Math.Round(mb.Volume / 1000, 1))} см³, капак {Geo.F(Math.Round(ml.Volume / 1000, 1))} см³ · ABS ≈ {Geo.F(Math.Round((mb.Volume + ml.Volume) * 1.04e-3, 0))} г";
        }
        catch (Exception ex)
        {
            info.Text = "Грешка: " + ex.Message;
            info.Foreground = Brushes.Firebrick;
        }
    }

    void Show3D(List<FeaturePart> parts)
    {
        var g = new Model3DGroup();
        var b = Rect3D.Empty;
        foreach (var p in parts)
        {
            var c = (Color)ColorConverter.ConvertFromString(p.Color);
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
            mat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 40));
            var mesh = p.BuildMesh().ToWpf();
            var tr = p.GetTransform().ToWpf();
            g.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = tr });
            b.Union(tr.TransformBounds(mesh.Bounds));
        }
        model.Content = g;
        if (b.IsEmpty) return;
        var ctr = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
        double r = Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ) / 2;
        double half = Math.Atan(Math.Tan(cam.FieldOfView / 2 * Math.PI / 180) * view3d.Height / view3d.Width);
        var dir = new Vector3D(Math.Cos(0.55) * Math.Cos(-0.96), Math.Cos(0.55) * Math.Sin(-0.96), Math.Sin(0.55));
        double dist = r / Math.Sin(half) * 1.05 + 5;
        cam.Position = ctr + dir * dist;
        cam.LookDirection = -dir * dist;
        cam.UpDirection = new Vector3D(0, 0, 1);
    }

    void Accept()
    {
        if (badFields.Count > 0) { MessageBox.Show(this, $"„{badFields.First()}“: въведете число.", Title); return; }
        if (t.Validate() is string err) { MessageBox.Show(this, err, Title); return; }
        if (!Make2D && !Make3D) { MessageBox.Show(this, "Изберете поне едно: 2D чертеж или 3D тела.", Title); return; }
        last = (CorpusTemplate)t.Copy();
        last2D = Make2D; last3D = Make3D; lastAsm = doAsm.IsChecked == true;
        Result = (CorpusTemplate)t.Copy();
        DialogResult = true;
    }
}
