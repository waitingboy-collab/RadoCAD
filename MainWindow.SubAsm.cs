using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>0.43 — възли (под-сглобки): SUBASM (от файл), GROUPASM / UNGROUPASM, разглобяване на избран възел.</summary>
public partial class MainWindow
{
    /// <summary>Възелът в разглобен изглед само за себе си (EXPLODE3D при избран възел) или null.</summary>
    string? explodeNodeId;

    void SubAsm()
    {
        ShowAssembly();
        var dlg = new OpenFileDialog { Filter = Filter, Title = "Вмъкни възел (сглобка) от файл" };
        if (dlg.ShowDialog(this) != true) return;
        var path = System.IO.Path.GetFullPath(dlg.FileName);
        if (filePath != null && string.Equals(path, System.IO.Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Не може да вмъкнете сглобката в самата нея.", "Възел от файл", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var existing = Asm.SubAsms.FirstOrDefault(d => d.Source == AsmDefSource.File && string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            var p = existing.Proxy();
            PlaceAsmPart(p, "Още копие на възела", FreeSpot(p), () => FreeSpot(p), "вдясно от сглобката", true);
            return;
        }
        AsmDef def;
        try { def = SubAssembly.FromFile(path, filePath); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Файлът не може да бъде вмъкнат като възел:\n" + ex.Message, "Възел от файл", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var proxy = def.Proxy();
        PlaceAsmPart(proxy, $"Възел ({def.LeafCount()} детайла, {def.Inner.Mates.Count} ограничения)", FreeSpot(proxy), () => FreeSpot(proxy), "вдясно от сглобката", true);
        if (filePath == null && place == null) AsmMessage("Възелът е вмъкнат. Запишете сглобката, за да се пази и относителният път до файла.");
    }

    /// <summary>Списък на компонентите за избор (няколко с Ctrl/Shift; single — само един).
    /// items — от кои (по подразбиране всички в сглобката); inner — сглобката им, ако са вътре във възел.</summary>
    List<AsmComponent>? ChooseComponents(string title, string text, List<AsmComponent>? items = null, bool single = false, Assembly? inner = null)
    {
        var src = items ?? Asm.Components.ToList();
        var owner = inner ?? Asm;
        var list = new ListBox { SelectionMode = single ? SelectionMode.Single : SelectionMode.Extended, Height = 240, Margin = new Thickness(0, 6, 0, 8) };
        foreach (var c in src) list.Items.Add(new ListBoxItem { Content = (owner.IsNode(c) ? "▣ " : "") + c.Name, Tag = c });
        if (single && list.Items.Count > 0) list.SelectedIndex = 0;
        list.MouseDoubleClick += (_, _) => { if (single && list.SelectedItem != null) Window.GetWindow(list)!.DialogResult = true; };
        var ok = new Button { Content = "Добре", IsDefault = true, Width = 90, Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)), Foreground = Brushes.White };
        var cancel = new Button { Content = "Отказ", IsCancel = true, Width = 90 };
        var w = new Window
        {
            Title = title, Width = 380, SizeToContent = SizeToContent.Height, Owner = this, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Brushes.White,
        };
        ok.Click += (_, _) => w.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var sp = new StackPanel { Margin = new Thickness(12) };
        sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(list);
        sp.Children.Add(buttons);
        w.Content = sp;
        if (w.ShowDialog() != true) return null;
        return list.SelectedItems.Cast<ListBoxItem>().Select(x => (AsmComponent)x.Tag).ToList();
    }

    void GroupAsm()
    {
        ShowAssembly();
        if (Asm.Components.Count < 2) { AsmMessage("GROUPASM — нужни са поне два компонента в сглобката."); return; }
        var sel = asmViewer.SelectedAll;
        if (sel.Count < 2)
            sel = ChooseComponents("Направи възел", "Изберете компонентите на възела (Ctrl+клик за няколко). В изгледа също може да ги изберете с Ctrl+клик.") ?? new();
        if (sel.Count < 1) return;
        var name = ParamDialog.AskText(this, "Направи възел", "Име на възела (за дървото и спецификацията):", SubAssembly.NextNodeName(Asm));
        if (string.IsNullOrWhiteSpace(name)) return;
        StopNodeExplode();
        undo.Push(doc);
        var node = SubAssembly.Group(Asm, sel, name.Trim());
        asmViewer.Select(node);
        var def = Asm.SubOf(node)!;
        AsmChanged(true, $"Възел „{node.Name}“: {def.Inner.Components.Count} компонента, {def.Inner.Mates.Count} вътрешни ограничения. Мести се като едно цяло; „Разгрупирай“ го разпада.");
    }

    void UngroupAsm(AsmComponent? node = null)
    {
        ShowAssembly();
        node ??= asmViewer.Selected;
        if (node == null || !Asm.IsNode(node)) { AsmMessage("UNGROUPASM — първо изберете възел (▣ в дървото)."); return; }
        var def = Asm.SubOf(node)!;
        if (def.Source == AsmDefSource.File &&
            MessageBox.Show(this, $"Възелът „{node.Name}“ е от файл. След разгрупиране компонентите му вече няма да се обновяват от файла.\n\nДа продължа ли?",
                "Разгрупирай", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        StopNodeExplode();
        undo.Push(doc);
        var back = SubAssembly.Ungroup(Asm, node);
        foreach (var c in Asm.Components) c.Selected = back.Contains(c);
        asmViewer.Rebuild();
        AsmChanged(true, $"„{node.Name}“ е разгрупиран: {back.Count} компонента на същите места.");
    }

    // ───────────── Разглобен изглед на възел ─────────────

    /// <summary>EXPLODE3D: при избран възел — само неговите детайли; иначе цялата сглобка.</summary>
    bool ExplodeSelectedNode()
    {
        var c = asmViewer.Selected;
        if (c == null || !Asm.IsNode(c)) return false;
        if (explodeNodeId == c.Id && ExplodeSlider.Value > 0) { ExplodeSlider.Value = 0; return true; }
        explodeNodeId = c.Id;
        if (ExplodeSlider.Value > 0) UpdateExplode();
        else ExplodeSlider.Value = 60;
        asmViewer.Rebuild();
        AsmMessage($"Разглобен изглед само на възела „{c.Name}“ — плъзгачът сменя разстоянието; 0 = сглобен.");
        return true;
    }

    void StopNodeExplode()
    {
        if (explodeNodeId == null) return;
        explodeNodeId = null;
        asmViewer.NodeExplode = null;
        if (ExplodeSlider.Value > 0) ExplodeSlider.Value = 0;
    }

    /// <summary>Отместванията за изгледа: на избрания възел или на цялата сглобка.</summary>
    void UpdateNodeExplode(double f)
    {
        var c = explodeNodeId != null ? Asm.Comp(explodeNodeId) : null;
        if (c == null || f <= 0) { explodeNodeId = f <= 0 ? null : explodeNodeId; asmViewer.NodeExplode = null; return; }
        asmViewer.NodeExplode = (c.Id, AssemblyOps.ExplodeNode(Asm, c, f));
    }

    // ───────────── Връзки на възлите с файлове ─────────────

    void CheckNodeLinks()
    {
        var links = SubAssembly.CheckLinks(Asm, filePath);
        bool changed = false;
        foreach (var (d, state, path) in links.Where(l => l.State == Assembly.LinkState.Changed))
        {
            if (MessageBox.Show(this, $"Възелът „{d.Name}“ е променен във файла:\n{path}\n\nДа го обновя ли в сглобката? (сменят се всички {Asm.CopiesOf(d)} копия)",
                    "Възел от файл", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) continue;
            try { SubAssembly.Reload(d, path!, filePath); changed = true; }
            catch (Exception ex) { MessageBox.Show(this, $"„{d.Name}“ не може да бъде обновен:\n{ex.Message}", "Възел от файл", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
        var missing = links.Where(l => l.State == Assembly.LinkState.Missing).Select(l => l.Node.Name).ToList();
        if (missing.Count > 0)
            MessageBox.Show(this, "Файловете на тези възли не са намерени — ползва се последното им копие в сглобката:\n\n" + string.Join("\n", missing.Select(n => "• " + n)),
                "Възел от файл", MessageBoxButton.OK, MessageBoxImage.Information);
        if (changed) AsmChanged(true, "Възлите от файлове са обновени — запишете сглобката (Ctrl+S).");
    }

    void ReloadNode(AsmDef d)
    {
        var path = SubAssembly.ResolveFile(d, filePath);
        if (path == null) { MessageBox.Show(this, $"Файлът не е намерен:\n{d.FilePath}", "Възел от файл", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        undo.Push(doc);
        try { SubAssembly.Reload(d, path, filePath); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Възел от файл", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        AsmChanged(true, $"Възелът „{d.Name}“ е обновен от файла (копия: {Asm.CopiesOf(d)}).");
    }

    /// <summary>Свойства на компонент-възел: какво има вътре и бутоните му.</summary>
    void NodeProps(AsmComponent c, AsmDef d)
    {
        void Info(string text) => PropsPanel.Children.Add(new TextBlock { Text = text, Foreground = Brushes.Gray, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        void Btn(string text, Action a)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(6, 3, 6, 3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => a();
            PropsPanel.Children.Add(b);
        }
        Info($"Възел „{d.Name}“ ({(d.Source == AsmDefSource.File ? "от файл " + System.IO.Path.GetFileName(d.FilePath) : "направен от компоненти")}): " +
             $"{d.Inner.Components.Count} компонента, {d.LeafCount()} детайла, {d.Inner.Mates.Count} вътрешни ограничения; копия: {Asm.CopiesOf(d)}.\n" +
             "Мести се и се завърта като едно цяло. Ограниченията към него се правят по лицата и осите на детайлите му (MATE, CONC…).");
        Btn("✎ Влез във възела (NODEEDIT)", () => NodeEdit(c));
        Btn("＋ Добави компоненти във възела (NODEADD)…", () =>
        {
            var add = ChooseComponents("Добави във възел", $"Кои компоненти да влязат в „{c.Name}“ (Ctrl+клик за няколко)?", Asm.Components.Where(x => x != c).ToList());
            if (add is { Count: > 0 }) NodeAddTo(c, add);
        });
        Btn("− Извади от възела (NODEOUT)…", () =>
        {
            var o = ChooseComponents("Извади от възел", $"Кои компоненти да излязат от „{c.Name}“ в сглобката?", d.Inner.Components.ToList(), inner: d.Inner);
            if (o is { Count: > 0 }) NodeTakeOut(c, o);
        });
        Btn("▣ Разглоби само възела (EXPLODE3D)", () => { ExplodeSelectedNode(); });
        Btn("Разгрупирай (UNGROUPASM)", () => UngroupAsm(c));
        if (d.Source == AsmDefSource.File) Btn("⟳ Обнови от файла", () => ReloadNode(d));
        Btn("💾 Запиши възела като файл (SAVENODE)…", SaveNode);
        var mates = Asm.Mates.Where(m => m.CompA == c.Id || m.CompB == c.Id).ToList();
        if (mates.Count > 0) Info("Ограничения: " + string.Join(", ", mates.Select(m => m.Name + (m.Error.Length > 0 ? " ⚠" : ""))));
    }

    void SubAsm_Click(object sender, RoutedEventArgs e) => SubAsm();
    void GroupAsm_Click(object sender, RoutedEventArgs e) => GroupAsm();
    void UngroupAsm_Click(object sender, RoutedEventArgs e) => UngroupAsm();

    /// <summary>Командите за възли. false = не е такава команда.</summary>
    bool SubAsmCommand(string cmd)
    {
        switch (cmd)
        {
            case "SUBASM": case "ВЪЗЕЛ": SubAsm(); return true;
            case "GROUPASM": case "ГРУПИРАЙ": GroupAsm(); return true;
            case "UNGROUPASM": case "РАЗГРУПИРАЙ": UngroupAsm(); return true;
        }
        return false;
    }
}
