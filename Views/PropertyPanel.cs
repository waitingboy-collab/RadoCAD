using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Генерира полета за редакция на свойствата на избран обект (чрез reflection).</summary>
public static class PropertyPanel
{
    public static void Show(StackPanel host, object? obj, string? message, IList<string> layers, Action before, Action after)
    {
        host.Children.Clear();
        if (obj == null)
        {
            host.Children.Add(new TextBlock { Text = message ?? "Няма избран обект.", Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
            return;
        }
        string kind = obj switch
        {
            Entity2D e => e.Kind(), Solid3D s => s.Kind(), Feature f => "Операция: " + f.Kind(),
            AsmComponent => "Компонент на сглобката", Mate m => "Ограничение: " + Mate.TypeName(m.Type), PartDef => "Детайл (общ за всички копия)",
            _ => obj.GetType().Name,
        };
        host.Children.Add(new TextBlock { Text = kind, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(37, 99, 235)), Margin = new Thickness(0, 0, 0, 6) });

        var props = obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<BrowsableAttribute>()?.Browsable != false)
            .Where(p => obj is not TemplateFeature tf || tf.Shows(p.Name))
            .OrderBy(p => p.DeclaringType == obj.GetType() ? 1 : 0);

        foreach (var p in props)
        {
            string label = p.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? p.Name;
            var t = p.PropertyType;
            if (t == typeof(Point))
            {
                var pt = (Point)p.GetValue(obj)!;
                AddRow(host, label + " X", Geo.F(pt.X), s => { if (Num(s, out var v)) { before(); var c = (Point)p.GetValue(obj)!; p.SetValue(obj, new Point(v, c.Y)); after(); } });
                AddRow(host, label + " Y", Geo.F(pt.Y), s => { if (Num(s, out var v)) { before(); var c = (Point)p.GetValue(obj)!; p.SetValue(obj, new Point(c.X, v)); after(); } });
            }
            else if (t == typeof(double))
            {
                AddRow(host, label, Geo.F((double)p.GetValue(obj)!), s => { if (Num(s, out var v)) { before(); p.SetValue(obj, v); after(); } });
            }
            else if (t == typeof(int))
            {
                AddRow(host, label, p.GetValue(obj)!.ToString()!, s => { if (int.TryParse(s, out var v)) { before(); p.SetValue(obj, v); after(); } });
            }
            else if (t == typeof(bool))
            {
                var cb = new CheckBox { Content = label, IsChecked = (bool)p.GetValue(obj)!, Margin = new Thickness(0, 4, 0, 4) };
                cb.Click += (_, _) => { before(); p.SetValue(obj, cb.IsChecked == true); after(); };
                host.Children.Add(cb);
            }
            else if (t.IsEnum)
            {
                host.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 1) });
                var values = Enum.GetValues(t).Cast<object>().ToList();
                string Name(object v) => t.GetField(v.ToString()!)?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? v.ToString()!;
                var combo = new ComboBox { ItemsSource = values.Select(Name).ToList(), SelectedIndex = values.IndexOf(p.GetValue(obj)!) };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex < 0) return;
                    var v = values[combo.SelectedIndex];
                    if (!Equals(v, p.GetValue(obj))) { before(); p.SetValue(obj, v); after(); }
                };
                host.Children.Add(combo);
            }
            else if (t == typeof(string) && p.Name == "Layer")
            {
                host.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 1) });
                var combo = new ComboBox { ItemsSource = layers, SelectedItem = p.GetValue(obj) };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is string s && s != (string?)p.GetValue(obj))
                    {
                        before();
                        p.SetValue(obj, s);
                        if (obj is GroupEntity g) foreach (var c in g.Children.Leaves()) c.Layer = s;
                        after();
                    }
                };
                host.Children.Add(combo);
            }
            else if (t == typeof(string))
            {
                AddRow(host, label, (string?)p.GetValue(obj) ?? "", s => { before(); p.SetValue(obj, s); after(); });
            }
        }

        if (obj is GroupEntity grp)
            host.Children.Add(new TextBlock { Text = $"Обекти в групата: {grp.Children.Leaves().Count()}\nСлой → всички обекти в групата. X = разбий.", Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (obj is PolylineEntity pl)
            host.Children.Add(new TextBlock { Text = $"Върхове: {pl.Points.Count}", Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0) });
        if (obj is LineEntity ln)
            host.Children.Add(new TextBlock { Text = $"Дължина: {Geo.F(Geo.Dist(ln.P1, ln.P2))}", Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0) });
        if (obj is MeshSolid ms)
            host.Children.Add(new TextBlock { Text = $"Триъгълници: {ms.TriangleCount}", Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0) });
        if (obj is EdgeFeature ef)
            host.Children.Add(new TextBlock { Text = "Ръбове: " + string.Join(", ", ef.Edges.Select(x => x.Text())), Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (obj is HoleFeature hf)
            host.Children.Add(new TextBlock { Text = $"Свредло Ø{Geo.F(hf.DrillD())}" + (hf.Type == HoleType.Counterbore ? $", зенкер Ø{Geo.F(HoleTable.Get(hf.Size).CbD)}×{Geo.F(HoleTable.Get(hf.Size).CbDepth)}" : hf.Type == HoleType.Countersink ? $", конус 90° Ø{Geo.F(HoleTable.Get(hf.Size).CsD)}" : hf.Type == HoleType.Tapped ? $", резба {hf.Size}×{Geo.F(HoleTable.Get(hf.Size).Pitch)}" : ""), Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (obj is DimBase dm)
            host.Children.Add(new TextBlock
            {
                Text = $"Измерено: {Geo.F(Math.Round(dm.Value(), 4))}\nТекст: {dm.Label()}" +
                       (dm.AssociationBroken ? "\n⚠ Асоциативната връзка е прекъсната." : ""),
                Foreground = dm.AssociationBroken ? Brushes.Firebrick : Brushes.Gray,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
    }

    static bool Num(string s, out double v) => Geo.TryNum(s.Replace(',', '.'), out v);

    static void AddRow(StackPanel host, string label, string value, Action<string> commit)
    {
        host.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 1) });
        var tb = new TextBox { Text = value, Padding = new Thickness(3, 2, 3, 2) };
        string original = value;
        void Commit()
        {
            if (tb.Text == original) return;
            original = tb.Text;
            commit(tb.Text);
        }
        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        host.Children.Add(tb);
    }
}
