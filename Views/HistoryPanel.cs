using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// Дървото на операциите на детайла: включване/изключване, избор (свойствата се редактират
/// в „Свойства“), редакция на скица, изтриване. Операциите с грешка са в червено.
/// </summary>
public class HistoryPanel
{
    readonly StackPanel host;
    public FeaturePart? Part { get; private set; }
    public Feature? Selected { get; set; }

    public event Action<Feature>? Clicked;
    public event Action<Feature, bool>? Toggled;
    public event Action<Feature>? EditRequested;
    public event Action<Feature>? DeleteRequested;
    public event Action<Feature, int>? MoveRequested;

    static Path IconPath(string key, string style = "SmallIcon") => new()
    {
        Data = (Geometry)Application.Current.FindResource(key),
        Style = (Style)Application.Current.FindResource(style),
    };

    static string FeatureIconKey(Feature feature) => feature switch
    {
        SketchFeature => "Icon.Sketch",
        BaseFeature => "Icon.Box",
        ExtrudeFeature => "Icon.Extrude",
        RevolveFeature => "Icon.Revolve",
        HoleFeature => "Icon.Hole",
        FilletFeature => "Icon.Fillet",
        ChamferFeature => "Icon.Chamfer",
        LinearPatternFeature or CircularPatternFeature => "Icon.Array",
        MirrorFeature => "Icon.Mirror",
        SweepFeature => "Icon.Sweep",
        LoftFeature => "Icon.Loft",
        ShellFeature => "Icon.Shell",
        PushPullFeature => "Icon.Extrude",
        TemplateFeature => "Icon.Template",
        _ => "Icon.Gear",
    };

    static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(37, 99, 235));
    static readonly Brush Red = new SolidColorBrush(Color.FromRgb(220, 38, 38));
    static readonly Brush SelBg = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE));

    public HistoryPanel(StackPanel host) { this.host = host; }

    public void Show(FeaturePart? part)
    {
        Part = part;
        if (Selected != null && part?.Features.Contains(Selected) != true) Selected = null;
        Refresh();
    }

    public void Refresh()
    {
        host.Children.Clear();
        if (Part == null)
        {
            host.Children.Add(new TextBlock
            {
                Text = "Изберете детайл в раздел „3D Модел“.\n\nНов детайл: SKETCH (Скица) — скица върху равнина XY/XZ/YZ или стена, после екструдиране, изрязване или завъртане.\nВсяко тяло (кутия, цилиндър…) става детайл с история при първата операция върху него (отвор, фаска…).",
                Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        Part.Evaluate();
        int errors = Part.Features.Count(f => f.Error != null && !f.Suppressed);
        host.Children.Add(new TextBlock { Text = Part.Name, Style = (Style)Application.Current.FindResource("PanelTitle") });
        host.Children.Add(new TextBlock
        {
            Text = $"Операции: {Part.Features.Count}" + (errors > 0 ? $"   С грешка: {errors}" : ""),
            Foreground = errors > 0 ? Red : Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 0, 0, 6),
        });
        for (int i = 0; i < Part.Features.Count; i++) host.Children.Add(Row(Part.Features[i], i));
        host.Children.Add(new TextBlock
        {
            Text = "Клик: свойствата на операцията в „Свойства“ (дълбочина, диаметър…). ✎ при скица: редакция на скицата. Отметката изключва операцията временно.",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
    }

    FrameworkElement Row(Feature f, int index)
    {
        var bg = f == Selected ? SelBg : Brushes.Transparent;
        var border = new Border { Background = bg, CornerRadius = new CornerRadius(3), Padding = new Thickness(2), Margin = new Thickness(0, 1, 0, 1), Width = 196 };
        var dp = new DockPanel();
        var cb = new CheckBox { IsChecked = !f.Suppressed, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 4, 0), ToolTip = "Включена (махнете отметката, за да я изключите временно)" };
        cb.Click += (_, _) => Toggled?.Invoke(f, cb.IsChecked == true);
        DockPanel.SetDock(cb, Dock.Left);
        dp.Children.Add(cb);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        Button B(string icon, string tip, Action a)
        {
            var b = new Button { Content = IconPath(icon), ToolTip = tip, Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(1, 0, 0, 0), Background = Brushes.White, BorderBrush = Brushes.LightGray, FontSize = 11 };
            b.Click += (_, _) => a();
            btns.Children.Add(b);
            return b;
        }
        if (index > 0) B("Icon.MoveUp", "По-нагоре в историята", () => MoveRequested?.Invoke(f, -1));
        if (Part != null && index < Part.Features.Count - 1) B("Icon.MoveDown", "По-надолу в историята", () => MoveRequested?.Invoke(f, +1));
        B("Icon.Rename", f is SketchFeature ? "Редактирай скицата" : "Редактирай параметрите", () => EditRequested?.Invoke(f));
        B("Icon.Delete", "Изтрий операцията", () => DeleteRequested?.Invoke(f));
        DockPanel.SetDock(btns, Dock.Right);
        dp.Children.Add(btns);

        var sp = new StackPanel();
        var name = new TextBlock
        {
            Text = f.Name,
            Foreground = f.Suppressed ? Brushes.Gray : f.Error != null ? Red : Brushes.Black,
            FontWeight = f == Selected ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (f.Suppressed) name.TextDecorations = TextDecorations.Strikethrough;
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(IconPath(FeatureIconKey(f)));
        title.Children.Add(name);
        sp.Children.Add(title);
        var sum = f.Summary();
        if (sum != "") sp.Children.Add(new TextBlock { Text = sum, Foreground = Brushes.Gray, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        if (f.Error != null && !f.Suppressed)
            sp.Children.Add(new TextBlock { Text = "Грешка: " + f.Error, Foreground = Red, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        dp.Children.Add(sp);

        border.Child = dp;
        border.Cursor = Cursors.Hand;
        border.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && (FindParent<Button>(d) != null || FindParent<CheckBox>(d) != null)) return;
            Selected = f;
            Clicked?.Invoke(f);
            Refresh();
        };
        return border;
    }

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
