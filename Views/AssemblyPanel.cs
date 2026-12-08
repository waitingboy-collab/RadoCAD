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

    public Mate? SelectedMate { get; set; }
    public PartDef? SelectedPart { get; set; }

    public AssemblyPanel(StackPanel host, Func<Assembly> asm, Action before, Action after,
        Func<string, string, string, string?> askText, Func<string, string, double, double?> askNumber)
    {
        this.host = host; this.asm = asm; this.before = before; this.after = after; this.askText = askText; this.askNumber = askNumber;
    }

    static Brush BrushOf(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { return Brushes.SteelBlue; }
    }

    void Change(Action a) { before(); a(); after(); }

    static readonly Brush SelBrush = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE));
    static readonly Brush ErrBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));

    static Button SmallBtn(string text, string tip) => new()
    {
        Content = text, ToolTip = tip, Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(2, 0, 0, 0),
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Cursor = Cursors.Hand,
    };

    public static string Icon(MateType t) => t switch
    {
        MateType.Mate => "⫴", MateType.Flush => "▭", MateType.Concentric => "◎", MateType.Distance => "↔", _ => "∠",
    };

    public void Refresh()
    {
        var a = asm();
        host.Children.Clear();
        if (a.Components.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Text = "Сглобката е празна.\n\nВмъкнете компоненти от раздел „Сглобка“:\n• ＋ Тяло от 3D (ASMBODY)\n• ⚙ Стандартен детайл (ASMPART)\n• 📂 Детайл от файл… (ASMFILE)\n\nПървият компонент е фиксиран; останалите се поставят с ограничения (MATE, FLUSH, CONCENTRIC, MDIST, MANGLE) или се местят със стрелките.",
                Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        var tree = new TreeView { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);

        // ── Компоненти ──
        var compsNode = new TreeViewItem { Header = Bold($"Компоненти ({a.Components.Count})"), IsExpanded = true };
        foreach (var c in a.Components)
        {
            var comp = c;
            var row = new DockPanel { LastChildFill = true, Width = 196, Background = c.Selected ? SelBrush : Brushes.Transparent };
            var vis = new CheckBox { IsChecked = c.Visible, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Видим", Margin = new Thickness(0, 0, 3, 0) };
            vis.Click += (_, _) => Change(() => comp.Visible = vis.IsChecked == true);
            var fix = new ToggleButton
            {
                Content = c.Fixed ? "📌" : "📍", IsChecked = c.Fixed, Padding = new Thickness(1, 0, 1, 0), Margin = new Thickness(0, 0, 3, 0),
                ToolTip = c.Fixed ? "Фиксиран — не се мести (щракнете за освобождаване)" : "Свободен — щракнете, за да го фиксирате (FIX)",
                Focusable = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Opacity = c.Fixed ? 1 : 0.45,
            };
            fix.Click += (_, _) => Change(() => comp.Fixed = fix.IsChecked == true);
            var sw = new Rectangle { Width = 12, Height = 12, Fill = BrushOf(a.ColorOf(c)), RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            var ren = SmallBtn("✎", "Преименувай");
            ren.Click += (_, _) => Rename(comp);
            var del = SmallBtn("✕", "Изтрий компонента и ограниченията му");
            del.Click += (_, _) =>
            {
                int n = a.Mates.Count(m => m.CompA == comp.Id || m.CompB == comp.Id);
                if (n > 0 && MessageBox.Show($"Да изтрия ли „{comp.Name}“ и ограниченията му ({n})?", "Сглобка", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                Change(() => a.Remove(comp));
            };
            DockPanel.SetDock(vis, Dock.Left); DockPanel.SetDock(fix, Dock.Left); DockPanel.SetDock(sw, Dock.Left);
            DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(ren, Dock.Right);
            row.Children.Add(vis); row.Children.Add(fix); row.Children.Add(sw); row.Children.Add(del); row.Children.Add(ren);
            var name = new TextBlock
            {
                Text = c.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = c.Selected ? FontWeights.SemiBold : FontWeights.Normal, Foreground = c.Visible ? Brushes.Black : Brushes.Gray,
                ToolTip = $"{c.Name}\nДетайл: {a.PartOf(c)?.Name} ({a.PartOf(c)?.SourceText()})\nДвоен клик = преименуване",
            };
            name.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { Rename(comp); e.Handled = true; return; }
                ComponentClicked?.Invoke(comp);
            };
            row.Children.Add(name);
            var item = new TreeViewItem { Header = row, IsExpanded = false };
            foreach (var m in a.Mates.Where(m => m.CompA == c.Id || m.CompB == c.Id))
            {
                var other = a.Comp(m.CompA == c.Id ? m.CompB : m.CompA);
                var mi = new TreeViewItem { Header = MateLine($"{Icon(m.Type)} {m.Name} → {other?.Name}", m) };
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
            var edit = SmallBtn("✎", mate.HasValue ? "Смени стойността" : "Обърни посоката на осите");
            edit.Click += (_, _) => EditMate(mate);
            var del = SmallBtn("✕", "Изтрий ограничението");
            del.Click += (_, _) => Change(() => a.Mates.Remove(mate));
            DockPanel.SetDock(on, Dock.Left); DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(on); row.Children.Add(del); row.Children.Add(edit);
            string val = m.ValueText();
            var txt = MateLine($"{Icon(m.Type)} {m.Name}{(val.Length > 0 ? " = " + val : "")}\n     {a.Comp(m.CompA)?.Name} ↔ {a.Comp(m.CompB)?.Name}", m);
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

        host.Children.Add(tree);
        host.Children.Add(new TextBlock
        {
            Text = "👁 видим · 📌 фиксиран · ✎ преименувай/стойност · ✕ изтрий\nДвоен клик върху име/ограничение = редакция.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
    }

    static TextBlock Bold(string s, Brush? fg = null) => new() { Text = s, FontWeight = FontWeights.SemiBold, Foreground = fg ?? Brushes.Black };

    static TextBlock MateLine(string text, Mate m) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        Foreground = m.Error.Length > 0 ? ErrBrush : m.Enabled ? Brushes.Black : Brushes.Gray,
        ToolTip = m.Error.Length > 0 ? "Неизпълнено: " + m.Error : $"{Mate.TypeName(m.Type)} {m.ValueText()}\nДвоен клик = редакция",
    };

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
