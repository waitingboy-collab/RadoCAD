using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.15 — лесен режим за цеха: прости размери върху детайла в 3D (DIMS3D),
/// технологична карта (CARD) и водач стъпка по стъпка (GUIDE).
/// </summary>
public partial class MainWindow
{
    bool dims3D;
    readonly Dictionary<Solid3D, (string Key, List<Dim3D> Dims)> dimsCache = new();
    static readonly Brush DimBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
    static readonly Brush PosBrush = new SolidColorBrush(Color.FromRgb(15, 118, 110));
    static readonly Brush DimBack = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));

    Guide? guide;
    int guideStep;
    readonly DispatcherTimer guideTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    void InitShop()
    {
        viewer.ViewChanged += DrawDims3D;
        InitDriveDims();
        View3DHost.SizeChanged += (_, _) => DrawDims3D();
        Tabs.SelectionChanged += (_, e) => { if (e.OriginalSource == Tabs) DrawDims3D(); };
        guideTimer.Tick += (_, _) => GuideTick();
    }

    // ───────────── Размери в 3D ─────────────

    void Dims3DCmd(bool? on = null)
    {
        dims3D = on ?? !dims3D;
        Dims3DBtn.IsChecked = dims3D;
        if (dims3D && sketch == null && Tabs.SelectedIndex != 1) Tabs.SelectedIndex = 1;   // при скица остава в 2D
        DrawDims3D();
        if (dims3D)
            FeatMessage(doc.Solids.Count == 0
                ? "📐 Размери: още няма детайл — започнете с „Кутия“ или „Шаблони“."
                : "📐 Размери: дължина × ширина × височина, диаметрите и (пунктир) разстоянията от ръбовете до отворите — на избрания детайл (без избор — на всички). Още веднъж = скрий.");
    }

    void Dims3D_Click(object sender, RoutedEventArgs e) => Dims3DCmd(Dims3DBtn.IsChecked == true);

    List<Dim3D> DimsOf(Solid3D s)
    {
        var t = s.GetTransform();
        string key = s.GeometryKey() + "|" + t.Key();
        if (dimsCache.TryGetValue(s, out var c) && c.Key == key) return c.Dims;
        List<Dim3D> d;
        try { d = ShopDims.For(s); }
        catch { d = new(); }
        if (dimsCache.Count > 64) dimsCache.Clear();
        dimsCache[s] = (key, d);
        return d;
    }

    void DrawDims3D()
    {
        ClearOverlay(Dims3DCanvas);
        if (Tabs.SelectedIndex != 1 || doc.Solids.Count == 0) return;
        DrawShopDims();
        DrawDriveModel();
    }

    /// <summary>DIMS3D: измерените размери (габарит, Ø, положения на отворите).</summary>
    void DrawShopDims()
    {
        if (!dims3D) return;
        var targets = doc.Solids.Where(s => s.Selected).ToList();
        if (targets.Count == 0) targets = doc.Solids.Take(8).ToList();
        foreach (var s in targets)
            foreach (var d in DimsOf(s))
            {
                foreach (var (a, b) in d.Lines)
                {
                    if (viewer.Project(a) is not Point pa || viewer.Project(b) is not Point pb) continue;
                    var ln = new Line { X1 = pa.X, Y1 = pa.Y, X2 = pb.X, Y2 = pb.Y, Stroke = d.IsPosition ? PosBrush : DimBrush, StrokeThickness = d.IsDiameter || d.IsPosition ? 1 : 1.3, IsHitTestVisible = false };
                    if (d.IsPosition) ln.StrokeDashArray = new DoubleCollection { 4, 3 };
                    Dims3DCanvas.Children.Add(ln);
                    if (!d.IsDiameter) continue;
                    Dims3DCanvas.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = DimBrush, Margin = new Thickness(pa.X - 2.5, pa.Y - 2.5, 0, 0), IsHitTestVisible = false });
                    Dims3DCanvas.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = DimBrush, Margin = new Thickness(pb.X - 2.5, pb.Y - 2.5, 0, 0), IsHitTestVisible = false });
                }
                if (viewer.Project(d.TextAt) is not Point pt) continue;
                var tb = new TextBlock
                {
                    Text = d.Text, FontSize = d.IsDiameter || d.IsPosition ? 12 : 14, FontWeight = FontWeights.SemiBold, Foreground = d.IsPosition ? PosBrush : DimBrush,
                    Background = DimBack, Padding = new Thickness(3, 0, 3, 0), IsHitTestVisible = false,
                };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(tb, pt.X - tb.DesiredSize.Width / 2);
                Canvas.SetTop(tb, pt.Y - tb.DesiredSize.Height / 2);
                Dims3DCanvas.Children.Add(tb);
            }
    }

    // ───────────── Технологична карта ─────────────

    void CardCmd()
    {
        var s = sel3D ?? (doc.Solids.Count == 1 ? doc.Solids[0] : null);
        if (s == null)
        {
            if (sketch == null && Tabs.SelectedIndex != 1) Tabs.SelectedIndex = 1;
            FeatMessage(doc.Solids.Count == 0
                ? "📋 Карта: още няма детайл — започнете с „Кутия“ или „Шаблони“."
                : "📋 Карта: щракнете детайла в 3D, после пак „Карта“.");
            return;
        }
        if (s is FeaturePart fp) fp.Evaluate();
        if (!RequireLicense("Технологична карта")) return;
        new TechCardWindow(s) { Owner = this }.ShowDialog();
    }

    void Card_Click(object sender, RoutedEventArgs e) => CardCmd();

    // ───────────── Водач стъпка по стъпка ─────────────

    void GuideCmd()
    {
        var names = Guides.All.Select(g => $"{g.Name} — {g.Goal}").ToArray();
        int i = FormDialog.Choose(this, "Стъпка по стъпка", "Какво искате да направите? Водачът показва всяка стъпка горе; „▶ Направи“ пуска командата.", names);
        if (i < 0) return;
        StartGuide(Guides.All[i]);
    }

    void StartGuide(Guide g)
    {
        guide = g;
        guideStep = Guides.NextUndone(g, doc, 0);
        ShowGuide();
        guideTimer.Start();
    }

    void ShowGuide()
    {
        if (guide is not Guide g) { GuideBar.Visibility = Visibility.Collapsed; guideTimer.Stop(); return; }
        GuideBar.Visibility = Visibility.Visible;
        int n = g.Steps.Count;
        if (guideStep >= n)
        {
            GuideTitle.Text = $"{g.Name}: готово!";
            GuideText.Text = "Всички стъпки са направени. Може да запишете файла (Ctrl+S) или да изберете друг водач от „Помощ“.";
            GuideDoBtn.Visibility = Visibility.Collapsed;
            GuideNextBtn.Visibility = Visibility.Collapsed;
            GuideBackBtn.IsEnabled = n > 0;
            return;
        }
        var st = g.Steps[guideStep];
        string dots = string.Concat(Enumerable.Range(0, n).Select(i => i < guideStep ? "●" : i == guideStep ? "◉" : "○"));
        GuideTitle.Text = $"{g.Name} — стъпка {guideStep + 1} от {n}: {st.Title}   {dots}";
        GuideText.Text = st.Text + (st.Done == null ? "  (после — „Напред“)" : "  (водачът продължава сам, когато е направено)");
        GuideDoBtn.Visibility = st.Command != null ? Visibility.Visible : Visibility.Collapsed;
        GuideNextBtn.Visibility = Visibility.Visible;
        GuideNextLabel.Text = guideStep == n - 1 ? "Край" : "Напред";
        GuideBackBtn.IsEnabled = guideStep > 0;
    }

    /// <summary>Проверка дали текущата стъпка е направена — тогава водачът минава напред сам.</summary>
    void GuideTick()
    {
        if (guide is not Guide g || guideStep >= g.Steps.Count) return;
        if (g.Steps[guideStep].Done is not { } done || !done(doc)) return;
        guideStep = Guides.NextUndone(g, doc, guideStep);
        ShowGuide();
    }

    void GuideDo_Click(object sender, RoutedEventArgs e)
    {
        if (guide is not Guide g || guideStep >= g.Steps.Count || g.Steps[guideStep].Command is not string cmd) return;
        if (pick3D != Pick3D.None) CancelPick();
        if (cmd == "DIMS3D") Dims3DCmd(true);   // от водача само включва (не скрива)
        else ExecuteCommand(cmd);
    }

    void GuideBack_Click(object sender, RoutedEventArgs e) { if (guideStep > 0) { guideStep--; ShowGuide(); } }
    void GuideNext_Click(object sender, RoutedEventArgs e) { if (guide != null) { guideStep = Math.Min(guideStep + 1, guide.Steps.Count); ShowGuide(); } }
    void GuideClose_Click(object sender, RoutedEventArgs e) { guide = null; ShowGuide(); }
    void Guide_Click(object sender, RoutedEventArgs e) => GuideCmd();
}
