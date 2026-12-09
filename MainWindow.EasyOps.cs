using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.45 — отвор, резба и елемент с един бутон: малък диалог за отвора (M3–M24, през/дълбочина, зенкер,
/// резба, подредба), „Резба“ върху отвор/вал, „Ребро“ във вътрешен ъгъл и меню „Добави“.
/// Всичко е операция в историята (редакция от дървото и с двоен клик, Ctrl+Z).
/// </summary>
public partial class MainWindow
{
    static HoleSpec lastHole = new();

    static List<Csg.Poly> BodyOf(Solid3D s) => s is FeaturePart fp ? fp.Evaluate().Body : PolyUtil.FromMesh(s.BuildMesh(), Frame3D.Identity);

    // ───────────── Отвор ─────────────

    /// <summary>Диалогът за нов отвор: изборите + подредбата. null = отказ.</summary>
    HoleFeature? HoleWizardDialog(Solid3D solid, List<HoleSpot> clicked)
    {
        var spec = new HoleSpec
        {
            Size = lastHole.Size, Thread = lastHole.Thread, Head = lastHole.Head, Through = lastHole.Through, Depth = lastHole.Depth,
            Layout = clicked.Count > 1 ? HoleLayout.Clicked : lastHole.Layout, Inset = lastHole.Inset,
        };
        string note = $"Щракнати центрове: {clicked.Count}. „4 в ъглите“ и „в центъра“ ползват стената на първото щракване. " +
                      "Резбата е козметична (ISO; свредло d − P). Всичко се сменя после от „🌳 История“ или с двоен клик върху размера.";
        var body = BodyOf(solid);
        while (true)
        {
            if (!FormDialog.Edit(this, "Отвор", spec, note, nameof(HoleSpec.Size), nameof(HoleSpec.Thread), nameof(HoleSpec.Head),
                    nameof(HoleSpec.Through), nameof(HoleSpec.Depth), nameof(HoleSpec.Layout), nameof(HoleSpec.Inset))) return null;
            string? err = spec.Validate();
            List<HoleSpot>? spots = null;
            if (err == null) spots = HoleWizard.Spots(body, clicked, spec, out err);
            if (err != null || spots == null)
            {
                MessageBox.Show(this, err ?? "Отворите не могат да се поставят.", "Отвор", MessageBoxButton.OK, MessageBoxImage.Information);
                continue;
            }
            lastHole = spec;
            return HoleWizard.Make(spec, spots);
        }
    }

    /// <summary>Редакция на отвор от историята — същият малък диалог (без подредбата).</summary>
    bool EditHoleSpec(HoleFeature h, string title)
    {
        var spec = HoleSpec.From(h);
        while (true)
        {
            if (!FormDialog.Edit(this, title, spec, $"Отвори: {h.Spots.Count}. Собствен диаметър и дължина на резбата — в „Свойства“.",
                    nameof(HoleSpec.Size), nameof(HoleSpec.Thread), nameof(HoleSpec.Head), nameof(HoleSpec.Through), nameof(HoleSpec.Depth))) return false;
            if (spec.Validate() is string err) { MessageBox.Show(this, err, title, MessageBoxButton.OK, MessageBoxImage.Information); continue; }
            spec.ApplyTo(h);
            return true;
        }
    }

    // ───────────── Резба ─────────────

    void ThreadCmd() => StartPick(Pick3D.Thread, sel3D,
        "РЕЗБА: щракнете стената на отвор (вътрешна резба) или на вал/цилиндър (външна). Esc = отказ.");

    void Thread_Click(object sender, RoutedEventArgs e) => ThreadCmd();

    void ThreadPicked(FaceHit h)
    {
        double tol = Math.Max(0.5, 10 * viewer.MmPerPixel(h.World));
        var c = ThreadTool.Pick(h.Solid, h.Local, tol);
        if (c == null) { FeatMessage("РЕЗБА: тук няма отвор или вал — щракнете цилиндричната стена (или ръба на отвора). Esc = отказ."); return; }
        var solid = h.Solid;
        double d = Math.Round(2 * c.R, 2);

        // отвор от операция „Отвор“ — същата операция става „с резба“ (не се дублира)
        if (solid is FeaturePart fp && ThreadTool.HoleOf(fp, c) is HoleFeature hole)
        {
            var pick = new ThreadFeature { Size = hole.Type == HoleType.Tapped ? hole.Size : ThreadTool.Suggest(d, true) };
            CancelPick();
            if (!FormDialog.Edit(this, $"Резба в „{hole.Name}“", pick,
                    $"„{hole.Name}“ ({hole.Spots.Count} бр.) става отвор с резба: свредлото се сменя на d − P по ISO" +
                    (hole.Type is HoleType.Counterbore or HoleType.Countersink ? ", зенкерът отпада." : "."), nameof(ThreadFeature.Size)))
            { FeatMessage("Отказано."); return; }
            undo.Push(doc);
            hole.Type = HoleType.Tapped;
            hole.Size = pick.Size;
            hole.Diameter = 0;
            selFeature = hole;
            history.Selected = hole;
            FeatChanged(hole);
            if (hole.Error == null) FeatMessage($"≋ „{hole.Name}“: резба {pick.Size} ({hole.Spots.Count} бр.). Ctrl+Z връща.");
            return;
        }

        var th = ThreadTool.Make(BodyOf(solid), c);
        CancelPick();
        string what = c.IsHole ? $"отвор Ø{Geo.F(d)}" : $"вал Ø{Geo.F(d)}";
        while (true)
        {
            if (!FormDialog.Edit(this, $"Резба — {what}", th,
                    $"Предложено по диаметъра: {th.Size}. Дължина 0 = цялата ({Geo.F(th.FullLength)} мм), от открития край.",
                    nameof(ThreadFeature.Size), nameof(ThreadFeature.Type), nameof(ThreadFeature.Length)))
            { FeatMessage("Отказано."); return; }
            if (th.Check() is string err) { MessageBox.Show(this, err, "Резба", MessageBoxButton.OK, MessageBoxImage.Information); continue; }
            break;
        }
        undo.Push(doc);
        AddFeatures(EnsureFeaturePart(solid), th);
    }

    // ───────────── Ребро ─────────────

    void RibCmd() => StartPick(Pick3D.Rib, sel3D,
        "РЕБРО: щракнете вътрешния ъгъл — ръба, където две стени се срещат (напр. дъно и стена). Esc = отказ.");

    void Rib_Click(object sender, RoutedEventArgs e) => RibCmd();

    void RibPicked(FaceHit h)
    {
        var mesh = h.Solid.BuildMesh();
        string key = h.Solid.GeometryKey();
        if (edgeCache?.Key != key)
        {
            var (t, f) = EdgeTools.Analyze(mesh);
            edgeCache = (key, t, f);
        }
        double tol = 10 * viewer.MmPerPixel(h.World);
        var e = EdgeTools.Pick(edgeCache!.Value.Tris, edgeCache.Value.Flat, h.Local, tol);
        if (e == null) { FeatMessage("РЕБРО: няма ръб близо до щракването — щракнете по-близо до вътрешния ъгъл. Esc = отказ."); return; }
        var solid = h.Solid;
        var rib = RibFeature.FromEdge(BodyOf(solid), e, out var err);
        if (rib == null) { FeatMessage("РЕБРО: " + err); return; }
        viewer.Lines.Clear();
        viewer.Lines.Add((solid, e.Points(), EdgeColor));
        viewer.RebuildOverlay();
        if (!FormDialog.Edit(this, $"Ребро — ъгъл {Geo.F(Math.Round((e.B - e.A).Length, 1))} мм", rib,
                "Първото рамо е по по-хоризонталната стена. Размерите се сменят после с двоен клик или от „🌳 История“.",
                nameof(RibFeature.Leg1), nameof(RibFeature.Leg2), nameof(RibFeature.Thickness), nameof(RibFeature.Count)))
        { CancelPick(); FeatMessage("Отказано."); return; }
        CancelPick();
        undo.Push(doc);
        AddFeatures(EnsureFeaturePart(solid), rib);
    }

    // ───────────── Меню „Добави“ ─────────────

    MenuItem Item(string header, string icon, string tip, Action run)
    {
        var mi = new MenuItem { Header = header, ToolTip = tip };
        if (TryFindResource(icon) is Geometry g)
            mi.Icon = new Path { Data = g, Style = (Style)FindResource("MenuIcon") };
        mi.Click += (_, _) => run();
        return mi;
    }

    static MenuItem Caption(string text) => new() { Header = text, IsEnabled = false, FontWeight = FontWeights.SemiBold };

    /// <summary>Нови елементи на менюто (WPF не позволява един елемент в две менюта).</summary>
    List<object> AddItems() => new()
    {
        Caption("Операция на детайла"),
        Item("Екструзия (скица → издърпване)", "Icon.Extrude", "SKETCH — скица върху стена или равнина, после „Екструдирай“", () => SketchCmd()),
        Item("Джоб (вдлъбнатина)", "Icon.Pocket", "PUSH — щракнете стена; „Правоъгълник“/„Кръг“ горе за част от стената; влачете навътре", () => { PushCmd(); FeatMessage("ДЖОБ: щракнете стена; за част от стената изберете „▭ Правоъгълник“ или „○ Кръг“ горе; влачете НАВЪТРЕ (или въведете отрицателно число + Enter)."); }),
        Item("Ребро (в ъгъл)", "Icon.Rib", "RIB — триъгълно ребро във вътрешен ъгъл", RibCmd),
        Item("Отвор…", "Icon.Hole", "HOLE — щракнете стена: M3–M24, през/дълбочина, зенкер, резба, 4 в ъглите", HoleCmd),
        Item("Резба…", "Icon.Thread", "THREAD — върху отвор или вал: ISO M3–M24, вътрешна/външна", ThreadCmd),
        Item("Закръгление на ръб", "Icon.Fillet", "FILLET3D", () => EdgeCmd(true)),
        Item("Фаска на ръб", "Icon.Chamfer", "CHAMFER3D", () => EdgeCmd(false)),
        new Separator(),
        Caption("Стандартен детайл в сглобката"),
        Item("Болт…", "Icon.Bolt", "Болт ISO 4014/4017 в сглобката", () => AddStd(0)),
        Item("Гайка…", "Icon.Nut", "Гайка ISO 4032 в сглобката", () => AddStd(1)),
        Item("Шайба…", "Icon.Washer", "Шайба ISO 7089 в сглобката", () => AddStd(2)),
        Item("Лагер…", "Icon.Bearing", "Сачмен лагер 62xx/63xx в сглобката", () => AddStd(3)),
    };

    void AddStd(int kind)
    {
        ShowAssembly();
        PartDialog.Preselect = kind;
        AsmPart();
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe) OpenAddMenu(fe);
    }

    void OpenAddMenu(FrameworkElement at)
    {
        var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
        foreach (var x in AddItems()) m.Items.Add(x);
        m.IsOpen = true;
    }

    /// <summary>Горното меню „Добави“ — пълни се при отваряне.</summary>
    void AddMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != AddMenu) return;
        AddMenu.Items.Clear();
        foreach (var x in AddItems()) AddMenu.Items.Add(x);
    }

    void AddCmd() => OpenAddMenu(InAsm ? AsmAddBtn : AddBtn);
}
