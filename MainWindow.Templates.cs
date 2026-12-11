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
        InsertTemplate(t, dlg.Lid, dlg.Make2D, dlg.Make3D);
    }

    /// <summary>Вмъква шаблон: 2D чертеж и/или 3D детайл (поставяне с щракване); една стъпка в Отмени/Върни.</summary>
    void InsertTemplate(TemplateFeature t, LidTemplate? lid, bool make2D, bool make3D)
    {
        // връзките (2D чертеж ↔ шаблон, капак ↔ кутия) се създават преди чертежа и тялото
        t.Link ??= Templates.NewLink();
        if (t is BoxTemplate bl && lid != null) { lid.Link ??= Templates.NewLink(); lid.BoxLink = bl.Link; }
        var ents = make2D ? t.Drawing() : new List<Entity2D>();
        var lents = make2D ? lid?.Drawing() ?? new List<Entity2D>() : new List<Entity2D>();

        // 0.17: само 2D — чертежът следва мишката, щракване = долният ляв ъгъл; Enter = вдясно от чертежа
        if (!make3D)
        {
            var nb = Rect.Empty;
            foreach (var e in ents.Concat(lents)) nb.Union(e.Bounds());
            if (nb.IsEmpty) return;
            var preview = new GroupEntity { Name = $"Шаблон „{t.PartName()}“" };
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
                Canvas2D.ShowMessage($"Шаблон „{t.PartName()}“: начертани {ents.Count + lents.Count} обекта. Размерите се сменят в „Свойства“.");
            };
            Canvas2D.PendingDefault = AutoShift2D(nb) + new Vector(nb.Left, nb.Top);
            Canvas2D.SetTool(Tool.InsertPart);
            Canvas2D.Focus();
            return;
        }

        void Place2D(Vector shift)
        {
            foreach (var e in doc.Entities) e.Selected = false;
            foreach (var e in ents.Concat(lents)) e.Selected = true;
            Templates.Place(doc, t, ents, shift);
            if (lid != null) Templates.Place(doc, lid, lents, shift);
            Canvas2D.InvalidateVisual();
        }

        var part = Templates.Part(t);
        var parts = new List<FeaturePart> { part };
        if (t is BoxTemplate box && lid != null) parts.Add(Templates.LidPart(box, lid));
        int n2d = ents.Count + lents.Count;

        // едно действие = една стъпка в Отмени/Върни (2D и 3D заедно)
        string Finish(Frame3D pose)
        {
            undo.Push(doc);
            if (n2d > 0)
            {
                var nb = Rect.Empty;
                foreach (var e in ents.Concat(lents)) nb.Union(e.Bounds());
                // 2D — вдясно от съществуващия чертеж, за да не се застъпва
                Place2D(AutoShift2D(nb));
            }
            foreach (var p in parts)
            {
                p.SetPose(pose.Compose(Frame3D.From(p.GetTransform())));
                doc.Solids.Add(p);
            }
            foreach (var s in doc.Solids) s.Selected = s == part;
            sel3D = part;
            selFeature = t;
            history.Selected = t;
            MarkDirty();
            Tabs.SelectedIndex = 1;
            SideTabs.SelectedItem = HistoryTab;
            viewer.Rebuild();
            history.Show(part);
            RefreshProps();
            return $"Шаблон „{part.Name}“" + (lid != null ? (lid.Lip ? " + капак с фалц" : " + капак") : "") + (n2d > 0 ? $" и 2D чертеж ({n2d} обекта)" : "") +
                   ". Размерите се сменят в „Свойства“ (шаблонът е избран в „🌳 История“) — 2D чертежът" + (lid != null ? " и капакът се обновяват" : " се обновява") + " сам; после може ⇕ Издърпай, ◎ Отвор, ◸ Фаска…";
        }

        // по-старото място: до съществуващите тела по X (фланецът е центриран в 0, кутията започва от 0)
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
            var own = PolyUtil.Bounds(part.Evaluate().Body);
            return Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(x - (own.IsEmpty ? 0 : own.X), 0, 0));
        }

        // първото тяло — направо; иначе с щракване върху стена или пода
        if (doc.Solids.Count == 0)
        {
            FeatMessage(Finish(Frame3D.Identity));
            viewer.Fit();
            return;
        }
        var b = BoundsOf(parts);
        StartPlace(new PlaceJob
        {
            What = $"Шаблон „{part.Name}“",
            Meshes = MeshesOf(parts),
            Spec = PlaceSpec.Bottom(b),
            Flipped = PlaceSpec.Top(b),
            Commit = (pose, _) => Finish(pose),
            Default = () => Finish(Beside()),
            DefaultText = "до другите тела",
        });
    }

    /// <summary>Преместване на нов 2D чертеж с габарит nb: вдясно от съществуващия чертеж (дъната подравнени).</summary>
    Vector AutoShift2D(Rect nb)
    {
        var b = Rect.Empty;
        foreach (var e in doc.Entities) b.Union(e.Bounds());
        if (b.IsEmpty || nb.IsEmpty) return new Vector();
        return new Vector(b.Right + Math.Max(30, nb.Width * 0.2) - nb.Left, b.Bottom - nb.Bottom);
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
