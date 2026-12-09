using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>0.42 — CORPUS: корпус (кутия с капак) — два свързани детайла „Корпус-база“ и „Корпус-капак“,
/// по желание сглобени в „Сглобка“ (съосни колонки + лице върху ръба).</summary>
public partial class MainWindow
{
    void CorpusCmd()
    {
        if (sketch != null) { Canvas2D.ShowMessage("Първо завършете скицата (FINISH / ✔) или я откажете (SKCANCEL / ✕)."); return; }
        var dlg = new CorpusDialog { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is not CorpusTemplate t) return;

        var (bp, lp) = Corpus.Parts(t);
        var lt = (CorpusTemplate)lp.Features[0];
        // имената са и връзката на детайлите от „Сглобка“ с телата — трябва да са уникални
        bp.Name = UniqueSolidName(bp.Name);
        lp.Name = UniqueSolidName(lp.Name);
        var ents = dlg.Make2D ? t.Drawing() : new List<Entity2D>();
        var lents = dlg.Make2D ? lt.Drawing() : new List<Entity2D>();
        int n2d = ents.Count + lents.Count;

        void Place2D(Vector shift)
        {
            foreach (var e in doc.Entities) e.Selected = false;
            foreach (var e in ents.Concat(lents)) e.Selected = true;
            Templates.Place(doc, t, ents, shift);
            Templates.Place(doc, lt, lents, shift);
            Canvas2D.InvalidateVisual();
        }

        Rect Bounds2D()
        {
            var nb = Rect.Empty;
            foreach (var e in ents.Concat(lents)) nb.Union(e.Bounds());
            return nb;
        }

        // само 2D — чертежът следва мишката, щракване = долният ляв ъгъл
        if (!dlg.Make3D)
        {
            var nb = Bounds2D();
            if (nb.IsEmpty) return;
            var preview = new GroupEntity { Name = "Корпус" };
            foreach (var e in ents.Concat(lents))
            {
                var c = CadDocument.Clone(e);
                c.Translate(new Vector(-nb.Left, -nb.Top));
                preview.Children.Add(c);
            }
            Tabs.SelectedIndex = 0;
            Canvas2D.PendingPart = preview;
            Canvas2D.PendingPlace = v =>
            {
                undo.Push(doc);
                Place2D(v - new Vector(nb.Left, nb.Top));
                MarkDirty();
                Canvas2D.ShowMessage($"Корпус: начертани {n2d} обекта (база и капак). Размерите се сменят в „Свойства“.");
            };
            Canvas2D.PendingDefault = AutoShift2D(nb) + new Vector(nb.Left, nb.Top);
            Canvas2D.SetTool(Tool.InsertPart);
            Canvas2D.Focus();
            return;
        }

        var parts = new List<FeaturePart> { bp, lp };
        string Finish(Frame3D pose)
        {
            undo.Push(doc);
            if (n2d > 0) Place2D(AutoShift2D(Bounds2D()));
            foreach (var p in parts)
            {
                p.SetPose(pose.Compose(Frame3D.From(p.GetTransform())));
                doc.Solids.Add(p);
            }
            foreach (var s in doc.Solids) s.Selected = s == bp;
            sel3D = bp;
            selFeature = t;
            history.Selected = t;
            string asmText = "";
            if (dlg.Assemble)
            {
                var (cb, cl) = Corpus.Assemble(Asm, bp, lp);
                asmText = $" В „Сглобка“: „{cb.Name}“ + „{cl.Name}“ с {Asm.Mates.Count(m => m.CompA == cb.Id && m.CompB == cl.Id)} ограничения (капакът е върху базата).";
                AsmChanged(true);
            }
            MarkDirty();
            Tabs.SelectedIndex = 1;
            SideTabs.SelectedItem = HistoryTab;
            viewer.Rebuild();
            history.Show(bp);
            RefreshProps();
            return $"Корпус {Geo.F(t.L)}×{Geo.F(t.W)}×{Geo.F(t.H)}: „{bp.Name}“ и „{lp.Name}“" + (n2d > 0 ? $" + 2D чертеж ({n2d} обекта)" : "") +
                   (t.Bosses ? $"; винтове {t.ScrewName}×{Geo.F(t.ScrewLength())}" : "") + "." + asmText +
                   " Размерите се сменят в „Свойства“ (шаблонът в „🌳 История“) — другата част ги следва.";
        }

        Frame3D Beside()
        {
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
            return Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(x, 0, 0));
        }

        if (doc.Solids.Count == 0)
        {
            FeatMessage(Finish(Frame3D.Identity));
            viewer.Fit();
            return;
        }
        var b = BoundsOf(parts);
        StartPlace(new PlaceJob
        {
            What = "Корпус",
            Meshes = MeshesOf(parts),
            Spec = PlaceSpec.Bottom(b),
            Flipped = PlaceSpec.Top(b),
            Commit = (pose, _) => Finish(pose),
            Default = () => Finish(Beside()),
            DefaultText = "до другите тела",
        });
    }

    void Corpus_Click(object sender, RoutedEventArgs e) => CorpusCmd();
}
