using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>3D изглед: орбитална камера, мрежа, оси, избор на тела.</summary>
public class Viewer3D
{
    readonly Viewport3D vp;
    readonly FrameworkElement host;
    readonly PerspectiveCamera cam = new() { FieldOfView = 45, NearPlaneDistance = 0.5, FarPlaneDistance = 200000 };
    readonly ModelVisual3D content = new();
    readonly Dictionary<GeometryModel3D, Solid3D> map = new();

    public CadDocument Doc { get; set; } = new();
    public event Action<Solid3D?>? SelectionChanged;

    Point3D target = new(0, 0, 0);
    double yaw = -55, pitch = 28, dist = 350;
    Point down, last;
    bool dragging;
    MouseButton? btn;

    public Viewer3D(Viewport3D viewport, FrameworkElement hostElement)
    {
        vp = viewport;
        host = hostElement;
        vp.Camera = cam;

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(85, 88, 95)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(205, 205, 205), new Vector3D(-0.5, -0.8, -1)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(110, 112, 120), new Vector3D(0.7, 0.5, -0.2)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(60, 60, 65), new Vector3D(0, 0, 1)));
        vp.Children.Add(new ModelVisual3D { Content = lights });
        vp.Children.Add(new ModelVisual3D { Content = BuildGround() });
        vp.Children.Add(new ModelVisual3D { Content = BuildAxes() });
        vp.Children.Add(content);

        host.MouseDown += OnDown;
        host.MouseMove += OnMove;
        host.MouseUp += OnUp;
        host.MouseWheel += (_, e) =>
        {
            dist = Math.Clamp(dist * (e.Delta > 0 ? 0.88 : 1.14), 2, 100000);
            UpdateCamera();
        };
        UpdateCamera();
    }

    static Model3D BuildGround()
    {
        const double s = 500;
        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection { new(-s, -s, -0.05), new(s, -s, -0.05), new(s, s, -0.05), new(-s, s, -0.05) },
            TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
            TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) },
            Normals = new Vector3DCollection { new(0, 0, 1), new(0, 0, 1), new(0, 0, 1), new(0, 0, 1) },
        };
        var cell = new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(25, 148, 163, 184)),
            new Pen(new SolidColorBrush(Color.FromArgb(110, 148, 163, 184)), 0.02),
            new RectangleGeometry(new Rect(0, 0, 1, 1)));
        var brush = new DrawingBrush(cell)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 0.01, 0.01),          // 100 клетки × 10 мм
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
        };
        var mat = new DiffuseMaterial(brush);
        return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
    }

    static Model3D BuildAxes()
    {
        var g = new Model3DGroup();
        void Axis(Point3D mn, Point3D mx, Color c)
        {
            var mb = new MeshBuilder();
            mb.Box(mn, mx);
            var m = new MaterialGroup();
            m.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
            m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(120, c.R, c.G, c.B))));
            g.Children.Add(new GeometryModel3D(mb.ToMesh().ToWpf(), m));
        }
        const double t = 0.35, L = 60;
        Axis(new(0, -t, -t), new(L, t, t), Color.FromRgb(220, 38, 38));
        Axis(new(-t, 0, -t), new(t, L, t), Color.FromRgb(22, 163, 74));
        Axis(new(-t, -t, 0), new(t, t, L), Color.FromRgb(37, 99, 235));
        return g;
    }

    static Material MakeMaterial(string hex, bool selected)
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(hex); }
        catch { c = Color.FromRgb(127, 167, 217); }
        if (selected) c = Color.FromRgb(245, 158, 11);
        var m = new MaterialGroup();
        m.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
        m.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 40));
        if (selected) m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(60, 245, 158, 11))));
        m.Freeze();
        return m;
    }

    public void Rebuild()
    {
        content.Children.Clear();
        map.Clear();
        foreach (var s in Doc.Solids)
        {
            MeshGeometry3D mesh;
            try { mesh = s.BuildMesh().ToWpf(); }
            catch { continue; }
            var mat = MakeMaterial(s.Color, s.Selected);
            var gm = new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = s.GetTransform().ToWpf() };
            map[gm] = s;
            content.Children.Add(new ModelVisual3D { Content = gm });
        }
    }

    /// <summary>Редът, в който са избрани телата (първото е основното при изваждане).</summary>
    public List<Solid3D> SelectionOrder { get; } = new();

    public void Select(Solid3D? s)
    {
        foreach (var x in Doc.Solids) x.Selected = false;
        SelectionOrder.Clear();
        if (s != null) { s.Selected = true; SelectionOrder.Add(s); }
        Rebuild();
        SelectionChanged?.Invoke(s);
    }

    public void UpdateCamera()
    {
        double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
        var dir = new Vector3D(Math.Cos(p) * Math.Cos(y), Math.Cos(p) * Math.Sin(y), Math.Sin(p));
        cam.Position = target + dir * dist;
        cam.LookDirection = -dir * dist;
        cam.UpDirection = new Vector3D(0, 0, 1);
    }

    public void SetView(string v)
    {
        (yaw, pitch) = v switch
        {
            "top" => (-90.0, 89.5),
            "front" => (-90.0, 0.0),
            "right" => (0.0, 0.0),
            _ => (-55.0, 28.0),
        };
        UpdateCamera();
    }

    public void Fit()
    {
        var b = Rect3D.Empty;
        foreach (var s in Doc.Solids)
        {
            try { b.Union(s.GetTransform().ToWpf().TransformBounds(s.BuildMesh().ToWpf().Bounds)); } catch { }
        }
        if (b.IsEmpty) { target = new Point3D(0, 0, 0); dist = 350; }
        else
        {
            target = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            dist = Math.Max(Math.Max(b.SizeX, b.SizeY), b.SizeZ) * 2.2 + 40;
        }
        UpdateCamera();
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        down = last = e.GetPosition(host);
        dragging = false;
        btn = e.ChangedButton;
        host.CaptureMouse();
        e.Handled = true;
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (btn == null) return;
        var p = e.GetPosition(host);
        var d = p - last;
        if ((p - down).Length > 3) dragging = true;
        if (!dragging) return;
        if (btn == MouseButton.Left)
        {
            yaw -= d.X * 0.4;
            pitch = Math.Clamp(pitch + d.Y * 0.4, -89.5, 89.5);
        }
        else
        {
            var look = cam.LookDirection; look.Normalize();
            var right = Vector3D.CrossProduct(look, new Vector3D(0, 0, 1)); right.Normalize();
            var up = Vector3D.CrossProduct(right, look); up.Normalize();
            double k = dist * 0.0018;
            target += -right * d.X * k + up * d.Y * k;
        }
        last = p;
        UpdateCamera();
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (btn == MouseButton.Left && !dragging) Pick(e.GetPosition(vp));
        btn = null;
        host.ReleaseMouseCapture();
    }

    void Pick(Point p)
    {
        Solid3D? hit = null;
        VisualTreeHelper.HitTest(vp, null, r =>
        {
            if (r is RayMeshGeometry3DHitTestResult rm && rm.ModelHit is GeometryModel3D gm && map.TryGetValue(gm, out var s))
            {
                hit = s;
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));

        // Ctrl/Shift + клик: добавя/маха тяло от избора (за сливане на няколко тела)
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (hit == null) return;
            hit.Selected = !hit.Selected;
            SelectionOrder.RemoveAll(x => !x.Selected || !Doc.Solids.Contains(x));
            if (hit.Selected) SelectionOrder.Add(hit);
            foreach (var x in Doc.Solids) if (x.Selected && !SelectionOrder.Contains(x)) SelectionOrder.Insert(0, x);
            Rebuild();
            SelectionChanged?.Invoke(hit.Selected ? hit : Doc.Solids.LastOrDefault(s => s.Selected));
            return;
        }
        Select(hit);
    }

    public List<Solid3D> SelectedSolids() => Doc.Solids.Where(s => s.Selected).ToList();
}
