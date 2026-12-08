using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.17 — поставяне с щракване. Новият детайл (тяло, шаблон, стандартен детайл, компонент на сглобката)
/// виси полупрозрачен под курсора и ляга върху стената под него (оста — по нормалата); до кръгъл отвор се
/// привлича към центъра му (зелено), извън телата — на пода. Щракване = постави, число = завъртане около
/// нормалата, О = обърни, Enter = старото място (или край), Esc = отказ.
/// </summary>
public partial class MainWindow
{
    /// <summary>Какво се поставя и какво става при щракване.</summary>
    sealed class PlaceJob
    {
        public string What = "";
        /// <summary>В раздел „Сглобка“ (иначе — „3D Модел“).</summary>
        public bool InAsm;
        /// <summary>Мрежите на детайла в собствените му координати (с положението на всяко тяло в него).</summary>
        public List<(Mesh Mesh, Frame3D F)> Meshes = new();
        public PlaceSpec Spec, Flipped;
        /// <summary>След щракване — следващо копие (стандартни детайли, копия).</summary>
        public bool Repeat;
        /// <summary>Сглобка: стандартен детайл в отвор получава ограничения сам.</summary>
        public bool AutoMate;
        /// <summary>Поставя детайла; връща съобщението.</summary>
        public Func<Frame3D, PlaceTarget, string> Commit = null!;
        /// <summary>Enter преди първото щракване: старото място (null = само край).</summary>
        public Func<string>? Default;
        public string DefaultText = "край";
        public double Spin;
        public bool Flip;
        public int Count;
        public Frame3D? Pose;
        public PlaceTarget Target = PlaceTarget.None;
    }

    /// <summary>Мястото под курсора: в света, описание, и (в сглобката) компонентът с отвора и лицето в координатите на детайла му.</summary>
    sealed record PlaceTarget(Seat? World, string On, AsmComponent? Comp = null, GeomRef? Hole = null, GeomRef? Face = null)
    {
        public static readonly PlaceTarget None = new(null, "");
    }

    PlaceJob? place;
    readonly Dictionary<string, PartGeometry> placeGeom = new();

    static readonly Color PlaceColor = Color.FromRgb(37, 99, 235);
    static readonly Color PlaceHoleColor = Color.FromRgb(22, 163, 74);

    Orbit3DView PlaceView(PlaceJob j) => j.InAsm ? asmViewer : viewer;

    static List<(Mesh, Frame3D)> MeshesOf(IEnumerable<Solid3D> solids)
        => solids.Select(s => (s.BuildMesh(), Frame3D.From(s.GetTransform()))).ToList();

    static Rect3D BoundsOf(IEnumerable<Solid3D> solids)
    {
        var b = Rect3D.Empty;
        foreach (var s in solids) b.Union(MeshOps.Bounds(MeshOps.WorldTriangles(s, Frame3D.Identity)));
        return b;
    }

    void StartPlace(PlaceJob job)
    {
        EndPlace(null);
        if (!job.InAsm && sketch != null) { FeatMessage("Първо завършете скицата (FINISH / ✔) или я откажете (SKCANCEL / ✕)."); return; }
        if (job.InAsm)
        {
            CancelAsmTool();
            if (ExplodeSlider.Value > 0) ExplodeSlider.Value = 0;   // поставяме върху истинските положения
            ShowAssembly();
        }
        else
        {
            CancelPick();
            Tabs.SelectedIndex = 1;
        }
        place = job;
        var v = PlaceView(job);
        v.PlaceHover = PlaceHover;
        v.PlaceClick = PlaceClick;
        PlacePrompt();
        (job.InAsm ? (UIElement)AsmHost3D : View3DHost).Focus();
    }

    /// <summary>Край на поставянето (msg = съобщение в командния ред).</summary>
    void EndPlace(string? msg)
    {
        var j = place;
        if (j == null) return;
        place = null;
        var v = PlaceView(j);
        v.PlaceHover = null;
        v.PlaceClick = null;
        v.ClearGhost();
        if (msg == null) return;
        if (j.InAsm) AsmMessage(msg);
        else { featPrompt = null; FeatMessage(msg); }
    }

    void PlacePrompt()
    {
        var j = place;
        if (j == null) return;
        string where = j.Target.World == null ? "преместете мишката върху стена или пода" : j.Target.On;
        if (j.AutoMate && j.Target.Hole != null) where += " — съосност и прилягане се добавят сами";
        string s = $"{j.What}{(j.Count > 0 ? $" ({j.Count} поставени)" : "")} — {where}. Щракване = постави · число = завъртане (сега {Geo.F(j.Spin)}°) · О = обърни · Enter = {(j.Count == 0 ? j.DefaultText : "край")} · Esc = {(j.Count == 0 ? "отказ" : "край")}.";
        if (j.InAsm) AsmMessage(s);
        else FeatMessage(s);
    }

    // ───────────── Мишка ─────────────

    void PlaceHover(Point p)
    {
        var j = place;
        if (j == null) return;
        j.Target = j.InAsm ? AsmSeat(p) : ModelSeat(p);
        var v = PlaceView(j);
        if (j.Target.World is not Seat s)
        {
            j.Pose = null;
            v.ClearGhost();
            PlacePrompt();
            return;
        }
        var pose = Placement.Pose(s.P, s.N, j.Flip ? j.Flipped : j.Spec, j.Spin);
        j.Pose = pose;
        v.ShowGhost(j.Meshes.Select(m => (m.Mesh, pose.Compose(m.F))), s.Hole > 0 ? PlaceHoleColor : PlaceColor,
            s.Hole > 0 ? (s.P, s.N, s.Hole) : null);
        PlacePrompt();
    }

    void PlaceClick(Point p)
    {
        var j = place;
        if (j == null) return;
        PlaceHover(p);
        if (j.Pose is not Frame3D pose) { PlacePrompt(); return; }
        string msg;
        try { msg = j.Commit(pose, j.Target); }
        catch (Exception ex)
        {
            EndPlace("⚠ Детайлът не може да бъде поставен: " + ex.Message);
            return;
        }
        j.Count++;
        if (!j.Repeat) { EndPlace(msg); return; }
        // следващо копие: прегледът остава под курсора
        PlaceHover(p);
        string next = $"{msg} Следващо — щракнете; Enter/Esc = край.";
        if (j.InAsm) AsmMessage(next); else FeatMessage(next);
    }

    /// <summary>Мястото в „3D Модел“: стена на тяло (отвор → центърът му) или подът.</summary>
    PlaceTarget ModelSeat(Point p)
    {
        var (o, d) = viewer.Ray(p);
        if (viewer.HitFace(p) is FaceHit h)
        {
            var w = Frame3D.From(h.Solid.GetTransform());
            var g = LocalGeometry(h.Solid);
            double snap = 12 * viewer.MmPerPixel(h.World);
            var seat = Placement.Find(g, h.Tri, h.Local, snap, w.Inverse().Rotate(-d)) ?? new Seat(h.Local, h.Normal, 0, false);
            var ws = Placement.ToWorld(seat, w);
            return new PlaceTarget(ws, seat.Hole > 0
                ? $"в центъра на Ø{Geo.F(Math.Round(2 * seat.Hole, 2))} на „{h.Solid.Name}“"
                : $"върху „{h.Solid.Name}“ ({Geo.F(Math.Round(ws.P.X, 2))}, {Geo.F(Math.Round(ws.P.Y, 2))}, {Geo.F(Math.Round(ws.P.Z, 2))})");
        }
        var gs = Placement.Ground(o, d);
        return gs is Seat s ? new PlaceTarget(s, $"на пода ({Geo.F(s.P.X)}, {Geo.F(s.P.Y)})") : PlaceTarget.None;
    }

    /// <summary>Геометрията на тялото в собствените му координати (триъгълниците са в реда на мрежата — FaceHit.Tri съвпада).</summary>
    PartGeometry LocalGeometry(Solid3D s)
    {
        var key = s.GeometryKey();
        if (placeGeom.TryGetValue(key, out var g)) return g;
        if (placeGeom.Count > 16) placeGeom.Clear();
        var m = s.BuildMesh();
        var ix = m.TriangleIndices;
        var tris = new List<(Point3D, Point3D, Point3D)>();
        for (int i = 0; i + 2 < ix.Count; i += 3) tris.Add((m.Positions[ix[i]], m.Positions[ix[i + 1]], m.Positions[ix[i + 2]]));
        return placeGeom[key] = PartGeometry.FromTriangles(tris);
    }

    /// <summary>Мястото в сглобката: лице на компонент (с препратки за автоматичните ограничения) или подът.</summary>
    PlaceTarget AsmSeat(Point p)
    {
        var (o, d) = asmViewer.Ray(p);
        if (asmViewer.HitPart(p) is (AsmComponent c, int tri, Point3D q) && Asm.PartOf(c) is PartDef part)
        {
            var g = PartGeometry.Of(part);
            var w = asmViewer.World(c);
            double snap = 12 * asmViewer.MmPerPixel(w.Transform(q));
            var seat = Placement.Find(g, tri, q, snap, w.Inverse().Rotate(-d)) ?? new Seat(q, g.N[tri], 0, false);
            GeomRef? hole = seat.Hole > 0 ? new GeomRef { P = seat.P, N = seat.N, IsAxis = true, Radius = seat.Hole } : null;
            GeomRef? face = seat.Hole > 0 || PushPull.IsPlanar(g, tri) ? new GeomRef { P = seat.P, N = seat.N } : null;
            var ws = Placement.ToWorld(seat, w);
            return new PlaceTarget(ws, seat.Hole > 0
                ? $"в отвора Ø{Geo.F(Math.Round(2 * seat.Hole, 2))} на „{c.Name}“"
                : $"върху „{c.Name}“", c, hole, face);
        }
        var gs = Placement.Ground(o, d);
        return gs is Seat s ? new PlaceTarget(s, $"на пода ({Geo.F(s.P.X)}, {Geo.F(s.P.Y)})") : PlaceTarget.None;
    }

    // ───────────── Клавиатура ─────────────

    /// <summary>Текст от командния ред по време на поставяне: число = завъртане, О = обърни, празно = Enter. true = обработено.</summary>
    bool PlaceTyped(string s)
    {
        var j = place;
        if (j == null) return false;
        var u = s.Trim().ToUpperInvariant();
        if (u.Length == 0) { PlaceEnter(); return true; }
        if (u is "О" or "O" or "F" or "FLIP" or "ОБЪРНИ")
        {
            j.Flip = !j.Flip;
            RefreshGhost();
            return true;
        }
        if (Geo.TryNum(u, out var deg))
        {
            j.Spin = Math.IEEERemainder(deg, 360);
            RefreshGhost();
            return true;
        }
        // друга команда — поставянето приключва
        EndPlace(j.Count > 0 ? $"Поставени: {j.Count}." : "Поставянето е отказано.");
        return false;
    }

    void RefreshGhost()
    {
        var j = place;
        if (j == null) return;
        var v = PlaceView(j);
        if (j.Target.World is Seat s)
        {
            var pose = Placement.Pose(s.P, s.N, j.Flip ? j.Flipped : j.Spec, j.Spin);
            j.Pose = pose;
            v.ShowGhost(j.Meshes.Select(m => (m.Mesh, pose.Compose(m.F))), s.Hole > 0 ? PlaceHoleColor : PlaceColor, s.Hole > 0 ? (s.P, s.N, s.Hole) : null);
        }
        PlacePrompt();
    }

    void PlaceEnter()
    {
        var j = place;
        if (j == null) return;
        if (j.Count == 0 && j.Default != null)
        {
            EndPlace(null);
            var msg = j.Default();
            if (j.InAsm) AsmMessage(msg); else FeatMessage(msg);
            return;
        }
        EndPlace(j.Count > 0 ? $"Поставени: {j.Count}." : "Поставянето е отказано.");
    }

    void PlaceEscape()
    {
        var j = place;
        if (j == null) return;
        EndPlace(j.Count > 0 ? $"Поставени: {j.Count}." : "Поставянето е отказано — нищо не е добавено.");
    }

    // ───────────── 3D Модел ─────────────

    /// <summary>Уникално име на тяло (сглобката свързва телата по име).</summary>
    string UniqueSolidName(string name)
    {
        if (!doc.Solids.Any(s => s.Name == name)) return name;
        int n = 2;
        while (doc.Solids.Any(s => s.Name == $"{name} ({n})")) n++;
        return $"{name} ({n})";
    }

    /// <summary>Добавя готово тяло в „3D Модел“ на мястото pose (собственото му положение се запазва вътре в pose).</summary>
    void AddPlacedSolid(Solid3D s, Frame3D pose)
    {
        s.SetPose(pose.Compose(Frame3D.From(s.GetTransform())));
        undo.Push(doc);
        doc.Solids.Add(s);
        MarkDirty();
        viewer.Select(s);
    }

    /// <summary>Тяло от бутоните „Кутия“, „Цилиндър“… — с щракване (първото тяло: в началото).</summary>
    void PlaceNewSolid(Solid3D s)
    {
        s.Name = UniqueSolidName($"{s.Kind()} {doc.Solids.Count + 1}");
        if (doc.Solids.Count == 0) { AddSolid(s); return; }
        var b = BoundsOf(new[] { s });
        StartPlace(new PlaceJob
        {
            What = s.Name,
            Meshes = MeshesOf(new[] { s }),
            Spec = PlaceSpec.Bottom(b),
            Flipped = PlaceSpec.Top(b),
            Commit = (pose, t) => { AddPlacedSolid(s, pose); return $"„{s.Name}“ е поставено {t.On}."; },
            Default = () => { AddSolid(s); return $"„{s.Name}“ е в началото (0, 0, 0)."; },
            DefaultText = "в началото",
        });
    }

    /// <summary>DUPLICATE3D: копия на избраното тяло с щракване (Enter = до оригинала, +20 мм по X).</summary>
    void PlaceDuplicate(Solid3D src)
    {
        Solid3D Fresh()
        {
            var c = CadDocument.Clone<Solid3D>(src);
            if (c is FeaturePart fp) Templates.Relink(fp);   // копието не управлява капака/чертежа на оригинала
            c.Selected = false;
            c.X = c.Y = c.Z = 0; c.RotX = c.RotY = c.RotZ = 0;
            c.Name = UniqueSolidName(src.Name + " (копие)");
            return c;
        }
        var proto = Fresh();
        var b = BoundsOf(new[] { proto });
        StartPlace(new PlaceJob
        {
            What = $"Копие на „{src.Name}“",
            Meshes = MeshesOf(new[] { proto }),
            Spec = PlaceSpec.Bottom(b),
            Flipped = PlaceSpec.Top(b),
            Repeat = true,
            Commit = (pose, t) => { var c = Fresh(); AddPlacedSolid(c, pose); return $"„{c.Name}“ е поставено {t.On}."; },
            Default = () =>
            {
                var c = CadDocument.Clone<Solid3D>(src);
                if (c is FeaturePart fp) Templates.Relink(fp);
                c.Selected = false;
                c.X += 20;
                c.Name = UniqueSolidName(src.Name + " (копие)");
                undo.Push(doc);
                doc.Solids.Add(c);
                MarkDirty();
                viewer.Select(c);
                return $"„{c.Name}“ е до оригинала (+20 мм по X).";
            },
            DefaultText = "до оригинала",
        });
    }

    /// <summary>PART3D: стандартен детайл (болт, гайка, шайба, лагер) направо в 3D — болтът влиза в отвора.</summary>
    void Part3DCmd()
    {
        if (sketch != null) { FeatMessage("Първо завършете скицата (FINISH / ✔) или я откажете (SKCANCEL / ✕)."); return; }
        var dlg = new PartDialog { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        var spec = StdParts.PartSpec(dlg.Result);
        var name = dlg.Result.Name;
        var proto = spec == null ? null : StdParts.BuildSolid(spec, name);
        if (spec == null || proto == null) { MessageBox.Show(this, "Този детайл няма 3D модел.", "Стандартен детайл"); return; }
        var b = BoundsOf(new[] { proto });
        StartPlace(new PlaceJob
        {
            What = name,
            Meshes = MeshesOf(new[] { proto }),
            Spec = Placement.ForStandard(spec, b, false),
            Flipped = Placement.ForStandard(spec, b, true),
            Repeat = true,
            Commit = (pose, t) =>
            {
                var s = StdParts.BuildSolid(spec, name)!;
                s.Name = UniqueSolidName(name);
                AddPlacedSolid(s, pose);
                return $"„{s.Name}“ е поставен {t.On}.";
            },
        });
    }

    void Part3D_Click(object sender, RoutedEventArgs e) => Part3DCmd();

    // ───────────── Сглобка ─────────────

    /// <summary>Компонент с щракване; първият компонент (основата) отива направо в началото.</summary>
    void PlaceAsmPart(PartDef part, string what, Frame3D first, Func<Frame3D> defaultPose, string defaultText, bool repeat)
    {
        if (Asm.Components.Count == 0) { InsertInstance(part, first, what); return; }
        var b = BoundsOf(part.Solids);
        bool std = part.Source == PartSource.Standard && part.Spec.Length > 0;
        var spec = std ? Placement.ForStandard(part.Spec, b, false) : PlaceSpec.Bottom(b);
        var flipped = std ? Placement.ForStandard(part.Spec, b, true) : PlaceSpec.Top(b);
        PlaceJob? job = null;
        job = new PlaceJob
        {
            What = $"{what}: „{part.Name}“",
            InAsm = true,
            Meshes = MeshesOf(part.Solids),
            Spec = spec,
            Flipped = flipped,
            Repeat = repeat,
            AutoMate = std,
            Commit = (pose, t) => AsmPlaceCommit(part, pose, t, std ? (job!.Flip ? flipped : spec) : null),
            Default = () => { InsertInstance(part, defaultPose(), what); return asmPrompt; },
            DefaultText = defaultText,
        };
        StartPlace(job);
    }

    /// <summary>Поставя компонента; стандартен детайл в отвор получава „Съосност“ и „Лице към лице“ с компонента на отвора.</summary>
    string AsmPlaceCommit(PartDef part, Frame3D pose, PlaceTarget t, PlaceSpec? std)
    {
        undo.Push(doc);
        var c = Asm.AddInstance(part, pose);
        string extra = "";
        if (std is PlaceSpec sp && t.Comp != null && t.Hole != null && t.Face != null && Asm.Components.Contains(t.Comp))
        {
            var ms = Placement.SeatMates(Asm, t.Comp, t.Hole, t.Face, c, sp);
            extra = $" + „{ms[0].Name}“ и „{ms[1].Name}“ с „{t.Comp.Name}“";
        }
        asmViewer.Select(c);
        var msg = $"„{c.Name}“ е поставен {t.On}{extra}.";
        AsmChanged(true, msg);
        return msg;
    }
}
