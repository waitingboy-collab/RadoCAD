using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>Раздел „Сглобка“: компоненти, ограничения, застъпване, разглобен изглед, спецификация.</summary>
public partial class MainWindow
{
    const int AsmTabIndex = 2;

    AssemblyViewer asmViewer = null!;
    AssemblyPanel asmPanel = null!;
    MateType? mateTool;
    (AsmComponent C, GeomRef R, List<int>? Tris)? mateFirst;
    Mate? selMate;
    PartDef? selPart;
    string asmPrompt = "Сглобка: вмъкнете компоненти (ASMBODY, ASMPART, ASMFILE) и ги свържете с ограничения (MATE, FLUSH, CONCENTRIC…).";
    int lastIssues;

    bool InAsm => Tabs.SelectedIndex == AsmTabIndex;

    void InitAssembly()
    {
        asmViewer = new AssemblyViewer(AsmViewport, AsmHost3D);
        asmViewer.SelectionChanged += c =>
        {
            selMate = null; selPart = null;
            asmPanel.SelectedMate = null; asmPanel.SelectedPart = null;
            asmViewer.Highlights.Clear();
            asmViewer.RebuildOverlay();
            RefreshProps();
            asmPanel.Refresh();
            if (c != null) AsmMessage($"Избран: „{c.Name}“ — {(c.Fixed ? "фиксиран (📌 в дървото го освобождава)" : "стрелки = местене по ос, кръгове = завъртане, влачене = свободно с привличане")}.");
        };
        asmViewer.FacePicked += OnFacePicked;
        asmViewer.BeforeMove += () => undo.Push(doc);
        asmViewer.Moved += c => AsmChanged(true, $"„{c.Name}“ е преместен.");
        asmViewer.Status += AsmMessage;

        asmPanel = new AssemblyPanel(AsmTreeHost, () => Asm,
            before: () => undo.Push(doc),
            after: () => AsmChanged(true),
            askText: (t, l, d) => ParamDialog.AskText(this, t, l, d),
            askNumber: (t, l, v) => ParamDialog.AskNumbers(this, t, (l, v))?[0]);
        asmPanel.ComponentClicked += c =>
        {
            Tabs.SelectedIndex = AsmTabIndex;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) asmViewer.Toggle(c); else asmViewer.Select(c);
        };
        asmPanel.UngroupClicked += c => UngroupAsm(c);
        asmPanel.EditClicked += c => NodeEdit(c);
        asmPanel.ExitClicked += () => NodeExit();
        asmPanel.DroppedOnNode += (c, node) => { ShowAssembly(); NodeAddTo(node, new() { c }); };
        asmPanel.TakeOutClicked += (node, ic) => { ShowAssembly(); NodeTakeOut(node, new() { ic }); };
        asmPanel.MateClicked += SelectMate;
        asmPanel.PartClicked += p =>
        {
            selPart = p; selMate = null;
            asmPanel.SelectedPart = p; asmPanel.SelectedMate = null;
            SideTabs.SelectedIndex = 0;
            RefreshProps();
            asmPanel.Refresh();
        };
    }

    void AsmMessage(string s)
    {
        asmPrompt = s;
        if (InAsm) PromptText.Text = s;
    }

    /// <summary>Нов документ/отмяна: сглобката се показва наново.</summary>
    void AsmSetDoc()
    {
        CancelAsmTool(false);
        selMate = null; selPart = null;
        asmPanel.SelectedMate = null; asmPanel.SelectedPart = null;
        TrimEditPath();
        asmViewer.Asm = Asm;
        asmViewer.Clash.Clear();
        asmViewer.Highlights.Clear();
        doc.Assembly.SyncBodies(doc.Solids);
        if (Asm != doc.Assembly) Asm.SyncBodies(doc.Solids);
        foreach (var m in Asm.Mates) m.Error = "";
        // без въпроси: само за червеното в дървото (решаването не мести нищо, ако е изпълнено)
        lastIssues = MateSolver.Solve(doc.Assembly).Issues.Count;
        UpdateNodeBar();
        UpdateExplode();
        asmViewer.Rebuild();
        asmPanel.Refresh();
    }

    /// <summary>
    /// След всяка промяна на сглобката: ограниченията се решават, изгледът и дървото се обновяват.
    /// Ново противоречие се показва в прозорец; съществуващото — в командния ред и в червено в дървото.
    /// </summary>
    void AsmChanged(bool solve, string? msg = null)
    {
        MarkDirty();
        asmViewer.Clash.Clear();
        if (solve)
        {
            foreach (var p in Asm.Parts)
            {
                var err = Assembly.RebuildStandard(p);
                if (err != null) MessageBox.Show(this, err, "Детайл", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            // 0.52: винаги цялата сглобка — вътрешността на редактирания възел се решава с нея
            var r = MateSolver.Solve(doc.Assembly);
            if (!r.Ok)
            {
                msg = "⚠ " + r.Issues[0].Message;
                if (r.Issues.Count > lastIssues)
                    MessageBox.Show(this, r.Summary() + "\n\nНеизпълнените ограничения са в червено в дървото на сглобката.", "Ограничения", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            lastIssues = r.Issues.Count;
        }
        if (selMate != null && !Asm.Mates.Contains(selMate)) selMate = null;
        if (selPart != null && !Asm.Parts.Contains(selPart)) selPart = null;
        UpdateExplode();
        HighlightSelectedMate();
        asmViewer.Rebuild();
        asmPanel.SelectedMate = selMate;
        asmPanel.SelectedPart = selPart;
        asmPanel.Refresh();
        RefreshProps();
        if (msg != null) AsmMessage(msg);
    }

    void ShowAssembly()
    {
        Tabs.SelectedIndex = AsmTabIndex;
        SideTabs.SelectedItem = AsmTab;
    }

    /// <summary>Влизане в раздела: телата от „3D Модел“ може да са сменени.</summary>
    void EnterAssemblyTab()
    {
        if (Asm.SyncBodies(doc.Solids) > 0) AsmChanged(true, "Детайлите от „3D Модел“ са обновени по телата.");
        else { asmViewer.Rebuild(); asmPanel.Refresh(); }
        SideTabs.SelectedItem = AsmTab;
        PromptText.Text = asmPrompt;
        if (Asm.Components.Count > 0 && !fittedOnce) { asmViewer.Fit(); fittedOnce = true; }
    }

    bool fittedOnce;

    // ───────────── Вмъкване ─────────────

    /// <summary>Място за нов компонент: вдясно от сглобката.</summary>
    Frame3D FreeSpot(PartDef p)
    {
        var all = AssemblyOps.Bounds(Asm);
        var pb = PartGeometry.Of(p).Bounds;
        if (all.IsEmpty || pb.IsEmpty) return Frame3D.Identity;
        double x = all.X + all.SizeX + 20 - pb.X;
        double y = all.Y + all.SizeY / 2 - (pb.Y + pb.SizeY / 2);
        return Frame3D.Translation(new Vector3D(x, y, -pb.Z));
    }

    void InsertInstance(PartDef p, Frame3D pose, string what)
    {
        undo.Push(doc);
        bool first = Asm.Components.Count == 0;
        var c = Asm.AddInstance(p, pose);
        ShowAssembly();
        asmViewer.Select(c);
        AsmChanged(false, $"{what}: „{c.Name}“{(c.Fixed ? " (фиксиран — основа на сглобката)" : "")}. Свържете го с ограничение (MATE, CONCENTRIC…) или го преместете със стрелките.");
        if (first || Asm.Components.Count <= 2) asmViewer.Fit();
    }

    void AsmBody()
    {
        var bodies = doc.Solids.Where(s => s.Selected).ToList();
        if (bodies.Count == 0) bodies = ChooseBodies() ?? new();
        if (bodies.Count == 0) return;
        var names = bodies.Select(b => b.Name).ToList();
        var existing = Asm.Parts.FirstOrDefault(p => p.Source == PartSource.Body && p.BodyNames.SequenceEqual(names));
        if (existing != null) { PlaceAsmPart(existing, "Още копие", FreeSpot(existing), () => FreeSpot(existing), "вдясно от сглобката", true); return; }
        string def = bodies.Count == 1 ? bodies[0].Name : $"Детайл {Asm.Parts.Count + 1}";
        var name = ParamDialog.AskText(this, "Детайл от тела", "Име на детайла (за спецификацията):", def);
        if (string.IsNullOrWhiteSpace(name)) return;
        var part = Assembly.FromBodies(bodies, name.Trim());
        PlaceAsmPart(part, "Детайл от тела", Frame3D.Translation((Vector3D)part.Origin), () => Frame3D.Translation((Vector3D)part.Origin), "на мястото му в „3D Модел“", false);
    }

    /// <summary>Списък на телата от „3D Модел“ за избор (няколко с Ctrl/Shift).</summary>
    List<Solid3D>? ChooseBodies()
    {
        if (doc.Solids.Count == 0)
        {
            MessageBox.Show(this, "В раздел „3D Модел“ няма тела.\nСъздайте тяло (кутия, екструзия, завъртане…) или вмъкнете стандартен детайл / детайл от файл.", "Тяло от 3D", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var list = new ListBox { SelectionMode = SelectionMode.Extended, Height = 220, Margin = new Thickness(0, 6, 0, 8) };
        foreach (var s in doc.Solids) list.Items.Add($"{s.Name}  ({s.Kind()})");
        list.SelectedIndex = 0;
        var ok = new Button { Content = "Вмъкни", IsDefault = true, Width = 90, Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)), Foreground = Brushes.White };
        var cancel = new Button { Content = "Отказ", IsCancel = true, Width = 90 };
        var w = new Window
        {
            Title = "Тяло от 3D", Width = 380, SizeToContent = SizeToContent.Height, Owner = this, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Brushes.White,
        };
        ok.Click += (_, _) => w.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var sp = new StackPanel { Margin = new Thickness(12) };
        sp.Children.Add(new TextBlock { Text = "Изберете тяло (или няколко с Ctrl+клик), което да стане детайл:", TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(list);
        sp.Children.Add(buttons);
        w.Content = sp;
        if (w.ShowDialog() != true) return null;
        return list.SelectedItems.Cast<string>().Select(x => doc.Solids[list.Items.IndexOf(x)]).ToList();
    }

    void AsmPart()
    {
        var dlg = new PartDialog { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        var spec = StdParts.PartSpec(dlg.Result);
        if (spec == null) return;
        var part = Asm.StandardPart(spec, dlg.Result.Name);
        if (part == null) { MessageBox.Show(this, "Този детайл няма 3D модел.", "Стандартен детайл"); return; }
        bool copy = Asm.Parts.Contains(part);
        PlaceAsmPart(part, copy ? "Още копие" : "Стандартен детайл", FreeSpot(part), () => FreeSpot(part), "вдясно от сглобката", true);
    }

    void AsmFile()
    {
        var dlg = new OpenFileDialog { Filter = Filter, Title = "Вмъкни детайл от файл" };
        if (dlg.ShowDialog(this) != true) return;
        var path = System.IO.Path.GetFullPath(dlg.FileName);
        if (filePath != null && string.Equals(path, System.IO.Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Не може да вмъкнете чертежа в самия него.", "Детайл от файл", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var existing = Asm.Parts.FirstOrDefault(p => p.Source == PartSource.File && string.Equals(p.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { PlaceAsmPart(existing, "Още копие", FreeSpot(existing), () => FreeSpot(existing), "вдясно от сглобката", true); return; }
        PartDef part;
        try { part = Assembly.FromFile(path, filePath); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Файлът не може да бъде вмъкнат:\n" + ex.Message, "Детайл от файл", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        PlaceAsmPart(part, "Детайл от файл", FreeSpot(part), () => FreeSpot(part), "вдясно от сглобката", false);
        if (filePath == null && place == null) AsmMessage("Детайлът е вмъкнат. Запишете сглобката, за да се пази и относителният път до файла.");
    }

    void AsmCopy()
    {
        var c = asmViewer.Selected;
        var p = c != null ? Asm.PartOf(c) : selPart;
        if (p == null) { AsmMessage("ASMCOPY — първо изберете компонент в сглобката."); return; }
        PlaceAsmPart(p, "Още копие", FreeSpot(p), () => FreeSpot(p), "вдясно от сглобката", true);
    }

    void AsmFix()
    {
        var c = asmViewer.Selected;
        if (c == null) { AsmMessage("FIX — първо изберете компонент."); return; }
        undo.Push(doc);
        c.Fixed = !c.Fixed;
        AsmChanged(true, c.Fixed ? $"„{c.Name}“ е фиксиран." : $"„{c.Name}“ е освободен.");
    }

    // ───────────── Ограничения ─────────────

    static string PickHint(MateType t, bool second) => (t, second) switch
    {
        (MateType.Concentric, false) => "Съосност: щракнете цилиндричната стена на отвор/вал (или плоското лице до отвора) на ПЪРВИЯ компонент.  Esc = край",
        (MateType.Concentric, true) => "Съосност: сега отвор/вал на ВТОРИЯ компонент.  Esc = отказ",
        (_, false) => $"{Mate.TypeName(t)}: щракнете плоско лице на ПЪРВИЯ компонент.  Esc = край",
        _ => $"{Mate.TypeName(t)}: сега плоско лице на ВТОРИЯ компонент.  Esc = отказ",
    };

    void MateTool(MateType t)
    {
        ShowAssembly();
        if (Asm.Components.Count(c => c.Visible) < 2)
        {
            AsmMessage($"{Mate.TypeName(t)} — нужни са поне два видими компонента в сглобката.");
            return;
        }
        if (ExplodeSlider.Value > 0) ExplodeSlider.Value = 0;
        mateTool = t;
        mateFirst = null;
        selMate = null;
        asmViewer.PickMode = t == MateType.Concentric ? AsmPick.Axis : AsmPick.Face;
        asmViewer.Highlights.Clear();
        asmViewer.Rebuild();
        AsmMessage(PickHint(t, false));
    }

    void CancelAsmTool(bool rebuild = true)
    {
        bool had = mateTool != null;
        mateTool = null;
        mateFirst = null;
        if (asmViewer == null) return;
        asmViewer.PickMode = AsmPick.None;
        asmViewer.Highlights.Clear();
        if (rebuild && had) { asmViewer.Rebuild(); AsmMessage("Готово."); }
    }

    void OnFacePicked(AsmComponent comp, int tri, Point3D local)
    {
        if (mateTool is not MateType t) return;
        var part = Asm.PartOf(comp);
        if (part == null) return;
        var pg = PartGeometry.Of(part);
        GeomRef? r;
        List<int>? tris = null;
        if (t == MateType.Concentric)
        {
            r = pg.Axis(tri, local);
            if (r == null) { AsmMessage("Тук не е намерена ос — щракнете цилиндрична стена (отвор, вал) или плоско лице до кръгъл отвор."); return; }
        }
        else
        {
            tris = pg.PlaneTriangles(tri);
            var smooth = pg.SmoothRegion(tri);
            if (smooth.Count > tris.Count + 2 && smooth.Any(x => Vector3D.DotProduct(pg.N[x], pg.N[tri]) < 0.995))
            {
                AsmMessage($"{Mate.TypeName(t)} иска плоско лице — това е извита повърхност. За отвори и валове ползвайте „Съосност“ (CONCENTRIC).");
                return;
            }
            r = pg.PlanarFace(tri);
        }
        if (mateFirst == null)
        {
            mateFirst = (comp, r, tris);
            asmViewer.Highlights.Clear();
            asmViewer.Highlights.Add((comp, r, tris));
            asmViewer.RebuildOverlay();
            AsmMessage(PickHint(t, true));
            return;
        }
        var first = mateFirst.Value;
        if (first.C == comp) { AsmMessage("Изберете лице на ДРУГ компонент (или Esc)."); return; }

        double value = 0;
        if (t is MateType.Distance or MateType.Angle)
        {
            var wa = first.R.World(first.C.Pose());
            var wb = r.World(comp.Pose());
            double cur = t == MateType.Distance
                ? Math.Abs(Vector3D.DotProduct(wb.P - wa.P, wa.N / wa.N.Length))
                : Vector3D.AngleBetween(wa.N, wb.N);
            var v = ParamDialog.AskNumbers(this, Mate.TypeName(t), (t == MateType.Distance ? "Разстояние между лицата (мм)" : "Ъгъл между лицата (°)", Math.Round(cur, 3)));
            if (v == null) { mateFirst = null; asmViewer.Highlights.Clear(); asmViewer.RebuildOverlay(); AsmMessage(PickHint(t, false)); return; }
            value = v[0];
            if (t == MateType.Angle && (value < 0 || value > 180)) { MessageBox.Show(this, "Ъгълът трябва да е от 0 до 180°.", "Ъгъл"); return; }
        }
        undo.Push(doc);
        var m = new Mate { Name = Asm.NextMateName(t), Type = t, CompA = first.C.Id, RefA = first.R, CompB = comp.Id, RefB = r, Value = value };
        Asm.Mates.Add(m);
        mateFirst = null;
        asmViewer.Highlights.Clear();
        AsmChanged(true, $"Добавено „{m.Name}“ ({first.C.Name} ↔ {comp.Name}). Следващо: {PickHint(t, false)}");
    }

    void SelectMate(Mate m)
    {
        ShowAssembly();
        selMate = m; selPart = null;
        asmPanel.SelectedMate = m; asmPanel.SelectedPart = null;
        foreach (var c in Asm.Components) c.Selected = false;
        HighlightSelectedMate();
        asmViewer.Rebuild();
        SideTabs.SelectedIndex = 0;
        RefreshProps();
        asmPanel.Refresh();
        AsmMessage($"„{m.Name}“: {Asm.Comp(m.CompA)?.Name} ↔ {Asm.Comp(m.CompB)?.Name}{(m.Error.Length > 0 ? " — НЕИЗПЪЛНЕНО: " + m.Error : "")}. Del = изтрий, двоен клик в дървото = стойност.");
    }

    void HighlightSelectedMate()
    {
        if (mateTool != null) return;
        asmViewer.Highlights.Clear();
        if (selMate == null) return;
        if (Asm.Comp(selMate.CompA) is AsmComponent a) asmViewer.Highlights.Add((a, selMate.RefA, null));
        if (Asm.Comp(selMate.CompB) is AsmComponent b) asmViewer.Highlights.Add((b, selMate.RefB, null));
    }

    // ───────────── Проверки ─────────────

    void Interfere()
    {
        ShowAssembly();
        if (Asm.Components.Count(c => c.Visible) < 2) { AsmMessage("INTERFERE — нужни са поне два видими компонента."); return; }
        List<Interference> res;
        var old = Mouse.OverrideCursor;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            res = AssemblyOps.Interferences(Asm);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Проверката не успя:\n" + ex.Message, "Застъпване", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { Mouse.OverrideCursor = old; }
        asmViewer.Clash.Clear();
        foreach (var x in res) { asmViewer.Clash.Add(x.A.Id); asmViewer.Clash.Add(x.B.Id); }
        asmViewer.Rebuild();
        if (res.Count == 0)
        {
            AsmMessage("Застъпване: няма — компонентите не навлизат един в друг (допирът на лица не се брои).");
            MessageBox.Show(this, "Няма застъпвания между компонентите.", "Застъпване", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        double total = res.Sum(x => x.Volume);
        AsmMessage($"Застъпвания: {res.Count}, общ обем {Geo.F(Math.Round(total, 1))} мм³ — оцветени в червено (Esc = изчисти).");
        MessageBox.Show(this, "Застъпващи се компоненти:\n\n" +
            string.Join("\n", res.Select(x => $"• {x.A.Name} ↔ {x.B.Name}: {Geo.F(Math.Round(x.Volume, 1))} мм³")) +
            $"\n\nОбщо: {Geo.F(Math.Round(total, 1))} мм³. Компонентите са оцветени в червено.", "Застъпване", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void UpdateExplode()
    {
        if (asmViewer == null) return;
        double f = ExplodeSlider.Value / 100;
        if (explodeNodeId != null && f > 0) { asmViewer.Explode = null; UpdateNodeExplode(f); return; }
        explodeNodeId = null;
        asmViewer.NodeExplode = null;
        asmViewer.Explode = f > 0 ? AssemblyOps.Explode(Asm, f) : null;
    }

    void ExplodeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (asmViewer == null) return;
        if (e.NewValue > 0) CancelAsmTool();
        UpdateExplode();
        asmViewer.Rebuild();
        if (InAsm) AsmMessage(e.NewValue > 0 ? $"Разглобен изглед {Math.Round(e.NewValue)}% — сглобката не е променена; плъзгачът на 0 = сглобен (местенето е изключено)." : "Сглобен изглед.");
    }

    void Explode3D()
    {
        ShowAssembly();
        if (ExplodeSelectedNode()) return;
        if (explodeNodeId != null) { explodeNodeId = null; UpdateExplode(); asmViewer.Rebuild(); return; }
        ExplodeSlider.Value = ExplodeSlider.Value > 0 ? 0 : 60;
    }

    void Explode3D_Click(object sender, RoutedEventArgs e) => Explode3D();

    void AsmBom()
    {
        var top = doc.Assembly;   // спецификацията е на цялата сглобка, и отвътре на възел
        if (top.Components.Count == 0) { ShowAssembly(); AsmMessage("ASMBOM — сглобката е празна."); return; }
        var old = doc.Bom;
        undo.Push(doc);
        doc.Bom = AssemblyOps.MergeBom(top, old);
        var dlg = new BomDialog(doc) { Owner = this };
        if (dlg.ShowDialog() != true) { doc.Bom = old; return; }
        doc.Bom = dlg.Result;
        MarkDirty();
        AsmMessage($"Спецификация от сглобката: {AssemblyOps.Positions(top).Count} детайла, {top.Components.Count} бр. Печата се над щампата (Ctrl+P); позициите съвпадат с балончетата от VIEWS.");
    }

    void AsmSolve()
    {
        ShowAssembly();
        undo.Push(doc);
        lastIssues = 0;
        AsmChanged(true, "Ограниченията са преизчислени.");
    }

    void AsmDeleteSelected()
    {
        if (selMate != null && Asm.Mates.Contains(selMate))
        {
            undo.Push(doc);
            var n = selMate.Name;
            Asm.Mates.Remove(selMate);
            selMate = null;
            AsmChanged(true, $"Изтрито „{n}“.");
            return;
        }
        var c = asmViewer.Selected;
        if (c == null) return;
        undo.Push(doc);
        Asm.Remove(c);
        AsmChanged(true, $"Изтрит „{c.Name}“ и ограниченията му.");
        RefreshProps();
    }

    /// <summary>Esc в сглобката: край на ограничението → изчисти застъпването → махни избора.</summary>
    void AsmEscape()
    {
        if (mateTool != null) { CancelAsmTool(); return; }
        if (asmViewer.Clash.Count > 0) { asmViewer.Clash.Clear(); asmViewer.Rebuild(); AsmMessage("Оцветяването е изчистено."); return; }
        selMate = null; selPart = null;
        asmPanel.SelectedMate = null; asmPanel.SelectedPart = null;
        asmViewer.Highlights.Clear();
        asmViewer.Select(null);
    }

    // ───────────── Свойства ─────────────

    void RefreshAsmProps()
    {
        object? obj;
        string? msg = null;
        if (selMate != null && Asm.Mates.Contains(selMate)) obj = selMate;
        else if (selPart != null && Asm.Parts.Contains(selPart)) obj = selPart;
        else
        {
            obj = asmViewer.Selected;
            if (obj == null) msg = Asm.Components.Count == 0
                ? "Сглобката е празна — вмъкнете компонент: „＋ Тяло от 3D“, „⚙ Стандартен детайл“ или „📂 Детайл от файл…“."
                : "Щракнете компонент в изгледа или в дървото (раздел „🔩 Сглобка“).";
        }
        PropertyPanel.Show(PropsPanel, obj, msg, doc.Layers.Select(l => l.Name).ToList(),
            before: () => undo.Push(doc),
            after: () => AsmChanged(true));

        void Info(string text, Brush? fg = null) => PropsPanel.Children.Add(new TextBlock { Text = text, Foreground = fg ?? Brushes.Gray, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        Button Btn(string text, Action a)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(6, 3, 6, 3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => a();
            PropsPanel.Children.Add(b);
            return b;
        }

        if (obj is AsmComponent nc && Asm.SubOf(nc) is AsmDef nd) NodeProps(nc, nd);
        else if (obj is AsmComponent c && Asm.PartOf(c) is PartDef p)
        {
            Info($"Детайл: {p.Name} ({p.SourceText()}), копия: {Asm.CopiesOf(p)}.\nЗавъртането е първо около X, после Y, после Z. Ограниченията имат предимство пред ръчно въведените стойности.");
            Btn("Детайлът (общ за копията)…", () => { selPart = p; asmPanel.SelectedPart = p; RefreshProps(); asmPanel.Refresh(); });
            var mates = Asm.Mates.Where(m => m.CompA == c.Id || m.CompB == c.Id).ToList();
            if (mates.Count > 0) Info("Ограничения: " + string.Join(", ", mates.Select(m => m.Name + (m.Error.Length > 0 ? " ⚠" : ""))));
        }
        else if (obj is Mate m)
        {
            Info($"{Asm.Comp(m.CompA)?.Name} ↔ {Asm.Comp(m.CompB)?.Name}\n" + m.Type switch
            {
                MateType.Mate => "Стойност = отстояние между лицата (0 = допират).",
                MateType.Flush => "Стойност = отстояние между равнините (0 = в една равнина).",
                MateType.Distance => "Стойност = разстояние между успоредните лица. „Обърни“ = от другата страна.",
                MateType.Angle => "Стойност = ъгъл между лицата, 0…180°.",
                _ => "„Обърни“ = обратна посока на осите.",
            });
            if (m.Error.Length > 0) Info("⚠ Неизпълнено: " + m.Error, Brushes.Firebrick);
        }
        else if (obj is PartDef part)
        {
            Info($"Източник: {part.SourceText()}. Копия в сглобката: {Asm.CopiesOf(part)} — промяната сменя всички.");
            if (part.Source == PartSource.Standard)
            {
                PropsPanel.Children.Add(new TextBlock { Text = "Стандартен детайл (вид|размер|…)", Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 1) });
                var tb = new TextBox { Text = part.Spec, Padding = new Thickness(3, 2, 3, 2), ToolTip = "Напр. bolt|M12|60|1 (болт M12×60, цяла резба), nut|M12, washer|M12, bearing|6204" };
                void Commit()
                {
                    if (tb.Text.Trim() == part.Spec) return;
                    undo.Push(doc);
                    part.Spec = tb.Text.Trim();
                    AsmChanged(true, "Детайлът е сменен във всички копия.");
                }
                tb.LostFocus += (_, _) => Commit();
                tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                PropsPanel.Children.Add(tb);
            }
            else if (part.Source == PartSource.Body)
                Info("Свързан с телата: " + string.Join(", ", part.BodyNames.Select(n => $"„{n}“")) + " от „3D Модел“. Сменете тялото там — детайлът и копията му се обновяват.");
            else
            {
                Info("Файл: " + part.FilePath);
                Btn("⟳ Обнови от файла", () => ReloadFilePart(part, ask: false));
            }
        }
    }

    // ───────────── Връзки към файлове ─────────────

    /// <summary>При отваряне: пита за обновяване на детайлите от променени файлове.</summary>
    void CheckAssemblyLinks()
    {
        var links = Asm.CheckFileLinks(filePath);
        var missing = links.Where(l => l.State == Assembly.LinkState.Missing).Select(l => l.Part.Name).ToList();
        bool changed = false;
        foreach (var (p, state, path) in links.Where(l => l.State == Assembly.LinkState.Changed))
        {
            var r = MessageBox.Show(this, $"Детайлът „{p.Name}“ е променен във файла:\n{path}\n\nДа го обновя ли в сглобката? (сменят се всички {Asm.CopiesOf(p)} копия)",
                "Детайл от файл", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) continue;
            try { Assembly.ReloadFile(p, path!, filePath); changed = true; }
            catch (Exception ex) { MessageBox.Show(this, $"„{p.Name}“ не може да бъде обновен:\n{ex.Message}", "Детайл от файл", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
        if (missing.Count > 0)
            MessageBox.Show(this, "Файловете на тези детайли не са намерени — ползва се последното им копие в сглобката:\n\n" + string.Join("\n", missing.Select(n => "• " + n)),
                "Детайл от файл", MessageBoxButton.OK, MessageBoxImage.Information);
        if (changed) AsmChanged(true, "Детайлите от файлове са обновени — запишете сглобката (Ctrl+S).");
    }

    void ReloadFilePart(PartDef p, bool ask)
    {
        var path = Assembly.ResolveFile(p, filePath);
        if (path == null) { MessageBox.Show(this, $"Файлът не е намерен:\n{p.FilePath}", "Детайл от файл", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        undo.Push(doc);
        try { Assembly.ReloadFile(p, path, filePath); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Детайл от файл", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        AsmChanged(true, $"„{p.Name}“ е обновен от файла (копия: {Asm.CopiesOf(p)}).");
    }

    // ───────────── Бутони ─────────────

    void AsmOpen_Click(object sender, RoutedEventArgs e) => ShowAssembly();
    void AsmBody_Click(object sender, RoutedEventArgs e) => AsmBody();
    void AsmPart_Click(object sender, RoutedEventArgs e) => AsmPart();
    void AsmFile_Click(object sender, RoutedEventArgs e) => AsmFile();
    void AsmCopy_Click(object sender, RoutedEventArgs e) => AsmCopy();
    void AsmFix_Click(object sender, RoutedEventArgs e) => AsmFix();
    void AsmSolve_Click(object sender, RoutedEventArgs e) => AsmSolve();
    void Interfere_Click(object sender, RoutedEventArgs e) => Interfere();
    void AsmBom_Click(object sender, RoutedEventArgs e) => AsmBom();
    void AsmFit_Click(object sender, RoutedEventArgs e) { ShowAssembly(); asmViewer.Fit(); }
    void AsmView_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string v }) asmViewer.SetView(v); }
    void MateTool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string t } && Enum.TryParse<MateType>(t, out var mt)) MateTool(mt);
    }

    /// <summary>Командите на сглобката (латиница и български). false = не е команда на сглобката.</summary>
    bool AsmCommand(string cmd)
    {
        switch (cmd)
        {
            case "SUBASM": case "ВЪЗЕЛ": case "GROUPASM": case "ГРУПИРАЙ": case "UNGROUPASM": case "РАЗГРУПИРАЙ": return SubAsmCommand(cmd);
            case "NEWNODE": case "НОВВЪЗЕЛ": case "NODEADD": case "ВЪВВЪЗЕЛ": case "NODEOUT": case "ОТВЪЗЕЛ":
            case "NODEEDIT": case "ВЛЕЗ": case "NODEEXIT": case "ИЗЛЕЗ": case "SAVENODE": case "ЗАПИШИВЪЗЕЛ": return NodeCommand(cmd);
            case "ASM": case "ASSEMBLY": case "СГЛОБКА": ShowAssembly(); return true;
            case "ASMBODY": case "ТЯЛО": ShowAssembly(); AsmBody(); return true;
            case "ASMPART": ShowAssembly(); AsmPart(); return true;
            case "ASMFILE": case "INSERTPART": ShowAssembly(); AsmFile(); return true;
            case "ASMCOPY": case "КОПИЕ": ShowAssembly(); AsmCopy(); return true;
            case "FIX": case "ФИКСИРАЙ": ShowAssembly(); AsmFix(); return true;
            case "MATE": case "ЛИЦЕ": MateTool(MateType.Mate); return true;
            case "FLUSH": case "ПОДРАВНИ": MateTool(MateType.Flush); return true;
            case "CONCENTRIC": case "CONC": case "СЪОСНОСТ": MateTool(MateType.Concentric); return true;
            case "MDIST": case "РАЗСТОЯНИЕ": MateTool(MateType.Distance); return true;
            case "MANGLE": case "MANG": case "ЪГЪЛ": MateTool(MateType.Angle); return true;
            case "ASMSOLVE": AsmSolve(); return true;
            case "INTERFERE": case "INF": case "ЗАСТЪПВАНЕ": Interfere(); return true;
            case "EXPLODE3D": case "EXP3D": case "РАЗГЛОБИ": Explode3D(); return true;
            case "ASMBOM": AsmBom(); return true;
        }
        return false;
    }
}
