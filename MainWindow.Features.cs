using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.9 — сложни детайли: история на операциите, скици върху равнини и стени,
/// екструдиране/изрязване, завъртане, отвори, масиви, огледало, закръгления и фаски,
/// SWEEP, LOFT, SHELL, измерване, маса и център на тежестта.
/// </summary>
public partial class MainWindow
{
    enum Pick3D { None, SketchFace, Hole, Edges, Measure, Push, Thread, Rib }

    HistoryPanel history = null!;
    Pick3D pick3D;
    string? featPrompt;
    Solid3D? pickSolid;
    bool edgeRound;
    readonly List<HoleSpot> pendingSpots = new();
    readonly List<EdgeRef> pendingEdges = new();
    readonly List<FaceHit> measureHits = new();
    Feature? selFeature;
    SketchSession? sketch;
    (string Key, List<(Point3D, Point3D, Point3D)> Tris, List<Vector3D> Flat)? edgeCache;

    static readonly Color EdgeColor = Color.FromRgb(234, 88, 12);
    static readonly Color SpotColor = Color.FromRgb(220, 38, 38);

    /// <summary>Скица в процес на рисуване: отделен 2D документ със собствена отмяна.</summary>
    sealed class SketchSession
    {
        public FeaturePart Part = null!;
        /// <summary>Тяло (кутия, екструзия…), което става детайл с история при завършване.</summary>
        public Solid3D? Original;
        public bool NewPart;
        public SketchFeature Sketch = null!;
        /// <summary>Редакция на съществуваща скица (без въпрос за операция).</summary>
        public bool Existing;
        public CadDocument Doc = null!;
        public readonly UndoStack Undo = new();
    }

    FeaturePart? ActivePart => sel3D as FeaturePart;

    void InitFeatures()
    {
        history = new HistoryPanel(HistoryHost);
        history.Clicked += f =>
        {
            selFeature = f;
            if (Tabs.SelectedIndex != 1) Tabs.SelectedIndex = 1;
            RefreshProps();
            FeatMessage($"{f.Kind()} „{f.Name}“: параметрите са в раздел „Свойства“" + (f is SketchFeature ? "; ✎ = редакция на скицата." : "."));
        };
        history.Toggled += (f, on) =>
        {
            undo.Push(doc);
            f.Suppressed = !on;
            FeatChanged(f);
        };
        history.EditRequested += f =>
        {
            if (f is SketchFeature sk && ActivePart is FeaturePart p) { BeginSketch(p, sk, existing: true); return; }
            if (f is BaseFeature) { selFeature = f; SideTabs.SelectedIndex = 0; RefreshProps(); return; }
            if (ActivePart == null) return;
            var copy = CadDocument.Clone<Feature>(f);
            if (!EditFeatureDialog(copy, "Редакция: " + f.Name)) return;
            undo.Push(doc);
            int i = ActivePart.Features.IndexOf(f);
            if (i < 0) return;
            ActivePart.Features[i] = copy;
            selFeature = copy;
            history.Selected = copy;
            FeatChanged(copy);
        };
        history.DeleteRequested += DeleteFeature;
        history.MoveRequested += (f, d) =>
        {
            if (ActivePart is not FeaturePart p) return;
            int i = p.Features.IndexOf(f), j = i + d;
            if (i < 0 || j < 0 || j >= p.Features.Count) return;
            undo.Push(doc);
            (p.Features[i], p.Features[j]) = (p.Features[j], p.Features[i]);
            FeatChanged(f);
        };
        viewer.FacePicked += OnFacePicked3D;
        InitPushPull();
        history.Show(null);
    }

    /// <summary>Сменен е избраният 3D обект.</summary>
    void OnSel3D(Solid3D? s)
    {
        if (selFeature != null && (s is not FeaturePart fp || !fp.Features.Contains(selFeature))) selFeature = null;
        history.Selected = selFeature;
        history.Show(s as FeaturePart);
        DrawDims3D();
    }

    void FeatMessage(string text)
    {
        featPrompt = text;
        if (Tabs.SelectedIndex == 0) Canvas2D.ShowMessage(text);
        UpdateStatus();
    }

    void PushUndo()
    {
        if (sketch != null) sketch.Undo.Push(sketch.Doc);
        else undo.Push(doc);
    }

    /// <summary>След промяна на операция: преизчисляване, изглед, история, съобщение за грешка.</summary>
    void FeatChanged(Feature? f = null)
    {
        MarkDirty();
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            (ActivePart)?.Evaluate();
            if (f is TemplateFeature tf) TemplateSync(tf);
        }
        finally { Mouse.OverrideCursor = null; }
        viewer.Rebuild();
        history.Show(ActivePart);
        RefreshProps();
        if (f != null && f.Error != null && !f.Suppressed) FeatMessage($"⚠ {f.Name}: {f.Error}");
        else if (ActivePart is FeaturePart p && p.ErrorCount() is int n && n > 0) FeatMessage($"⚠ Операции с грешка: {n} — вижте раздел „🌳 История“.");
    }

    /// <summary>Превръща тялото в детайл с история (на същото място в списъка). Извиква се след undo.Push.</summary>
    FeaturePart EnsureFeaturePart(Solid3D s)
    {
        if (s is FeaturePart fp) return fp;
        var np = FeaturePart.FromSolid(s);
        int i = doc.Solids.IndexOf(s);
        if (i >= 0) doc.Solids[i] = np; else doc.Solids.Add(np);
        sel3D = np;
        return np;
    }

    void AddFeatures(FeaturePart p, params Feature[] fs)
    {
        foreach (var f in fs)
        {
            if (f.Name == "") f.Name = p.NextName(f.Kind());
            p.Features.Add(f);
        }
        foreach (var x in doc.Solids) x.Selected = x == p;
        sel3D = p;
        selFeature = fs[^1];
        history.Selected = selFeature;
        Tabs.SelectedIndex = 1;
        SideTabs.SelectedItem = HistoryTab;
        FeatChanged(fs[^1]);
        if (fs[^1].Error == null) FeatMessage($"Добавена операция: {fs[^1].Kind()} „{fs[^1].Name}“ ({fs[^1].Summary()}). Параметрите се сменят от „Свойства“ (Ctrl+Z = отмени).");
    }

    void DeleteFeature(Feature f)
    {
        if (ActivePart is not FeaturePart p || !p.Features.Contains(f)) return;
        var users = p.Features.Where(x => x != f && Uses(x, f)).ToList();
        if (users.Count > 0 && MessageBox.Show(this,
                $"„{f.Name}“ се ползва от: {string.Join(", ", users.Select(u => u.Name))}.\nДа я изтрия ли? Тези операции ще покажат грешка (може да ги изтриете или отмените с Ctrl+Z).",
                "Изтриване на операция", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        undo.Push(doc);
        p.Features.Remove(f);
        if (selFeature == f) selFeature = null;
        FeatChanged();
        FeatMessage($"Изтрита операция „{f.Name}“.");
    }

    static bool Uses(Feature user, Feature f) => user switch
    {
        ExtrudeFeature e => e.SketchId == f.Id,
        RevolveFeature r => r.SketchId == f.Id,
        SweepFeature s => s.PathSketchId == f.Id || s.ProfileSketchId == f.Id,
        LoftFeature l => l.SketchId1 == f.Id || l.SketchId2 == f.Id,
        PatternFeature pt => pt.TargetIds.Contains(f.Id),
        ShellFeature sh => sh.BaseId == f.Id,
        _ => false,
    };

    /// <summary>Диалог с основните параметри на операцията.</summary>
    bool EditFeatureDialog(Feature f, string title)
    {
        return f switch
        {
            ExtrudeFeature => FormDialog.Edit(this, title, f, "„Напред“: добавянето е по нормалата на скицата, изрязването — навътре в материала.",
                nameof(ExtrudeFeature.End), nameof(ExtrudeFeature.Side), nameof(ExtrudeFeature.Depth), nameof(ExtrudeFeature.Depth2)),
            RevolveFeature => FormDialog.Edit(this, title, f, "Ос: линия на слой „Оси“ в скицата; без такава линия — оста Y на скицата (x = 0).",
                nameof(RevolveFeature.Angle), nameof(RevolveFeature.Reverse), nameof(RevolveFeature.Segments)),
            HoleFeature hf => EditHoleSpec(hf, title),
            ThreadFeature => FormDialog.Edit(this, title, f, "Козметична резба ISO (метрична, едра стъпка): в отвор — свредлото е d − P; на вал — диаметърът е d.",
                nameof(ThreadFeature.Size), nameof(ThreadFeature.Type), nameof(ThreadFeature.Length)),
            RibFeature => FormDialog.Edit(this, title, f, "Триъгълно ребро в ъгъла; при няколко — равномерно по ръба.",
                nameof(RibFeature.Leg1), nameof(RibFeature.Leg2), nameof(RibFeature.Thickness), nameof(RibFeature.Count)),
            LinearPatternFeature => FormDialog.Edit(this, title, f, "Копията са по осите на детайла; стъпката може да е отрицателна.",
                nameof(LinearPatternFeature.Dir1), nameof(LinearPatternFeature.Count1), nameof(LinearPatternFeature.Spacing1),
                nameof(LinearPatternFeature.Dir2), nameof(LinearPatternFeature.Count2), nameof(LinearPatternFeature.Spacing2)),
            CircularPatternFeature => FormDialog.Edit(this, title, f, "Ос през центъра (в координатите на детайла).",
                nameof(CircularPatternFeature.Axis), nameof(CircularPatternFeature.CX), nameof(CircularPatternFeature.CY), nameof(CircularPatternFeature.CZ),
                nameof(CircularPatternFeature.Count), nameof(CircularPatternFeature.Angle)),
            MirrorFeature => FormDialog.Edit(this, title, f, null, nameof(MirrorFeature.Plane), nameof(MirrorFeature.Offset)),
            FilletFeature => FormDialog.Edit(this, title, f, null, nameof(FilletFeature.Radius)),
            ChamferFeature => FormDialog.Edit(this, title, f, null, nameof(ChamferFeature.Distance)),
            SweepFeature => FormDialog.Edit(this, title, f, "Без скица на профила: кръг (прът) или тръба с вътрешен диаметър.",
                nameof(SweepFeature.Cut), nameof(SweepFeature.Diameter), nameof(SweepFeature.InnerDiameter), nameof(SweepFeature.Segments)),
            LoftFeature => FormDialog.Edit(this, title, f, null, nameof(LoftFeature.Cut)),
            PushPullFeature { Surface: PushSurface.Cone } => FormDialog.Edit(this, title, f, "+ = стената навън по нормалата (конусът по-дебел, отворът/зенкерът по-тесен), − = навътре. Ъгълът на конуса остава.",
                nameof(PushPullFeature.Distance)),
            PushPullFeature { Surface: PushSurface.Cylinder } => FormDialog.Edit(this, title, f, "+ = стената навън (вал по-дебел, отвор по-тесен), − = навътре. Диаметърът се сменя с 2 × разстоянието.",
                nameof(PushPullFeature.Distance)),
            PushPullFeature => FormDialog.Edit(this, title, f, "+ = навън (добавя материал), − = навътре (изрязва). Правоъгълникът и кръгът са в координатите на стената. Наклон: + стеснява към края.",
                nameof(PushPullFeature.Distance), nameof(PushPullFeature.Draft), nameof(PushPullFeature.Region),
                nameof(PushPullFeature.X1), nameof(PushPullFeature.Y1), nameof(PushPullFeature.X2), nameof(PushPullFeature.Y2),
                nameof(PushPullFeature.CX), nameof(PushPullFeature.CY), nameof(PushPullFeature.CR)),
            TemplateFeature => FormDialog.Edit(this, title, f, "Размерите на шаблона; детайлът се преизчислява (и операциите след шаблона).",
                f.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                    .Where(p => p.CanWrite && p.GetCustomAttributes(typeof(System.ComponentModel.BrowsableAttribute), true)
                        .OfType<System.ComponentModel.BrowsableAttribute>().All(b => b.Browsable)).Where(p => ((TemplateFeature)f).Shows(p.Name)).Select(p => p.Name).ToArray()),
            ShellFeature => FormDialog.Edit(this, title, f, "„Горе“ е краят по посоката на екструдирането (за кутия/цилиндър: горната стена).",
                nameof(ShellFeature.Thickness), nameof(ShellFeature.Open)),
            SheetFeature sf => EditSheet(sf, title),
            BendFeature => FormDialog.Edit(this, title, f,
                "Координатите са на детайла. Линията на огъване е напреко на „дължината“, на даденото място; огъва се избраната част. " +
                "+ъгъл = към + по оста на дебелината, − = на другата страна. K = къде е слоят, който не се разтяга (0,5 = по средата; ламарина ≈ 0,33–0,45).",
                nameof(BendFeature.Along), nameof(BendFeature.Toward), nameof(BendFeature.At), nameof(BendFeature.Angle),
                nameof(BendFeature.Radius), nameof(BendFeature.K), nameof(BendFeature.Side)),
            SketchFeature => FormDialog.Edit(this, title, f, null, nameof(SketchFeature.Offset)),
            _ => FormDialog.Edit(this, title, f, null, nameof(Feature.Name)),
        };
    }

    // ───────────────────────── Скица ─────────────────────────

    /// <summary>SKETCH: скица върху работна равнина или стена на избрания детайл (или нов детайл).</summary>
    void SketchCmd(bool newPart = false)
    {
        if (sketch != null) { FeatMessage("Вече рисувате скица — ✔ Завърши или ✕ Откажи."); return; }
        var target = newPart ? null : sel3D;
        int c = FormDialog.Choose(this, "Скица", target == null
                ? "Нов детайл: изберете равнината на първата скица."
                : $"Скица в „{target.Name}“: изберете равнина.",
            "XY — хоризонтална (поглед отгоре)", "XZ — фронтална (поглед отпред)", "YZ — странична (поглед отдясно)", "Стена на детайла — щракнете я в 3D");
        if (c < 0) return;
        if (c == 3)
        {
            Tabs.SelectedIndex = 1;
            StartPick(Pick3D.SketchFace, target, "СКИЦА: щракнете равнинна стена на детайла (Esc = отказ).");
            return;
        }
        var kind = (SketchPlaneKind)c;
        string axis = kind switch { SketchPlaneKind.XY => "Z", SketchPlaneKind.XZ => "Y", _ => "X" };
        var v = ParamDialog.AskNumbers(this, "Скица — " + kind, ($"Отместване: {axis} = (мм)", 0));
        if (v == null) return;
        BeginSketch(target, new SketchFeature { Plane = kind, Offset = v[0] });
    }

    void BeginSketch(Solid3D? target, SketchFeature sk, bool existing = false)
    {
        CancelPick();
        var s = new SketchSession { Sketch = sk, Existing = existing };
        if (target is FeaturePart fp) s.Part = fp;
        else if (target != null) { s.Part = FeaturePart.FromSolid(target); s.Original = target; }
        else
        {
            int n = 1;
            while (doc.Solids.Any(x => x.Name == $"Детайл {n}")) n++;
            s.Part = new FeaturePart { Name = $"Детайл {n}" };
            s.NewPart = true;
        }
        var sd = new CadDocument { Layers = CadDocument.Clone(doc.Layers) };
        if (!sd.Layers.Any(l => l.Name == SketchFeature.SketchRefLayer))
            sd.Layers.Add(new Layer { Name = SketchFeature.SketchRefLayer, Color = "#9CA3AF", Thickness = 1, LineType = "solid", Locked = true });
        sd.Entities.AddRange(RefEntities(s.Part, sk, existing));
        sd.Entities.AddRange(sk.Entities.Select(e => CadDocument.Clone(e)));
        s.Doc = sd;
        sketch = s;

        Canvas2D.Cancel();
        Canvas2D.Doc = sd;
        if (Canvas2D.CurrentLayer == SketchFeature.SketchRefLayer || !sd.Layers.Any(l => l.Name == Canvas2D.CurrentLayer)) Canvas2D.CurrentLayer = sd.Layers[0].Name;
        SketchBar.Visibility = Visibility.Visible;
        ApplyEasyVisibility();
        string where = sk.Plane == SketchPlaneKind.Face ? "стена" : $"равнина {sk.Plane}" + (sk.Offset != 0 ? $", отместване {Geo.F(sk.Offset)}" : "");
        SketchBarText.Text = $"✏ СКИЦА ({where}) в „{s.Part.Name}“ — рисувайте с 2D инструментите и размерите. Сивите линии са ръбовете на детайла (за привличане). Ос за завъртане: линия на слой „Оси“.";
        Tabs.SelectedIndex = 0;
        Canvas2D.ZoomExtents();
        Canvas2D.InvalidateVisual();
        RefreshProps();
        Canvas2D.ShowMessage("СКИЦА: начертайте затворен контур (правоъгълник, окръжност, линии…). FINISH или ✔ = завърши, SKCANCEL или ✕ = откажи.");
        Canvas2D.Focus();
    }

    /// <summary>Ръбовете на детайла в равнината на скицата (сиви, заключени) и кръст в началото.</summary>
    List<Entity2D> RefEntities(FeaturePart part, SketchFeature sk, bool existing)
    {
        var res = new List<Entity2D>();
        string L = SketchFeature.SketchRefLayer;
        res.Add(new LineEntity { P1 = new Point(-5, 0), P2 = new Point(5, 0), Layer = L });
        res.Add(new LineEntity { P1 = new Point(0, -5), P2 = new Point(0, 5), Layer = L });
        if (part.Features.Count == 0) return res;
        Mesh mesh;
        if (existing)
        {
            // ръбовете на тялото преди скицата
            int i = part.Features.IndexOf(sk);
            var tmp = new FeaturePart { Features = part.Features.Take(Math.Max(0, i)).ToList() };
            if (tmp.Features.Count == 0) return res;
            mesh = tmp.BuildMesh();
        }
        else mesh = part.BuildMesh();
        var inv = sk.Frame().Inverse();
        var tris = new List<(Point A, Point B, Point C)>();
        var idx = mesh.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            var a = inv.Transform(mesh.Positions[idx[i]]); var b = inv.Transform(mesh.Positions[idx[i + 1]]); var c = inv.Transform(mesh.Positions[idx[i + 2]]);
            if (Math.Abs(a.Z) < 1e-3 && Math.Abs(b.Z) < 1e-3 && Math.Abs(c.Z) < 1e-3)
                tris.Add((new Point(a.X, a.Y), new Point(b.X, b.Y), new Point(c.X, c.Y)));
        }
        bool Inside(Point q) => tris.Any(t =>
        {
            double d1 = Geo.Cross(t.B - t.A, q - t.A), d2 = Geo.Cross(t.C - t.B, q - t.B), d3 = Geo.Cross(t.A - t.C, q - t.C);
            bool neg = d1 < -1e-9 || d2 < -1e-9 || d3 < -1e-9, pos = d1 > 1e-9 || d2 > 1e-9 || d3 > 1e-9;
            return !(neg && pos);
        });
        var seen = new HashSet<(long, long, long, long)>();
        foreach (var t in tris)
            foreach (var (p, q) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) })
            {
                var d = q - p;
                if (d.Length < 1e-6) continue;
                var nrm = new Vector(-d.Y, d.X) / d.Length * 0.02;
                var m = Geo.Mid(p, q);
                if (Inside(m + nrm) == Inside(m - nrm)) continue; // вътрешен ръб на триангулацията
                long R(double x) => (long)Math.Round(x * 1000);
                var key = R(p.X) < R(q.X) || R(p.X) == R(q.X) && R(p.Y) <= R(q.Y) ? (R(p.X), R(p.Y), R(q.X), R(q.Y)) : (R(q.X), R(q.Y), R(p.X), R(p.Y));
                if (seen.Add(key)) res.Add(new LineEntity { P1 = p, P2 = q, Layer = L });
                if (res.Count > 4000) return res;
            }
        return res;
    }

    void FinishSketch()
    {
        if (sketch is not SketchSession s) return;
        var ents = s.Doc.Entities.Where(e => e.Layer != SketchFeature.SketchRefLayer).Select(e => CadDocument.Clone(e)).ToList();
        foreach (var e in ents) e.Selected = false;
        var test = new SketchFeature { Entities = ents };
        var loops = test.Loops();
        var paths = test.Paths();

        if (s.Existing)
        {
            EndSketchMode();
            undo.Push(doc);
            s.Sketch.Entities = ents;
            Tabs.SelectedIndex = 1;
            FeatChanged(s.Sketch);
            FeatMessage($"Скицата „{s.Sketch.Name}“ е обновена — детайлът е преизчислен.");
            return;
        }
        if (loops.Count == 0 && paths.Count == 0)
        {
            MessageBox.Show(this, "Скицата е празна: начертайте затворен контур (правоъгълник, окръжност, затворена полилиния или свързани линии и дъги) или път за SWEEP.",
                "Скица", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var opts = new List<(string Text, Func<Feature?> Make)>();
        if (loops.Count > 0)
        {
            opts.Add(("⬆ Екструдирай (добави материал)", () => new ExtrudeFeature()));
            opts.Add(("⬇ Изрежи (джоб / отвор по контура)", () => new ExtrudeFeature { Cut = true }));
            opts.Add(("⟳ Завърти около ос", () => new RevolveFeature()));
            opts.Add(("⟲ Изрежи със завъртане (канал)", () => new RevolveFeature { Cut = true }));
        }
        if (paths.Count > 0) opts.Add(("〰 Изтегли по пътя (прът / тръба)", () => new SweepFeature()));
        opts.Add(("✏ Само скица (за LOFT / SWEEP по-късно)", () => null));
        int c = FormDialog.Choose(this, "Скицата е готова", $"Контури: {loops.Count}, пътища: {paths.Count}. Какво да направя с нея?", opts.Select(o => o.Text).ToArray());
        if (c < 0) { Canvas2D.ShowMessage("Продължете скицата (✕ Откажи = без промени)."); return; }
        var op = opts[c].Make();
        switch (op)
        {
            case ExtrudeFeature ex: ex.SketchId = s.Sketch.Id; break;
            case RevolveFeature rv: rv.SketchId = s.Sketch.Id; break;
            case SweepFeature sw: sw.PathSketchId = s.Sketch.Id; break;
        }
        if (op != null && !EditFeatureDialog(op, opts[c].Text.Substring(2))) { Canvas2D.ShowMessage("Продължете скицата (✕ Откажи = без промени)."); return; }

        EndSketchMode();
        undo.Push(doc);
        s.Sketch.Entities = ents;
        var part = s.Part;
        if (s.NewPart) doc.Solids.Add(part);
        else if (s.Original != null)
        {
            int i = doc.Solids.IndexOf(s.Original);
            if (i >= 0) doc.Solids[i] = part; else doc.Solids.Add(part);
        }
        bool first = s.NewPart;
        AddFeatures(part, op == null ? new Feature[] { s.Sketch } : new Feature[] { s.Sketch, op });
        if (first) viewer.Fit();
    }

    void CancelSketch()
    {
        if (sketch == null) return;
        EndSketchMode();
        Canvas2D.ShowMessage("Скицата е отказана — няма промени.");
    }

    void EndSketchMode()
    {
        sketch = null;
        Canvas2D.Cancel();
        Canvas2D.Doc = doc;
        SketchBar.Visibility = Visibility.Collapsed;
        ApplyEasyVisibility();
        Canvas2D.InvalidateVisual();
        RebuildLayers();
        RefreshProps();
    }

    void SketchFinish_Click(object sender, RoutedEventArgs e) => FinishSketch();
    void SketchCancel_Click(object sender, RoutedEventArgs e) => CancelSketch();

    // ───────────────────────── Щракане в 3D ─────────────────────────

    void StartPick(Pick3D mode, Solid3D? solid, string prompt)
    {
        CancelPick();
        if (sketch != null) { FeatMessage("Първо завършете или откажете скицата."); return; }
        pick3D = mode;
        pickSolid = solid;
        viewer.PickFaces = true;
        Tabs.SelectedIndex = 1;
        PickDoneBtn.Visibility = mode is Pick3D.Hole or Pick3D.Edges ? Visibility.Visible : Visibility.Collapsed;
        FeatMessage(prompt);
        View3DHost.Focus();
    }

    void CancelPick()
    {
        bool had = pick3D != Pick3D.None;
        pick3D = Pick3D.None;
        viewer.PickFaces = false;
        pickSolid = null;
        pendingSpots.Clear();
        pendingEdges.Clear();
        measureHits.Clear();
        viewer.Lines.Clear();
        viewer.Markers.Clear();
        PickDoneBtn.Visibility = Visibility.Collapsed;
        PushReset();
        if (had) { viewer.RebuildOverlay(); featPrompt = null; UpdateStatus(); }
    }

    static bool FlatAt(Solid3D s, int tri)
    {
        var m = s.BuildMesh();
        if (tri < 0 || tri * 3 + 2 >= m.TriangleIndices.Count) return false;
        int a = m.TriangleIndices[tri * 3], b = m.TriangleIndices[tri * 3 + 1], c = m.TriangleIndices[tri * 3 + 2];
        var n = Vector3D.CrossProduct(m.Positions[b] - m.Positions[a], m.Positions[c] - m.Positions[a]);
        if (n.LengthSquared < 1e-24) return false;
        n.Normalize();
        foreach (int k in new[] { a, b, c })
        {
            if (m.Normals.Count <= k) continue;
            var vn = m.Normals[k];
            if (vn.LengthSquared < 1e-18) continue;
            vn.Normalize();
            if (Vector3D.DotProduct(vn, n) < 0.9995) return false;
        }
        return true;
    }

    /// <summary>Точката върху стената, закръглена до 0.5 мм в координатите на стената.</summary>
    static Point3D SnapOnFace(Point3D p, Vector3D n)
    {
        var o = (Point3D)(n * Vector3D.DotProduct((Vector3D)p, n));
        var f = SketchFeature.OnFace(o, n).Frame();
        var q = f.Inverse().Transform(p);
        return f.Transform(new Point3D(Math.Round(q.X * 2) / 2, Math.Round(q.Y * 2) / 2, 0));
    }

    void OnFacePicked3D(FaceHit h)
    {
        switch (pick3D)
        {
            case Pick3D.SketchFace:
            {
                if (pickSolid != null && h.Solid != pickSolid) { FeatMessage($"Щракнете стена на „{pickSolid.Name}“ (или Esc)."); return; }
                if (!FlatAt(h.Solid, h.Tri)) { FeatMessage("Стената не е равнинна — изберете плоска стена."); return; }
                var n = h.Normal;
                var o = (Point3D)(n * Vector3D.DotProduct((Vector3D)h.Local, n)); // проекцията на началото на детайла
                var target = h.Solid;
                CancelPick();
                BeginSketch(target, SketchFeature.OnFace(o, n));
                break;
            }
            case Pick3D.Hole:
            {
                if (pickSolid != null && h.Solid != pickSolid) { FeatMessage($"Всички отвори от една операция са в „{pickSolid.Name}“."); return; }
                if (!FlatAt(h.Solid, h.Tri)) { FeatMessage("Отвор се поставя върху равнинна стена."); return; }
                pickSolid = h.Solid;
                var p = SnapOnFace(h.Local, h.Normal);
                pendingSpots.Add(new HoleSpot { P = p, N = h.Normal });
                viewer.Markers.Add((h.Solid, p, SpotColor));
                viewer.RebuildOverlay();
                // без Ctrl — диалогът веднага (подредба: щракнатото, 4 в ъглите, център); с Ctrl — още центрове, после Enter
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { FinishPick(); break; }
                FeatMessage($"ОТВОР: центрове: {pendingSpots.Count} (последен {Geo.F(p.X)}, {Geo.F(p.Y)}, {Geo.F(p.Z)}). Ctrl+щракване = още, Enter / ✔ Готово = диалогът.");
                break;
            }
            case Pick3D.Thread:
                ThreadPicked(h);
                break;
            case Pick3D.Rib:
                RibPicked(h);
                break;
            case Pick3D.Edges:
            {
                if (pickSolid != null && h.Solid != pickSolid) { FeatMessage($"Ръбовете от една операция са в „{pickSolid.Name}“."); return; }
                pickSolid = h.Solid;
                var mesh = h.Solid.BuildMesh();
                string key = h.Solid.GeometryKey();
                if (edgeCache?.Key != key)
                {
                    var (t, f) = EdgeTools.Analyze(mesh);
                    edgeCache = (key, t, f);
                }
                double tol = 10 * viewer.MmPerPixel(h.World);
                var e = EdgeTools.Pick(edgeCache!.Value.Tris, edgeCache.Value.Flat, h.Local, tol);
                if (e == null) { FeatMessage("Няма ръб близо до щракването — щракнете по-близо до ръба (прав ръб между две равнинни стени или кръгов ръб на отвор/цилиндър)."); return; }
                int i = pendingEdges.FindIndex(x => x.Same(e));
                if (i >= 0) pendingEdges.RemoveAt(i); else pendingEdges.Add(e);
                viewer.Lines.Clear();
                foreach (var x in pendingEdges) viewer.Lines.Add((h.Solid, x.Points(), EdgeColor));
                viewer.RebuildOverlay();
                FeatMessage($"{(edgeRound ? "ЗАКРЪГЛЕНИЕ" : "ФАСКА")}: избрани ръбове: {pendingEdges.Count} ({e.Text()} {(i >= 0 ? "махнат" : "добавен")}). Още щраквания или Enter / ✔ Готово.");
                break;
            }
            case Pick3D.Measure:
                MeasurePick(h);
                break;
            case Pick3D.Push:
                PushFacePicked(h);
                break;
        }
    }

    void FinishPick()
    {
        switch (pick3D)
        {
            case Pick3D.Hole when pendingSpots.Count > 0 && pickSolid != null:
            {
                var solid = pickSolid;
                var hf = HoleWizardDialog(solid, pendingSpots.ToList());
                if (hf == null) { CancelPick(); FeatMessage("Отказано — отвор не е добавен."); return; }
                CancelPick();
                undo.Push(doc);
                AddFeatures(EnsureFeaturePart(solid), hf);
                break;
            }
            case Pick3D.Edges when pendingEdges.Count > 0 && pickSolid != null:
            {
                EdgeFeature ef = edgeRound ? new FilletFeature() : new ChamferFeature();
                ef.Edges = pendingEdges.ToList();
                var solid = pickSolid;
                if (!EditFeatureDialog(ef, $"{ef.Kind()} ({ef.Edges.Count} ръба)")) return;
                CancelPick();
                undo.Push(doc);
                AddFeatures(EnsureFeaturePart(solid), ef);
                break;
            }
            case Pick3D.Push:
                if (push != null && pushStage == PushStage.Drag) PushCommit(push.D);
                else if (push != null && pushStage == PushStage.Corner2 && PushPolyBtn.IsChecked == true) PushPolyClose();
                else FeatMessage("ИЗДЪРПАЙ: първо щракнете плоска стена (Esc = отказ).");
                break;
            case Pick3D.None:
                break;
            default:
                CancelPick();
                break;
        }
    }

    void PickDone_Click(object sender, RoutedEventArgs e) => FinishPick();

    // ───────────────────────── Команди ─────────────────────────

    Solid3D? TargetSolid(string what)
    {
        var s = sel3D ?? (doc.Solids.Count == 1 ? doc.Solids[0] : null);
        if (s == null) FeatMessage($"{what}: изберете тяло (детайл) в раздел „3D Модел“.");
        return s;
    }

    void HoleCmd()
    {
        StartPick(Pick3D.Hole, sel3D, "ОТВОР: щракнете върху равнинна стена — отваря се диалогът (размер, през/дълбочина, зенкер, резба, „4 в ъглите“). Ctrl+щракване = няколко центъра, после Enter. Esc = отказ.");
    }

    void EdgeCmd(bool round)
    {
        edgeRound = round;
        StartPick(Pick3D.Edges, sel3D, (round ? "ЗАКРЪГЛЕНИЕ" : "ФАСКА") + ": щракнете ръбовете (прави между равнинни стени или кръгови на отвори/цилиндри); повторно щракване маха ръба. Enter / ✔ Готово = край.");
    }

    ToolFeature? TargetTool(FeaturePart p, string what)
    {
        if (selFeature is ToolFeature t && p.Features.Contains(t) && t is not BaseFeature) return t;
        var last = p.Features.OfType<ToolFeature>().LastOrDefault(f => f is not BaseFeature && !f.Suppressed);
        if (last == null) FeatMessage($"{what}: няма операция за повтаряне — изберете я в „🌳 История“.");
        return last;
    }

    void PatternCmd()
    {
        if (TargetSolid("МАСИВ") is not FeaturePart p) { FeatMessage("МАСИВ (PATTERN3D): изберете детайл с история и операция в „🌳 История“ (напр. отвор)."); return; }
        var t = TargetTool(p, "МАСИВ");
        if (t == null) return;
        int c = FormDialog.Choose(this, "Масив", $"Повтаряне на „{t.Name}“ ({t.Kind()}):", "▦ Правоъгълен (по осите X/Y/Z)", "✺ Кръгов (около ос)");
        if (c < 0) return;
        PatternFeature pf = c == 0 ? new LinearPatternFeature { Count1 = 3 } : new CircularPatternFeature { Count = 6 };
        pf.TargetIds.Add(t.Id);
        if (pf is CircularPatternFeature cp)
        {
            var b = PolyUtil.Bounds(p.Evaluate().Body);
            if (!b.IsEmpty) { cp.CX = Math.Round(b.X + b.SizeX / 2, 3); cp.CY = Math.Round(b.Y + b.SizeY / 2, 3); }
        }
        if (!EditFeatureDialog(pf, pf.Kind() + " на „" + t.Name + "“")) return;
        undo.Push(doc);
        AddFeatures(p, pf);
    }

    void MirrorCmd()
    {
        if (TargetSolid("ОГЛЕДАЛО") is not FeaturePart p) { FeatMessage("ОГЛЕДАЛО (MIRROR3D): изберете детайл с история и операция в „🌳 История“."); return; }
        var t = TargetTool(p, "ОГЛЕДАЛО");
        if (t == null) return;
        var mf = new MirrorFeature();
        mf.TargetIds.Add(t.Id);
        var b = PolyUtil.Bounds(p.Evaluate().Body);
        if (!b.IsEmpty) mf.Offset = Math.Round(b.X + b.SizeX / 2, 3);
        if (!EditFeatureDialog(mf, "Огледално копие на „" + t.Name + "“")) return;
        undo.Push(doc);
        AddFeatures(p, mf);
    }

    List<SketchFeature> Sketches(FeaturePart p) => p.Features.OfType<SketchFeature>().Where(s => !s.Suppressed).ToList();

    void SweepCmd()
    {
        if (TargetSolid("SWEEP") is not FeaturePart p) { FeatMessage("SWEEP: първо направете скица на пътя (линия, дъга или полилиния) — SKETCH → „Само скица“."); return; }
        var sks = Sketches(p);
        var path = (selFeature as SketchFeature) is { } sp && sp.Paths().Count > 0 ? sp : sks.LastOrDefault(s => s.Paths().Count > 0);
        if (path == null) { FeatMessage("SWEEP: няма скица с отворен път (линия, дъга, полилиния). Направете я със SKETCH → „Само скица“."); return; }
        var sw = new SweepFeature { PathSketchId = path.Id };
        var prof = selFeature is SketchFeature ps && ps != path && ps.Loops().Count > 0 ? ps : null;
        if (prof != null) sw.ProfileSketchId = prof.Id;
        if (prof == null && !EditFeatureDialog(sw, "Изтегляне по „" + path.Name + "“")) return;
        if (prof != null && !FormDialog.Edit(this, "Изтегляне на „" + prof.Name + "“ по „" + path.Name + "“", sw, "Профилът трябва да е в равнина, перпендикулярна на началото на пътя.", nameof(SweepFeature.Cut))) return;
        undo.Push(doc);
        AddFeatures(p, sw);
    }

    void LoftCmd()
    {
        if (TargetSolid("LOFT") is not FeaturePart p) { FeatMessage("LOFT: направете две скици със затворени контури в различни равнини (SKETCH → „Само скица“)."); return; }
        var closed = Sketches(p).Where(s => s.Loops().Count > 0).ToList();
        SketchFeature? b = selFeature as SketchFeature is { } x && closed.Contains(x) ? x : closed.LastOrDefault();
        var a = b == null ? null : closed.Take(closed.IndexOf(b)).LastOrDefault();
        if (a == null || b == null) { FeatMessage("LOFT: нужни са две скици със затворени контури (напр. XY с отместване 0 и XY с отместване 50)."); return; }
        var lf = new LoftFeature { SketchId1 = a.Id, SketchId2 = b.Id };
        if (!EditFeatureDialog(lf, $"Преход „{a.Name}“ → „{b.Name}“")) return;
        undo.Push(doc);
        AddFeatures(p, lf);
    }

    void ShellCmd()
    {
        var s = TargetSolid("SHELL");
        if (s == null) return;
        var sh = new ShellFeature();
        if (!EditFeatureDialog(sh, "Черупка — " + s.Name)) return;
        undo.Push(doc);
        AddFeatures(EnsureFeaturePart(s), sh);
    }

    /// <summary>0.57 BEND: огъване на избраното тяло (и на внесено STL) около линия.</summary>
    void BendCmd()
    {
        var s = TargetSolid("ОГЪНИ (BEND)");
        if (s == null) return;
        var body = s is FeaturePart fp0 ? fp0.Evaluate().Body : PolyUtil.FromSolid(s, Frame3D.Identity);
        var bf = BendFeature.Suggest(body);
        if (!EditFeatureDialog(bf, "Огъване — " + (s.Name != "" ? s.Name : s.Kind()))) return;
        undo.Push(doc);
        AddFeatures(EnsureFeaturePart(s), bf);
    }

    void MeasureCmd()
    {
        StartPick(Pick3D.Measure, null, "ИЗМЕРВАНЕ: щракнете стена или точка — площ / диаметър; второ щракване — разстояние и ъгъл. Esc = край.");
    }

    void MeasurePick(FaceHit h)
    {
        if (measureHits.Count >= 2) { measureHits.Clear(); viewer.Markers.Clear(); }
        measureHits.Add(h);
        viewer.Markers.Add((h.Solid, h.Local, Color.FromRgb(37, 99, 235)));
        viewer.RebuildOverlay();
        var info = FaceInfo(h);
        if (measureHits.Count == 1) { FeatMessage($"ИЗМЕРВАНЕ: {info}. Щракнете втора точка/стена."); return; }

        var a = measureHits[0]; var b = measureHits[1];
        var d = b.World - a.World;
        var fa = Frame3D.From(a.Solid.GetTransform()); var fb = Frame3D.From(b.Solid.GetTransform());
        var na = fa.Rotate(a.Normal); var nb = fb.Rotate(b.Normal);
        string text = $"Разстояние: {Geo.F(Math.Round(d.Length, 3))} мм (ΔX {Geo.F(Math.Round(d.X, 3))}, ΔY {Geo.F(Math.Round(d.Y, 3))}, ΔZ {Geo.F(Math.Round(d.Z, 3))})";
        if (FlatAt(a.Solid, a.Tri) && FlatAt(b.Solid, b.Tri))
        {
            double ang = Vector3D.AngleBetween(na, nb);
            text += $"\nЪгъл между стените: {Geo.F(Math.Round(ang, 3))}°";
            if (ang < 0.01 || ang > 179.99) text += $"\nРазстояние между успоредните стени: {Geo.F(Math.Round(Math.Abs(Vector3D.DotProduct(d, na)), 3))} мм";
        }
        text += $"\n\n1: {FaceInfo(a)}\n2: {FaceInfo(b)}";
        FeatMessage(text.Replace('\n', ' '));
        MessageBox.Show(this, text, "Измерване", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    static string FaceInfo(FaceHit h)
    {
        string pt = $"точка {Geo.F(Math.Round(h.World.X, 3))}, {Geo.F(Math.Round(h.World.Y, 3))}, {Geo.F(Math.Round(h.World.Z, 3))}";
        var pg = PartGeometry.Build(new[] { h.Solid });
        if (h.Tri >= 0 && h.Tri < pg.Count)
        {
            if (FlatAt(h.Solid, h.Tri)) return $"{pt}; равнинна стена, площ {Geo.F(Math.Round(pg.PlaneArea(h.Tri), 2))} мм²";
            if (pg.Axis(h.Tri) is GeomRef ax && ax.Radius > 0) return $"{pt}; цилиндрична стена Ø{Geo.F(Math.Round(2 * ax.Radius, 3))}";
        }
        return pt;
    }

    void MassCmd()
    {
        var list = doc.Solids.Where(s => s.Selected).ToList();
        if (list.Count == 0) list = doc.Solids.ToList();
        if (list.Count == 0) { FeatMessage("МАСА: няма 3D тела."); return; }
        var lines = new List<string>();
        var all = new List<MassProps>();
        foreach (var s in list)
        {
            var m = MassCalc.Of(s);
            all.Add(m);
            string mat = s.Material == MaterialKind.Custom ? $"плътност {Geo.F(s.Density)} kg/m³" : Materials.Name(s.Material);
            lines.Add($"„{s.Name}“ ({mat}):\n{m.Text()}");
        }
        if (list.Count > 1) lines.Add("ОБЩО:\n" + MassCalc.Combine(all).Text());
        lines.Add("Материалът и плътността се сменят в „Свойства“ на тялото. Масата влиза в спецификацията (ASMBOM).");
        MessageBox.Show(this, string.Join("\n\n", lines), "Маса и център на тежестта", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Командите на етап 0.9. true = командата е обработена.</summary>
    bool FeatureCommand(string cmd)
    {
        // за цеха (0.15) — и по време на скица: водачът и картата не пипат скицата, размерите са само изглед
        switch (cmd)
        {
            case "DIMS3D": case "DIM3D": case "РАЗМЕРИ": Dims3DCmd(); return true;
            case "EDITDIMS": case "DRIVEDIMS": case "СМЕНИРАЗМЕР": case "ВОДЕЩИ": DriveDimsCmd(); return true;
            case "CARD": case "TECHCARD": case "КАРТА": case "ТЕХКАРТА": CardCmd(); return true;
            case "GUIDE": case "ВОДАЧ": case "СТЪПКИ": GuideCmd(); return true;
        }
        if (sketch != null)
        {
            switch (cmd)
            {
                case "FINISH": case "SKFINISH": case "ЗАВЪРШИ": FinishSketch(); return true;
                case "SKCANCEL": case "SKEXIT": CancelSketch(); return true;
                case "EXT": case "EXTRUDE": case "REV": case "REVOLVE": case "VIEWS": case "PLATE": case "PART": case "LIB": case "BOM":
                case "UNI": case "SU": case "IN": case "BOX": case "CYL": case "CONE": case "SPHERE":
                case "SKETCH": case "SK": case "PARTNEW": case "HOLE": case "THREAD": case "RIB": case "ADD": case "FILLET3D": case "F3D": case "CHAMFER3D": case "CHA3D":
                case "PATTERN3D": case "PAT3D": case "MIRROR3D": case "MIR3D": case "SWEEP": case "LOFT": case "SHELL": case "BEND": case "SHEET": case "SHEETFLAT":
                case "PUSH": case "PULL": case "PP": case "TEMPLATE": case "TPL": case "CORPUS": case "GCODE": case "NC": case "CAXIS": case "MILL": case "POCKET": case "GEARPAIR": case "GPAIR": case "GEARCUT": case "GCUT": case "PLANET": case "PLANETARY": case "GEARTURN": case "GTURN": case "GEARLOAD": case "GLOAD": case "SHAFT": case "DIEINFO": case "DINFO": case "DIEDXF": case "PART3D": case "DUP3D": case "DUPLICATE3D":
                case "ASM": case "ASMBODY": case "ASMPART": case "ASMFILE": case "ASMBOM":
                    Canvas2D.ShowMessage("Първо завършете скицата (FINISH / ✔) или я откажете (SKCANCEL / ✕).");
                    return true;
            }
            return false;
        }
        switch (cmd)
        {
            case "SKETCH": case "SK": case "СКИЦА": SketchCmd(); return true;
            case "PARTNEW": case "NEWPART": SketchCmd(newPart: true); return true;
            case "FINISH": case "SKFINISH": FeatMessage("Няма отворена скица."); return true;
            case "HOLE": case "ОТВОР": HoleCmd(); return true;
            case "THREAD": case "РЕЗБА": ThreadCmd(); return true;
            case "RIB": case "РЕБРО": RibCmd(); return true;
            case "ADD": case "ДОБАВИ": AddCmd(); return true;
            case "PUSH": case "PULL": case "PP": case "ИЗДЪРПАЙ": case "НАТИСНИ": PushCmd(); return true;
            case "TEMPLATE": case "TPL": case "ШАБЛОН": case "ШАБЛОНИ": TemplateCmd(); return true;
            case "CORPUS": case "КОРПУС": CorpusCmd(); return true;
            case "GCODE": case "NC": case "CAXIS": case "ГКОД": GcodeCmd(); return true;
            case "MILL": case "ФРЕЗА": case "ФРЕЗОВАНЕ": case "PROFILE": case "КОНТУР": MillCmd(); return true;
            case "POCKET": case "ДЖОБ": MillCmd(MillOperation.Pocket); return true;
            case "GEARPAIR": case "GPAIR": case "ДВОЙКА": GearPairCmd(); return true;
            case "GEARCUT": case "GCUT": case "ЗЪБИ": GearCutCmd(); return true;
            case "PLANET": case "PLANETARY": case "ПЛАНЕТАРНА": PlanetaryCmd(); return true;
            case "GEARTURN": case "GTURN": case "ЗАВЪРТИ": GearTurnCmd(); return true;
            case "GEARLOAD": case "GLOAD": case "ТОВАР": GearLoadCmd(); return true;
            case "DIEINFO": case "DINFO": case "МАТРИЦА": DieInfoCmd(); return true;
            case "DIEDXF": case "DXFDIE": case "МАТРИЦАDXF": DieDxfCmd(); return true;
            case "SHAFT": case "ВАЛ": ShaftCmd(); return true;
            case "PART3D": case "ДЕТАЙЛ3D": Part3DCmd(); return true;
            case "DUP3D": case "DUPLICATE3D": case "ДУБЛИРАЙ": Tabs.SelectedIndex = 1; Duplicate3D_Click(this, new RoutedEventArgs()); return true;
            case "FILLET3D": case "F3D": EdgeCmd(true); return true;
            case "CHAMFER3D": case "CHA3D": EdgeCmd(false); return true;
            case "PATTERN3D": case "PAT3D": PatternCmd(); return true;
            case "MIRROR3D": case "MIR3D": MirrorCmd(); return true;
            case "SWEEP": SweepCmd(); return true;
            case "LOFT": LoftCmd(); return true;
            case "SHELL": ShellCmd(); return true;
            case "BEND": case "ОГЪНИ": case "ОГЪВАНЕ": BendCmd(); return true;
            case "SHEET": case "SM": case "ЛАМАРИНА": SheetCmd(); return true;
            case "SHEETFLAT": case "FLAT": case "UNFOLD": case "РАЗВИВКА": SheetFlatCmd(); return true;
            case "MEASURE": case "MEA": case "ИЗМЕРИ": MeasureCmd(); return true;
            case "MASSPROP": case "MASS": case "МАСА": MassCmd(); return true;
            case "HISTORY": case "TREE": Tabs.SelectedIndex = 1; SideTabs.SelectedItem = HistoryTab; return true;
        }
        return false;
    }

    void Sketch_Click(object sender, RoutedEventArgs e) => SketchCmd();
    void PartNew_Click(object sender, RoutedEventArgs e) => SketchCmd(newPart: true);
    void Hole_Click(object sender, RoutedEventArgs e) => HoleCmd();
    void Fillet3D_Click(object sender, RoutedEventArgs e) => EdgeCmd(true);
    void Chamfer3D_Click(object sender, RoutedEventArgs e) => EdgeCmd(false);
    void Pattern3D_Click(object sender, RoutedEventArgs e) => PatternCmd();
    void Mirror3D_Click(object sender, RoutedEventArgs e) => MirrorCmd();
    void Sweep_Click(object sender, RoutedEventArgs e) => SweepCmd();
    void Loft_Click(object sender, RoutedEventArgs e) => LoftCmd();
    void Shell_Click(object sender, RoutedEventArgs e) => ShellCmd();
    void Bend_Click(object sender, RoutedEventArgs e) => BendCmd();
    void Measure_Click(object sender, RoutedEventArgs e) => MeasureCmd();
    void Mass_Click(object sender, RoutedEventArgs e) => MassCmd();

    /// <summary>Свойствата в раздел „3D Модел“: избраната операция или тялото + маса.</summary>
    bool RefreshFeatureProps()
    {
        if (Tabs.SelectedIndex != 1) return false;
        if (selFeature != null && ActivePart is FeaturePart p && p.Features.Contains(selFeature))
        {
            object obj = selFeature is BaseFeature { Solid: Solid3D bs } ? bs : selFeature;
            PropertyPanel.Show(PropsPanel, obj, null, doc.Layers.Select(l => l.Name).ToList(),
                before: () => undo.Push(doc),
                after: () => FeatChanged(selFeature));
            if (selFeature.Error != null && !selFeature.Suppressed)
                PropsPanel.Children.Insert(1, new TextBlock { Text = "⚠ " + selFeature.Error, Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            var back = new Button { Content = "← Свойства на детайла", Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(6, 3, 6, 3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            back.Click += (_, _) => { selFeature = null; history.Selected = null; history.Refresh(); RefreshProps(); };
            PropsPanel.Children.Add(back);
            if (selFeature is SketchFeature sk)
            {
                var ed = new Button { Content = "✏ Редактирай скицата", Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(6, 3, 6, 3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
                ed.Click += (_, _) => BeginSketch(p, sk, existing: true);
                PropsPanel.Children.Add(ed);
            }
            return true;
        }
        return false;
    }

    /// <summary>Под свойствата на тяло: маса и бутон за подробности.</summary>
    void AppendMassInfo(Solid3D s)
    {
        var m = MassCalc.Of(s);
        PropsPanel.Children.Add(new TextBlock
        {
            Text = $"Обем: {Geo.F(Math.Round(m.Volume / 1000, 3))} см³\nМаса: {Geo.F(Math.Round(m.Mass, 3))} кг",
            Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 0),
        });
        var massContent = new StackPanel { Orientation = Orientation.Horizontal };
        massContent.Children.Add(new Path { Data = (Geometry)FindResource("Icon.Mass"), Style = (Style)FindResource("RibbonIcon") });
        massContent.Children.Add(new TextBlock { Text = "Маса и център на тежестта", Style = (Style)FindResource("RibbonLabel") });
        var b = new Button { Content = massContent, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(6, 3, 6, 3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => MassCmd();
        PropsPanel.Children.Add(b);
        if (s is FeaturePart fp)
        {
            var historyContent = new StackPanel { Orientation = Orientation.Horizontal };
            historyContent.Children.Add(new Path { Data = (Geometry)FindResource("Icon.History"), Style = (Style)FindResource("RibbonIcon") });
            historyContent.Children.Add(new TextBlock { Text = $"История ({fp.Features.Count} операции)", Style = (Style)FindResource("RibbonLabel") });
            var h = new Button { Content = historyContent, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(6, 3, 6, 3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            h.Click += (_, _) => SideTabs.SelectedItem = HistoryTab;
            PropsPanel.Children.Add(h);
        }
    }
}
