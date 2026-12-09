using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Щракване върху стена: тялото, точката и нормалата (в собствените координати на тялото),
/// номерът на триъгълника и точката в света.</summary>
public readonly record struct FaceHit(Solid3D Solid, Point3D Local, Vector3D Normal, int Tri, Point3D World);

/// <summary>3D изглед: орбитална камера, мрежа, оси, избор на тела, щракване върху стени и ръбове.</summary>
public class Viewer3D : Orbit3DView
{
    readonly Dictionary<GeometryModel3D, Solid3D> map = new();
    readonly ModelVisual3D overlay = new();

    public CadDocument Doc { get; set; } = new();
    public event Action<Solid3D?>? SelectionChanged;

    /// <summary>Режим „щракни стена“: щракването не избира тяло, а вдига FacePicked.</summary>
    public bool PickFaces { get; set; }
    public event Action<FaceHit>? FacePicked;

    /// <summary>Линии за подсветка (ръбове, резби) в координатите на тялото.</summary>
    public List<(Solid3D S, List<Point3D> Pts, Color C)> Lines { get; } = new();
    /// <summary>Маркери (центрове на отвори, точки на измерване) в координатите на тялото.</summary>
    public List<(Solid3D S, Point3D P, Color C)> Markers { get; } = new();
    /// <summary>Показва козметичните резби (оранжеви окръжности по големия диаметър).</summary>
    public bool ShowThreads { get; set; } = true;

    public Viewer3D(Viewport3D viewport, FrameworkElement hostElement) : base(viewport, hostElement)
    {
        vp.Children.Add(overlay);
    }

    /// <summary>Само местата на телата (без нови мрежи) — за движение.</summary>
    public void UpdateTransforms()
    {
        foreach (var (gm, s) in map) gm.Transform = s.GetTransform().ToWpf();
    }

    public void Rebuild()
    {
        RebuildCore();
        ViewChanged?.Invoke();
    }

    void RebuildCore()
    {
        content.Children.Clear();
        map.Clear();
        foreach (var s in Doc.Solids)
        {
            MeshGeometry3D mesh;
            try { mesh = s.BuildMesh().ToWpf(); } // мрежите се кешират — изграждат се само променените тела
            catch { continue; }
            var mat = MakeMaterial(s.Color, s.Selected ? 1 : 0);
            var gm = new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = s.GetTransform().ToWpf() };
            map[gm] = s;
            content.Children.Add(new ModelVisual3D { Content = gm });
        }
        RebuildOverlay();
    }

    /// <summary>Подсветките (ръбове, маркери, козметични резби).</summary>
    public void RebuildOverlay()
    {
        var g = new Model3DGroup();
        double scale = Math.Max(0.05, 0.9 / Math.Max(PixelsPerMm(target), 1e-6)); // ≈ 1 пиксел
        void Add(Solid3D s, MeshBuilder mb, Color c)
        {
            var m = new MaterialGroup();
            m.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
            m.Children.Add(new EmissiveMaterial(new SolidColorBrush(c)));
            g.Children.Add(new GeometryModel3D(mb.ToMesh().ToWpf(), m) { BackMaterial = m, Transform = s.GetTransform().ToWpf() });
        }
        foreach (var (s, pts, c) in Lines)
        {
            var mb = new MeshBuilder();
            for (int i = 0; i + 1 < pts.Count; i++) Rod(mb, pts[i], pts[i + 1], scale * 1.6);
            Add(s, mb, c);
        }
        foreach (var (s, p, c) in Markers)
        {
            var mb = new MeshBuilder();
            double r = scale * 4;
            mb.Box(p - new Vector3D(r, r, r), p + new Vector3D(r, r, r));
            Add(s, mb, c);
        }
        if (ShowThreads)
            foreach (var fp in Doc.Solids.OfType<FeaturePart>())
            {
                var th = fp.Threads();
                if (th.Count == 0) continue;
                var mb = new MeshBuilder();
                foreach (var t in th)
                {
                    var d = t.Dir; d.Normalize();
                    var x = Frame3D.AnyPerpendicular(d); var y = Vector3D.CrossProduct(d, x);
                    foreach (double z in new[] { 0.0, t.Length })
                    {
                        Point3D P(double a) => t.Start + d * z + x * (t.Major / 2 * Math.Cos(a)) + y * (t.Major / 2 * Math.Sin(a));
                        for (int i = 0; i < 48; i++) Rod(mb, P(2 * Math.PI * i / 48), P(2 * Math.PI * (i + 1) / 48), scale);
                    }
                }
                Add(fp, mb, Color.FromRgb(217, 119, 6));
            }
        overlay.Content = g;
    }

    static void Rod(MeshBuilder mb, Point3D a, Point3D b, double r)
    {
        var d = b - a;
        double len = d.Length;
        if (len < 1e-9) return;
        d /= len;
        var x = Frame3D.AnyPerpendicular(d); var y = Vector3D.CrossProduct(d, x);
        Point3D Q(Point3D o, int k) => o + x * (r * Math.Cos(k * Math.PI / 2)) + y * (r * Math.Sin(k * Math.PI / 2));
        for (int k = 0; k < 4; k++)
        {
            var n = x * Math.Cos((k + 0.5) * Math.PI / 2) + y * Math.Sin((k + 0.5) * Math.PI / 2);
            mb.Quad(Q(a, k), Q(b, k), Q(b, k + 1), Q(a, k + 1), n);
        }
    }

    /// <summary>След смяна на камерата или преначертаване (за надписите върху изгледа).</summary>
    public event Action? ViewChanged;

    protected override void OnCameraChanged()
    {
        ViewChanged?.Invoke();
        if (Lines.Count > 0 || Markers.Count > 0 || Doc.Solids.OfType<FeaturePart>().Any()) RebuildOverlay();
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

    public void Fit()
    {
        var b = Rect3D.Empty;
        foreach (var s in Doc.Solids)
        {
            try { b.Union(s.GetTransform().ToWpf().TransformBounds(s.BuildMesh().ToWpf().Bounds)); } catch { }
        }
        FitBounds(b);
    }

    /// <summary>Влачене с левия бутон, поето от инструмент (напр. PUSH): true = без въртене на камерата.</summary>
    public Func<Point, bool>? DragStart { get; set; }
    public Action<Point>? DragMove { get; set; }
    public Action<Point>? DragStop { get; set; }
    /// <summary>Движение на мишката без натиснат бутон.</summary>
    public Action<Point>? HoverMove { get; set; }

    protected override bool BeginDrag(Point p) => DragStart?.Invoke(p) ?? false;
    protected override void Drag(Point p) => DragMove?.Invoke(p);
    protected override void EndDrag(Point p) => DragStop?.Invoke(p);
    protected override void Hover(Point p) => HoverMove?.Invoke(p);

    protected override void Click(Point p)
    {
        if (PickFaces)
        {
            if (HitFace(p) is FaceHit h) FacePicked?.Invoke(h);
            return;
        }
        Pick(p);
    }

    /// <summary>Стената под курсора.</summary>
    public FaceHit? HitFace(Point p)
    {
        FaceHit? res = null;
        VisualTreeHelper.HitTest(vp, null, r =>
        {
            if (r is RayMeshGeometry3DHitTestResult rm && rm.ModelHit is GeometryModel3D gm && map.TryGetValue(gm, out var s))
            {
                var mesh = s.BuildMesh();
                var mp = mesh.Positions;
                int i1 = rm.VertexIndex1, i2 = rm.VertexIndex2, i3 = rm.VertexIndex3;
                var q = new Point3D(
                    mp[i1].X * rm.VertexWeight1 + mp[i2].X * rm.VertexWeight2 + mp[i3].X * rm.VertexWeight3,
                    mp[i1].Y * rm.VertexWeight1 + mp[i2].Y * rm.VertexWeight2 + mp[i3].Y * rm.VertexWeight3,
                    mp[i1].Z * rm.VertexWeight1 + mp[i2].Z * rm.VertexWeight2 + mp[i3].Z * rm.VertexWeight3);
                var n = Vector3D.CrossProduct(mp[i2] - mp[i1], mp[i3] - mp[i1]);
                if (n.LengthSquared > 1e-24) n.Normalize();
                int tri = -1;
                var idx = mesh.TriangleIndices;
                for (int i = 0; i + 2 < idx.Count; i += 3)
                    if (idx[i] == i1 && idx[i + 1] == i2 && idx[i + 2] == i3) { tri = i / 3; break; }
                res = new FaceHit(s, q, n, tri, Frame3D.From(s.GetTransform()).Transform(q));
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        return res;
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
