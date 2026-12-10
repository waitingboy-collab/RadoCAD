using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RadoCAD.Views;

/// <summary>
/// Групиращ бутон на лентата: иконата на последно избраната команда (клик = пак нея) и малка стрелка,
/// която разгъва надолу списък със сродните команди (икона, име, кратка команда).
/// Командите се пишат в XAML като обикновени бутони с Click/Tag/ToolTip — обработчиците им не се сменят:
/// изборът от списъка вдига Click на същия бутон.
/// </summary>
[ContentProperty(nameof(Items))]
public class ToolFlyout : StackPanel
{
    /// <summary>Командите (бутони с Click, Tag, ToolTip „Име (КОМАНДА)“ и икона: Path или Geometry).</summary>
    public List<ButtonBase> Items { get; } = new();
    /// <summary>Името на групата (за подсказката на стрелката).</summary>
    public string Title { get; set; } = "";

    readonly Button main = new(), arrow = new();
    readonly Popup popup = new();
    readonly StackPanel list = new();
    readonly Path mainIcon = new();
    readonly Dictionary<ButtonBase, Button> rows = new();
    readonly Dictionary<ButtonBase, (Button Btn, Path Icon)> stars = new();

    /// <summary>0.48: дали командата е в „Любими“ и превключване — подават се от главния прозорец преди лентите.</summary>
    public static Func<ButtonBase, bool>? IsFavorite;
    public static Action<ButtonBase>? ToggleFavorite;
    static readonly Brush StarBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));

    static void UpdateStar(ButtonBase item, Button btn, Path icon)
    {
        bool on = IsFavorite?.Invoke(item) == true;
        icon.Fill = on ? StarBrush : Brushes.Transparent;
        btn.ToolTip = on ? "Махни от „Любими“" : "Добави в „Любими“ (лентата горе)";
    }

    /// <summary>Големият бутон на групата (за менюто с десен бутон).</summary>
    public Button MainButton => main;

    /// <summary>Командата на бутона (последно избраната).</summary>
    public ButtonBase? Current { get; private set; }

    public ToolFlyout() { Orientation = Orientation.Horizontal; }

    static object? Res(string key) => Application.Current?.TryFindResource(key);

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        if (Res("BarButton") is Style bs) main.Style = bs;
        if (Res("BarArrow") is Style asty) arrow.Style = asty;
        if (Res("BarIcon") is Style ist) mainIcon.Style = ist;
        main.Content = mainIcon;
        main.Click += (_, _) => Run(Current);
        arrow.Content = new Path { Data = Geometry.Parse("M0,0 L7,0 L3.5,4 Z"), Fill = Brushes.Gray, Width = 7, Height = 4, Stretch = Stretch.Fill };
        arrow.ToolTip = $"{Title}: още команди";
        AutomationProperties.SetName(arrow, Title + " ▾");
        arrow.Click += (_, _) => { popup.IsOpen = !popup.IsOpen; };
        Children.Add(main);
        Children.Add(arrow);

        foreach (var item in Items)
        {
            var (name, cmd) = Split(TipOf(item));
            var row = new Button { Tag = item, ToolTip = TipOf(item) };
            if (Res("FlyoutItem") is Style fs) row.Style = fs;
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new Path { Data = GeometryOf(item) };
            if (Res("BarIcon") is Style fi) icon.Style = fi;
            icon.Margin = new Thickness(0, 0, 8, 0);
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, MinWidth = 150 });
            if (cmd.Length > 0)
                sp.Children.Add(new TextBlock { Text = cmd, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush?)Res("CadTextSecondaryBrush") ?? Brushes.Gray, FontSize = 11, Margin = new Thickness(12, 0, 0, 0), MinWidth = 70 });
            if (ToggleFavorite != null)
            {
                // 0.48: звездичка — добави/махни от лентата „Любими“, без да се пуска командата и без да се затваря списъкът
                var starPath = new Path { Data = Res("Icon.Star") as Geometry, Width = 14, Height = 14, Stretch = Stretch.Uniform, StrokeThickness = 1.3, Stroke = StarBrush };
                var star = new Button { Content = starPath, Padding = new Thickness(3), Margin = new Thickness(8, 0, 0, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
                AutomationProperties.SetName(star, name + " — Любими");
                var it = item;
                star.Click += (_, e) => { e.Handled = true; ToggleFavorite(it); UpdateStar(it, star, starPath); };
                stars[item] = (star, starPath);
                sp.Children.Add(star);
            }
            row.Content = sp;
            AutomationProperties.SetName(row, name);
            row.Click += (_, _) => { popup.IsOpen = false; SetCurrent(item); Run(item); };
            rows[item] = row;
            list.Children.Add(row);
        }
        popup.Child = new Border
        {
            Background = (Brush?)Res("CadSurfaceBrush") ?? Brushes.White,
            BorderBrush = (Brush?)Res("CadBorderBrush") ?? Brushes.LightGray,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(3),
            Child = list,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Opacity = 0.18 },
        };
        popup.PlacementTarget = this;
        popup.Placement = PlacementMode.Bottom;
        popup.StaysOpen = false;
        popup.AllowsTransparency = true;
        popup.Opened += (_, _) => { foreach (var (it, s) in stars) UpdateStar(it, s.Btn, s.Icon); };
        Children.Add(popup);
        SetCurrent(Items.FirstOrDefault());
    }

    /// <summary>Отваря/затваря списъка (за командата от клавиатурата и за проверката на лентата).</summary>
    public bool IsOpen { get => popup.IsOpen; set => popup.IsOpen = value; }

    public void SetCurrent(ButtonBase? item)
    {
        if (item == null) return;
        Current = item;
        mainIcon.Data = GeometryOf(item);
        main.ToolTip = TipOf(item) + $"\n▾ {Title}: още команди";
        AutomationProperties.SetName(main, Split(TipOf(item)).Name);
    }

    /// <summary>Вдига Click на бутона на командата — изпълнява се неговият обработчик (sender = бутонът).</summary>
    static void Run(ButtonBase? item) => item?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, item));

    /// <summary>Отбелязва активния инструмент: ако е в групата, става текущ и бутонът се оцветява.</summary>
    public void Highlight(Func<ButtonBase, bool> active, Brush back, Brush fore)
    {
        var hit = Items.FirstOrDefault(active);
        if (hit != null) SetCurrent(hit);
        foreach (var (item, row) in rows)
        {
            if (item == hit) { row.Background = back; row.Foreground = fore; }
            else { row.ClearValue(BackgroundProperty); row.ClearValue(Control.ForegroundProperty); }
        }
        if (hit != null) { main.Background = back; main.Foreground = fore; }
        else { main.ClearValue(BackgroundProperty); main.ClearValue(Control.ForegroundProperty); }
    }

    static string TipOf(ButtonBase b) => b.ToolTip as string ?? AutomationProperties.GetName(b) ?? "";

    static Geometry? GeometryOf(ButtonBase b) => b.Content switch
    {
        Geometry g => g,
        Path p => p.Data,
        Panel sp => sp.Children.OfType<Path>().FirstOrDefault()?.Data,
        _ => null,
    };

    static readonly Regex TipRx = new(@"^\s*(?<n>[^(—]+?)\s*\((?<c>[^)]*)\)", RegexOptions.Compiled);

    /// <summary>„Линия (L)“ → („Линия“, „L“); „Екструдирай (EXT) — …“ → („Екструдирай“, „EXT“).</summary>
    public static (string Name, string Cmd) Split(string tip)
    {
        var m = TipRx.Match(tip);
        if (m.Success) return (m.Groups["n"].Value.Trim(), m.Groups["c"].Value.Trim());
        int i = tip.IndexOf(" — ", StringComparison.Ordinal);
        return ((i > 0 ? tip[..i] : tip).Trim(), "");
    }
}
