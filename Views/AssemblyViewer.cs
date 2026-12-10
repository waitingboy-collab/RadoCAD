using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Какво се избира с щракване в изгледа на сглобката.</summary>
public enum AsmPick { None, Face, Axis }

/// <summary>
/// 3D изглед на сглобката: компоненти (мрежите са кеширани — при местене се сменя само
/// трансформацията), стрелки и кръгове за местене/въртене на избрания компонент, влачене
/// с привличане към върхове, ръбове и центрове на отвори, избор на лица и оси за ограниченията.
/// </summary>
public class AssemblyViewer : Orbit3DView
{
    public Assembly Asm { get; set; } = new();
    /// <summary>Отмествания за разглобения изглед (само за изобразяване); null = сглобен.</summary>
    public Dictionary<string, Vector3D>? Explode { get; set; }
    /// <summary>0.43: разглобен изглед само на един възел — компонентът и отместванията на вътрешните му компоненти.</summary>
    public (string CompId, Dictionary<string, Vector3D> Offsets)? NodeExplode { get; set; }
    /// <summary>Компоненти със застъпване (червени).</summary>
    public HashSet<string> Clash { get; } = new();
    public AsmPick PickMode { get; set; }
    /// <summary>Оцветени лица/оси (избор за ограничение, избрано ограничение).</summary>
    public List<(AsmComponent C, GeomRef Ref, List<int>? Tris)> Highlights { get; } = new();

    public event Action<AsmComponent?>? SelectionChanged;
    /// <summary>Щракнато лице: компонент, триъгълник на детайла, точка в координатите на детайла.</summary>
    public event Action<AsmComponent, int, Point3D>? FacePicked;
    /// <summary>Преди да се запише новото положение след влачене (за Отмени).</summary>
    public event Action? BeforeMove;
    public event Action<AsmComponent>? Moved;
    public event Action<string>? Status;

    readonly ModelVisual3D gizmoVisual = new(), overlayVisual = new(), snapVisual = new();
    readonly Dictionary<GeometryModel3D, (AsmComponent C, int Solid)> map = new();
    readonly Dictionary<string, List<(GeometryModel3D G, Solid3D S)>> byComp = new();
    readonly Dictionary<GeometryModel3D, int> gizmoMap = new();

    bool Exploded => (Explode != null && Explode.Values.Any(v => v.LengthSquared > 1e-12)) || NodeExplode != null;

    /// <summary>Детайлът за изобразяване: за възела в разглобен изглед — с отместените вътрешни компоненти.</summary>
    PartDef? ShownPart(AsmComponent c)
        => NodeExplode is { } ne && ne.CompId == c.Id && Asm.SubOf(c) is AsmDef d ? d.Proxy(ne.Offsets) : Asm.PartOf(c);

    public AssemblyViewer(Viewport3D viewport, FrameworkElement hostElement) : base(viewport, hostElement)
    {
        vp.Children.Add(overlayVisual);
        vp.Children.Add(gizmoVisual);
        vp.Children.Add(snapVisual);
    }

    public AsmComponent? Selected => Asm.Components.FirstOrDefault(c => c.Selected);

    // ───────────── Изрисуване ─────────────

    public Frame3D World(AsmComponent c) => AssemblyOps.WorldFrame(c, Explode);

    public void Rebuild()
    {
        content.Children.Clear();
        map.Clear();
        byComp.Clear();
        foreach (var c in Asm.Components)
        {
            if (!c.Visible) continue;
            var part = ShownPart(c);
            if (part == null) continue;
            var list = new List<(GeometryModel3D, Solid3D)>();
            int state = c.Selected ? 1 : Clash.Contains(c.Id) ? 2 : Clash.Count > 0 ? 3 : 0;
            var mat = MakeMaterial(Asm.ColorOf(c), state);
            // възел без собствен цвят — всеки детайл в неговия цвят
            bool perSolid = part.Node != null && string.IsNullOrWhiteSpace(c.Color);
            var mats = new Dictionary<string, Material>();
            var world = World(c);
            for (int i = 0; i < part.Solids.Count; i++)
            {
                var s = part.Solids[i];
                MeshGeometry3D mesh;
                try { mesh = s.BuildMesh().ToWpf(); }
                catch { continue; }
                var sm = !perSolid ? mat : mats.TryGetValue(s.Color, out var mm) ? mm : mats[s.Color] = MakeMaterial(s.Color, state);
                var gm = new GeometryModel3D(mesh, sm) { BackMaterial = sm, Transform = world.Compose(Frame3D.From(s.GetTransform())).ToWpf() };
                map[gm] = (c, i);
                list.Add((gm, s));
                content.Children.Add(new ModelVisual3D { Content = gm });
            }
            byComp[c.Id] = list;
        }
        RebuildGizmo();
        RebuildOverlay();
        snapVisual.Content = null;
        RaiseOverlay();
    }

    /// <summary>Само трансформациите на един компонент (при влачене — без нищо друго).</summary>
    void ShowPose(AsmComponent c, Frame3D pose)
    {
        if (!byComp.TryGetValue(c.Id, out var list)) return;
        foreach (var (g, s) in list) g.Transform = pose.Compose(Frame3D.From(s.GetTransform())).ToWpf();
    }

    public void Select(AsmComponent? c)
    {
        foreach (var x in Asm.Components) x.Selected = false;
        if (c != null) c.Selected = true;
        Rebuild();
        SelectionChanged?.Invoke(c);
    }

    public void Fit() => FitBounds(AssemblyOps.Bounds(Asm, Explode));

    // ───────────── Оцветяване на лица и оси ─────────────

    public void RebuildOverlay()
    {
        var g = new Model3DGroup();
        var mat = new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(150, 22, 163, 74))));
        mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(150, 22, 163, 74))));
        foreach (var (c, r, tris) in Highlights)
        {
            var part = Asm.PartOf(c);
            if (part == null || !c.Visible) continue;
            var pg = PartGeometry.Of(part);
            var mb = new MeshBuilder();
            double lift = pg.Size * 0.002 + 0.02;
            if (r.IsAxis)
            {
                // ос: тънък цилиндър по оста, малко по-дълъг от детайла
                double len = pg.Size * 1.4, rad = Math.Max(0.4, pg.Size * 0.012);
                var f = Frame3D.RotationBetween(new Vector3D(0, 0, 1), r.N);
                var start = r.P - f.Rotate(new Vector3D(0, 0, len / 2));
                AddTransformed(mb, Cyl(rad, len), f.WithT((Vector3D)start));
                if (r.Radius > 0) AddTransformed(mb, Torus(r.Radius, rad * 0.8, 48, 6), f.WithT((Vector3D)r.P));
            }
            else
            {
                foreach (int t in tris ?? pg.FindPlaneTriangles(r))
                {
                    var n = pg.N[t] * lift;
                    mb.FlatTri(pg.A[t] + n, pg.B[t] + n, pg.C[t] + n, pg.N[t]);
                }
            }
            var gm = new GeometryModel3D(mb.ToMesh().ToWpf(), mat) { BackMaterial = mat, Transform = World(c).ToWpf() };
            g.Children.Add(gm);
        }
        overlayVisual.Content = g;
    }

    static Mesh Cyl(double r, double h)
    {
        var mb = new MeshBuilder();
        mb.Frustum(r, r, h, 12);
        return mb.ToMesh();
    }

    static Mesh Torus(double R, double r, int seg, int side)
    {
        var mb = new MeshBuilder();
        var idx = new int[seg + 1, side + 1];
        for (int i = 0; i <= seg; i++)
            for (int j = 0; j <= side; j++)
            {
                double a = 2 * Math.PI * i / seg, b = 2 * Math.PI * j / side;
                var n = new Vector3D(Math.Cos(b) * Math.Cos(a), Math.Cos(b) * Math.Sin(a), Math.Sin(b));
                idx[i, j] = mb.V(new Point3D((R + r * Math.Cos(b)) * Math.Cos(a), (R + r * Math.Cos(b)) * Math.Sin(a), r * Math.Sin(b)), n);
            }
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < side; j++)
            {
                mb.Tri(idx[i, j], idx[i + 1, j], idx[i + 1, j + 1]);
                mb.Tri(idx[i, j], idx[i + 1, j + 1], idx[i, j + 1]);
            }
        return mb.ToMesh();
    }

    static void AddTransformed(MeshBuilder mb, Mesh m, Frame3D f)
    {
        var ids = new int[m.Positions.Count];
        for (int i = 0; i < ids.Length; i++) ids[i] = mb.V(f.Transform(m.Positions[i]), f.Rotate(m.Normals[i]));
        for (int i = 0; i + 2 < m.TriangleIndices.Count; i += 3) mb.Tri(ids[m.TriangleIndices[i]], ids[m.TriangleIndices[i + 1]], ids[m.TriangleIndices[i + 2]]);
    }

    // ───────────── Стрелки и кръгове ─────────────

    static readonly Vector3D[] Axes = { new(1, 0, 0), new(0, 1, 0), new(0, 0, 1) };
    static readonly Color[] AxisColors = { Color.FromRgb(220, 38, 38), Color.FromRgb(22, 163, 74), Color.FromRgb(37, 99, 235) };
    Point3D gizmoCenter;
    double gizmoSize;

    bool GizmoActive(AsmComponent? c) => c != null && !c.Fixed && c.Visible && !Exploded && PickMode == AsmPick.None;

    void RebuildGizmo()
    {
        gizmoMap.Clear();
        var c = Selected;
        if (!GizmoActive(c)) { gizmoVisual.Content = null; return; }
        var b = AssemblyOps.Bounds(Asm, c!);
        if (b.IsEmpty) { gizmoVisual.Content = null; return; }
        // горе на габарита — стрелките не потъват в съседните детайли (напр. болт в плоча)
        gizmoCenter = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ);
        double diag = Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ);
        gizmoSize = Math.Max(diag * 0.5, 12);
        var g = new Model3DGroup();
        for (int k = 0; k < 3; k++)
        {
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(AxisColors[k])));
            mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(140, AxisColors[k].R, AxisColors[k].G, AxisColors[k].B))));
            var rot = Frame3D.RotationBetween(new Vector3D(0, 0, 1), Axes[k]);
            // стрелка: стебло + връх
            double L = gizmoSize * 1.25, r = gizmoSize * 0.025;
            var mb = new MeshBuilder();
            AddTransformed(mb, Cyl(r, L), rot.WithT((Vector3D)gizmoCenter));
            var cone = new MeshBuilder(); cone.Frustum(r * 3.2, 0, gizmoSize * 0.2, 16);
            AddTransformed(mb, cone.ToMesh(), rot.WithT((Vector3D)(gizmoCenter + Axes[k] * L)));
            var arrow = new GeometryModel3D(mb.ToMesh().ToWpf(), mat) { BackMaterial = mat };
            gizmoMap[arrow] = k;
            g.Children.Add(arrow);
            // кръг за въртене около оста
            var tb = new MeshBuilder();
            AddTransformed(tb, Torus(gizmoSize * 0.95, r * 1.1, 72, 6), rot.WithT((Vector3D)gizmoCenter));
            var ring = new GeometryModel3D(tb.ToMesh().ToWpf(), mat) { BackMaterial = mat };
            gizmoMap[ring] = 3 + k;
            g.Children.Add(ring);
        }
        gizmoVisual.Content = g;
        gizmoVisual.Transform = Transform3D.Identity;
    }

    // ───────────── Мишка ─────────────

    enum DragKind { None, Axis, Ring, Free }
    DragKind drag;
    int dragAxis;
    AsmComponent? dragComp;
    Frame3D dragStart, dragPose;
    double dragT0, dragA0;
    Point3D dragAnchor;
    Vector3D dragPlaneN;
    bool moved;
    // привличане
    List<Point3D> movePts = new();
    List<(Point3D P, bool Hole)> targets = new();
    Dictionary<(int, int), List<int>> targetGrid = new();
    List<Point?> targetScreen = new();
    double[] sortedAlong = Array.Empty<double>();
    int[] sortedIdx = Array.Empty<int>();
    const double SnapPx = 10, Cell = 10;

    /// <summary>Компонентът под курсора (за менюто с десен бутон).</summary>
    public AsmComponent? ComponentAt(Point p) => HitAt(p).C;

    /// <summary>Всичко под курсора: компонент (с тяло и триъгълник) или стрелка/кръг.</summary>
    (int Handle, AsmComponent? C, int Solid, RayMeshGeometry3DHitTestResult? Hit) HitAt(Point p)
    {
        int handle = -1; AsmComponent? comp = null; int solid = -1; RayMeshGeometry3DHitTestResult? hit = null;
        VisualTreeHelper.HitTest(vp, null, r =>
        {
            if (r is not RayMeshGeometry3DHitTestResult rm || rm.ModelHit is not GeometryModel3D gm) return HitTestResultBehavior.Continue;
            if (gizmoMap.TryGetValue(gm, out int h)) { if (handle < 0) handle = h; return HitTestResultBehavior.Continue; }
            if (comp == null && map.TryGetValue(gm, out var cs)) { comp = cs.C; solid = cs.Solid; hit = rm; }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        return (handle, comp, solid, hit);
    }

    protected override bool BeginDrag(Point p)
    {
        if (PickMode != AsmPick.None) return false;
        var c = Selected;
        if (!GizmoActive(c)) return false;
        var (handle, comp, _, hit) = HitAt(p);
        moved = false;
        dragComp = c;
        dragStart = dragPose = c!.Pose();
        if (handle >= 0 && handle < 3)
        {
            drag = DragKind.Axis; dragAxis = handle;
            dragT0 = AxisParam(p, gizmoCenter, Axes[handle]);
        }
        else if (handle >= 3)
        {
            drag = DragKind.Ring; dragAxis = handle - 3;
            dragA0 = RingAngle(p, gizmoCenter, Axes[dragAxis]) ?? 0;
        }
        else if (comp == c && hit != null)
        {
            drag = DragKind.Free;
            dragAnchor = hit.PointHit;
            dragPlaneN = cam.LookDirection; dragPlaneN.Normalize();
        }
        else { drag = DragKind.None; return false; }
        if (drag != DragKind.Ring) PrepareSnaps(c);
        return true;
    }

    protected override void Drag(Point p)
    {
        if (drag == DragKind.None || dragComp == null) return;
        moved = true;
        string snapText = "";
        Point3D? snapAt = null;
        switch (drag)
        {
            case DragKind.Axis:
            {
                var a = Axes[dragAxis];
                double t = AxisParam(p, gizmoCenter, a) - dragT0;
                (t, snapText, snapAt) = SnapAlong(a, t);
                dragPose = dragStart.WithT(dragStart.T + a * t);
                Status?.Invoke($"Преместване по {"XYZ"[dragAxis]}: {Geo.F(Math.Round(t, 3))} мм{snapText}");
                break;
            }
            case DragKind.Ring:
            {
                var a = Axes[dragAxis];
                if (RingAngle(p, gizmoCenter, a) is not double ang) return;
                double deg = (ang - dragA0) * 180 / Math.PI;
                deg = Math.IEEERemainder(deg, 360);
                double r15 = Math.Round(deg / 15) * 15;
                deg = Math.Abs(deg - r15) < 3 ? r15 : Math.Round(deg);
                dragPose = Frame3D.AxisAngleAt(gizmoCenter, a, deg * Math.PI / 180).Compose(dragStart);
                Status?.Invoke($"Завъртане около {"XYZ"[dragAxis]}: {Geo.F(deg)}°  (през 15° се задържа)");
                break;
            }
            case DragKind.Free:
            {
                var (o, d) = Ray(p);
                double den = Vector3D.DotProduct(d, dragPlaneN);
                if (Math.Abs(den) < 1e-9) return;
                double s = Vector3D.DotProduct(dragAnchor - o, dragPlaneN) / den;
                var delta = (o + d * s) - dragAnchor;
                var pose = dragStart.WithT(dragStart.T + delta);
                (pose, snapText, snapAt) = SnapFree(pose);
                dragPose = pose;
                var tot = dragPose.T - dragStart.T;
                Status?.Invoke($"Преместване: {Geo.F(Math.Round(tot.X, 2))}, {Geo.F(Math.Round(tot.Y, 2))}, {Geo.F(Math.Round(tot.Z, 2))} мм{snapText}");
                break;
            }
        }
        ShowPose(dragComp, dragPose);
        // стрелките вървят с компонента
        var move = dragPose.Compose(dragStart.Inverse());
        gizmoVisual.Transform = move.ToWpf();
        ShowSnap(snapAt);
    }

    protected override void EndDrag(Point p)
    {
        var c = dragComp;
        var k = drag;
        drag = DragKind.None;
        dragComp = null;
        snapVisual.Content = null;
        if (c == null || k == DragKind.None || !moved) return;
        BeforeMove?.Invoke();
        c.SetPose(dragPose);
        Moved?.Invoke(c);
    }

    protected override void Click(Point p)
    {
        if (PickMode != AsmPick.None)
        {
            if (HitPart(p) is not (AsmComponent comp, int partTri, Point3D q)) { Status?.Invoke("Щракнете върху лице на компонент (Esc = отказ)."); return; }
            FacePicked?.Invoke(comp, partTri, q);
            return;
        }
        var hit = HitAt(p).C;
        // 0.43: Ctrl+клик добавя/маха от избора (за „Направи възел“)
        if (hit != null && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Toggle(hit); return; }
        Select(hit);
    }

    /// <summary>Избраните компоненти (за „Направи възел“).</summary>
    public List<AsmComponent> SelectedAll => Asm.Components.Where(c => c.Selected).ToList();

    public void Toggle(AsmComponent c)
    {
        c.Selected = !c.Selected;
        Rebuild();
        SelectionChanged?.Invoke(c.Selected ? c : Selected);
    }

    /// <summary>Лицето под курсора: компонентът, триъгълникът в PartGeometry на детайла и точката в координатите на детайла.</summary>
    public (AsmComponent C, int Tri, Point3D Local)? HitPart(Point p)
    {
        var (_, comp, solid, hit) = HitAt(p);
        if (comp == null || hit == null) return null;
        var part = ShownPart(comp);
        if (part == null || solid < 0 || solid >= part.Solids.Count) return null;
        var s = part.Solids[solid];
        var mesh = s.BuildMesh();
        int tri = FindTriangle(mesh, hit.VertexIndex1, hit.VertexIndex2, hit.VertexIndex3);
        if (tri < 0) return null;
        var pg = PartGeometry.Of(part);
        int partTri = pg.TriIndex(solid, tri);
        if (partTri < 0 || partTri >= pg.Count) return null;
        var mp = mesh.Positions;
        var q = new Point3D(
            mp[hit.VertexIndex1].X * hit.VertexWeight1 + mp[hit.VertexIndex2].X * hit.VertexWeight2 + mp[hit.VertexIndex3].X * hit.VertexWeight3,
            mp[hit.VertexIndex1].Y * hit.VertexWeight1 + mp[hit.VertexIndex2].Y * hit.VertexWeight2 + mp[hit.VertexIndex3].Y * hit.VertexWeight3,
            mp[hit.VertexIndex1].Z * hit.VertexWeight1 + mp[hit.VertexIndex2].Z * hit.VertexWeight2 + mp[hit.VertexIndex3].Z * hit.VertexWeight3);
        return (comp, partTri, Frame3D.From(s.GetTransform()).Transform(q));
    }

    static int FindTriangle(Mesh m, int a, int b, int c)
    {
        var ix = m.TriangleIndices;
        for (int i = 0; i + 2 < ix.Count; i += 3)
            if (ix[i] == a && ix[i + 1] == b && ix[i + 2] == c) return i / 3;
        return -1;
    }

    /// <summary>Параметърът по оста (през center) на точката, най-близка до лъча на мишката.</summary>
    double AxisParam(Point p, Point3D center, Vector3D a)
    {
        var (o, d) = Ray(p);
        var w = center - o;
        double b = Vector3D.DotProduct(a, d), dd = Vector3D.DotProduct(a, w), e = Vector3D.DotProduct(d, w);
        double den = 1 - b * b;
        if (den < 1e-9) return 0;
        return (b * e - dd) / den;
    }

    /// <summary>Ъгълът на мишката в равнината ⊥ на оста през center.</summary>
    double? RingAngle(Point p, Point3D center, Vector3D a)
    {
        var (o, d) = Ray(p);
        double den = Vector3D.DotProduct(d, a);
        if (Math.Abs(den) < 1e-6) return null;
        double s = Vector3D.DotProduct(center - o, a) / den;
        var v = (o + d * s) - center;
        var u = Frame3D.AnyPerpendicular(a);
        var w = Vector3D.CrossProduct(a, u);
        return Math.Atan2(Vector3D.DotProduct(v, w), Vector3D.DotProduct(v, u));
    }

    // ───────────── Привличане ─────────────

    void PrepareSnaps(AsmComponent c)
    {
        var part = Asm.PartOf(c);
        movePts = part == null ? new() : PartGeometry.Of(part).SnapPoints();
        targets = new();
        foreach (var o in Asm.Components)
        {
            if (o == c || !o.Visible) continue;
            var op = Asm.PartOf(o);
            if (op == null) continue;
            var pg = PartGeometry.Of(op);
            var f = World(o);
            var holes = pg.HoleCenters().ToHashSet();
            foreach (var q in pg.SnapPoints()) targets.Add((f.Transform(q), holes.Contains(q)));
        }
        targetScreen = targets.Select(t => Project(t.P)).ToList();
        targetGrid = new();
        for (int i = 0; i < targetScreen.Count; i++)
        {
            if (targetScreen[i] is not Point s) continue;
            var k = ((int)Math.Floor(s.X / Cell), (int)Math.Floor(s.Y / Cell));
            if (!targetGrid.TryGetValue(k, out var l)) targetGrid[k] = l = new List<int>();
            l.Add(i);
        }
        if (drag == DragKind.Axis)
        {
            var a = Axes[dragAxis];
            var along = targets.Select(t => Vector3D.DotProduct((Vector3D)t.P, a)).ToArray();
            sortedIdx = Enumerable.Range(0, along.Length).OrderBy(i => along[i]).ToArray();
            sortedAlong = sortedIdx.Select(i => along[i]).ToArray();
        }
    }

    static string SnapName(bool hole) => hole ? "  ◎ център на отвор" : "  □ връх/ръб";

    /// <summary>Местене по ос: подравнява точка на компонента с точка на друг компонент по тази ос.</summary>
    (double T, string Text, Point3D? At) SnapAlong(Vector3D a, double t)
    {
        if (sortedAlong.Length == 0 || movePts.Count == 0) return (t, "", null);
        double tol = SnapPx / PixelsPerMm(gizmoCenter);
        double bestD = tol; double bestT = t; int bestI = -1;
        int step = Math.Max(1, movePts.Count / 3000);
        for (int m = 0; m < movePts.Count; m += step)
        {
            double m0 = Vector3D.DotProduct((Vector3D)dragStart.Transform(movePts[m]), a);
            double want = m0 + t;
            int i = Array.BinarySearch(sortedAlong, want);
            if (i < 0) i = ~i;
            for (int k = Math.Max(0, i - 1); k <= Math.Min(sortedAlong.Length - 1, i); k++)
            {
                double d = Math.Abs(sortedAlong[k] - want);
                if (d < bestD) { bestD = d; bestT = sortedAlong[k] - m0; bestI = sortedIdx[k]; }
            }
        }
        return bestI < 0 ? (t, "", null) : (bestT, SnapName(targets[bestI].Hole), targets[bestI].P);
    }

    /// <summary>Свободно местене: точка на компонента, която на екрана е до точка на друг компонент, съвпада с нея в 3D.</summary>
    (Frame3D Pose, string Text, Point3D? At) SnapFree(Frame3D pose)
    {
        if (targetGrid.Count == 0) return (pose, "", null);
        double best = SnapPx; int bi = -1; Point3D bm = default;
        int step = Math.Max(1, movePts.Count / 3000);
        for (int m = 0; m < movePts.Count; m += step)
        {
            var w = pose.Transform(movePts[m]);
            if (Project(w) is not Point s) continue;
            int cx = (int)Math.Floor(s.X / Cell), cy = (int)Math.Floor(s.Y / Cell);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (!targetGrid.TryGetValue((cx + dx, cy + dy), out var l)) continue;
                    foreach (int i in l)
                    {
                        double d = (targetScreen[i]!.Value - s).Length;
                        // центровете на отвори имат предимство
                        if (targets[i].Hole) d *= 0.6;
                        if (d < best) { best = d; bi = i; bm = w; }
                    }
                }
        }
        if (bi < 0) return (pose, "", null);
        var delta = targets[bi].P - bm;
        return (pose.WithT(pose.T + delta), SnapName(targets[bi].Hole), targets[bi].P);
    }

    void ShowSnap(Point3D? at)
    {
        if (at is not Point3D p) { snapVisual.Content = null; return; }
        var mb = new MeshBuilder();
        mb.Sphere(Math.Max(0.6, 5 / PixelsPerMm(p)), 8, 12);
        var g = new GeometryModel3D(mb.ToMesh().ToWpf(), new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(234, 88, 12)))) { Transform = new TranslateTransform3D((Vector3D)p) };
        var grp = new Model3DGroup();
        grp.Children.Add(g);
        snapVisual.Content = grp;
    }
}
