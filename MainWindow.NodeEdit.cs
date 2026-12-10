using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// 0.52 — сглобка чрез възли: нов празен възел (NEWNODE), добави във възел (NODEADD), извади от възел (NODEOUT),
/// редакция вътре във възела (NODEEDIT / NODEEXIT) и запис на възела като файл (SAVENODE).
/// По време на редакция Asm е вътрешността на възела — всички команди на сглобката работят в нея.
/// </summary>
public partial class MainWindow
{
    /// <summary>Пътят на редактирания възел: Id-тата на възлите от горната сглобка навътре (празно = горната сглобка).</summary>
    readonly List<string> editPath = new();
    /// <summary>Съдържанието на възел от файл при влизане — за въпроса „запиши във файла“ при излизане.</summary>
    readonly Dictionary<string, string> editSnap = new();

    List<AsmDef> EditChain => SubAssembly.ResolvePath(doc.Assembly, editPath);
    AsmDef? EditDef => editPath.Count == 0 ? null : EditChain.LastOrDefault();

    /// <summary>Сглобката, в която се работи: горната или вътрешността на редактирания възел.</summary>
    Assembly Asm => EditDef?.Inner ?? doc.Assembly;

    static string InnerJson(AsmDef d) => JsonSerializer.Serialize(d.Inner, CadDocument.Opts);

    /// <summary>След отмяна/нов документ: пътят се скъсява до възлите, които още съществуват.</summary>
    void TrimEditPath()
    {
        int n = EditChain.Count;
        if (n < editPath.Count) editPath.RemoveRange(n, editPath.Count - n);
        foreach (var k in editSnap.Keys.Where(k => !editPath.Contains(k)).ToList()) editSnap.Remove(k);
    }

    void UpdateNodeBar()
    {
        var chain = EditChain;
        asmPanel.EditingName = chain.Count > 0 ? chain[^1].Name : null;
        if (chain.Count == 0) { NodeBar.Visibility = Visibility.Collapsed; return; }
        var d = chain[^1];
        var parent = chain.Count > 1 ? chain[^2].Inner : doc.Assembly;
        int copies = parent.CopiesOf(d);
        NodeBarText.Text = "Редактирате възела " + string.Join(" ▸ ", chain.Select(x => $"„{x.Name}“")) +
            (copies > 1 ? $" — промените сменят всичките {copies} копия." : ".") +
            (d.Source == AsmDefSource.File ? $" Възелът е от файл {System.IO.Path.GetFileName(d.FilePath)}." : "") +
            " Вмъквайте детайли, ограничения и възли както в сглобката.";
        NodeBar.Visibility = Visibility.Visible;
    }

    /// <summary>Смяна на сглобката, в която се работи (влизане/излизане от възел).</summary>
    void SwitchAsmContext(string msg, AsmComponent? select = null)
    {
        CancelAsmTool(false);
        StopNodeExplode();
        if (ExplodeSlider.Value > 0) ExplodeSlider.Value = 0;
        selMate = null; selPart = null;
        asmPanel.SelectedMate = null; asmPanel.SelectedPart = null;
        asmViewer.Asm = Asm;
        asmViewer.Clash.Clear();
        asmViewer.Highlights.Clear();
        foreach (var c in Asm.Components) c.Selected = c == select;
        UpdateNodeBar();
        // само изглед — без „незаписано“ (промените си викат MarkDirty)
        lastIssues = MateSolver.Solve(doc.Assembly).Issues.Count;
        UpdateExplode();
        asmViewer.Rebuild();
        asmPanel.Refresh();
        RefreshProps();
        AsmMessage(msg);
        asmViewer.Fit();
    }

    /// <summary>Възел, с който да се работи: избраният, единственият или от списък.</summary>
    AsmComponent? PickNode(string title, string text, IEnumerable<AsmComponent>? except = null)
    {
        if (asmViewer.Selected is AsmComponent s && Asm.IsNode(s) && asmViewer.SelectedAll.Count == 1) return s;
        var nodes = Asm.Components.Where(c => Asm.IsNode(c) && (except == null || !except.Contains(c))).ToList();
        if (nodes.Count == 0)
        {
            AsmMessage("В сглобката няма възел — направете с „Нов възел“ (NEWNODE) или „Направи възел“ (GROUPASM).");
            return null;
        }
        if (nodes.Count == 1) return nodes[0];
        return ChooseComponents(title, text, nodes, single: true)?.FirstOrDefault();
    }

    /// <summary>Промяна на възела: от файл → откача се (с въпрос); с няколко копия → предупреждение. false = отказ.</summary>
    bool ConfirmNodeChange(AsmDef d, string title)
    {
        int copies = Asm.CopiesOf(d);
        if (d.Source == AsmDefSource.File)
        {
            if (MessageBox.Show(this, $"Възелът „{d.Name}“ е от файл. След промяната той вече няма да се обновява от файла " +
                    "(може да го запишете отново с „Запиши възела като файл“, SAVENODE).\n\nДа продължа ли?",
                    title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
        }
        else if (copies > 1 &&
            MessageBox.Show(this, $"Възелът „{d.Name}“ има {copies} копия — промяната сменя всичките.\n\nДа продължа ли?",
                title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
        return true;
    }

    // ───────────── Нов празен възел ─────────────

    void NewNode()
    {
        ShowAssembly();
        var name = ParamDialog.AskText(this, "Нов възел", "Име на новия възел (за дървото и спецификацията):", SubAssembly.NextNodeName(Asm));
        if (string.IsNullOrWhiteSpace(name)) return;
        undo.Push(doc);
        var all = AssemblyOps.Bounds(Asm);
        var pose = all.IsEmpty ? Frame3D.Identity
            : Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(Math.Round(all.X + all.SizeX + 40), Math.Round(all.Y + all.SizeY / 2), Math.Round(all.Z)));
        var node = SubAssembly.NewNode(Asm, name.Trim(), pose);
        var d = Asm.SubOf(node)!;
        editPath.Add(d.Id);
        SwitchAsmContext($"Нов възел „{node.Name}“ — вмъкнете детайлите му (стандартен детайл, тяло от 3D, детайл от файл, възел) и ги свържете с ограничения. " +
                         "„Излез от възела“ (NODEEXIT) връща в сглобката, където възелът е едно цяло.");
        MarkDirty();
    }

    // ───────────── Добави / извади ─────────────

    void NodeAdd()
    {
        ShowAssembly();
        var sel = asmViewer.SelectedAll;
        var selNodes = sel.Where(Asm.IsNode).ToList();
        AsmComponent? target;
        List<AsmComponent> comps;
        if (sel.Count >= 2 && selNodes.Count == 1)
        {
            // избрани: един възел + компоненти → те влизат в него
            target = selNodes[0];
            comps = sel.Where(c => c != target).ToList();
        }
        else
        {
            comps = sel.Count > 0 ? sel : ChooseComponents("Добави във възел", "Изберете компонентите, които влизат във възела (Ctrl+клик за няколко):",
                Asm.Components.ToList()) ?? new();
            if (comps.Count == 0) return;
            target = PickNode("Добави във възел", $"В кой възел да влязат ({comps.Count} компонента)?", comps);
        }
        if (target == null) return;
        NodeAddTo(target, comps);
    }

    void NodeAddTo(AsmComponent target, List<AsmComponent> comps)
    {
        var d = Asm.SubOf(target);
        if (d == null) return;
        comps = comps.Where(c => c != target).ToList();
        if (comps.Count == 0) { AsmMessage("NODEADD — изберете компоненти извън възела."); return; }
        if (comps.Any(c => Asm.SubOf(c) is AsmDef cd && SubAssembly.Contains(cd, d)))
        {
            AsmMessage("Възел не може да влезе в самия себе си (или в свое копие).");
            return;
        }
        if (!ConfirmNodeChange(d, "Добави във възел")) return;
        StopNodeExplode();
        undo.Push(doc);
        if (d.Source == AsmDefSource.File) SubAssembly.Detach(d);
        var added = SubAssembly.AddToNode(Asm, target, comps);
        foreach (var c in Asm.Components) c.Selected = c == target;
        asmPanel.Expand(target.Id);
        AsmChanged(true, $"Във възела „{target.Name}“ влязоха: {string.Join(", ", added.Select(c => c.Name))}. Сега той има {d.Inner.Components.Count} компонента.");
    }

    void NodeOut()
    {
        ShowAssembly();
        var node = PickNode("Извади от възел", "От кой възел да се извадят компоненти?");
        if (node == null) return;
        var d = Asm.SubOf(node)!;
        if (d.Inner.Components.Count == 0) { AsmMessage($"Възелът „{node.Name}“ е празен."); return; }
        var inner = d.Inner.Components.Count == 1 ? d.Inner.Components.ToList()
            : ChooseComponents("Извади от възел", $"Кои компоненти да излязат от „{node.Name}“ в сглобката (Ctrl+клик за няколко)?", d.Inner.Components.ToList(), inner: d.Inner);
        if (inner == null || inner.Count == 0) return;
        NodeTakeOut(node, inner);
    }

    void NodeTakeOut(AsmComponent node, List<AsmComponent> inner)
    {
        var d = Asm.SubOf(node);
        if (d == null) return;
        if (!ConfirmNodeChange(d, "Извади от възел")) return;
        StopNodeExplode();
        undo.Push(doc);
        if (d.Source == AsmDefSource.File) SubAssembly.Detach(d);
        bool all = inner.Count >= d.Inner.Components.Count;
        var back = SubAssembly.TakeOut(Asm, node, inner);
        foreach (var c in Asm.Components) c.Selected = back.Contains(c);
        asmViewer.Rebuild();
        AsmChanged(true, $"Извадени от „{node.Name}“: {string.Join(", ", back.Select(c => c.Name))}" +
                         (all ? " — възелът остана празен и е махнат." : $"; във възела остават {d.Inner.Components.Count}."));
    }

    // ───────────── Редакция вътре във възела ─────────────

    void NodeEdit(AsmComponent? node = null)
    {
        ShowAssembly();
        node ??= PickNode("Влез във възела", "Кой възел да редактирате?");
        if (node == null) return;
        var d = Asm.SubOf(node);
        if (d == null) { AsmMessage("NODEEDIT — изберете възел (▣ в дървото)."); return; }
        if (d.Source == AsmDefSource.File) editSnap[d.Id] = InnerJson(d);
        editPath.Add(d.Id);
        SwitchAsmContext($"Вътре във възела „{d.Name}“: тук вмъквате и местите детайли, слагате ограничения, правите вложени възли. " +
                         "„Излез от възела“ (NODEEXIT) връща една стъпка нагоре.");
    }

    /// <summary>Излиза един възел нагоре. false = отказано (въпросът за файла).</summary>
    bool NodeExit()
    {
        var chain = EditChain;
        if (chain.Count == 0) { AsmMessage("NODEEXIT — не сте вътре във възел."); return false; }
        var d = chain[^1];
        if (d.Source == AsmDefSource.File && editSnap.TryGetValue(d.Id, out var snap) && snap != InnerJson(d) && d.Inner.Components.Count > 0)
        {
            var r = MessageBox.Show(this, $"Възелът „{d.Name}“ е от файл и е променен.\n\nДа запиша ли промените във файла?\n{d.FilePath}\n\n" +
                    "Да = файлът се презаписва (и другите сглобки с него ще го обновят)\nНе = промените остават само в тази сглобка\nОтказ = оставам във възела",
                "Излез от възела", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            undo.Push(doc);
            if (r == MessageBoxResult.Yes)
            {
                try { SubAssembly.SaveToFile(d, d.FilePath, filePath); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Файлът не може да бъде записан:\n" + ex.Message, "Излез от възела", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }
            else SubAssembly.Detach(d);
            MarkDirty();
        }
        editSnap.Remove(d.Id);
        editPath.RemoveAt(editPath.Count - 1);
        var parent = Asm;
        string msg;
        if (d.Inner.Components.Count == 0)
        {
            undo.Push(doc);
            foreach (var c in parent.Components.Where(c => c.PartId == d.ProxyId).ToList()) parent.Remove(c);
            msg = $"Възелът „{d.Name}“ остана празен и е махнат.";
            SwitchAsmContext(msg);
            MarkDirty();
            return true;
        }
        var first = parent.Components.FirstOrDefault(c => c.PartId == d.ProxyId);
        msg = $"Обратно в {(editPath.Count == 0 ? "сглобката" : $"„{EditDef?.Name}“")}: възелът „{d.Name}“ е едно цяло ({d.LeafCount()} детайла). " +
              "Свържете го с ограничения или го преместете със стрелките.";
        SwitchAsmContext(msg, first);
        return true;
    }

    // ───────────── Запис като файл ─────────────

    void SaveNode()
    {
        ShowAssembly();
        AsmDef? d;
        if (asmViewer.Selected is AsmComponent s && Asm.IsNode(s)) d = Asm.SubOf(s);
        else if (EditDef != null && asmViewer.Selected == null) d = EditDef;   // вътре във възела, нищо избрано — самият той
        else
        {
            var node = PickNode("Запиши възела като файл", "Кой възел да се запише като отделна сглобка?");
            if (node == null) return;
            d = Asm.SubOf(node);
        }
        if (d == null) return;
        if (d.Inner.Components.Count == 0) { AsmMessage($"Възелът „{d.Name}“ е празен — няма какво да се запише."); return; }
        var dlg = new SaveFileDialog
        {
            Filter = Filter, Title = $"Запиши възела „{d.Name}“ като сглобка",
            FileName = d.Source == AsmDefSource.File && d.FilePath.Length > 0 ? System.IO.Path.GetFileName(d.FilePath) : d.Name + ".rcad",
            InitialDirectory = d.Source == AsmDefSource.File && d.FilePath.Length > 0 ? System.IO.Path.GetDirectoryName(d.FilePath)
                : filePath != null ? System.IO.Path.GetDirectoryName(filePath) : null,
        };
        if (dlg.ShowDialog(this) != true) return;
        var path = System.IO.Path.GetFullPath(dlg.FileName);
        if (filePath != null && string.Equals(path, System.IO.Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Изберете друг файл — това е файлът на самата сглобка.", "Запиши възела", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        undo.Push(doc);
        try { SubAssembly.SaveToFile(d, path, filePath); }
        catch (Exception ex)
        {
            undo.Drop();
            MessageBox.Show(this, "Файлът не може да бъде записан:\n" + ex.Message, "Запиши възела", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        editSnap.Remove(d.Id);
        if (editPath.Contains(d.Id)) editSnap[d.Id] = InnerJson(d);
        UpdateNodeBar();
        AsmChanged(false, $"Възелът „{d.Name}“ е записан в {System.IO.Path.GetFileName(path)} и е свързан с файла — " +
                          "вмъкнете го в други сглобки с „Възел от файл“ (SUBASM); при промяна на файла сглобките питат за обновяване.");
    }

    void NewNode_Click(object sender, RoutedEventArgs e) => NewNode();
    void NodeAdd_Click(object sender, RoutedEventArgs e) => NodeAdd();
    void NodeOut_Click(object sender, RoutedEventArgs e) => NodeOut();
    void NodeEdit_Click(object sender, RoutedEventArgs e) => NodeEdit();
    void NodeExit_Click(object sender, RoutedEventArgs e) => NodeExit();
    void SaveNode_Click(object sender, RoutedEventArgs e) => SaveNode();

    /// <summary>Командите за сглобяване чрез възли. false = не е такава команда.</summary>
    bool NodeCommand(string cmd)
    {
        switch (cmd)
        {
            case "NEWNODE": case "НОВВЪЗЕЛ": NewNode(); return true;
            case "NODEADD": case "ВЪВВЪЗЕЛ": NodeAdd(); return true;
            case "NODEOUT": case "ОТВЪЗЕЛ": NodeOut(); return true;
            case "NODEEDIT": case "ВЛЕЗ": NodeEdit(); return true;
            case "NODEEXIT": case "ИЗЛЕЗ": ShowAssembly(); NodeExit(); return true;
            case "SAVENODE": case "ЗАПИШИВЪЗЕЛ": SaveNode(); return true;
        }
        return false;
    }
}
