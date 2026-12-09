using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// TEMPLATE: готови шаблони за чести детайли — вид, размери (полетата идват от свойствата на шаблона),
/// 2D чертеж и/или 3D тяло, с преглед в 3D и 2D.
/// </summary>
public class TemplateDialog : Window
{
    static readonly Dictionary<Type, TemplateFeature> last = new();
    static int lastKind;
    static bool last2D = true, last3D = true, lastLid, lastLip;
    static double lastLidT = 4, lastLipH = 5;

    readonly TemplateFeature[] kinds;
    readonly ComboBox kind = new() { Width = 260 };
    readonly StackPanel fields = new();
    readonly CheckBox do2d = new() { Content = "2D чертеж (изглед с размери)", Margin = new Thickness(0, 8, 0, 0) };
    readonly CheckBox do3d = new() { Content = "3D тяло (детайл с история)", Margin = new Thickness(0, 4, 0, 0) };
    readonly CheckBox lid = new() { Content = "С капак (отделно тяло)", Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBox lidT = new() { Width = 70, Padding = new Thickness(4, 2, 4, 2) };
    readonly CheckBox lip = new() { Content = "С фалц (ръб отдолу, влиза в кутията)", Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBox lipH = new() { Width = 70, Padding = new Thickness(4, 2, 4, 2) };
    readonly FrameworkElement lidRow;
    readonly Viewport3D view3d = new() { Width = 320, Height = 220 };
    readonly ModelVisual3D model = new();
    readonly PerspectiveCamera cam = new() { FieldOfView = 40, NearPlaneDistance = 0.5, FarPlaneDistance = 1e6 };
    readonly Image preview = new() { Width = 320, Height = 200, Stretch = Stretch.Uniform };
    readonly TextBlock info = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Width = 320, Margin = new Thickness(0, 6, 0, 0) };
    readonly Button ok;

    public TemplateFeature? Result { get; private set; }
    public bool Make2D => do2d.IsChecked == true;
    public bool Make3D => do3d.IsChecked == true;
    public double? LidThickness => Result is BoxTemplate && lid.IsChecked == true && Geo.TryNum(lidT.Text.Replace(',', '.'), out var v) && v > 0 ? v : null;
    /// <summary>Капакът (свързан с кутията) или null.</summary>
    public LidTemplate? Lid => Result is BoxTemplate box ? LidOf(box) : null;

    LidTemplate? LidOf(BoxTemplate box)
        => lid.IsChecked == true && LidValue() is double t
            ? Templates.LidFor(box, t, lip.IsChecked == true, LipValue() ?? 5)
            : null;

    TemplateFeature Current => kinds[Math.Max(0, kind.SelectedIndex)];

    public TemplateDialog()
    {
        AppWindowIcon.Apply(this);
        Title = "Шаблони — готови детайли";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("CadSurfaceBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        kinds = Templates.All().Select(t => last.TryGetValue(t.GetType(), out var l) ? l.Copy() : t).ToArray();
        foreach (var t in kinds) kind.Items.Add(t.Title());
        do2d.IsChecked = last2D; do3d.IsChecked = last3D; lid.IsChecked = lastLid; lidT.Text = Geo.F(lastLidT);
        lip.IsChecked = lastLip; lipH.Text = Geo.F(lastLipH);

        var left = new StackPanel { Margin = new Thickness(16), Width = 330 };
        left.Children.Add(Row("Шаблон", kind, 90));
        left.Children.Add(new Border { Height = 1, Background = (Brush)Application.Current.FindResource("CadBorderBrush"), Margin = new Thickness(0, 8, 0, 6) });
        left.Children.Add(fields);
        var lp = new StackPanel();
        lp.Children.Add(lid);
        lp.Children.Add(Row("Дебелина на капака", lidT, 170));
        lp.Children.Add(lip);
        lp.Children.Add(Row("Височина на фалца", lipH, 170));
        lidRow = lp;
        left.Children.Add(lidRow);
        left.Children.Add(do2d);
        left.Children.Add(do3d);
        left.Children.Add(new TextBlock
        {
            Text = "3D тялото е детайл с история: размерите се сменят после в „Свойства“ (изберете шаблона в „История“), а след него може да добавите Издърпай, Отвор, Фаска… 2D чертежът се добавя в раздел „2D Чертеж“.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        ok = new Button { Content = "Създай", IsDefault = true, MinWidth = 90, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        left.Children.Add(buttons);

        // 3D преглед
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(90, 92, 100)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(210, 210, 210), new Vector3D(-0.5, -0.8, -1)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(110, 112, 120), new Vector3D(0.7, 0.5, -0.2)));
        view3d.Children.Add(new ModelVisual3D { Content = lights });
        view3d.Children.Add(model);
        view3d.Camera = cam;
        var right = new StackPanel { Margin = new Thickness(0, 16, 16, 16) };
        var border = (Brush)Application.Current.FindResource("CadBorderBrush");
        right.Children.Add(new TextBlock { Text = "3D", Foreground = Brushes.Gray, FontSize = 11 });
        right.Children.Add(new Border { Child = view3d, BorderBrush = border, BorderThickness = new Thickness(1), Background = (Brush)Application.Current.FindResource("CadBackgroundBrush") });
        right.Children.Add(new TextBlock { Text = "2D чертеж", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(new Border { Child = preview, BorderBrush = border, BorderThickness = new Thickness(1), Padding = new Thickness(4) });
        right.Children.Add(info);

        var root = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        kind.SelectionChanged += (_, _) => { BuildFields(); Update(); };
        lid.Click += (_, _) => Update();
        lidT.TextChanged += (_, _) => Update();
        lip.Click += (_, _) => Update();
        lipH.TextChanged += (_, _) => Update();
        kind.SelectedIndex = Math.Clamp(lastKind, 0, kinds.Length - 1);
    }

    static FrameworkElement Row(string label, FrameworkElement el, double w = 190)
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

    /// <summary>Полетата — от свойствата на шаблона (число, цяло число, отметка, избор).</summary>
    /// <summary>Полетата, в които текстът не е число (докато има такива, „Създай“ е спрян).</summary>
    readonly HashSet<string> badFields = new();

    void BuildFields()
    {
        fields.Children.Clear();
        badFields.Clear();
        var t = Current;
        lidRow.Visibility = t is BoxTemplate ? Visibility.Visible : Visibility.Collapsed;
        foreach (var p in t.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (!p.CanWrite || p.GetCustomAttribute<BrowsableAttribute>()?.Browsable == false || !t.Shows(p.Name)) continue;
            string label = p.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? p.Name;
            var pt = p.PropertyType;
            if (pt == typeof(double) || pt == typeof(int))
            {
                var tb = new TextBox { Width = 90, Padding = new Thickness(4, 2, 4, 2), Text = pt == typeof(int) ? p.GetValue(t)!.ToString() : Geo.F((double)p.GetValue(t)!) };
                tb.TextChanged += (_, _) =>
                {
                    var s = (tb.Text ?? "").Replace(',', '.').Trim();
                    bool good;
                    if (pt == typeof(int)) { good = int.TryParse(s, out var iv); if (good) p.SetValue(t, iv); }
                    else { good = Geo.TryNum(s, out var dv); if (good) p.SetValue(t, dv); }
                    tb.Background = good ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xFE, 0xE2, 0xE2));
                    if (good) badFields.Remove(label); else badFields.Add(label);
                    Update();
                };
                fields.Children.Add(Row(label, tb));
            }
            else if (pt == typeof(string))
            {
                var tb = new TextBox { Width = 200, Padding = new Thickness(4, 2, 4, 2), Text = (string?)p.GetValue(t) ?? "" };
                tb.TextChanged += (_, _) => { p.SetValue(t, tb.Text ?? ""); Update(); };
                fields.Children.Add(Row(label, tb, 125));
            }
            else if (pt == typeof(bool))
            {
                var cb = new CheckBox { Content = label, IsChecked = (bool)p.GetValue(t)!, Margin = new Thickness(0, 4, 0, 4) };
                cb.Click += (_, _) => { p.SetValue(t, cb.IsChecked == true); Update(); };
                fields.Children.Add(cb);
            }
            else if (pt.IsEnum)
            {
                var cb = new ComboBox { Width = 130 };
                var values = Enum.GetValues(pt).Cast<object>().ToList();
                foreach (var v in values) cb.Items.Add(pt.GetField(v.ToString()!)?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? v.ToString());
                cb.SelectedIndex = values.IndexOf(p.GetValue(t)!);
                cb.SelectionChanged += (_, _) => { if (cb.SelectedIndex >= 0) { p.SetValue(t, values[cb.SelectedIndex]); Update(); } };
                fields.Children.Add(Row(label, cb));
            }
        }
    }

    void Update(string? inputError = null)
    {
        if (kind.SelectedIndex < 0) return;
        var t = Current;
        var err = inputError ?? (badFields.Count > 0 ? $"„{badFields.First()}“: въведете число." : t.Validate());
        if (err == null && lid.IsChecked == true && t is BoxTemplate && LidValue() == null) err = "Дебелината на капака трябва да е положително число.";
        if (err == null && lid.IsChecked == true && lip.IsChecked == true && t is BoxTemplate && LipValue() == null) err = "Височината на фалца трябва да е положително число.";
        if (err == null && t is BoxTemplate bx && LidOf(bx)?.Validate() is string le) err = "Капак: " + le;
        ok.IsEnabled = err == null;
        if (err != null)
        {
            info.Text = "Грешка: " + err;
            info.Foreground = Brushes.Firebrick;
            return;
        }
        info.Foreground = Brushes.DimGray;
        info.Text = t.PartName();
        try
        {
            var parts = new List<FeaturePart> { Templates.Part(t.Copy()) };
            var drawing = t.Drawing();
            if (t is BoxTemplate box && LidOf(box) is LidTemplate lt)
            {
                parts.Add(Templates.LidPart(box.Copy() is BoxTemplate bc ? bc : box, lt));
                drawing.AddRange(lt.Drawing());
            }
            Show3D(parts);
            preview.Source = Render(drawing);
            var m = MassCalc.Of(parts[0]);
            info.Text += $"\nОбем {Geo.F(Math.Round(m.Volume / 1000, 2))} см³ · стомана ≈ {Geo.F(Math.Round(m.Volume * 7.85e-6, 2))} кг";
        }
        catch (Exception ex)
        {
            info.Text = "Грешка: " + ex.Message;
            info.Foreground = Brushes.Firebrick;
        }
    }

    double? LidValue() => Geo.TryNum(lidT.Text.Replace(',', '.'), out var v) && v > 0 ? v : null;
    double? LipValue() => Geo.TryNum(lipH.Text.Replace(',', '.'), out var v) && v > 0 ? v : null;

    void Show3D(List<FeaturePart> parts)
    {
        var g = new Model3DGroup();
        var b = Rect3D.Empty;
        var mat = new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(127, 167, 217))));
        mat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 40));
        foreach (var p in parts)
        {
            var mesh = p.BuildMesh().ToWpf();
            var tr = p.GetTransform().ToWpf();
            g.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = tr });
            b.Union(tr.TransformBounds(mesh.Bounds));
        }
        model.Content = g;
        if (b.IsEmpty) return;
        var c = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
        // описаната сфера трябва да се побере и по по-малкия (вертикалния) ъгъл на изгледа
        double r = Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ) / 2;
        double half = Math.Atan(Math.Tan(cam.FieldOfView / 2 * Math.PI / 180) * view3d.Height / view3d.Width);
        var dir = new Vector3D(Math.Cos(0.49) * Math.Cos(-0.96), Math.Cos(0.49) * Math.Sin(-0.96), Math.Sin(0.49));
        double dist = r / Math.Sin(half) * 1.05 + 5;
        cam.Position = c + dir * dist;
        cam.LookDirection = -dir * dist;
        cam.UpDirection = new Vector3D(0, 0, 1);
    }

    /// <summary>2D чертежът в картинка (цветовете на стандартните слоеве).</summary>
    internal static ImageSource Render(List<Entity2D> ents)
    {
        const double W = 320, H = 200;
        var layers = Layer.Defaults();
        var b = Rect.Empty;
        foreach (var e in ents) b.Union(e.Bounds());
        double k = Math.Min((W - 20) / Math.Max(b.Width, 1e-6), (H - 20) / Math.Max(b.Height, 1e-6));
        var vt = new ViewTransform { Scale = k, OffsetX = W / 2 - (b.X + b.Width / 2) * k, OffsetY = H / 2 + (b.Y + b.Height / 2) * k };
        var dg = new DrawingGroup();
        using (var dc = dg.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, W, H));
            foreach (var e in ents.Leaves())
            {
                var l = layers.FirstOrDefault(x => x.Name == e.Layer) ?? layers[0];
                var br = new SolidColorBrush((Color)ColorConverter.ConvertFromString(l.Color));
                var pen = new Pen(br, l.Thickness * 0.6)
                {
                    DashStyle = l.LineType switch { "dashed" => new DashStyle(new double[] { 6, 3 }, 0), "center" => new DashStyle(new double[] { 12, 3, 2, 3 }, 0), _ => DashStyles.Solid },
                };
                e.Render(dc, new RenderCtx(vt, pen, br, 1.0));
            }
        }
        dg.Freeze();
        return new DrawingImage(dg);
    }

    void Accept()
    {
        var t = Current;
        if (badFields.Count > 0) { MessageBox.Show(this, $"„{badFields.First()}“: въведете число.", Title); return; }
        if (t.Validate() is string err) { MessageBox.Show(this, err, Title); return; }
        if (!Make2D && !Make3D) { MessageBox.Show(this, "Изберете поне едно: 2D чертеж или 3D тяло.", Title); return; }
        last[t.GetType()] = t.Copy();
        lastKind = kind.SelectedIndex;
        last2D = Make2D; last3D = Make3D; lastLid = lid.IsChecked == true; lastLip = lip.IsChecked == true;
        if (LidValue() is double lt) lastLidT = lt;
        if (LipValue() is double lh) lastLipH = lh;
        Result = t.Copy();
        DialogResult = true;
    }
}
