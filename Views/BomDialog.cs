using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Спецификация: позиция, наименование, брой, материал. Печата се над щампата.</summary>
public class BomDialog : Window
{
    public class Row
    {
        public int Pos { get; set; }
        public string Name { get; set; } = "";
        public int Qty { get; set; } = 1;
        public string Material { get; set; } = "";
        public double Mass { get; set; }
    }

    readonly ObservableCollection<Row> rows = new();
    readonly DataGrid grid;
    readonly CadDocument doc;

    public List<BomItem> Result { get; } = new();

    public BomDialog(CadDocument doc)
    {
        this.doc = doc;
        AppWindowIcon.Apply(this);
        Title = "Спецификация";
        Width = 640; Height = 460; MinWidth = 480; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        foreach (var b in doc.Bom.OrderBy(b => b.Pos)) rows.Add(new Row { Pos = b.Pos, Name = b.Name, Qty = b.Qty, Material = b.Material, Mass = b.Mass });

        grid = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true,
            HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), Background = Brushes.White,
            RowHeaderWidth = 0, SelectionMode = DataGridSelectionMode.Extended,
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "Поз.", Binding = new System.Windows.Data.Binding(nameof(Row.Pos)), Width = 55 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Наименование", Binding = new System.Windows.Data.Binding(nameof(Row.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Брой", Binding = new System.Windows.Data.Binding(nameof(Row.Qty)), Width = 60 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Материал", Binding = new System.Windows.Data.Binding(nameof(Row.Material)), Width = 160 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Маса, кг", Binding = new System.Windows.Data.Binding(nameof(Row.Mass)), Width = 80 });

        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        Button Btn(string text, string tip, Action a)
        {
            var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0), Background = Brushes.White };
            b.Click += (_, _) => a();
            top.Children.Add(b);
            return b;
        }
        Btn("⟲ Попълни от балончетата", "Създава ред за всяко балонче (BALLOON); наименованието и бройката идват от детайла, към който сочи", FillFromBalloons);
        Btn("＋ Ред", "Нов ред", () => { rows.Add(new Row { Pos = rows.Count == 0 ? 1 : rows.Max(r => r.Pos) + 1 }); });
        Btn("✕ Изтрий реда", "Изтрива избраните редове", () =>
        {
            foreach (var r in grid.SelectedItems.OfType<Row>().ToList()) rows.Remove(r);
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var ok = new Button { Content = "OK", MinWidth = 80, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отказ", IsCancel = true, MinWidth = 80, Padding = new Thickness(10, 4, 10, 4) };
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var hint = new TextBlock
        {
            Text = "Спецификацията се печата над щампата (Ctrl+P → „Спецификация над щампата“). Заглавният ред е най-долу, позициите растат нагоре.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        };

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(hint);
        root.Children.Add(grid);
        Content = root;
    }

    /// <summary>Детайлът (група), към който сочи балончето: най-близката група до точката.</summary>
    public static GroupEntity? PartAt(CadDocument doc, BalloonEntity b)
    {
        double tol = Math.Max(2, b.TextHeight);
        return doc.Entities.OfType<GroupEntity>()
            .Select(g => (G: g, D: g.Distance(b.Target)))
            .Where(x => x.D <= tol).OrderBy(x => x.D).Select(x => x.G).FirstOrDefault();
    }

    /// <summary>Редовете на спецификацията от балончетата в чертежа (материалът се пази от старите редове).</summary>
    public static List<BomItem> FromBalloons(CadDocument doc, IEnumerable<BomItem> existing)
    {
        var old = existing.GroupBy(r => r.Pos).ToDictionary(g => g.Key, g => g.First());
        var res = new List<BomItem>();
        foreach (var b in doc.Entities.OfType<BalloonEntity>())
        {
            if (!int.TryParse(b.Number.Trim(), out int pos) || res.Any(r => r.Pos == pos)) continue;
            var part = PartAt(doc, b);
            old.TryGetValue(pos, out var o);
            string name = part?.Name ?? o?.Name ?? "";
            int qty = part != null ? doc.Entities.OfType<GroupEntity>().Count(g => g.Name == part.Name) : o?.Qty ?? 1;
            res.Add(new BomItem { Pos = pos, Name = name, Qty = Math.Max(1, qty), Material = o?.Material ?? "", Mass = o?.Mass ?? 0 });
        }
        // редове без балонче остават
        foreach (var o in existing) if (res.All(r => r.Pos != o.Pos)) res.Add(o);
        return res.OrderBy(r => r.Pos).ToList();
    }

    void FillFromBalloons()
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!doc.Entities.OfType<BalloonEntity>().Any())
        {
            MessageBox.Show(this, "В чертежа няма балончета. Поставете ги с „① Позиция“ (BALLOON).", Title);
            return;
        }
        var cur = rows.Select(r => new BomItem { Pos = r.Pos, Name = r.Name, Qty = r.Qty, Material = r.Material, Mass = r.Mass }).ToList();
        rows.Clear();
        foreach (var b in FromBalloons(doc, cur)) rows.Add(new Row { Pos = b.Pos, Name = b.Name, Qty = b.Qty, Material = b.Material, Mass = b.Mass });
    }

    void Accept()
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        var dup = rows.GroupBy(r => r.Pos).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) { MessageBox.Show(this, $"Позиция {dup.Key} се повтаря.", Title); return; }
        Result.AddRange(rows.Where(r => r.Pos > 0 || r.Name.Length > 0)
            .OrderBy(r => r.Pos).Select(r => new BomItem { Pos = r.Pos, Name = r.Name.Trim(), Qty = Math.Max(0, r.Qty), Material = r.Material.Trim(), Mass = Math.Max(0, r.Mass) }));
        DialogResult = true;
    }
}
