using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using RadoCAD.Model;

namespace RadoCAD;

/// <summary>
/// Етап 0.44 — смяна на размер с двоен клик: водещите размери на избрания детайл (от операциите му) се
/// показват в оранжево върху модела; двоен клик → поле на място → Enter → детайлът се преизчислява.
/// В сглобката — същото, а детайлът в „3D Модел“, всичките му копия и ограниченията се обновяват.
/// </summary>
public partial class MainWindow
{
    bool driveDims = true;
    TextBox? dimEditor;
    readonly Dictionary<Solid3D, (string Key, List<DriveDim> Dims)> driveCache = new();
    static readonly Brush DriveBrush = new SolidColorBrush(Color.FromRgb(194, 65, 12));
    static readonly Brush DriveBack = new SolidColorBrush(Color.FromArgb(240, 255, 247, 237));
    static readonly Brush LockBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
    static readonly Brush LockBack = new SolidColorBrush(Color.FromArgb(235, 241, 245, 249));

    void InitDriveDims()
    {
        asmViewer.OverlayChanged += DrawAsmDims;
        asmViewer.SelectionChanged += _ => DrawAsmDims();
        AsmHost3D.SizeChanged += (_, _) => DrawAsmDims();
    }

    void DriveDims_Click(object sender, RoutedEventArgs e) => DriveDimsCmd((sender as ToggleButton)?.IsChecked == true);

    void DriveDimsCmd(bool? on = null)
    {
        driveDims = on ?? !driveDims;
        EditDimsBtn.IsChecked = AsmEditDimsBtn.IsChecked = driveDims;
        DrawDims3D();
        DrawAsmDims();
        string msg = driveDims
            ? "✎ Смени размер: изберете детайл — водещите му размери са в оранжево. Двоен клик върху размер → ново число → Enter (Esc = откажи, Ctrl+Z връща)."
            : "✎ Водещите размери са скрити (бутонът „Смени размер“ ги показва отново).";
        if (InAsm) AsmMessage(msg); else FeatMessage(msg);
    }

    List<DriveDim> DriveOf(Solid3D s)
    {
        string key = s.GeometryKey() + "|" + s.GetType().Name;
        if (driveCache.TryGetValue(s, out var c) && c.Key == key) return c.Dims;
        var d = DriveDims.Dims(s);
        if (driveCache.Count > 64) driveCache.Clear();
        driveCache[s] = (key, d);
        return d;
    }

    /// <summary>Чисти надписите, без полето за редакция (ако се пише в него).</summary>
    void ClearOverlay(Canvas cv)
    {
        for (int i = cv.Children.Count - 1; i >= 0; i--)
            if (cv.Children[i] != dimEditor) cv.Children.RemoveAt(i);
    }

    // ───────────── 3D Модел ─────────────

    /// <summary>Водещите размери на избрания детайл в „3D Модел“ (вика се от DrawDims3D).</summary>
    void DrawDriveModel()
    {
        if (!driveDims || sketch != null || Tabs.SelectedIndex != 1 || pick3D != Pick3D.None) return;
        if (sel3D is not Solid3D s || !doc.Solids.Contains(s) || doc.Solids.Count(x => x.Selected) > 1) return;
        var local = DriveOf(s);
        if (local.Count == 0) { DrawLock(Dims3DCanvas, s.Name, DriveDims.NotEditable(s)); return; }
        var world = Frame3D.From(s.GetTransform());
        for (int i = 0; i < local.Count; i++)
        {
            int k = i;
            DrawDrive(Dims3DCanvas, viewer.Project, Moved(local[i], world), tb => BeginDimEdit(Dims3DCanvas, tb, local[k], text => ApplyModelDim(s, k, text)));
        }
    }

    static DriveDim Moved(DriveDim d, Frame3D world)
    {
        var lines = d.Dim.Lines.Select(l => (world.Transform(l.A), world.Transform(l.B))).ToList();
        return new DriveDim
        {
            Feature = d.Feature, Target = d.Target, Prop = d.Prop, Scale = d.Scale, Label = d.Label, AllowNegative = d.AllowNegative, IsHole = d.IsHole,
            Dim = d.Dim with { Lines = lines, TextAt = world.Transform(d.Dim.TextAt) },
        };
    }

    void ApplyModelDim(Solid3D s, int index, string text)
    {
        // след отмяна/преизчисляване търсим размера наново (същият номер в същото тяло)
        var dims = DriveDims.Dims(s);
        if (index >= dims.Count) return;
        var d = dims[index];
        double before = d.Value;
        undo.Push(doc);
        var err = DriveDims.Apply(s, d, text);
        if (err != null)
        {
            undo.Drop();
            FeatMessage("⚠ " + err);
            DrawDims3D();
            return;
        }
        if (s is FeaturePart) FeatChanged(d.Feature);
        else
        {
            MarkDirty();
            viewer.Rebuild();
            history.Refresh();
            RefreshProps();
        }
        FeatMessage($"✎ {d.Label}: {Geo.F(Math.Round(before, 3))} → {Geo.F(Math.Round(DriveDims.Dims(s).ElementAtOrDefault(index)?.Value ?? before, 3))} мм. Ctrl+Z връща.");
        DrawDims3D();
    }

    // ───────────── Сглобка ─────────────

    /// <summary>Детайлът на компонента в „3D Модел“ (живо свързан) и преобразуването от неговите координати
    /// към сглобката; или причината, поради която не се сменя оттук.</summary>
    (Solid3D? Body, Frame3D World, string? Why) AsmBodyOf(AsmComponent c)
    {
        if (Asm.SubOf(c) is AsmDef node) return (null, Frame3D.Identity, $"„{c.Name}“ е възел (под-сглобка „{node.Name}“) — разгърнете го в дървото или сменете детайла в неговия файл.");
        var p = Asm.PartOf(c);
        if (p == null) return (null, Frame3D.Identity, null);
        if (p.Source == PartSource.Standard) return (null, Frame3D.Identity, $"„{p.Name}“ е стандартен детайл ({p.Spec}) — размерът се сменя от „Свойства“ (Спецификация).");
        if (p.Source != PartSource.Body || p.BodyNames.Count == 0) return (null, Frame3D.Identity, $"„{p.Name}“ е вмъкнат от файл — отворете файла му, за да смените размерите.");
        if (p.BodyNames.Count != 1 || p.Solids.Count != 1) return (null, Frame3D.Identity, $"„{p.Name}“ е от няколко тела — сменете размерите в „3D Модел“.");
        var src = doc.Solids.FirstOrDefault(s => s.Name == p.BodyNames[0]);
        if (src == null) return (null, Frame3D.Identity, $"Тялото „{p.BodyNames[0]}“ вече го няма в „3D Модел“.");
        return (src, asmViewer.World(c).Compose(Frame3D.From(p.Solids[0].GetTransform())), null);
    }

    void DrawAsmDims()
    {
        ClearOverlay(AsmDimsCanvas);
        if (!driveDims || !InAsm || asmViewer.SelectedAll.Count != 1 || asmViewer.Selected is not AsmComponent c) return;
        var (src, world, why) = AsmBodyOf(c);
        if (src == null) { if (why != null) DrawLock(AsmDimsCanvas, c.Name, why); return; }
        var local = DriveOf(src);
        if (local.Count == 0) { DrawLock(AsmDimsCanvas, c.Name, DriveDims.NotEditable(src)); return; }
        for (int i = 0; i < local.Count; i++)
        {
            int k = i;
            DrawDrive(AsmDimsCanvas, asmViewer.Project, Moved(local[i], world), tb => BeginDimEdit(AsmDimsCanvas, tb, local[k], text => ApplyAsmDim(c, k, text)));
        }
    }

    void ApplyAsmDim(AsmComponent c, int index, string text)
    {
        var (src, _, why) = AsmBodyOf(c);
        if (src == null) { AsmMessage("⚠ " + why); return; }
        var dims = DriveDims.Dims(src);
        if (index >= dims.Count) return;
        var d = dims[index];
        double before = d.Value;
        undo.Push(doc);
        var err = DriveDims.Apply(src, d, text);
        if (err != null)
        {
            undo.Drop();
            AsmMessage("⚠ " + err);
            DrawAsmDims();
            return;
        }
        if (src is FeaturePart fp)
        {
            fp.Evaluate();
            if (d.Feature is TemplateFeature tf) TemplateSync(tf);   // капакът на корпуса следва базата и в „3D Модел“
        }
        viewer.Rebuild();
        int n = Asm.SyncBodies(doc.Solids);
        int copies = Asm.Components.Count(x => x.PartId == c.PartId);
        AsmChanged(true, $"✎ {d.Label}: {Geo.F(Math.Round(before, 3))} → {Geo.F(Math.Round(DriveDims.Dims(src).ElementAtOrDefault(index)?.Value ?? before, 3))} мм" +
            (copies > 1 ? $" (копия: {copies})" : "") + (n > 1 ? $"; обновени детайли: {n}" : "") + ". Ctrl+Z връща.");
        DrawAsmDims();
    }

    // ───────────── Рисуване и поле за редакция ─────────────

    void DrawDrive(Canvas cv, Func<Point3D, Point?> project, DriveDim d, Action<TextBlock> edit)
    {
        foreach (var (a, b) in d.Dim.Lines)
        {
            if (project(a) is not Point pa || project(b) is not Point pb) continue;
            var ln = new Line { X1 = pa.X, Y1 = pa.Y, X2 = pb.X, Y2 = pb.Y, Stroke = DriveBrush, StrokeThickness = 1.4, IsHitTestVisible = false };
            if (d.Dim.IsPosition) ln.StrokeDashArray = new DoubleCollection { 3, 3 };
            cv.Children.Add(ln);
            if (d.Dim.IsDiameter && !d.Dim.IsPosition)
                cv.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = DriveBrush, Margin = new Thickness(pb.X - 2.5, pb.Y - 2.5, 0, 0), IsHitTestVisible = false });
        }
        if (project(d.Dim.TextAt) is not Point pt) return;
        var tb = new TextBlock
        {
            Text = d.Dim.Text, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = DriveBrush, Background = DriveBack,
            Padding = new Thickness(4, 1, 4, 1), Cursor = Cursors.Hand,
            ToolTip = d.Label + "\nДвоен клик → ново число → Enter (Esc = откажи)" + (d.IsHole ? "\nМоже и размер по ISO: M3 … M24" : ""),
        };
        tb.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;   // да не избира/върти изгледа под надписа
            if (e.ClickCount == 2) edit(tb);
        };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(tb, pt.X - tb.DesiredSize.Width / 2);
        Canvas.SetTop(tb, pt.Y - tb.DesiredSize.Height / 2);
        cv.Children.Add(tb);
    }

    static void DrawLock(Canvas cv, string name, string? why)
    {
        if (why == null) return;
        var tb = new TextBlock
        {
            Text = $"🔒 {name}: {why}", Foreground = LockBrush, Background = LockBack, Padding = new Thickness(6, 3, 6, 3),
            TextWrapping = TextWrapping.Wrap, MaxWidth = 460, IsHitTestVisible = false, FontSize = 12,
        };
        Canvas.SetLeft(tb, 8);
        Canvas.SetTop(tb, 8);
        cv.Children.Add(tb);
    }

    void BeginDimEdit(Canvas cv, TextBlock tb, DriveDim d, Action<string> commit)
    {
        EndDimEdit();
        var box = new TextBox
        {
            Text = d.EditText, MinWidth = 70, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = DriveBrush,
            BorderBrush = DriveBrush, BorderThickness = new Thickness(2), Padding = new Thickness(2, 0, 2, 0),
            ToolTip = d.Label + "\nEnter = приложи, Esc = откажи",
        };
        Canvas.SetLeft(box, Canvas.GetLeft(tb) - 4);
        Canvas.SetTop(box, Canvas.GetTop(tb) - 3);
        bool done = false;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (done) return;
                done = true;
                string text = box.Text;
                EndDimEdit();
                commit(text);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                done = true;
                EndDimEdit();
                if (InAsm) AsmMessage("Отказано — размерът не е сменен."); else FeatMessage("Отказано — размерът не е сменен.");
            }
        };
        box.LostKeyboardFocus += (_, _) => { if (!done) { done = true; EndDimEdit(); } };
        cv.Children.Add(box);
        dimEditor = box;
        string prompt = $"✎ {d.Label}: въведете новата стойност и натиснете Enter (Esc = откажи).";
        if (InAsm) AsmMessage(prompt); else FeatMessage(prompt);
        Dispatcher.BeginInvoke(() => { box.Focus(); Keyboard.Focus(box); box.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    void EndDimEdit()
    {
        if (dimEditor == null) return;
        var box = dimEditor;
        dimEditor = null;
        (box.Parent as Canvas)?.Children.Remove(box);
    }
}
