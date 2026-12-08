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
/// 0.13: вал/отвор (по-голям или по-малък диаметър), кръг от стената, наклон на стените.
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
        /// <summary>Кръг в координатите на стената (режим „кръг от стената“).</summary>
        public (Point C, double R)? Circle;
        /// <summary>Цилиндър (вал или отвор) — тогава Face не се ползва.</summary>
        public CylinderInfo? Cyl;
        /// <summary>Конус (0.16).</summary>
        public ConeInfo? Cone;
        /// <summary>Върховете на многоъгълника — докато се щракват, и готовият контур.</summary>
        public List<Point> PolyPts = new();
        public List<Point>? Poly;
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
    /// <summary>Наклон на стените (°), запомнен до края на сесията.</summary>
    double pushDraft;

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

    const string PushPromptFace = "ИЗДЪРПАЙ: щракнете стена и я влачете — навън добавя материал, навътре изрязва (число + Enter = точно). Вал/отвор: по-голям или по-малък диаметър. Влачене ПО стената = правоъгълник за джоб/издатина (Shift = кръг). Esc = отказ.";
    const string PushPromptRect = "ИЗДЪРПАЙ (част): щракнете първия ъгъл на правоъгълника върху плоска стена (може да излиза извън нея — за стъпало). Esc = отказ.";
    const string PushPromptPoly = "ИЗДЪРПАЙ (многоъгълник): щракнете първия връх върху плоска стена. Esc = отказ.";
    const string PushPromptCircle = "ИЗДЪРПАЙ (кръг): щракнете центъра на кръга върху плоска стена. Esc = отказ.";

    bool PushPartMode => PushRectBtn.IsChecked == true || PushCircleBtn.IsChecked == true || PushPolyBtn.IsChecked == true;
    bool PushPolyMode => PushPolyBtn.IsChecked == true;
    /// <summary>0.17: правоъгълник/кръг от влачене по стената, без бутоните (0 = не, 1 = правоъгълник, 2 = кръг).</summary>
    int pushAuto;
    bool PushCircleMode => PushCircleBtn.IsChecked == true || pushAuto == 2;

    void PushCmd()
    {
        StartPick(Pick3D.Push, null, PushRectBtn.IsChecked == true ? PushPromptRect : PushCircleBtn.IsChecked == true ? PushPromptCircle : PushPolyMode ? PushPromptPoly : PushPromptFace);
        if (pick3D != Pick3D.Push) return;
        pushStage = PushStage.Face;
        push = null;
        PushDraftBtn.Content = $"∠ Наклон {Geo.F(pushDraft)}°";
        PushTools.Visibility = Visibility.Visible;
    }

    void Push_Click(object sender, RoutedEventArgs e) => PushCmd();

    void PushRect_Click(object sender, RoutedEventArgs e)
    {
        if (PushRectBtn.IsChecked == true) PushCircleBtn.IsChecked = PushPolyBtn.IsChecked = false;
        if (pick3D != Pick3D.Push) return;
        // смяна на режима в началото: започваме отначало
        if (pushStage != PushStage.Drag) PushCmd();
        View3DHost.Focus();
    }

    void PushCircle_Click(object sender, RoutedEventArgs e)
    {
        if (PushCircleBtn.IsChecked == true) PushRectBtn.IsChecked = PushPolyBtn.IsChecked = false;
        if (pick3D != Pick3D.Push) return;
        // смяна на режима в началото: започваме отначало
        if (pushStage != PushStage.Drag) PushCmd();
        View3DHost.Focus();
    }

    void PushPoly_Click(object sender, RoutedEventArgs e)
    {
        if (PushPolyBtn.IsChecked == true) PushRectBtn.IsChecked = PushCircleBtn.IsChecked = false;
        if (pick3D != Pick3D.Push) return;
        if (pushStage != PushStage.Drag) PushCmd();
        View3DHost.Focus();
    }

    void PushReset()
    {
        push = null;
        pushStage = PushStage.Face;
        pushPressed = pushMoved = pushSwallowClick = false;
        pushAuto = 0;
        PushLabel.Visibility = Visibility.Collapsed;
        PushTools.Visibility = Visibility.Collapsed;
    }

    void PushDraft_Click(object sender, RoutedEventArgs e)
    {
        var v = ParamDialog.AskNumbers(this, "Наклон на стените", ("Наклон (°): + стеснява към края, − разширява, 0 = прави", pushDraft));
        if (v != null)
        {
            if (Math.Abs(v[0]) >= 60) FeatMessage("⚠ Наклонът трябва да е между −60° и 60°.");
            else pushDraft = Math.Round(v[0], 3);
        }
        PushDraftBtn.Content = $"∠ Наклон {Geo.F(pushDraft)}°";
        if (push != null && pushStage == PushStage.Drag) { PushPreview(); ShowPushLabel(null); }
        View3DHost.Focus();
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

    /// <summary>Разпознава стената под щракването (плоска или цял цилиндър); false + съобщение, ако не става.</summary>
    bool PushBeginFace(FaceHit h)
    {
        var g = PushGeometry(h.Solid);
        // нормалата в координатите на тялото (PartGeometry е в света — при завъртян детайл се различава)
        var n = h.Normal;
        n.Normalize();
        var body = LocalBody(h.Solid);
        if (!PushPull.IsPlanar(g, h.Tri) || !FlatAt(h.Solid, h.Tri))
        {
            if (PushPartMode)
            {
                FeatMessage("⚠ „▭ Част“, „◯ Кръг“ и „⬠ Многоъгълник“ са само за плоски стени — изключете ги, за да смените вал, отвор или конус.");
                return false;
            }
            var (cyl, err) = PushPull.FindCylinder(body, h.Local, n);
            if (cyl != null)
            {
                push = new PushState { Solid = h.Solid, P = h.Local, N = n, Cyl = cyl, Base = h.Local };
                return true;
            }
            var (cone, cerr) = PushPull.FindCone(body, h.Local, n);
            if (cone != null)
            {
                push = new PushState { Solid = h.Solid, P = h.Local, N = n, Cone = cone, Base = h.Local };
                return true;
            }
            // съобщението за конус е по-точно, ако е „част от конус“; иначе — общото
            FeatMessage("⚠ " + (cerr != null && cerr.Contains("част от конус") ? cerr : err != null && err.Contains("част от цилиндър") ? err : cerr ?? err)
                        + " За друга извита стена: ✏ Скица върху съседна плоска стена → Изрежи/Екструдирай.");
            return false;
        }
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
        FeatMessage(push.Cone is ConeInfo k
            ? $"ИЗДЪРПАЙ {(k.IsHole ? "конусен отвор" : "конус")} (половин ъгъл {Geo.F(Math.Round(k.HalfAngle(), 1))}°): движете мишката — стената се мести успоредно, ъгълът остава; щракване = готово. Число + Enter = точно. Esc = отказ."
            : push.Cyl is CylinderInfo c
            ? $"ИЗДЪРПАЙ {(c.IsHole ? "отвор" : "вал")} Ø{Geo.F(2 * c.R)}: движете мишката — навън/навътре сменя диаметъра; щракване = готово. Число + Enter = с колко мм се мести стената (−число = навътре). Esc = отказ."
            : "ИЗДЪРПАЙ: движете мишката — навън добавя, навътре изрязва; щракване = готово. Число + Enter = точно разстояние (−число = навътре). Esc = отказ.");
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
        if (push.Circle is (Point cc, double cr)) return new() { Geo.CirclePoints(cc, cr, 64) };
        if (push.Poly is { } poly) return new() { poly };
        return push.Face.Holes.Prepend(push.Face.Outer).ToList();
    }

    /// <summary>Отместването на далечния край от наклона (за плоска стена).</summary>
    double PushFar => Math.Abs(push!.D) * Math.Tan(pushDraft * Math.PI / 180);

    void PushPreview()
    {
        viewer.Lines.Clear();
        viewer.Markers.Clear();
        if (push == null) { viewer.RebuildOverlay(); return; }
        var c = push.D < 0 ? PushCutColor : PushAddColor;
        if (push.Cyl is CylinderInfo cyl) { PushCylPreview(cyl, c); viewer.RebuildOverlay(); return; }
        if (push.Cone is ConeInfo cone) { PushConePreview(cone, c); viewer.RebuildOverlay(); return; }
        var fr = push.Face.Frame;
        Point3D P(Point p, double z) => fr.Transform(new Point3D(p.X, p.Y, z));
        var loops = PushLoops2D();
        for (int k = 0; k < loops.Count; k++)
        {
            var loop = loops[k];
            var bottom = loop.Append(loop[0]).Select(p => P(p, 0)).ToList();
            viewer.Lines.Add((push.Solid, bottom, c));
            if (Math.Abs(push.D) < 1e-9) continue;
            // отворите на цялата стена са „дупки“ (k > 0), частта е само външен контур
            var top = PushPull.DraftLoop(loop, k > 0, PushFar) ?? loop;
            viewer.Lines.Add((push.Solid, top.Append(top[0]).Select(p => P(p, push.D)).ToList(), c));
            int step = Math.Max(1, loop.Count / 24);
            for (int i = 0; i < loop.Count; i += step) viewer.Lines.Add((push.Solid, new List<Point3D> { P(loop[i], 0), P(top[i], push.D) }, c));
        }
        if (push.Level >= 0) viewer.Markers.Add((push.Solid, push.Levels[push.Level].V, PushLevelColor));
        viewer.RebuildOverlay();
    }

    void PushCylPreview(CylinderInfo cyl, Color c)
    {
        var u = Frame3D.AnyPerpendicular(cyl.Axis); var w = Vector3D.CrossProduct(cyl.Axis, u);
        List<Point3D> Ring(double r, double t) => Enumerable.Range(0, 65)
            .Select(i => { double a = 2 * Math.PI * i / 64; return cyl.Center + cyl.Axis * t + (u * Math.Cos(a) + w * Math.Sin(a)) * r; }).ToList();
        double nr = cyl.NewRadius(push!.D);
        foreach (var t in new[] { cyl.T0, cyl.T1 }) viewer.Lines.Add((push.Solid, Ring(cyl.R, t), PushLevelColor));
        if (Math.Abs(push.D) < 1e-9 || nr <= 0.05) return;
        var a0 = Ring(nr, cyl.T0); var a1 = Ring(nr, cyl.T1);
        viewer.Lines.Add((push.Solid, a0, c));
        viewer.Lines.Add((push.Solid, a1, c));
        for (int i = 0; i < 64; i += 8) viewer.Lines.Add((push.Solid, new List<Point3D> { a0[i], a1[i] }, c));
    }

    void PushConePreview(ConeInfo k, Color c)
    {
        var u = Frame3D.AnyPerpendicular(k.Axis); var w = Vector3D.CrossProduct(k.Axis, u);
        List<Point3D> Ring(double r, double t) => Enumerable.Range(0, 65)
            .Select(i => { double a = 2 * Math.PI * i / 64; return k.Center + k.Axis * t + (u * Math.Cos(a) + w * Math.Sin(a)) * r; }).ToList();
        foreach (var (r, t) in new[] { (k.R0, k.T0), (k.R1, k.T1) }) if (r > 1e-6) viewer.Lines.Add((push!.Solid, Ring(r, t), PushLevelColor));
        if (Math.Abs(push!.D) < 1e-9) return;
        double s = k.Shift(push.D), n0 = k.R0 + s, n1 = k.R1 + s;
        if (Math.Min(n0, n1) < 0) return;
        var a0 = Ring(n0, k.T0); var a1 = Ring(n1, k.T1);
        viewer.Lines.Add((push.Solid, a0, c));
        viewer.Lines.Add((push.Solid, a1, c));
        for (int i = 0; i < 64; i += 8) viewer.Lines.Add((push.Solid, new List<Point3D> { a0[i], a1[i] }, c));
    }

    /// <summary>Затваря многоъгълника (поне 3 върха, без пресичащи се страни) и минава към влаченето.</summary>
    void PushPolyClose()
    {
        if (push == null) return;
        if (PushPull.CheckPolygon(push.PolyPts) is string err) { FeatMessage("⚠ " + err); return; }
        push.Poly = new List<Point>(push.PolyPts);
        double cx = push.Poly.Average(q => q.X), cy = push.Poly.Average(q => q.Y);
        push.Base = push.Face.Frame.Transform(new Point3D(cx, cy, 0));
        if (viewer.Project(PushWorld(push.Base)) is Point sp) PushEnterDrag(sp);
    }

    void PushPolyPreview(Point? cursor)
    {
        if (push == null) return;
        var fr = push.Face.Frame;
        var pts = new List<Point>(push.PolyPts);
        if (cursor is Point q) pts.Add(q);
        viewer.Lines.Clear();
        if (pts.Count > 1) viewer.Lines.Add((push.Solid, pts.Select(p => fr.Transform(new Point3D(p.X, p.Y, 0))).ToList(), PushLevelColor));
        viewer.Markers.Clear();
        if (push.PolyPts.Count > 0) viewer.Markers.Add((push.Solid, fr.Transform(new Point3D(push.PolyPts[0].X, push.PolyPts[0].Y, 0)), PushAddColor));
        viewer.RebuildOverlay();
        PushLabelText.Text = $"{push.PolyPts.Count} върха — щракване върху зеления връх или Enter = затвори";
        PushLabel.Visibility = Visibility.Visible;
    }

    Point pushLabelAt;

    void ShowPushLabel(Point? screen)
    {
        if (push == null) { PushLabel.Visibility = Visibility.Collapsed; return; }
        if (screen is Point s) pushLabelAt = s;
        string text = push.D < 0 ? $"⇓ −{Geo.F(Math.Abs(push.D))} мм — изрязва" : $"⇑ +{Geo.F(push.D)} мм — добавя";
        if (push.Cone is ConeInfo kc)
        {
            double sh = kc.Shift(push.D);
            string Pair(double a, double b) => $"Ø{Geo.F(Math.Round(2 * a, 2))}…Ø{Geo.F(Math.Round(2 * b, 2))}";
            text = (kc.IsHole ? "Конусен отвор " : "Конус ") + Pair(kc.R0, kc.R1) + " → "
                   + (Math.Min(kc.R0, kc.R1) + sh >= 0 && Math.Max(kc.R0, kc.R1) + sh > 0.05 ? Pair(kc.R0 + sh, kc.R1 + sh) : "⚠ изчезва");
        }
        else if (push.Cyl is CylinderInfo cyl)
        {
            double nr = cyl.NewRadius(push.D);
            text = (cyl.IsHole ? "Отвор" : "Вал") + $" Ø{Geo.F(2 * cyl.R)} → " + (nr > 0.05 ? $"Ø{Geo.F(Math.Round(2 * nr, 3))}" : "⚠ затваря се");
        }
        else if (Math.Abs(pushDraft) > 1e-9) text += $"   ∠ {Geo.F(pushDraft)}°";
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
        if (PushPolyMode) { PushPolyPreview(c2); return; }
        if (PushCircleMode)
        {
            double rad = (c2 - c1).Length;
            viewer.Lines.Clear();
            if (rad > 1e-6)
                viewer.Lines.Add((push.Solid, Geo.CirclePoints(c1, rad, 64).Append(Geo.CirclePoints(c1, rad, 64)[0])
                    .Select(p => fr.Transform(new Point3D(p.X, p.Y, 0))).ToList(), PushLevelColor));
            viewer.RebuildOverlay();
            PushLabelText.Text = $"Ø{Geo.F(2 * rad)} мм";
            PushLabel.Visibility = Visibility.Visible;
            return;
        }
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
                if (PushPartMode) return false;
                if (viewer.HitFace(p) is not FaceHit h) return false;
                if (!PushBeginFace(h)) { pushSwallowClick = true; return true; }
                return true;
        }
    }

    void PushDragMove(Point p)
    {
        if (pick3D != Pick3D.Push || !pushPressed) return;
        if (pushStage == PushStage.Face && push != null && !pushMoved && push.Face != null && push.Cyl == null && push.Cone == null && !PushPartMode)
        {
            // 0.17: посоката на влаченето решава — по нормалата = цялата стена, по стената = правоъгълник (Shift = кръг)
            if ((p - pushPressAt).Length < 6) return;
            if (PushAcross(p))
            {
                pushMoved = true;
                pushAuto = System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift) ? 2 : 1;
                var l = push.Face.Frame.Inverse().Transform(push.P);
                push.C1 = new Point(Math.Round(l.X * 2) / 2, Math.Round(l.Y * 2) / 2);
                pushStage = PushStage.Corner2;
                FeatMessage(pushAuto == 2
                    ? "ИЗДЪРПАЙ (кръг): влачете до радиуса и пуснете — после разстоянието. Esc = отказ."
                    : "ИЗДЪРПАЙ (част): влачете до отсрещния ъгъл и пуснете — после разстоянието. Esc = отказ.");
                if (PushPlanePoint(p) is Point a) PushRectPreview(a);
                return;
            }
        }
        pushMoved = true;
        if (pushStage == PushStage.Face && push != null) PushEnterDrag(pushPressAt);
        if (pushStage == PushStage.Drag) PushUpdate(p);
        else if (pushStage == PushStage.Corner2 && PushPlanePoint(p) is Point c2) PushRectPreview(c2);
    }

    /// <summary>Влаченето е по стената (а не по нормалата ѝ) — или стената гледа право към нас.</summary>
    bool PushAcross(Point p)
    {
        var b = PushWorld(push!.P);
        double px = 40, mm = viewer.MmPerPixel(b);
        if (viewer.Project(b) is not Point s0 || viewer.Project(PushWorld(push.P + push.N * (px * mm))) is not Point s1) return false;
        var ns = s1 - s0;
        if (ns.Length < px * 0.3) return true;
        var d = p - pushPressAt;
        d.Normalize(); ns.Normalize();
        return Math.Abs(d.X * ns.X + d.Y * ns.Y) < 0.6;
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
                    if (PushPolyMode)
                    {
                        // щракване до първия връх (до 10 точки на екрана) = затваряне
                        var first = push.PolyPts[0];
                        bool near = viewer.Project(PushWorld(push.Face.Frame.Transform(new Point3D(first.X, first.Y, 0)))) is Point fs && (fs - p).Length < 10;
                        if (near && push.PolyPts.Count >= 3) { PushPolyClose(); break; }
                        if ((c2 - push.PolyPts[^1]).Length < 0.1) break;
                        push.PolyPts.Add(c2);
                        PushPolyPreview(null);
                        FeatMessage($"ИЗДЪРПАЙ (многоъгълник): {push.PolyPts.Count} върха — следващ връх, щракване върху първия (зеления) или Enter = затвори. Esc = отказ.");
                        break;
                    }
                    if (PushCircleMode)
                    {
                        double rad = (c2 - c1).Length;
                        if (rad < 0.1) { FeatMessage("Кръгът е твърде малък — щракнете точка от окръжността."); return; }
                        push.Circle = (c1, rad);
                        push.Base = push.Face.Frame.Transform(new Point3D(c1.X, c1.Y, 0));
                        PushEnterDrag(p);
                        break;
                    }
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
        if (PushPartMode)
        {
            var l = push!.Face.Frame.Inverse().Transform(h.Local);
            push.C1 = new Point(Math.Round(l.X * 2) / 2, Math.Round(l.Y * 2) / 2);
            pushStage = PushStage.Corner2;
            if (PushPolyMode)
            {
                push.PolyPts = new() { push.C1.Value };
                PushPolyPreview(null);
                FeatMessage("ИЗДЪРПАЙ (многоъгълник): първи връх — щракнете следващите (през 0.5 мм по стената); щракване върху първия или Enter = затвори.");
                return;
            }
            FeatMessage(PushCircleBtn.IsChecked == true
                ? $"ИЗДЪРПАЙ (кръг): център {Geo.F(push.C1.Value.X)}, {Geo.F(push.C1.Value.Y)} — щракнете точка от окръжността (през 0.5 мм)."
                : $"ИЗДЪРПАЙ (част): първи ъгъл {Geo.F(push.C1.Value.X)}, {Geo.F(push.C1.Value.Y)} — щракнете отсрещния ъгъл (координатите са по стената, през 0.5 мм).");
            return;
        }
        if (viewer.Project(h.World) is Point sp) PushEnterDrag(sp);
    }

    // ───────────── Клавиатура и край ─────────────

    /// <summary>Число от командния ред по време на влаченето: точно разстояние. true = обработено.</summary>
    bool PushTypedNumber(string s)
    {
        if (pick3D != Pick3D.Push || push == null || pushStage != PushStage.Drag) return false;
        // не е число → обикновена команда (изборът на стена се отказва)
        if (PushPull.ParseDistance(s, push.D) is not double d) { CancelPick(); return false; }
        PushCommit(d);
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
        if (st.Cyl != null) f.Surface = PushSurface.Cylinder;
        else if (st.Cone != null) f.Surface = PushSurface.Cone;
        else f.Draft = pushDraft;
        if (st.Rect is Rect r)
        {
            f.Region = PushRegion.Rect;
            f.X1 = r.Left; f.Y1 = r.Top; f.X2 = r.Right; f.Y2 = r.Bottom;
        }
        else if (st.Poly is { } poly)
        {
            f.Region = PushRegion.Polygon;
            f.Pts = poly.Select(q => new Point(Math.Round(q.X, 4), Math.Round(q.Y, 4))).ToList();
        }
        else if (st.Circle is (Point cc, double cr))
        {
            f.Region = PushRegion.Circle;
            f.CX = Math.Round(cc.X, 4); f.CY = Math.Round(cc.Y, 4); f.CR = Math.Round(cr, 4);
        }
        var solid = st.Solid;
        CancelPick();
        undo.Push(doc);
        AddFeatures(EnsureFeaturePart(solid), f);
        if (f.Error == null)
            FeatMessage($"{f.Kind()} {Geo.F(Math.Abs(f.Distance))} мм — операция „{f.Name}“ в „🌳 История“; разстоянието се сменя в „Свойства“ (Ctrl+Z = отмени).");
    }
}
