using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>Етап 0.11 — TEMPLATE: готови шаблони за чести детайли (кутия/корпус, Г-скоба, фланец, профил).
/// 0.14: капак с фалц, който следва кутията; 2D чертежът се обновява при смяна на размерите; вал, втулка, ребро.</summary>
public partial class MainWindow
{
    void TemplateCmd()
    {
        if (sketch != null) { Canvas2D.ShowMessage("Първо завършете скицата (FINISH / ✔) или я откажете (SKCANCEL / ✕)."); return; }
        var dlg = new TemplateDialog { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is not TemplateFeature t) return;
        var lid = dlg.Lid;

        // едно действие = една стъпка в Отмени/Върни (2D и 3D заедно)
        undo.Push(doc);
        int n2d = 0;
        // връзките (2D чертеж ↔ шаблон, капак ↔ кутия) се създават преди чертежа и тялото
        t.Link ??= Templates.NewLink();
        if (t is BoxTemplate bl && lid != null) { lid.Link ??= Templates.NewLink(); lid.BoxLink = bl.Link; }
        if (dlg.Make2D)
        {
            var ents = t.Drawing();
            var lents = lid?.Drawing() ?? new List<Entity2D>();
            // вдясно от съществуващия чертеж, за да не се застъпва
            var b = Rect.Empty;
            foreach (var e in doc.Entities) b.Union(e.Bounds());
            var nb = Rect.Empty;
            foreach (var e in ents.Concat(lents)) nb.Union(e.Bounds());
            var shift = new Vector();
            if (!b.IsEmpty && !nb.IsEmpty) shift = new Vector(b.Right + Math.Max(30, nb.Width * 0.2) - nb.Left, b.Bottom - nb.Bottom);
            foreach (var e in doc.Entities) e.Selected = false;
            foreach (var e in ents.Concat(lents)) e.Selected = true;
            Templates.Place(doc, t, ents, shift);
            if (lid != null) Templates.Place(doc, lid, lents, shift);
            n2d = ents.Count + lents.Count;
            Canvas2D.InvalidateVisual();
        }

        FeaturePart? part = null;
        if (dlg.Make3D)
        {
            part = Templates.Part(t);
            var parts = new List<FeaturePart> { part };
            if (t is BoxTemplate box && lid != null) parts.Add(Templates.LidPart(box, lid));
            // до съществуващите тела по X
            double x = 0;
            foreach (var s in doc.Solids)
            {
                try
                {
                    var wb = s.GetTransform().ToWpf().TransformBounds(s.BuildMesh().ToWpf().Bounds);
                    if (!wb.IsEmpty) x = Math.Max(x, wb.X + wb.SizeX + 30);
                }
                catch { }
            }
            // по собствения габарит на детайла (фланецът е центриран в 0, кутията започва от 0)
            var own = PolyUtil.Bounds(part.Evaluate().Body);
            double dx = x - (own.IsEmpty ? 0 : own.X);
            foreach (var p in parts) { p.X = dx; doc.Solids.Add(p); }
            foreach (var s in doc.Solids) s.Selected = s == part;
            sel3D = part;
            selFeature = t;
            history.Selected = t;
        }
        MarkDirty();

        if (part != null)
        {
            Tabs.SelectedIndex = 1;
            SideTabs.SelectedItem = HistoryTab;
            viewer.Rebuild();
            viewer.Fit();
            history.Show(part);
            RefreshProps();
            FeatMessage($"Шаблон „{part.Name}“" + (lid != null ? (lid.Lip ? " + капак с фалц" : " + капак") : "") + (n2d > 0 ? $" и 2D чертеж ({n2d} обекта)" : "") +
                        ". Размерите се сменят в „Свойства“ (шаблонът е избран в „🌳 История“) — 2D чертежът" + (lid != null ? " и капакът се обновяват" : " се обновява") + " сам; после може ⇕ Издърпай, ◎ Отвор, ◸ Фаска…");
        }
        else
        {
            Tabs.SelectedIndex = 0;
            Canvas2D.ShowMessage($"Шаблон „{t.PartName()}“: начертани {n2d} обекта в 2D.");
        }
    }

    void Template_Click(object sender, RoutedEventArgs e) => TemplateCmd();

    /// <summary>След промяна на шаблон: 2D чертежът му и свързаните капаци (в същата стъпка на Отмени).</summary>
    void TemplateSync(TemplateFeature t)
    {
        int before = Templates.DrawingOf(doc, t).Count;
        var lids = Templates.Sync(doc, t);
        if (before > 0) Canvas2D.InvalidateVisual();
        if (lids.Count > 0) viewer.Rebuild();
    }
}
