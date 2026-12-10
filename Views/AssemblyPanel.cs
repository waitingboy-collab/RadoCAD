using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// Дърво на сглобката: компоненти (видимост, фиксиран, преименуване, изтриване, ограниченията им),
/// ограничения (включено, стойност, изтриване, грешка в червено) и детайли (брой копия).
/// </summary>
public class AssemblyPanel
{
    readonly StackPanel host;
    readonly Func<Assembly> asm;
    readonly Action before, after;
    readonly Func<string, string, string, string?> askText;
    readonly Func<string, string, double, double?> askNumber;

    /// <summary>Избран компонент от дървото.</summary>
    public event Action<AsmComponent>? ComponentClicked;
    /// <summary>Избрано ограничение от дървото.</summary>
    public event Action<Mate>? MateClicked;
    /// <summary>Избран детайл от дървото.</summary>
    public event Action<PartDef>? PartClicked;
    /// <summary>„Разгрупирай“ на възел.</summary>
    public event Action<AsmComponent>? UngroupClicked;
    /// <summary>0.52: „Влез във възела“.</summary>
    public event Action<AsmComponent>? EditClicked;
    /// <summary>0.52: „Излез от възела“ (горният ред при редакция).</summary>
    public event Action? ExitClicked;
    /// <summary>0.52: компонент, пуснат с влачене върху възел (компонент, възел).</summary>
    public event Action<AsmComponent, AsmComponent>? DroppedOnNode;
    /// <summary>0.52: вътрешен компонент, изваден от възела (възел, вътрешен компонент).</summary>
    public event Action<AsmComponent, AsmComponent>? TakeOutClicked;

    /// <summary>Името на редактирания възел (null = горната сглобка).</summary>
    public string? EditingName { get; set; }

    public Mate? SelectedMate { get; set; }
    public PartDef? SelectedPart { get; set; }

    public AssemblyPanel(StackPanel host, Func<Assembly> asm, Action before, Action after,
        Func<string, string, string, string?> askText, Func<string, string, double, double?> askNumber)
    {
        this.host = host; this.asm = asm; this.before = before; this.after = after; this.askText = askText; this.askNumber = askNumber;
        host.PreviewMouseMove += DragMove;
        host.PreviewMouseLeftButtonUp += (_, _) => drag = null;
    }

    public void Expand(string compId) => expanded.Add(compId);

    // ───────────── 0.52: влачене в дървото — компонент върху възел = влиза в него; вътрешен навън = излиза ─────────────

    const string DragFormat = "RadoCAD.AsmDrag";
    /// <summary>Започнато влачене: "c:&lt;id&gt;" (компонент) или "o:&lt;възел&gt;:&lt;вътрешен&gt;" (вътрешен компонент) и началната точка.</summary>
    (string Data, Point Start)? drag;

    void StartDrag(string data, MouseButtonEventArgs e) => drag = (data, e.GetPosition(host));

    void DragMove(object sender, MouseEventArgs e)
    {
        if (drag is not { } d || e.LeftButton != MouseButtonState.Pressed) { drag = null; return; }
        var p = e.GetPosition(host);
        if (Math.Abs(p.X - d.Start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - d.Start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        drag = null;
        DragDrop.DoDragDrop(host, new DataObject(DragFormat, d.Data), DragDropEffects.Move);
    }

    static string? DragData(DragEventArgs e) => e.Data.GetDataPresent(DragFormat) ? e.Data.GetData(DragFormat) as string : null;

    /// <summary>Ред на възел приема компонент от същата сглобка (не себе си).</summary>
    void NodeDropTarget(FrameworkElement row, AsmComponent node, Brush normal)
    {
        row.AllowDrop = true;
        bool Ok(DragEventArgs e) => DragData(e) is string s && s.StartsWith("c:", StringComparison.Ordinal) && s[2..] != node.Id;
        row.DragOver += (_, e) => { e.Effects = Ok(e) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        row.DragEnter += (_, e) => { if (Ok(e)) ((Panel)row).Background = DropBrush; };
        row.DragLeave += (_, _) => ((Panel)row).Background = normal;
        row.Drop += (_, e) =>
        {
            ((Panel)row).Background = normal;
            if (!Ok(e)) return;
            e.Handled = true;
            var c = asm().Comp(DragData(e)![2..]);
            if (c != null) DroppedOnNode?.Invoke(c, node);
        };
    }

    /// <summary>Заглавието „Компоненти“ приема вътрешен компонент — излиза от възела.</summary>
    void OutDropTarget(FrameworkElement target)
    {
        target.AllowDrop = true;
        static bool Ok(DragEventArgs e) => DragData(e) is string s && s.StartsWith("o:", StringComparison.Ordinal);
        target.DragOver += (_, e) => { e.Effects = Ok(e) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        target.Drop += (_, e) =>
        {
            if (!Ok(e)) return;
            e.Handled = true;
            var parts = DragData(e)!.Split(':');
            var a = asm();
            if (parts.Length == 3 && a.Comp(parts[1]) is AsmComponent node && a.SubOf(node)?.Inner.Comp(parts[2]) is AsmComponent ic)
                TakeOutClicked?.Invoke(node, ic);
        };
    }

    static Brush BrushOf(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { return Brushes.SteelBlue; }
    }

    void Change(Action a) { before(); a(); after(); }

    static readonly Brush SelBrush = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE));
    static readonly Brush DropBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xF7, 0xD0));
    static readonly Brush EditBrush = new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xC7));
    static readonly Brush ErrBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));

    static Path IconPath(string key, string style = "SmallIcon") => new()
    {
        Data = (Geometry)Application.Current.FindResource(key),
        Style = (Style)Application.Current.FindResource(style),
    };

    static Button SmallBtn(string icon, string tip) => new()
    {
        Content = IconPath(icon), ToolTip = tip, Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(2, 0, 0, 0),
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Cursor = Cursors.Hand,
    };

    static string MateIconKey(MateType t) => t switch
    {
        MateType.Mate => "Icon.Mate",
        MateType.Flush => "Icon.Flush",
        MateType.Concentric => "Icon.Concentric",
        MateType.Distance => "Icon.Distance",
        _ => "Icon.Angle",
    };

    public void Refresh()
    {
        var a = asm();
        host.Children.Clear();
        if (EditingName != null) AddEditHeader();
        if (a.Components.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Text = EditingName != null
                    ? $"Възелът „{EditingName}“ е празен.\n\nВмъкнете детайлите му: стандартен детайл (ASMPART), тяло от 3D (ASMBODY), детайл от файл (ASMFILE) или друг възел (SUBASM) — и ги свържете с ограничения.\n\n„Излез от възела“ (NODEEXIT) връща в сглобката; празен възел се маха."
                    : "Сглобката е празна.\n\nВмъкнете компоненти от раздел „Сглобка“:\nТяло от 3D (ASMBODY)\nСтандартен детайл (ASMPART)\nДетайл от файл (ASMFILE)\n\nПървият компонент е фиксиран; останалите се поставят с ограничения (MATE, FLUSH, CONCENTRIC, MDIST, MANGLE) или се местят със стрелките.",
                Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        var tree = new TreeView { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);

        // ── Компоненти ──
        var compsNode = new TreeViewItem { Header = Bold($"Компоненти ({a.Components.Count})"), IsExpanded = true };
        OutDropTarget(tree);
        foreach (var c in a.Components)
        {
            var comp = c;
            var row = new DockPanel { LastChildFill = true, Width = 196, Background = c.Selected ? SelBrush : Brushes.Transparent };
            var vis = new CheckBox { IsChecked = c.Visible, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Видим", Margin = new Thickness(0, 0, 3, 0) };
            vis.Click += (_, _) => Change(() => comp.Visible = vis.IsChecked == true);
            var fix = new ToggleButton
            {
                Content = IconPath(c.Fixed ? "Icon.Pin" : "Icon.PinOpen", "StatusIcon"), IsChecked = c.Fixed, Padding = new Thickness(1, 0, 1, 0), Margin = new Thickness(0, 0, 3, 0),
                ToolTip = c.Fixed ? "Фиксиран — не се мести (щракнете за освобождаване)" : "Свободен — щракнете, за да го фиксирате (FIX)",
                Focusable = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Opacity = c.Fixed ? 1 : 0.45,
            };
            fix.Click += (_, _) => Change(() => comp.Fixed = fix.IsChecked == true);
            var sw = new Rectangle { Width = 12, Height = 12, Fill = BrushOf(a.ColorOf(c)), RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            var ren = SmallBtn("Icon.Rename", "Преименувай");
            ren.Click += (_, _) => Rename(comp);
            var del = SmallBtn("Icon.Delete", "Изтрий компонента и ограниченията му");
            del.Click += (_, _) =>
            {
                int n = a.Mates.Count(m => m.CompA == comp.Id || m.CompB == comp.Id);
                if (n > 0 && MessageBox.Show($"Да изтрия ли „{comp.Name}“ и ограниченията му ({n})?", "Сглобка", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                Change(() => a.Remove(comp));
            };
            DockPanel.SetDock(vis, Dock.Left); DockPanel.SetDock(fix, Dock.Left); DockPanel.SetDock(sw, Dock.Left);
            DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(ren, Dock.Right);
            row.Children.Add(vis); row.Children.Add(fix); row.Children.Add(sw); row.Children.Add(del); row.Children.Add(ren);
            var node = a.SubOf(c);
            if (node != null)
            {
                var ug = SmallBtn("Icon.Ungroup", "Разгрупирай възела (UNGROUPASM) — компонентите му се връщат в сглобката");
                ug.Click += (_, _) => UngroupClicked?.Invoke(comp);
                DockPanel.SetDock(ug, Dock.Right);
                row.Children.Add(ug);
                var ed = SmallBtn("Icon.NodeEdit", "Влез във възела (NODEEDIT) — добавяте и местите детайлите му вътре");
                ed.Click += (_, _) => EditClicked?.Invoke(comp);
                DockPanel.SetDock(ed, Dock.Right);
                row.Children.Add(ed);
                NodeDropTarget(row, comp, row.Background);
            }
            var name = new TextBlock
            {
                Text = node != null ? $"▣ {c.Name}" : c.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = c.Selected ? FontWeights.SemiBold : FontWeights.Normal, Foreground = c.Visible ? Brushes.Black : Brushes.Gray,
                ToolTip = node != null
                    ? $"{c.Name}\nВъзел „{node.Name}“: {node.Inner.Components.Count} компонента ({node.LeafCount()} детайла), {node.Inner.Mates.Count} ограничения" +
                      (node.Source == AsmDefSource.File ? $"\nот файл {System.IO.Path.GetFileName(node.FilePath)}" : "") +
                      "\nМести се като едно цяло. Пуснете тук компонент (влачене), за да влезе във възела. Двоен клик = преименуване"
                    : $"{c.Name}\nДетайл: {a.PartOf(c)?.Name} ({a.PartOf(c)?.SourceText()})\nВлачете върху ▣ възел, за да влезе в него. Двоен клик = преименуване",
            };
            name.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { Rename(comp); e.Handled = true; return; }
                StartDrag("c:" + comp.Id, e);
                ComponentClicked?.Invoke(comp);
            };
            row.Children.Add(name);
            var item = new TreeViewItem { Header = row, IsExpanded = node != null && expanded.Contains(c.Id) };
            if (node != null)
            {
                item.Expanded += (_, e) => { if (e.OriginalSource == item) expanded.Add(comp.Id); };
                item.Collapsed += (_, e) => { if (e.OriginalSource == item) expanded.Remove(comp.Id); };
                AddInner(item, node, comp);
            }
            foreach (var m in a.Mates.Where(m => m.CompA == c.Id || m.CompB == c.Id))
            {
                var other = a.Comp(m.CompA == c.Id ? m.CompB : m.CompA);
                var mi = new TreeViewItem { Header = MateLine($"{m.Name} към {other?.Name}", m) };
                var mate = m;
                mi.Selected += (_, e) => { e.Handled = true; MateClicked?.Invoke(mate); };
                item.Items.Add(mi);
            }
            compsNode.Items.Add(item);
        }
        tree.Items.Add(compsNode);

        // ── Ограничения ──
        int bad = a.Mates.Count(m => m.Error.Length > 0);
        var matesNode = new TreeViewItem { Header = Bold($"Ограничения ({a.Mates.Count})" + (bad > 0 ? $" — неизпълнени: {bad}" : ""), bad > 0 ? ErrBrush : null), IsExpanded = true };
        foreach (var m in a.Mates)
        {
            var mate = m;
            var row = new DockPanel { LastChildFill = true, Width = 196, Background = m == SelectedMate ? SelBrush : Brushes.Transparent };
            var on = new CheckBox { IsChecked = m.Enabled, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Включено (изключеното не се изпълнява)", Margin = new Thickness(0, 0, 3, 0) };
            on.Click += (_, _) => Change(() => mate.Enabled = on.IsChecked == true);
            var edit = SmallBtn("Icon.Rename", mate.HasValue ? "Смени стойността" : "Обърни посоката на осите");
            edit.Click += (_, _) => EditMate(mate);
            var del = SmallBtn("Icon.Delete", "Изтрий ограничението");
            del.Click += (_, _) => Change(() => a.Mates.Remove(mate));
            DockPanel.SetDock(on, Dock.Left); DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(on); row.Children.Add(del); row.Children.Add(edit);
            string val = m.ValueText();
            var txt = MateLine($"{m.Name}{(val.Length > 0 ? " = " + val : "")}\n     {a.Comp(m.CompA)?.Name} — {a.Comp(m.CompB)?.Name}", m);
            txt.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { EditMate(mate); e.Handled = true; return; }
                MateClicked?.Invoke(mate);
            };
            row.Children.Add(txt);
            matesNode.Items.Add(new TreeViewItem { Header = row });
        }
        if (a.Mates.Count == 0) matesNode.Items.Add(new TreeViewItem { Header = new TextBlock { Text = "няма — MATE, FLUSH, CONCENTRIC, MDIST, MANGLE", Foreground = Brushes.Gray } });
        tree.Items.Add(matesNode);

        // ── Детайли ──
        var partsNode = new TreeViewItem { Header = Bold($"Детайли ({a.Parts.Count})"), IsExpanded = false };
        foreach (var p in a.Parts)
        {
            var part = p;
            var t = new TextBlock
            {
                Text = $"{p.Name} × {a.CopiesOf(p)}", ToolTip = $"{p.SourceText()}\nПромяната на детайла сменя всички копия.",
                Background = p == SelectedPart ? SelBrush : Brushes.Transparent,
            };
            t.MouseLeftButtonDown += (_, _) => PartClicked?.Invoke(part);
            partsNode.Items.Add(new TreeViewItem { Header = t });
        }
        tree.Items.Add(partsNode);
        if (a.SubAsms.Count > 0)
        {
            var nodesNode = new TreeViewItem { Header = Bold($"Възли ({a.SubAsms.Count})"), IsExpanded = false };
            foreach (var d in a.SubAsms)
                nodesNode.Items.Add(new TreeViewItem
                {
                    Header = new TextBlock
                    {
                        Text = $"▣ {d.Name} × {a.CopiesOf(d)}",
                        ToolTip = (d.Source == AsmDefSource.File ? "От файл " + d.FilePath : "Направен от компоненти (GROUPASM)") + $"\n{d.LeafCount()} детайла; промяната на възела сменя всички копия.",
                    },
                });
            tree.Items.Add(nodesNode);
        }

        host.Children.Add(tree);
        host.Children.Add(new TextBlock
        {
            Text = "Видимост · фиксиран компонент · преименуване/стойност · изтриване\nДвоен клик върху име/ограничение = редакция.\nВлачене: компонент върху ▣ възел = влиза в него; детайл от възела към празното = излиза.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
    }

    /// <summary>При редакция вътре във възел: жълт ред с името му и „Излез“.</summary>
    void AddEditHeader()
    {
        var exit = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { IconPath("Icon.Exit"), new TextBlock { Text = " Излез", VerticalAlignment = VerticalAlignment.Center } } },
            ToolTip = "Излез от възела (NODEEXIT) — обратно в сглобката, където възелът е едно цяло",
            Padding = new Thickness(4, 1, 4, 1), Background = Brushes.White, Cursor = Cursors.Hand, Focusable = false,
        };
        exit.Click += (_, _) => ExitClicked?.Invoke();
        DockPanel.SetDock(exit, Dock.Right);
        var dp = new DockPanel { Children = { exit, new TextBlock { Text = $"▣ Вътре във „{EditingName}“", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } };
        host.Children.Add(new Border { Child = dp, Background = EditBrush, Padding = new Thickness(6, 4, 4, 4), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(3) });
    }

    /// <summary>Разгънатите възли (пази се между опресняванията).</summary>
    readonly HashSet<string> expanded = new();

    /// <summary>Детайлите на възела (и вложените възли) под реда му — щракване избира възела.</summary>
    void AddInner(TreeViewItem parent, AsmDef node, AsmComponent top, int depth = 0)
    {
        var inner = node.Inner;
        foreach (var ic in inner.Components)
        {
            var sub = inner.SubOf(ic);
            var p = inner.PartOf(ic);
            var innerComp = ic;
            var line = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            line.Children.Add(new Rectangle { Width = 10, Height = 10, Fill = BrushOf(inner.ColorOf(ic)), RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new TextBlock
            {
                Text = (sub != null ? "▣ " : "") + ic.Name + (ic.Fixed ? "  📌" : ""), Foreground = ic.Visible ? Brushes.DimGray : Brushes.LightGray,
                ToolTip = (sub != null ? $"Вложен възел „{sub.Name}“ ({sub.LeafCount()} детайла)" : $"Детайл: {p?.Name} ({p?.SourceText()})\nЩракване = избира целия възел „{top.Name}“") +
                          (depth == 0 ? "\nВлачете навън (върху празното в дървото), за да излезе от възела" : ""),
            });
            if (depth == 0)
            {
                // само преките компоненти на възела: бутон и влачене навън
                var outBtn = SmallBtn("Icon.NodeOut", $"Извади „{ic.Name}“ от възела (NODEOUT) — остава на същото място в сглобката");
                outBtn.Click += (_, e) => { e.Handled = true; TakeOutClicked?.Invoke(top, innerComp); };
                line.Children.Add(outBtn);
                line.MouseLeftButtonDown += (_, e) => StartDrag($"o:{top.Id}:{innerComp.Id}", e);
            }
            var it = new TreeViewItem { Header = line };
            it.Selected += (_, e) => { e.Handled = true; ComponentClicked?.Invoke(top); };
            if (sub != null) AddInner(it, sub, top, depth + 1);
            parent.Items.Add(it);
        }
        if (inner.Mates.Count > 0)
        {
            int bad = inner.Mates.Count(m => m.Error.Length > 0);
            var mi = new TreeViewItem { Header = new TextBlock { Text = $"вътрешни ограничения: {inner.Mates.Count}" + (bad > 0 ? $" (неизпълнени {bad})" : ""), Foreground = bad > 0 ? ErrBrush : Brushes.Gray, FontStyle = FontStyles.Italic } };
            foreach (var m in inner.Mates)
                mi.Items.Add(new TreeViewItem { Header = MateLine($"{m.Name}: {inner.Comp(m.CompA)?.Name} — {inner.Comp(m.CompB)?.Name}", m) });
            parent.Items.Add(mi);
        }
    }

    static TextBlock Bold(string s, Brush? fg = null) => new() { Text = s, FontWeight = FontWeights.SemiBold, Foreground = fg ?? Brushes.Black };

    static StackPanel MateLine(string text, Mate m)
    {
        var foreground = m.Error.Length > 0 ? ErrBrush : m.Enabled ? Brushes.Black : Brushes.Gray;
        var icon = new Path
        {
            Data = (Geometry)Application.Current.FindResource(MateIconKey(m.Type)),
            Width = 14, Height = 14, Stretch = Stretch.Uniform, Fill = Brushes.Transparent,
            Stroke = foreground, StrokeThickness = 1.5, Margin = new Thickness(0, 2, 5, 0),
        };
        var label = new TextBlock
        {
            Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.Wrap, Foreground = foreground,
            ToolTip = m.Error.Length > 0 ? "Неизпълнено: " + m.Error : $"{Mate.TypeName(m.Type)} {m.ValueText()}\nДвоен клик = редакция",
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label } };
    }

    void Rename(AsmComponent c)
    {
        var s = askText("Преименуване", "Ново име на компонента:", c.Name);
        if (string.IsNullOrWhiteSpace(s) || s.Trim() == c.Name) return;
        Change(() => c.Name = s.Trim());
    }

    public void EditMate(Mate m)
    {
        if (!m.HasValue)
        {
            Change(() => m.Flip = !m.Flip);
            return;
        }
        string label = m.Type switch
        {
            MateType.Angle => "Ъгъл между лицата (°):",
            MateType.Distance => "Разстояние между лицата (мм):",
            _ => "Отстояние между лицата (мм):",
        };
        var v = askNumber(m.Name, label, m.Value);
        if (v is not double d) return;
        if (m.Type == MateType.Angle && (d < 0 || d > 180)) { MessageBox.Show("Ъгълът трябва да е от 0 до 180°.", m.Name); return; }
        Change(() => m.Value = d);
    }
}
