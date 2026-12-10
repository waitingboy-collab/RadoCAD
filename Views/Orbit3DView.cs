using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// Общото за 3D изгледите: орбитална камера, светлини, мрежа на пода, оси, мащаб с колелото,
/// въртене с ляв бутон, преместване с десен/среден. Наследниците могат да „вземат“ левия бутон
/// (напр. за влачене на стрелка) и получават щракванията.
/// </summary>
public abstract class Orbit3DView
{
    protected readonly System.Windows.Controls.Viewport3D vp;
    protected readonly FrameworkElement host;
    protected readonly PerspectiveCamera cam = new() { FieldOfView = 45, NearPlaneDistance = 0.5, FarPlaneDistance = 200000 };
    protected readonly ModelVisual3D content = new();

    protected Point3D target = new(0, 0, 0);
    protected double yaw = -55, pitch = 28, dist = 350;
    Point down, last;
    bool dragging, custom;
    MouseButton? btn;

    protected Orbit3DView(System.Windows.Controls.Viewport3D viewport, FrameworkElement hostElement)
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

    static readonly Dictionary<(string, int), Material> materials = new();

    /// <summary>Материал по цвят; state: 0 обикновен, 1 избран, 2 застъпване, 3 полупрозрачен.</summary>
    protected static Material MakeMaterial(string hex, int state)
    {
        if (materials.TryGetValue((hex, state), out var cached)) return cached;
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(hex); }
        catch { c = Color.FromRgb(127, 167, 217); }
        if (state == 1) c = Color.FromRgb(245, 158, 11);
        if (state == 2) c = Color.FromRgb(220, 38, 38);
        if (state == 3) c = Color.FromArgb(70, c.R, c.G, c.B);
        var m = new MaterialGroup();
        m.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
        if (state != 3) m.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 40));
        if (state == 1) m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(60, 245, 158, 11))));
        if (state == 2) m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(70, 220, 38, 38))));
        m.Freeze();
        if (materials.Count > 400) materials.Clear();
        materials[(hex, state)] = m;
        return m;
    }

    public void UpdateCamera()
    {
        double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
        var dir = new Vector3D(Math.Cos(p) * Math.Cos(y), Math.Cos(p) * Math.Sin(y), Math.Sin(p));
        cam.Position = target + dir * dist;
        cam.LookDirection = -dir * dist;
        cam.UpDirection = new Vector3D(0, 0, 1);
        OnCameraChanged();
        RaiseOverlay();
    }

    protected virtual void OnCameraChanged() { }

    /// <summary>Камерата или показаното е сменено — за надписите върху изгледа (водещи размери).</summary>
    public event Action? OverlayChanged;
    protected void RaiseOverlay() => OverlayChanged?.Invoke();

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

    protected void FitBounds(Rect3D b)
    {
        if (b.IsEmpty) { target = new Point3D(0, 0, 0); dist = 350; }
        else
        {
            target = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            dist = Math.Max(Math.Max(b.SizeX, b.SizeY), b.SizeZ) * 2.2 + 40;
        }
        UpdateCamera();
    }

    // ───────────── Лъч от екрана и проекция ─────────────

    protected (Vector3D Look, Vector3D Right, Vector3D Up, double TanH, double Aspect) Basis()
    {
        var look = cam.LookDirection; look.Normalize();
        var right = Vector3D.CrossProduct(look, cam.UpDirection); right.Normalize();
        var up = Vector3D.CrossProduct(right, look); up.Normalize();
        double w = Math.Max(1, vp.ActualWidth), h = Math.Max(1, vp.ActualHeight);
        return (look, right, up, Math.Tan(cam.FieldOfView * Math.PI / 360), h / w);
    }

    /// <summary>Лъчът през точка от екрана (начало в камерата).</summary>
    public (Point3D O, Vector3D D) Ray(Point p)
    {
        var (look, right, up, tanH, aspect) = Basis();
        double w = Math.Max(1, vp.ActualWidth), h = Math.Max(1, vp.ActualHeight);
        double nx = 2 * p.X / w - 1, ny = 1 - 2 * p.Y / h;
        var d = look + right * (nx * tanH) + up * (ny * tanH * aspect);
        d.Normalize();
        return (cam.Position, d);
    }

    /// <summary>Екранната точка на 3D точка (null, ако е зад камерата).</summary>
    public Point? Project(Point3D q)
    {
        var (look, right, up, tanH, aspect) = Basis();
        var rel = q - cam.Position;
        double z = Vector3D.DotProduct(rel, look);
        if (z < 1e-6) return null;
        double x = Vector3D.DotProduct(rel, right) / (z * tanH), y = Vector3D.DotProduct(rel, up) / (z * tanH * aspect);
        double w = Math.Max(1, vp.ActualWidth), h = Math.Max(1, vp.ActualHeight);
        return new Point((x + 1) / 2 * w, (1 - y) / 2 * h);
    }

    /// <summary>Мм на пиксел около точка в света (допуск при щракване върху ръб и привличане).</summary>
    public double MmPerPixel(Point3D q) => 1 / PixelsPerMm(q);

    /// <summary>Пиксели на мм около точката (за допуска на привличането).</summary>
    protected double PixelsPerMm(Point3D q)
    {
        var (look, right, _, _, _) = Basis();
        var a = Project(q); var b = Project(q + right);
        return a is Point pa && b is Point pb ? Math.Max(1e-6, (pb - pa).Length) : 1;
    }

    // ───────────── Мишка ─────────────

    /// <summary>Натиснат ляв бутон: true = наследникът поема влаченето (няма въртене на камерата).</summary>
    // ───────────── 0.17: поставяне с щракване ─────────────

    /// <summary>Режим „поставяне“: движението на мишката и щракването отиват тук (влаченето пак върти камерата).</summary>
    public Action<Point>? PlaceHover { get; set; }
    public Action<Point>? PlaceClick { get; set; }

    ModelVisual3D? ghost;

    /// <summary>Полупрозрачен преглед на детайла, който се поставя, и пръстен на мястото (center, нормала, радиус).</summary>
    public void ShowGhost(IEnumerable<(Mesh Mesh, Frame3D Pose)> parts, Color c, (Point3D C, Vector3D N, double R)? ring = null)
    {
        if (ghost == null) { ghost = new ModelVisual3D(); vp.Children.Add(ghost); }
        else if (vp.Children.IndexOf(ghost) != vp.Children.Count - 1) { vp.Children.Remove(ghost); vp.Children.Add(ghost); } // прозрачното — последно
        var g = new Model3DGroup();
        var fill = new MaterialGroup();
        fill.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(110, c.R, c.G, c.B))));
        fill.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(50, c.R, c.G, c.B))));
        foreach (var (m, f) in parts)
            g.Children.Add(new GeometryModel3D(m.ToWpf(), fill) { BackMaterial = fill, Transform = f.ToWpf() });
        if (ring is (Point3D rc, Vector3D rn, double rr) && rr > 0)
        {
            var mb = new MeshBuilder();
            var b = Placement.Basis(rn);
            double w = Math.Max(rr * 0.12, 0.4 / Math.Max(PixelsPerMm(rc), 1e-6) * 3);
            var lift = b.Rotate(new Vector3D(0, 0, 1)) * Math.Max(0.05, rr * 0.01);
            Point3D P(double a, double r) => rc + lift + b.Rotate(new Vector3D(r * Math.Cos(a), r * Math.Sin(a), 0));
            const int seg = 48;
            for (int i = 0; i < seg; i++)
            {
                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                mb.Quad(P(a0, rr), P(a1, rr), P(a1, rr + w), P(a0, rr + w), rn);
            }
            var rm = new MaterialGroup();
            rm.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
            rm.Children.Add(new EmissiveMaterial(new SolidColorBrush(c)));
            g.Children.Add(new GeometryModel3D(mb.ToMesh().ToWpf(), rm) { BackMaterial = rm });
        }
        ghost.Content = g;
    }

    public void ClearGhost()
    {
        if (ghost != null) ghost.Content = null;
    }

    protected virtual bool BeginDrag(Point p) => false;
    protected virtual void Drag(Point p) { }
    protected virtual void EndDrag(Point p) { }
    /// <summary>Щракване с левия бутон без влачене.</summary>
    protected virtual void Click(Point p) { }
    protected virtual void Hover(Point p) { }

    /// <summary>0.50: щракване с десния бутон без влачене (влаченето с него мести изгледа) — меню според мястото.</summary>
    public event Action<Point>? RightClick;

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        down = last = e.GetPosition(host);
        dragging = false;
        btn = e.ChangedButton;
        custom = btn == MouseButton.Left && PlaceClick == null && BeginDrag(e.GetPosition(vp));
        host.CaptureMouse();
        e.Handled = true;
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(host);
        if (btn == null)
        {
            if (PlaceHover != null) PlaceHover(e.GetPosition(vp));
            else Hover(e.GetPosition(vp));
            return;
        }
        var d = p - last;
        if ((p - down).Length > 3) dragging = true;
        if (!dragging) return;
        if (custom) { Drag(e.GetPosition(vp)); last = p; return; }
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
        var p = e.GetPosition(vp);
        if (custom) { if (dragging) EndDrag(p); else { EndDrag(p); Click(p); } }
        else if (btn == MouseButton.Left && !dragging) { if (PlaceClick != null) PlaceClick(p); else Click(p); }
        else if (btn == MouseButton.Right && !dragging && PlaceClick == null)
        {
            btn = null;
            host.ReleaseMouseCapture();
            RightClick?.Invoke(p);
            return;
        }
        else if (PlaceHover != null) PlaceHover(p); // след въртене на камерата прегледът следва курсора
        btn = null;
        custom = false;
        host.ReleaseMouseCapture();
    }
}
