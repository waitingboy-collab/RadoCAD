using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>3D изглед: орбитална камера, мрежа, оси, избор на тела.</summary>
public class Viewer3D : Orbit3DView
{
    readonly Dictionary<GeometryModel3D, Solid3D> map = new();

    public CadDocument Doc { get; set; } = new();
    public event Action<Solid3D?>? SelectionChanged;

    public Viewer3D(Viewport3D viewport, FrameworkElement hostElement) : base(viewport, hostElement) { }

    public void Rebuild()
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

    protected override void Click(Point p) => Pick(p);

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
