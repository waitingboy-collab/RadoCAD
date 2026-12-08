using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.10 — PUSH (издърпай/натисни): щракване върху плоска стена и влачене по нормалата ѝ.
/// Навън = добавя материал, навътре = изрязва. Число + Enter = точно разстояние; привличане
/// към нивата на другите ръбове. Резултатът е операция в историята (PushPullFeature).
/// </summary>
public partial class MainWindow
{
    enum PushStage { Face, Corner2, Drag }

    sealed class PushState
    {
        public Solid3D Solid = null!;
        /// <summary>Точка върху стената и нормала навън — в координатите на тялото.</summary>
        public Point3D P;
        public Vector3D N;
        public FaceRegion Face = null!;
        public List<(double T, Point3D V)> Levels = new();
        /// <summary>Правоъгълник в координатите на стената (режим „част от стената“).</summary>
        public Point? C1;
        public Rect? Rect;
        /// <summary>Точката, от която се мери разстоянието (центърът на правоъгълника или щракнатата точка).</summary>
        public Point3D Base;
        public double T0;
        public Point Start;
        public double D;
        public int Level = -1;
    }

    PushStage pushStage;
    PushState? push;
    bool pushPressed, pushMoved, pushSwallowClick;
    Point pushPressAt;
    readonly Dictionary<string, PartGeometry> pushGeom = new();

    static readonly Color PushAddColor = Color.FromRgb(22, 163, 74);
    static readonly Color PushCutColor = Color.FromRgb(220, 38, 38);
    static readonly Color PushLevelColor = Color.FromRgb(37, 99, 235);

    void InitPushPull()
    {
        viewer.DragStart = PushDragStart;
        viewer.DragMove = PushDragMove;
        viewer.DragStop = PushDragStop;
        viewer.HoverMove = PushHover;
        CmdBox.TextChanged += (_, _) => { if (pick3D == Pick3D.Push && pushStage == PushStage.Drag) ShowPushLabel(null); };
    }

    const string PushPromptFace = "ИЗДЪРПАЙ: щракнете плоска стена и я влачете — навън добавя материал, навътре изрязва (число + Enter = точно). „▭ Само част от стената“ = джоб/стъпало. Esc = отказ.";
    const string PushPromptRect = "ИЗДЪРПАЙ (част): щракнете първия ъгъл на правоъгълника върху стената (може да излиза извън нея — за стъпало). Esc = отказ.";

    void PushCmd()
    {
        StartPick(Pick3D.Push, null, PushRectBtn.IsChecked == true ? PushPromptRect : PushPromptFace);
        if (pick3D != Pick3D.Push) return;
        pushStage = PushStage.Face;
        push = null;
        PushRectBtn.Visibility = Visibility.Visible;
    }

    void Push_Click(object sender, RoutedEventArgs e) => PushCmd();

    void PushRect_Click(object sender, RoutedEventArgs e)
    {
        if (pick3D != Pick3D.Push) return;
        // смяна на режима в началото: започваме отначало
        if (pushStage != PushStage.Drag) PushCmd();
        View3DHost.Focus();
    }

    void PushReset()
    {
        push = null;
        pushStage = PushStage.Face;
        pushPressed = pushMoved = pushSwallowClick = false;
        PushLabel.Visibility = Visibility.Collapsed;
        PushRectBtn.Visibility = Visibility.Collapsed;
    }

    PartGeometry PushGeometry(Solid3D s)
    {
        var key = s.GeometryKey();
        if (pushGeom.TryGetValue(key, out var g)) return g;
        if (pushGeom.Count > 16) pushGeom.Clear();
        return pushGeom[key] = PartGeometry.Build(new[] { s });
    }

    static List<Csg.Poly> LocalBody(Solid3D s)
        => s is FeaturePart fp ? fp.Evaluate().Body : PolyUtil.FromMesh(s.BuildMesh(), Frame3D.Identity);

    /// <summary>Разпознава стената под щракването; false + съобщение, ако не е плоска.</summary>
    bool PushBeginFace(FaceHit h)
    {
        var g = PushGeometry(h.Solid);
        if (!PushPull.IsPlanar(g, h.Tri) || !FlatAt(h.Solid, h.Tri))
        {
            FeatMessage("⚠ ИЗДЪРПАЙ засега работи само с плоски стени — тази е извита (цилиндър, сфера, закръгление). За нея: ✏ Скица върху съседна плоска стена → Изрежи/Екструдирай.");
            return false;
        }
        var n = g.PlanarFace(h.Tri).N;
        n.Normalize();
        var body = LocalBody(h.Solid);
        var face = PushPull.FindFace(body, h.Local, n);
        if (face == null || Math.Abs(face.Shift) > 1e-3)
        {
            FeatMessage("⚠ Стената не е разпозната — опитайте друга точка от нея.");
            return false;
        }
        push = new PushState { Solid = h.Solid, P = h.Local, N = n, Face = face, Base = h.Local, Levels = PushPull.Levels(body, h.Local, n) };
        return true;
    }

    /// <summary>Точката от стената под курсора (в координатите на стената), закръглена до 0.5 мм.</summary>
    Point? PushPlanePoint(Point screen)
    {
        if (push == null) return null;
        var f = Frame3D.From(push.Solid.GetTransform()).Inverse();
        var (ro, rd) = viewer.Ray(screen);
        var hit = PushPull.RayPlane(f.Transform(ro), f.Rotate(rd), push.P, push.N);
        if (hit is not Point3D q) return null;
        var l = push.Face.Frame.Inverse().Transform(q);
        return new Point(Math.Round(l.X * 2) / 2, Math.Round(l.Y * 2) / 2);
    }

    Point3D PushWorld(Point3D local) => Frame3D.From(push!.Solid.GetTransform()).Transform(local);

    /// <summary>Параметърът по нормалата за точка от екрана (null = гледа се точно по нормалата).</summary>
    double? PushAxisT(Point screen)
    {
        var f = Frame3D.From(push!.Solid.GetTransform()).Inverse();
        var (ro, rd) = viewer.Ray(screen);
        return PushPull.AxisParam(push.Base, push.N, f.Transform(ro), f.Rotate(rd));
    }

    void PushEnterDrag(Point screen)
    {
        if (push == null) return;
        pushStage = PushStage.Drag;
        push.Start = screen;
        push.T0 = PushAxisT(screen) ?? 0;
        push.D = 0;
        PickDoneBtn.Visibility = Visibility.Visible;
        FeatMessage("ИЗДЪРПАЙ: движете мишката — навън добавя, навътре изрязва; щракване = готово. Число + Enter = точно разстояние (−число = навътре). Esc = отказ.");
        PushUpdate(screen);
    }

    void PushUpdate(Point screen)
    {
        if (push == null) return;
        double mm = viewer.MmPerPixel(PushWorld(push.Base));
        double raw = PushAxisT(screen) is double t ? t - push.T0 : (push.Start.Y - screen.Y) * mm;
        (push.D, push.Level) = PushPull.Snap(raw, push.Levels, 8 * mm);
        PushPreview();
        ShowPushLabel(screen);
    }

    /// <summary>Контурите на областта, която се издърпва, в координатите на стената.</summary>
    List<List<Point>> PushLoops2D()
    {
        if (push!.Rect is Rect r) return new() { new() { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft } };
        return push.Face.Holes.Prepend(push.Face.Outer).ToList();
    }

    void PushPreview()
    {
        viewer.Lines.Clear();
        viewer.Markers.Clear();
        if (push == null) { viewer.RebuildOverlay(); return; }
        var fr = push.Face.Frame;
        Point3D P(Point p, double z) => fr.Transform(new Point3D(p.X, p.Y, z));
        var c = push.D < 0 ? PushCutColor : PushAddColor;
        foreach (var loop in PushLoops2D())
        {
            var bottom = loop.Append(loop[0]).Select(p => P(p, 0)).ToList();
            viewer.Lines.Add((push.Solid, bottom, c));
            if (Math.Abs(push.D) < 1e-9) continue;
            viewer.Lines.Add((push.Solid, loop.Append(loop[0]).Select(p => P(p, push.D)).ToList(), c));
            int step = Math.Max(1, loop.Count / 24);
            for (int i = 0; i < loop.Count; i += step) viewer.Lines.Add((push.Solid, new List<Point3D> { P(loop[i], 0), P(loop[i], push.D) }, c));
        }
        if (push.Level >= 0) viewer.Markers.Add((push.Solid, push.Levels[push.Level].V, PushLevelColor));
        viewer.RebuildOverlay();
    }

    Point pushLabelAt;

    void ShowPushLabel(Point? screen)
    {
        if (push == null) { PushLabel.Visibility = Visibility.Collapsed; return; }
        if (screen is Point s) pushLabelAt = s;
        string text = push.D < 0 ? $"⇓ −{Geo.F(Math.Abs(push.D))} мм — изрязва" : $"⇑ +{Geo.F(push.D)} мм — добавя";
        if (push.Level >= 0) text += "   ◆ до ниво на ръб";
        var typed = CmdBox.Text.Trim();
        text += typed.Length > 0 ? $"\nВъведено: {typed}  (Enter = приложи)" : "\nЧисло + Enter = точно разстояние";
        PushLabelText.Text = text;
        PushLabel.Visibility = Visibility.Visible;
        Canvas.SetLeft(PushLabel, pushLabelAt.X + 18);
        Canvas.SetTop(PushLabel, pushLabelAt.Y + 14);
    }

    void PushRectPreview(Point c2)
    {
        if (push?.C1 is not Point c1) return;
        var fr = push.Face.Frame;
        var r = new Rect(c1, c2);
        viewer.Lines.Clear();
        viewer.Lines.Add((push.Solid, new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft, r.TopLeft }
            .Select(p => fr.Transform(new Point3D(p.X, p.Y, 0))).ToList(), PushLevelColor));
        viewer.RebuildOverlay();
        PushLabelText.Text = $"{Geo.F(r.Width)} × {Geo.F(r.Height)} мм";
        PushLabel.Visibility = Visibility.Visible;
    }

    // ───────────── Мишка ─────────────

    bool PushDragStart(Point p)
    {
        if (pick3D != Pick3D.Push) return false;
        pushPressed = true;
        pushMoved = false;
        pushPressAt = p;
        switch (pushStage)
        {
            case PushStage.Drag:
            case PushStage.Corner2:
                return true;
            default:
                // цялата стена: натискане върху стената и влачене (без въртене на камерата)
                if (PushRectBtn.IsChecked == true) return false;
                if (viewer.HitFace(p) is not FaceHit h) return false;
                if (!PushBeginFace(h)) { pushSwallowClick = true; return true; }
                return true;
        }
    }

    void PushDragMove(Point p)
    {
        if (pick3D != Pick3D.Push || !pushPressed) return;
        pushMoved = true;
        if (pushStage == PushStage.Face && push != null) PushEnterDrag(pushPressAt);
        if (pushStage == PushStage.Drag) PushUpdate(p);
        else if (pushStage == PushStage.Corner2 && PushPlanePoint(p) is Point c2) PushRectPreview(c2);
    }

    void PushDragStop(Point p)
    {
        if (pick3D != Pick3D.Push || !pushPressed) return;
        pushPressed = false;
        switch (pushStage)
        {
            case PushStage.Drag:
                // след влаченето или с щракване в режим „движение“ — готово
                pushSwallowClick = true;
                if (pushMoved || push != null)
                {
                    double d = push?.D ?? 0;
                    Dispatcher.BeginInvoke(() => PushCommit(d));
                }
                break;
            case PushStage.Corner2:
                pushSwallowClick = true;
                if (PushPlanePoint(p) is Point c2 && push?.C1 is Point c1)
                {
                    var r = new Rect(c1, c2);
                    if (r.Width < 0.1 || r.Height < 0.1) { FeatMessage("Правоъгълникът е твърде малък — щракнете отсрещния ъгъл."); return; }
                    push.Rect = r;
                    var mid = new Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
                    push.Base = push.Face.Frame.Transform(new Point3D(mid.X, mid.Y, 0));
                    PushEnterDrag(p);
                }
                break;
            case PushStage.Face when push != null && !pushMoved:
                // щракване без влачене: стената е избрана, разстоянието следва мишката
                pushSwallowClick = true;
                PushEnterDrag(p);
                break;
        }
    }

    void PushHover(Point p)
    {
        if (pick3D != Pick3D.Push || push == null) return;
        if (pushStage == PushStage.Drag) PushUpdate(p);
        else if (pushStage == PushStage.Corner2 && PushPlanePoint(p) is Point c2) { PushRectPreview(c2); pushLabelAt = p; Canvas.SetLeft(PushLabel, p.X + 18); Canvas.SetTop(PushLabel, p.Y + 14); }
    }

    /// <summary>Щракване върху стена в режим PUSH (вдига се от Viewer3D след DragStop).</summary>
    void PushFacePicked(FaceHit h)
    {
        if (pushSwallowClick) { pushSwallowClick = false; return; }
        if (pushStage != PushStage.Face) return;
        if (!PushBeginFace(h)) return;
        if (PushRectBtn.IsChecked == true)
        {
            var l = push!.Face.Frame.Inverse().Transform(h.Local);
            push.C1 = new Point(Math.Round(l.X * 2) / 2, Math.Round(l.Y * 2) / 2);
            pushStage = PushStage.Corner2;
            FeatMessage($"ИЗДЪРПАЙ (част): първи ъгъл {Geo.F(push.C1.Value.X)}, {Geo.F(push.C1.Value.Y)} — щракнете отсрещния ъгъл (координатите са по стената, през 0.5 мм).");
            return;
        }
        if (viewer.Project(h.World) is Point sp) PushEnterDrag(sp);
    }

    // ───────────── Клавиатура и край ─────────────

    /// <summary>Число от командния ред по време на влаченето: точно разстояние. true = обработено.</summary>
    bool PushTypedNumber(string s)
    {
        if (pick3D != Pick3D.Push || push == null || pushStage != PushStage.Drag) return false;
        var t = s.Trim().Replace(" ", "");
        int sign = t.StartsWith('-') ? -1 : t.StartsWith('+') ? 1 : push.D < 0 ? -1 : 1;
        if (!Geo.TryNum(t.TrimStart('+', '-'), out var v) || v <= 0)
        {
            FeatMessage($"„{s}“ не е положително число — въведете разстояние в мм (напр. 25 или −10).");
            ShowPushLabel(null);
            return true;
        }
        PushCommit(sign * v);
        return true;
    }

    void PushCommit(double d)
    {
        if (push is not PushState st || pick3D != Pick3D.Push) return;
        if (Math.Abs(d) < 1e-9)
        {
            FeatMessage("Разстоянието е 0 — движете мишката навън/навътре или въведете число и Enter.");
            pushStage = PushStage.Drag;
            return;
        }
        var f = new PushPullFeature { P = st.P, N = st.N, Distance = Math.Round(d, 4) };
        if (st.Rect is Rect r)
        {
            f.Region = PushRegion.Rect;
            f.X1 = r.Left; f.Y1 = r.Top; f.X2 = r.Right; f.Y2 = r.Bottom;
        }
        var solid = st.Solid;
        CancelPick();
        undo.Push(doc);
        AddFeatures(EnsureFeaturePart(solid), f);
        if (f.Error == null)
            FeatMessage($"{f.Kind()} {Geo.F(Math.Abs(f.Distance))} мм — операция „{f.Name}“ в „🌳 История“; разстоянието се сменя в „Свойства“ (Ctrl+Z = отмени).");
    }
}
