using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.50 — меню с десен бутон според избраното:
/// 2D — без започната команда (иначе десният бутон си е Enter): чертане или редакция на избраното;
/// 3D — щракване без влачене (влаченето мести изгледа): стената под курсора (издърпай, отвор, скица,
/// резба, измери — веднага с тази стена), детайлът (предавка/матрица — и техните команди) или празно място;
/// Сглобка — компонентът (фиксирай, копие, ограничения, възел) или празно място.
/// Командите се пускат през каталога на лентите — точно като от бутона си.
/// </summary>
public partial class MainWindow
{
    void InitContextMenus()
    {
        Canvas2D.ContextRequested += () =>
        {
            int n = Canvas2D.Selected().Count;
            ShowContext(ContextMenus.For2D(n), n == 0 ? "2D чертеж" : n == 1 ? Canvas2D.Selected()[0].Kind() : $"Избрани обекти: {n}", null);
        };
        viewer.RightClick += Context3D;
        asmViewer.RightClick += ContextAsm;
    }

    void Context3D(Point p)
    {
        if (place != null) return;
        if (pick3D != Pick3D.None) { ShowContext(ContextMenus.Picking, FeatTitle(), null); return; }
        if (viewer.HitFace(p) is not FaceHit h) { ShowContext(ContextMenus.Empty3D, "3D модел", null); return; }
        if (!h.Solid.Selected) viewer.Select(h.Solid);
        int n = doc.Solids.Count(s => s.Selected);
        var face = FlatAt(h.Solid, h.Tri) ? FaceKind.Flat
            : ThreadTool.Pick(h.Solid, h.Local, Math.Max(0.5, 10 * viewer.MmPerPixel(h.World))) != null ? FaceKind.Round : FaceKind.None;
        ShowContext(ContextMenus.ForSolid(KindOf(h.Solid), face, n), n > 1 ? $"Избрани тела: {n}" : h.Solid.Name, h);
    }

    string FeatTitle() => pick3D switch
    {
        Pick3D.Push => "Издърпай",
        Pick3D.Hole => "Отвор",
        Pick3D.Edges => "Ръбове",
        Pick3D.Measure => "Измерване",
        Pick3D.Thread => "Резба",
        Pick3D.Rib => "Ребро",
        Pick3D.SketchFace => "Скица",
        _ => "Команда",
    };

    static SolidKind KindOf(Solid3D s) =>
        s is FeaturePart { Features.Count: > 0 } fp
            ? fp.Features[0] switch
            {
                GearTemplate or RackTemplate or WormTemplate => SolidKind.Gear,
                IPelletDie => SolidKind.Die,
                SheetFeature => SolidKind.Sheet,
                _ => SolidKind.Plain,
            }
            : SolidKind.Plain;

    void ContextAsm(Point p)
    {
        if (place != null) return;
        if (mateTool != null) { ShowContext(new[] { ContextMenus.PickCancel }, "Ограничение", null); return; }
        var c = asmViewer.ComponentAt(p);
        if (c != null && !c.Selected) asmViewer.Select(c);
        ShowContext(ContextMenus.ForAsm(c != null, c != null && c.PartId.StartsWith(AsmDef.Prefix, StringComparison.Ordinal)), c?.Name ?? "Сглобка", null);
    }

    // ───────────────────────── Менюто ─────────────────────────

    void ShowContext(IReadOnlyList<string> items, string title, FaceHit? face)
    {
        var m = new ContextMenu { Placement = PlacementMode.MousePoint };
        var head = new MenuItem { Header = title, IsEnabled = false, FontWeight = FontWeights.SemiBold };
        m.Items.Add(head);
        m.Items.Add(new Separator());
        int added = 0;
        foreach (var x in ContextMenus.Tidy(items.Where(i => i == ContextMenus.Sep || ContextMenus.IsAction(i) || catalogByKey.ContainsKey(i))))
        {
            if (x == ContextMenus.Sep) { m.Items.Add(new Separator()); continue; }
            var mi = ContextMenus.IsAction(x) ? ActionItem(x, face) : KeyItem(catalogByKey[x], m);
            if (mi == null) continue;
            m.Items.Add(mi);
            added++;
        }
        if (added == 0) return;
        m.IsOpen = true;
    }

    MenuItem KeyItem(CmdItem it, ContextMenu owner)
    {
        var mi = new MenuItem { Header = it.Entry.Name, InputGestureText = it.Entry.Cmd };
        if (it.Icon != null) mi.Icon = new System.Windows.Shapes.Path { Data = it.Icon, Style = (Style)FindResource("MenuIcon") };
        if (it.Entry.Tip.Length > 0) mi.ToolTip = it.Entry.Tip;
        // менюто се затваря преди командата (тя може да отвори диалог или да започне щракане)
        mi.Click += (_, _) => { owner.IsOpen = false; Dispatcher.BeginInvoke(() => RunCatalogItem(it, (FrameworkElement?)owner.PlacementTarget ?? this)); };
        return mi;
    }

    MenuItem? ActionItem(string action, FaceHit? hit)
    {
        bool has = hit.HasValue;
        var h = hit.GetValueOrDefault();
        (string Header, string Icon, string Gesture, Action Run)? a = action switch
        {
            ContextMenus.PushHere when has => ("Издърпай тази стена", "Icon.Extrude", "PUSH", () => PickHere(PushCmd, h)),
            ContextMenus.HoleHere when has => ("Отвор тук", "Icon.Hole", "HOLE", () => PickHere(HoleCmd, h)),
            ContextMenus.SketchHere when has => ("Скица върху тази стена", "Icon.Sketch", "SKETCH",
                () => PickHere(() => StartPick(Pick3D.SketchFace, h.Solid, "СКИЦА: щракнете равнинна стена на детайла (Esc = отказ)."), h)),
            ContextMenus.ThreadHere when has => ("Резба тук", "Icon.Thread", "THREAD", () => PickHere(ThreadCmd, h)),
            ContextMenus.MeasureHere when has => ("Измери оттук", "Icon.Measure", "MEA", () => PickHere(MeasureCmd, h)),
            ContextMenus.Props => ("Свойства", "Icon.Property", "", () => SideTabs.SelectedIndex = 0),
            ContextMenus.History => ("История на детайла", "Icon.History", "HISTORY", () => SideTabs.SelectedItem = HistoryTab),
            ContextMenus.ToAssembly => ("Постави в сглобката", "Icon.Assembly", "ASMBODY", () => { if (catalogByKey.TryGetValue("ASM/ASMBODY", out var it)) RunCatalogItem(it, this); }),
            ContextMenus.AsmMates => ("Ограничения в дървото", "Icon.Assembly", "", () => SideTabs.SelectedItem = AsmTab),
            ContextMenus.ZoomAll => ("Покажи всичко", "Icon.ZoomFit", "Z", () => Canvas2D.ZoomExtents()),
            ContextMenus.Search => ("Търси команда…", "Icon.Search", "Ctrl+K", FocusSearch),
            ContextMenus.PickDone => ("Готово", "Icon.Solve", "Enter", FinishPick),
            ContextMenus.PickCancel => ("Отказ", "Icon.Exit", "Esc", () =>
            {
                if (InAsm) AsmEscape();
                else { CancelPick(); FeatMessage("Отказано."); }
            }),
            _ => null,
        };
        if (a == null) return null;
        var mi = new MenuItem { Header = a.Value.Header, InputGestureText = a.Value.Gesture };
        SetMenuIcon(mi, a.Value.Icon);
        var run = a.Value.Run;
        mi.Click += (_, _) => Dispatcher.BeginInvoke(run);
        return mi;
    }

    /// <summary>Започва командата и веднага ѝ подава щракнатата стена (без второ щракване).</summary>
    void PickHere(Action start, FaceHit h)
    {
        if (pick3D != Pick3D.None) CancelPick();
        start();
        if (pick3D != Pick3D.None) OnFacePicked3D(h);
    }
}
