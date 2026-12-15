using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>Етап 0.20 — GCODE: програма за пробиване на отворите на матрица за пелети с C ос.</summary>
public partial class MainWindow
{
    static readonly Dictionary<bool, CAxisOptions> lastCAxis = new();

    /// <summary>Матрицата: избраният детайл, иначе единствената в документа.</summary>
    (FeaturePart Part, IPelletDie Die)? FindDie()
    {
        static IPelletDie? DieOf(Solid3D? s) => s is FeaturePart p && p.Features.Count > 0 ? p.Features[0] as IPelletDie : null;
        if (sel3D is FeaturePart sp && DieOf(sp) is { } d) return (sp, d);
        var all = doc.Solids.OfType<FeaturePart>().Where(p => DieOf(p) != null).ToList();
        return all.Count == 1 ? (all[0], DieOf(all[0])!) : null;
    }

    void GcodeCmd()
    {
        // избрано колело/рейка — програма за фрезоване на зъбите
        if (sel3D is FeaturePart tp && tp.Features.Count > 0 && tp.Features[0] is GearTemplate or RackTemplate) { GearCutCmd(); return; }
        DieGcodeCmd();
    }

    void DieGcodeCmd()
    {
        var found = FindDie();
        if (found == null)
        {
            int n = doc.Solids.OfType<FeaturePart>().Count(p => p.Features.Count > 0 && p.Features[0] is IPelletDie);
            FeatMessage(n == 0
                ? "G-код за C ос: няма матрица. „★ Шаблони“ → „Матрица за пелети — пръстеновидна“ или „— плоска“, или DIEDXF (матрица от DXF шарка), после пак GCODE."
                : "G-код за C ос: изберете матрицата в 3D (щракване върху нея), после пак GCODE.");
            return;
        }
        var (part, die) = found.Value;
        if ((die as TemplateFeature)?.Validate() is { } err) { FeatMessage("Матрицата има грешка: " + err); return; }

        lastCAxis.TryGetValue(die.Radial, out var prev);
        var o = prev != null ? CadDocument.Clone(prev) : CAxisOptions.For(die);
        // машина: последните настройки, готова настройка или подразбиращите се
        var presets = CAxisOptions.Presets(die);
        var choices = new List<string>();
        if (prev != null) choices.Add("Последните настройки");
        choices.AddRange(presets.Select(p => p.Name));
        choices.Add("Подразбиращи се (G83, оси по вида матрица)");
        int ch = FormDialog.Choose(this, "G-код за C ос — машина", "Изберете машината; настройките се сменят в следващата стъпка.", choices.ToArray());
        if (ch < 0) return;
        if (prev != null) ch--;
        if (ch >= 0 && ch < presets.Length) { o = CAxisOptions.For(die); presets[ch].Apply(o); }
        else if (ch == presets.Length) o = CAxisOptions.For(die);
        string note = die.Radial
            ? "Пръстен: нулата е оста на пръстена (X = радиус) и предното чело (Z0), материалът е към −Z; редовете са по Z, отворите — с въртене по C, пробиване отвън към оста (на струг — G87). Отворите по челото се пробиват по Z."
            : "Диск: нулата е центърът (X0) и горната страна (Z0); редовете са по X (радиус), отворите — с въртене по C. Разширението се прави след обръщане (M0).";
        if (!FormDialog.Edit(this, "G-код за C ос — " + part.Name, o, note,
                nameof(CAxisOptions.Program), nameof(CAxisOptions.Cycle), nameof(CAxisOptions.Rotary), nameof(CAxisOptions.DrillAxis),
                nameof(CAxisOptions.RowAxis), nameof(CAxisOptions.Lathe), nameof(CAxisOptions.Clearance), nameof(CAxisOptions.Peck),
                nameof(CAxisOptions.Overrun), nameof(CAxisOptions.Speed), nameof(CAxisOptions.Feed),
                nameof(CAxisOptions.ToolDrill), nameof(CAxisOptions.ToolRelief), nameof(CAxisOptions.ToolCone),
                nameof(CAxisOptions.ToolFace), nameof(CAxisOptions.Rapid), nameof(CAxisOptions.StartCode),
                nameof(CAxisOptions.SpindleOn), nameof(CAxisOptions.EndCode), nameof(CAxisOptions.Subprograms)))
            return;
        if (o.Feed <= 0 || o.Clearance < 0 || o.Peck < 0 || o.Overrun < 0) { FeatMessage("Подаването трябва да е над 0, а разстоянията — не отрицателни."); return; }
        if (o.DrillAxis == o.RowAxis) { FeatMessage("Оста на пробиване и оста на реда трябва да са различни."); return; }
        lastCAxis[die.Radial] = CadDocument.Clone(o);

        string code = CAxisGcode.Generate(die, o);
        var rows = die.Rows();
        var ops = CAxisGcode.Ops(die, o);
        string info = $"{part.Name}: {PelletDie.HoleCount(die)} отвора в {rows.Count} реда; операции: " +
                      string.Join(", ", ops.Select(x => $"T{x.Tool} Ø{Geo.F(x.Diameter)}")) +
                      $"; около {Math.Ceiling(CAxisGcode.Minutes(die, o))} мин машинно време; {code.Count(c => c == '\n')} реда програма.";
        string file = CAxisGcode.Ascii(part.Name).Replace(' ', '_').Replace('/', '-') + ".nc";
        var opts = CadDocument.Clone(o);
        if (!RequireLicense("G-код")) return;
        new GcodeWindow("G-код за C ос — " + part.Name, info, code, file, text => GcodeCheck.Check(die, opts, text)) { Owner = this }.ShowDialog();
        FeatMessage("G-код: " + info);
    }

    void Gcode_Click(object sender, RoutedEventArgs e) => GcodeCmd();

    // ───────────── 0.34: компресия и отчет на матрицата ─────────────

    public class DieInfoOptions
    {
        [System.ComponentModel.DisplayName("Желана компресия L/d (1:…, 0 = без промяна)")] public double Compression { get; set; }
    }

    void DieInfoCmd()
    {
        var found = FindDie();
        if (found == null)
        {
            FeatMessage("Матрица — отчет: изберете матрица за пелети в 3D (★ Шаблони → „Матрица за пелети“), после пак DIEINFO.");
            return;
        }
        var (part, die) = found.Value;
        var t = (TemplateFeature)die;
        if (t.Validate() is { } err) { FeatMessage("Матрицата има грешка: " + err); return; }
        var o = new DieInfoOptions();
        string note = $"Сега: работна дължина L = {Geo.F(Math.Round(PelletDie.WorkLength(die), 2))} мм при отвор Ø{Geo.F(die.HoleD)} — компресия 1:{Geo.F(Math.Round(PelletDie.Compression(die), 2))}; " +
                      $"най-много 1:{Geo.F(Math.Round(DieReport.MaxCompression(die), 2))} (без разширение). Нова компресия сменя само дълбочината на разширението " +
                      "(входът и стената остават; ако няма разширение — Ø d + 2 мм). Подходящата компресия зависи от суровината и пресата — уточнете с доставчика.";
        if (!FormDialog.Edit(this, "Матрица — компресия и отчет", o, note, nameof(DieInfoOptions.Compression))) return;
        if (o.Compression > 0)
        {
            undo.Push(doc);
            if (DieReport.SetCompression(die, o.Compression) is { } e1) { undo.Drop(); FeatMessage(e1); return; }
            part.Evaluate();
            Templates.Sync(doc, t);   // свързаният чертеж
            MarkDirty();
            viewer.Rebuild();
            RefreshProps();
        }
        lastCAxis.TryGetValue(die.Radial, out var prev);
        var opts = prev != null ? CadDocument.Clone(prev) : CAxisOptions.For(die);
        string head = $"{part.Name}: {PelletDie.HoleCount(die)} отвора, компресия 1:{Geo.F(Math.Round(PelletDie.Compression(die), 2))}" +
                      (o.Compression > 0 ? " (сменена — Ctrl+Z връща)" : "");
        var (inRow, between) = DieReport.Bridges(die);
        bool ok = inRow >= 1.5 && (double.IsNaN(between) || between >= 1.5);
        new ReportWindow("📋 Матрица — отчет", head, DieReport.Text(die, part, opts), CAxisGcode.Ascii(part.Name).Replace(' ', '_').Replace('/', '-') + "_otchet.txt", ok) { Owner = this }.ShowDialog();
        FeatMessage("Матрица: " + head);
    }

    void DieInfo_Click(object sender, RoutedEventArgs e) => DieInfoCmd();

    // ───────────── 0.54: матрица от DXF шарка ─────────────

    void DieDxfCmd()
    {
        if (sketch != null) { Canvas2D.ShowMessage("Първо завършете скицата (FINISH / ✔) или я откажете (SKCANCEL / ✕)."); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "AutoCAD DXF (*.dxf)|*.dxf|Всички файлове|*.*", Title = "Матрица от DXF шарка — лицето на матрицата" };
        if (dlg.ShowDialog(this) != true) return;
        DiePatternResult pat;
        var old = System.Windows.Input.Mouse.OverrideCursor;
        try
        {
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            var imp = RadoCAD.IO.DxfImporter.Import(dlg.FileName);
            pat = DiePattern.Analyze(imp.Doc.Entities, imp.Doc.Layers);
        }
        catch (Exception ex)
        {
            System.Windows.Input.Mouse.OverrideCursor = old;
            MessageBox.Show(this, "DXF файлът не може да бъде прочетен:\n" + ex.Message, "Матрица от DXF шарка", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { System.Windows.Input.Mouse.OverrideCursor = old; }
        if (pat.Error != null)
        {
            MessageBox.Show(this, pat.Error, "Матрица от DXF шарка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var t = ImportedDieTemplate.From(pat, System.IO.Path.GetFileName(dlg.FileName));
        while (true)
        {
            var rows = t.Rows();
            string note = $"Разпознато в DXF: външен Ø{Geo.F(Math.Round(pat.OuterD, 3))}, централен отвор Ø{Geo.F(Math.Round(pat.CenterD, 3))}; " +
                          $"{t.Centers.Count} отвора Ø{Geo.F(pat.HoleD)} в {rows.Count} реда" +
                          (pat.InletD > pat.HoleD ? $", вход Ø{Geo.F(pat.InletD)} (концентрични окръжности)" : "") + ".\n" +
                          "Редове: " + string.Join("; ", rows.Take(6).Select(r => $"Ø{Geo.F(Math.Round(2 * r.Pos, 3))} × {r.Count}" + (r.Irregular ? " (неравн.)" : ""))) + (rows.Count > 6 ? $"; … (+{rows.Count - 6})" : "") + ".\n" +
                          "Диаметри: " + string.Join(", ", pat.Diameters.Select(x => $"Ø{Geo.F(x.D)} × {x.Count}")) + ".\n" +
                          string.Concat(pat.Notes.Select(n => n + "\n")) +
                          "Центровете идват от DXF; задайте профила на отвора (общ за всички). Толерансът решава кои отвори са в един ред по C.";
            if (!FormDialog.Edit(this, "Матрица от DXF шарка — профил на отвора", t, note,
                    nameof(ImportedDieTemplate.Thickness), nameof(ImportedDieTemplate.HoleD), nameof(ImportedDieTemplate.InletD),
                    nameof(ImportedDieTemplate.InletAngle), nameof(ImportedDieTemplate.ReliefD), nameof(ImportedDieTemplate.ReliefDepth),
                    nameof(ImportedDieTemplate.ReliefTip), nameof(ImportedDieTemplate.RowTolerance)))
                return;
            if (t.Validate() is not { } err) break;
            MessageBox.Show(this, err, "Матрица от DXF шарка", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        InsertTemplate(t, null, true, true);
    }

    void DieDxf_Click(object sender, RoutedEventArgs e) => DieDxfCmd();

    // ───────────── 0.24: фрезоване на зъбите с делителна ос ─────────────

    static readonly Dictionary<bool, GearCutOptions> lastGearCut = new();

    /// <summary>Колелото/рейката: избраният детайл, иначе единственият в документа.</summary>
    (FeaturePart Part, TemplateFeature T)? FindToothed()
    {
        static TemplateFeature? Of(Solid3D? s) => s is FeaturePart p && p.Features.Count > 0 && p.Features[0] is GearTemplate or RackTemplate ? (TemplateFeature)((FeaturePart)s).Features[0] : null;
        if (sel3D is FeaturePart sp && Of(sp) is { } t) return (sp, t);
        var all = doc.Solids.OfType<FeaturePart>().Where(p => Of(p) != null).ToList();
        return all.Count == 1 ? (all[0], Of(all[0])!) : null;
    }

    void GearCutCmd()
    {
        if (sel3D is FeaturePart ip && ip.Features.Count > 0 && ip.Features[0] is InternalGearTemplate)
        {
            FeatMessage("Фрезоване на зъбите: вътрешните зъби на венеца не се правят с дискова фреза — нужни са дълбаене (зъбодълбачка) или протегляне. Програма няма.");
            return;
        }
        var found = FindToothed();
        if (found == null)
        {
            FeatMessage("Фрезоване на зъбите: изберете зъбно колело или рейка в 3D (★ Шаблони → „Зъбно колело“ / „Зъбна рейка“), после пак GEARCUT.");
            return;
        }
        var (part, t) = found.Value;
        if (t is GearTemplate { IsBevel: true }) { FeatMessage("Фрезоване на зъбите: коничните зъби се стесняват към върха — дискова фреза с делене не ги прави точно (нужно е рендосване/обкатване). Програма няма."); return; }
        if (t.Validate() is { } err) { FeatMessage("Детайлът има грешка: " + err); return; }
        bool rack = t is RackTemplate;

        lastGearCut.TryGetValue(rack, out var prev);
        var o = prev != null ? CadDocument.Clone(prev) : GearCutOptions.For(t);
        var presets = GearCutOptions.Presets(t);
        var choices = new List<string>();
        if (prev != null) choices.Add("Последните настройки");
        choices.AddRange(presets.Select(p => p.Name));
        int ch = FormDialog.Choose(this, "Фрезоване на зъбите — машина", "Изберете машината; настройките се сменят в следващата стъпка.", choices.ToArray());
        if (ch < 0) return;
        if (prev != null) ch--;
        if (ch >= 0 && ch < presets.Length) { o = GearCutOptions.For(t); presets[ch].Apply(o); }

        var (no, range) = GearCut.CutterNo(GearCut.VirtualTeeth(t));
        string note = (rack
            ? "Рейка: нулата е левият край (впадина), върховете на зъбите и предната страна; делене по линейната ос със стъпка πm."
            : "Колело: нулата е оста на колелото (дълбочина 0) и предното чело (ход 0), материалът е към −хода; 0° по делителната ос = първата впадина.") +
            $" Модулна фреза № {no} (за z {range.Replace(" I REIKA", " и рейка")})" +
            (t is GearTemplate g && Math.Abs(g.HelixAngle) > 1e-9 ? $"; косозъбо — фрезата се накланя на β = {Geo.F(Math.Abs(g.HelixAngle))}°, а делителната ос се върти по време на хода." : ".");
        var names = new List<string> { nameof(GearCutOptions.Program) };
        if (rack) names.Add(nameof(GearCutOptions.IndexAxis)); else names.Add(nameof(GearCutOptions.Rotary));
        names.AddRange(new[]
        {
            nameof(GearCutOptions.FeedAxis), nameof(GearCutOptions.DepthAxis), nameof(GearCutOptions.Lathe), nameof(GearCutOptions.CutterD),
            nameof(GearCutOptions.Tool), nameof(GearCutOptions.Speed), nameof(GearCutOptions.Feed), nameof(GearCutOptions.DepthStep),
            nameof(GearCutOptions.Clearance), nameof(GearCutOptions.Rapid), nameof(GearCutOptions.StartCode), nameof(GearCutOptions.SpindleOn),
            nameof(GearCutOptions.EndCode),
        });
        if (!FormDialog.Edit(this, "Фрезоване на зъбите — " + part.Name, o, note, names.ToArray())) return;
        if (rack) o.Lathe = false;
        if (GearCut.Validate(t, o) is { } e2) { FeatMessage("Фрезоване на зъбите: " + e2); return; }
        lastGearCut[rack] = CadDocument.Clone(o);

        string code = GearCut.Generate(t, o);
        var passes = GearCut.Passes(t, o);
        string info = $"{part.Name}: {GearCut.Spaces(t)} впадини × {passes.Count} минавания до h = {Geo.F(Math.Round(GearCut.Depth(t), 3))} мм; " +
                      $"модулна фреза № {no} Ø{Geo.F(o.CutterD)}; около {Math.Ceiling(GearCut.Minutes(t, o))} мин машинно време; {code.Count(c => c == '\n')} реда програма.";
        if (t is GearTemplate gp && gp.OverPins() is { Dp: > 0 } pins)
            info += $" Контрол: W{gp.SpanWidth().K} = {Geo.F(Math.Round(gp.SpanWidth().W, 3))}, M през Ø{Geo.F(pins.Dp)} = {Geo.F(Math.Round(pins.M, 3))}.";
        string file = CAxisGcode.Ascii(part.Name).Replace(' ', '_').Replace('/', '-') + ".nc";
        var opts = CadDocument.Clone(o);
        if (!RequireLicense("G-код")) return;
        new GcodeWindow("Фрезоване на зъбите — " + part.Name, info, code, file, text => GearCut.Check(t, opts, text)) { Owner = this }.ShowDialog();
        FeatMessage("G-код за зъбите: " + info);
    }

    void GearCut_Click(object sender, RoutedEventArgs e) => GearCutCmd();

    // ───────────── 0.22: зъбна двойка ─────────────

    void GearPairCmd()
    {
        if (sel3D is not FeaturePart p || p.Features.Count == 0 || p.Features[0] is not GearTemplate g1)
        {
            FeatMessage("Зъбна двойка: изберете зъбно колело в 3D (★ Шаблони → „Зъбно колело“), после пак GEARPAIR.");
            return;
        }
        if (g1.Validate() is { } e1) { FeatMessage("Колелото има грешка: " + e1); return; }
        if (g1.IsBevel)
        {
            int bk = FormDialog.Choose(this, "Конично колело", $"Какво да добавя към „{p.Name}“?", "⊿ Насрещно конично колело (оси под 90°)", "⇉ Колело на същия вал (следващо стъпало)");
            if (bk == 1) CoaxialCmd(p, g1); else if (bk == 0) BevelPairCmd(p, g1);
            return;
        }
        int kind = FormDialog.Choose(this, "Зъбна двойка", $"Какво да зацепва с „{p.Name}“? Свързано е: при смяна на първото колело второто (рейката) се променя и премества само.",
            "⚙ Второ колело (външно зацепване)", "▬ Зъбна рейка (само за право колело)", "◎ Вътрешно колело — венец (вътрешно зацепване)",
            "🌀 Червяк (колелото става червячно)", "⊿ Конично колело (оси под 90°, колелото става конично)",
            "⇉ Колело на същия вал (следващо стъпало на редуктор)");
        if (kind < 0) return;
        if (kind == 4) { BevelPairCmd(p, g1); return; }
        if (kind == 5) { CoaxialCmd(p, g1); return; }
        if (kind == 1) { RackPairCmd(p, g1); return; }
        if (kind == 2) { InternalPairCmd(p, g1); return; }
        if (kind == 3) { WormPairCmd(p, g1); return; }
        var g2 = GearPair.Mate(g1, Math.Min(400, g1.Teeth * 2));
        g2.MateAngle = Math.Round(Templates.ChainAngle(doc, p), 3);
        string note = $"Модулът m{Geo.F(g1.Module)}, ъгълът α{Geo.F(g1.PressureAngle)}°" +
                      (Math.Abs(g1.HelixAngle) > 1e-9 ? $" и наклонът β = {Geo.F(-g1.HelixAngle)}° (обратна посока)" : "") +
                      " се вземат от първото колело. Второто се поставя на междуосието в посоката (0° = по оста X на първото; във верига — направо напред), завъртяно така, че да зацепва.";
        if (!FormDialog.Edit(this, "Зъбна двойка — второ колело", g2, note,
                nameof(GearTemplate.Teeth), nameof(GearTemplate.ProfileShift), nameof(GearTemplate.Width), nameof(GearTemplate.BoreD),
                nameof(GearTemplate.Keyway), nameof(GearTemplate.HubD), nameof(GearTemplate.HubLength), nameof(GearTemplate.HubBoth),
                nameof(GearTemplate.LightHoles), nameof(GearTemplate.LightHoleD), nameof(GearTemplate.MateAngle)))
            return;
        if (g2.Validate() is { } e2) { FeatMessage("Второто колело: " + e2); return; }
        if (GearPair.Check(g1, g2) is { } e3) { FeatMessage(e3); return; }

        var part = Templates.Part(g2);
        undo.Push(doc);
        part.SetPose(GearPair.Pose(Frame3D.From(p.GetTransform()), g1, g2));
        doc.Solids.Add(part);
        foreach (var s in doc.Solids) s.Selected = s == part;
        sel3D = part;
        selFeature = g2;
        history.Selected = g2;
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Rebuild();
        history.Show(part);
        RefreshProps();
        double a = GearPair.CenterDistance(g1, g2), eps = GearPair.ContactRatio(g1, g2);
        FeatMessage($"Зъбна двойка z{g1.Teeth}/z{g2.Teeth}: предавателно число i = {Geo.F(Math.Round((double)g2.Teeth / g1.Teeth, 4))}, " +
                    $"междуосие a = {Geo.F(Math.Round(a, 3))} мм, ъгъл на зацепване αw = {Geo.F(Math.Round(GearPair.WorkingAngle(g1, g2) * 180 / Math.PI, 3))}°, " +
                    $"препокриване εα = {Geo.F(Math.Round(eps, 2))}" + (eps < 1.1 ? " — твърде малко (под 1,1)!" : "") +
                    ". Двойката е свързана: смяна на първото колело (модул, α, β, зъби, изместване) променя и мести второто.");
    }

    void RackPairCmd(FeaturePart p, GearTemplate g)
    {
        var r = RackPair.For(g);
        r.MateAngle = Math.Round(Templates.ChainAngle(doc, p), 3);
        if (RackPair.Check(g, r) is { } e0) { FeatMessage(e0); return; }
        if (!FormDialog.Edit(this, "Зъбна рейка за " + p.Name, r,
                $"Модулът m{Geo.F(g.Module)} и ъгълът α{Geo.F(g.PressureAngle)}° са от колелото. Делителната линия на рейката е на r + x·m от оста на колелото, а рейката е по оста Y на колелото.",
                nameof(RackTemplate.Teeth), nameof(RackTemplate.Height), nameof(RackTemplate.Width), nameof(RackTemplate.MateAngle)))
            return;
        if (r.Validate() is { } e1) { FeatMessage("Рейката: " + e1); return; }
        var part = Templates.Part(r);
        undo.Push(doc);
        part.SetPose(RackPair.Pose(Frame3D.From(p.GetTransform()), g, r));
        doc.Solids.Add(part);
        foreach (var s in doc.Solids) s.Selected = s == part;
        sel3D = part;
        selFeature = r;
        history.Selected = r;
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Rebuild();
        history.Show(part);
        RefreshProps();
        FeatMessage($"Рейка {r.Teeth} зъба, L = {Geo.F(Math.Round(r.Length, 3))} мм: за един оборот на колелото рейката минава π·d = {Geo.F(Math.Round(RackPair.TravelPerRev(g), 3))} мм. " +
                    "Свързана е с колелото: смяна на модула/ъгъла/изместването го следва.");
    }

    void GearPair_Click(object sender, RoutedEventArgs e) => GearPairCmd();

    // ───────────── 0.37: колело на същия вал ─────────────

    void CoaxialCmd(FeaturePart p, GearTemplate g)
    {
        if (g.Planet) { FeatMessage("Колело на същия вал: сателитите са свободни на щифтовете — изберете друго колело."); return; }
        // по подразбиране: малко колело за следващото стъпало, зад главината (при конично — зад гърба)
        double hubTop = g.HubD > 0 && g.HubLength > 0 ? g.HubLength : 0;
        var c = new GearTemplate
        {
            Module = g.Module, Teeth = 17, PressureAngle = g.PressureAngle, Width = Math.Round(g.Width * 1.25),
            BoreD = g.BoreD, Keyway = g.Keyway, Coaxial = true, MateLink = g.Link,
        };
        c.ShaftOffset = g.IsBevel ? -(c.Width + hubTop + 2.5 * g.Module + 3) : g.Width + hubTop + 3;
        if (!FormDialog.Edit(this, "Колело на същия вал като " + p.Name, c,
                "Новото колело е на вала на избраното и се върти заедно с него (същите обороти и момент). Модулът и зъбите са свободни — " +
                "така се прави следващото стъпало на редуктора: изберете новото колело и пак „⚙⚙ Зъбна двойка“. Отстоянието е по оста (+ към горното чело).",
                nameof(GearTemplate.Module), nameof(GearTemplate.Teeth), nameof(GearTemplate.PressureAngle), nameof(GearTemplate.HelixAngle),
                nameof(GearTemplate.Width), nameof(GearTemplate.BoreD), nameof(GearTemplate.Keyway), nameof(GearTemplate.HubD),
                nameof(GearTemplate.HubLength), nameof(GearTemplate.LightHoles), nameof(GearTemplate.ShaftOffset)))
            return;
        if (c.Validate() is { } e1) { FeatMessage("Колелото на същия вал: " + e1); return; }
        undo.Push(doc);
        c.MateSpin = g.Spin;
        var part = AddLinked(c, Frame3D.From(p.GetTransform()).Compose(Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(0, 0, c.ShaftOffset))), true);
        ShowAdded(part);
        FeatMessage($"Колело z{c.Teeth} m{Geo.F(c.Module)} на вала на „{p.Name}“ (на {Geo.F(c.ShaftOffset)} мм по оста): върти се заедно с него. " +
                    "Изберете го и „⚙⚙ Зъбна двойка“ за следващото зацепване; „⟳ Завърти“ и „⚖ Сили“ минават през цялата верига.");
    }

    // ───────────── 0.38: вал за предавката ─────────────

    void ShaftCmd()
    {
        if (sel3D is not FeaturePart p || p.Features.Count == 0 || p.Features[0] is not GearTemplate)
        {
            FeatMessage("Вал: изберете зъбно колело с отвор в 3D, после пак SHAFT — валът минава през него и през колелата на същия вал.");
            return;
        }
        var (sh, b, err) = ShaftMaker.For(doc, p);
        if (err != null || sh == null || b == null) { FeatMessage("Вал: " + err); return; }
        if (doc.Solids.OfType<FeaturePart>().Any(s => s.Features.Count > 0 && s.Features[0] is ShaftTemplate o && o.MateLink == sh.MateLink))
        {
            FeatMessage("Вал: това колело вече има вал — изберете вала и сменете стъпалата и каналите в „Свойства“.");
            return;
        }
        if (!FormDialog.Edit(this, "Вал за " + b.Name, sh,
                "Предложение: шийки за лагери (Ø — стандартен отвор на лагер под седалката) отляво и отдясно, седалка с Ø на отвора под всички колела " +
                "на вала и шпонкови канали под колелата с канал. Позициите на каналите са от левия край (той е на шийката). Валът се върти с колелото.",
                nameof(ShaftTemplate.Steps), nameof(ShaftTemplate.Keyways), nameof(ShaftTemplate.Chamfer)))
            return;
        if (sh.Validate() is { } e1) { FeatMessage("Вал: " + e1); return; }
        undo.Push(doc);
        var part = AddLinked(sh, ShaftTemplate.OnGear(Frame3D.From(b.GetTransform()), sh.Start), true);
        ShowAdded(part);
        FeatMessage($"Вал {sh.Summary()} на оста на „{b.Name}“" + (sh.Keyways.Trim().Length > 0 ? $", шпонкови канали {sh.Keyways}" : "") +
                    ". Върти се с колелото; стъпалата и каналите — в „Свойства“.");
    }

    void Shaft_Click(object sender, RoutedEventArgs e) => ShaftCmd();

    // ───────────── 0.31: конична двойка ─────────────

    void BevelPairCmd(FeaturePart p, GearTemplate g)
    {
        bool hasFollowers = doc.Solids.OfType<FeaturePart>().Any(s => s != p && s.Features.Count > 0 && s.Features[0] is TemplateFeature f && Templates.MateLinkOf(f) == g.Link);
        bool driven = g.MateLink != null && !g.Coaxial;   // на същия вал — не зацепва с водещото, може да стане конично
        if (g.IsBevel && (driven || hasFollowers))
        {
            FeatMessage("Това конично колело вече е в двойка — смяната на зъбите му или на „насрещното“ в „Свойства“ сменя и другото колело.");
            return;
        }
        if (!g.IsBevel && (driven || g.Planet || hasFollowers))
        {
            FeatMessage("Конична двойка: колелото е свързано с други колела — изберете самостоятелно колело (то ще стане конично).");
            return;
        }
        var trial = CadDocument.Clone(g);
        int z2 = g.IsBevel ? g.BevelMate : Math.Min(400, g.Teeth * 2);
        BevelPair.Adapt(trial, z2);
        var g2 = BevelPair.Mate(trial, z2);
        g2.MateAngle = 0;
        string note = $"Модулът m{Geo.F(g.Module)} (на голямата страна) и ъгълът α{Geo.F(g.PressureAngle)}° се вземат от първото колело. " +
                      (g.IsBevel ? "" : "Внимание: първото колело става конично — правите зъби, без изместване, ширина до Re/3, главина само отзад. ") +
                      "Второто е с ос под 90°, в посоката (°) от оста на първото; делителните конуси се допират, върхът им е общ. " +
                      "Делителните ъгли: tg δ₁ = z₁/z₂, δ₁ + δ₂ = 90°.";
        if (!FormDialog.Edit(this, "Конична двойка — второ колело", g2, note,
                nameof(GearTemplate.Teeth), nameof(GearTemplate.Width), nameof(GearTemplate.BoreD), nameof(GearTemplate.Keyway),
                nameof(GearTemplate.HubD), nameof(GearTemplate.HubLength), nameof(GearTemplate.MateAngle)))
            return;
        BevelPair.Adapt(trial, g2.Teeth);
        g2.BevelMate = trial.Teeth;
        g2.Width = Math.Min(g2.Width, Math.Floor(g2.ConeDistance / 3 * 10) / 10);
        if (trial.Validate() is { } e1) { FeatMessage("Първото колело като конично: " + e1); return; }
        if (g2.Validate() is { } e2) { FeatMessage("Второто колело: " + e2); return; }
        if (BevelPair.Check(trial, g2) is { } e3) { FeatMessage(e3); return; }
        undo.Push(doc);
        BevelPair.Adapt(g, g2.Teeth);
        p.Name = g.PartName();
        p.Evaluate();
        var part = AddLinked(g2, GearPair.Pose(Frame3D.From(p.GetTransform()), g, g2), true);
        Templates.Sync(doc, g);
        ShowAdded(part);
        double eps = BevelPair.ContactRatio(g, g2);
        FeatMessage($"Конична двойка z{g.Teeth}/z{g2.Teeth}: i = {Geo.F(Math.Round(BevelPair.Ratio(g, g2), 4))}, δ₁ = {Geo.F(Math.Round(g.BevelAngle * 180 / Math.PI, 3))}°, " +
                    $"δ₂ = {Geo.F(Math.Round(g2.BevelAngle * 180 / Math.PI, 3))}°, Re = {Geo.F(Math.Round(g.ConeDistance, 3))} мм, εα ≈ {Geo.F(Math.Round(eps, 2))}" +
                    (eps < 1.1 ? " — твърде малко!" : "") + ". Свързани са: смяна на зъбите, модула или ъгъла на едното сменя и мести другото.");
    }

    // ───────────── 0.30: червячна предавка ─────────────

    void WormPairCmd(FeaturePart p, GearTemplate g)
    {
        if (g.MateLink != null && !g.Coaxial || g.Planet)
        {
            FeatMessage("Червяк: колелото се задвижва от друго колело — изберете самостоятелно колело (то ще стане червячно).");
            return;
        }
        if (g.Teeth < 20) { FeatMessage("Червячното колело трябва да има поне 20 зъба — увеличете зъбите на колелото."); return; }
        if (doc.Solids.OfType<FeaturePart>().Any(s => s.Features.Count > 0 && s.Features[0] is WormTemplate ow && ow.MateLink == g.Link))
        {
            FeatMessage("Това колело вече има червяк.");
            return;
        }
        var w = WormPair.For(g);
        w.MateAngle = Math.Round(Templates.ChainAngle(doc, p), 3);
        if (!FormDialog.Edit(this, "Червяк за " + p.Name, w,
                $"Осовият модул на червяка е челният модул на колелото (m{Geo.F(Math.Round(g.TransverseModule, 4))}). Внимание: колелото ще се промени — " +
                "наклонът му става β = γ (дясно, при лява резба — ляво), модулът m·cos γ, ъгълът — нормалният на червяка, изместването 0. " +
                "Червякът е на междуосието в посоката (°), с ос по допирателната и по средата на ширината на колелото.",
                nameof(WormTemplate.Starts), nameof(WormTemplate.Q), nameof(WormTemplate.PressureAngle), nameof(WormTemplate.Length),
                nameof(WormTemplate.ShaftD), nameof(WormTemplate.ShaftLength), nameof(WormTemplate.LeftHand), nameof(WormTemplate.MateAngle)))
            return;
        if (w.Validate() is { } e1) { FeatMessage("Червякът: " + e1); return; }
        var trial = CadDocument.Clone(g);
        WormPair.AdaptWheel(w, trial);
        if (trial.Validate() is { } e2) { FeatMessage("Колелото след нагаждането: " + e2); return; }
        if (WormPair.Check(trial, w) is { } e3) { FeatMessage(e3); return; }
        undo.Push(doc);
        var part = AddLinked(w, Frame3D.From(p.GetTransform()), true);
        Templates.Sync(doc, w);   // нагажда колелото и поставя червяка
        ShowAdded(part);
        double eta = WormPair.Efficiency(w, 0.05);
        FeatMessage($"Червячна предавка z₁ = {w.Starts} / z₂ = {g.Teeth}: i = {Geo.F(Math.Round(WormPair.Ratio(g, w), 3))}, " +
                    $"междуосие a = {Geo.F(Math.Round(WormPair.CenterDistance(g, w), 3))} мм, γ = {Geo.F(Math.Round(w.LeadAngle * 180 / Math.PI, 3))}°, " +
                    $"к.п.д. ≈ {Geo.F(Math.Round(eta * 100, 1))} % (μ = 0,05)" +
                    (WormPair.SelfLocking(w, 0.05) ? ", самоспираща (колелото не върти червяка)" : ", не е самоспираща") +
                    ". Червякът е свързан с колелото: смяна на заходите/q нагажда колелото, а колелото върти червяка (⟳ Завърти предавката).");
    }

    // ───────────── 0.25: вътрешно зацепване и планетарна предавка ─────────────

    /// <summary>Добавя детайла от шаблона на позата, избира го и показва историята му.</summary>
    FeaturePart AddLinked(TemplateFeature t, Frame3D pose, bool select)
    {
        var part = Templates.Part(t);
        part.SetPose(pose);
        doc.Solids.Add(part);
        if (select)
        {
            foreach (var s in doc.Solids) s.Selected = s == part;
            sel3D = part;
            selFeature = t;
            history.Selected = t;
        }
        return part;
    }

    void ShowAdded(FeaturePart part)
    {
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Rebuild();
        history.Show(part);
        RefreshProps();
    }

    void InternalPairCmd(FeaturePart p, GearTemplate g)
    {
        int d = InternalPair.MinDiff(g.PressureAngle);
        var r = InternalPair.For(g, Math.Max(g.Teeth + d, (int)Math.Round(g.Teeth * 2.5)));
        r.MateAngle = Math.Round(Templates.ChainAngle(doc, p), 3);
        if (!FormDialog.Edit(this, "Венец за " + p.Name, r,
                $"Модулът m{Geo.F(g.Module)}, ъгълът α{Geo.F(g.PressureAngle)}° и наклонът (в същата посока) са от колелото. Венецът трябва да има поне {d} зъба повече. " +
                "Центърът на венеца е на междуосието в посоката (°); колелото е вътре и зацепва от другата си страна. Изместването x на венеца (+ навън, от оста) променя междуосието; при x₂ = x₁ то е (z₂ − z₁)·m/2.",
                nameof(InternalGearTemplate.Teeth), nameof(InternalGearTemplate.ProfileShift), nameof(InternalGearTemplate.Width), nameof(InternalGearTemplate.OuterD),
                nameof(InternalGearTemplate.Holes), nameof(InternalGearTemplate.HoleD), nameof(InternalGearTemplate.HoleCircleD),
                nameof(InternalGearTemplate.MateAngle)))
            return;
        if (r.Validate() is { } e1) { FeatMessage("Венецът: " + e1); return; }
        if (InternalPair.Check(g, r) is { } e2) { FeatMessage(e2); return; }
        undo.Push(doc);
        var part = AddLinked(r, InternalPair.Pose(Frame3D.From(p.GetTransform()), g, r), true);
        ShowAdded(part);
        double eps = InternalPair.ContactRatio(g, r);
        FeatMessage($"Вътрешна двойка z{g.Teeth}/z{r.Teeth}: i = {Geo.F(Math.Round((double)r.Teeth / g.Teeth, 4))} (въртят се в една посока), " +
                    $"междуосие a = {Geo.F(Math.Round(InternalPair.CenterDistance(g, r), 3))} мм" + (Math.Abs(r.ProfileShift - g.ProfileShift) > 1e-9 ? $", αw = {Geo.F(Math.Round(InternalPair.WorkingAngle(g, r) * 180 / Math.PI, 3))}°" : "") + $", εα = {Geo.F(Math.Round(eps, 2))}" + (eps < 1.1 ? " — твърде малко!" : "") +
                    ". Венецът е свързан с колелото.");
    }

    /// <summary>Настройките на планетарната предавка (за нова — и слънчевото колело).</summary>
    public class PlanetaryOptions
    {
        [System.ComponentModel.DisplayName("Модул m (мм)")] public double Module { get; set; } = 2;
        [System.ComponentModel.DisplayName("Слънчево колело — зъби zs")] public int SunTeeth { get; set; } = 20;
        [System.ComponentModel.DisplayName("Сателит — зъби zp")] public int PlanetTeeth { get; set; } = 20;
        [System.ComponentModel.DisplayName("Брой сателити")] public int Planets { get; set; } = 4;
        [System.ComponentModel.DisplayName("Ширина b (мм)")] public double Width { get; set; } = 20;
        [System.ComponentModel.DisplayName("Наклон β на слънчевото (°, 0 = право)")] public double HelixAngle { get; set; }
        [System.ComponentModel.DisplayName("Венец — външен Ø (мм, 0 = автоматично)")] public double RingOuterD { get; set; }
        [System.ComponentModel.DisplayName("Венец — отвори за закрепване")] public int RingHoles { get; set; } = 8;
        [System.ComponentModel.DisplayName("Водило (диск с щифтове за сателитите)")] public bool Carrier { get; set; } = true;
    }

    void PlanetaryCmd()
    {
        GearTemplate? sun = null;
        FeaturePart? sunPart = null;
        if (sel3D is FeaturePart sp && sp.Features.Count > 0 && sp.Features[0] is GearTemplate sg) { sun = sg; sunPart = sp; }
        if (sun is { IsBevel: true }) { FeatMessage("Планетарна предавка: слънчевото колело не може да е конично — изберете цилиндрично колело."); return; }
        var o = new PlanetaryOptions();
        if (sun != null) { o.Module = sun.Module; o.SunTeeth = sun.Teeth; o.Width = sun.Width; o.HelixAngle = sun.HelixAngle; o.PlanetTeeth = Math.Max(12, sun.Teeth); }
        var names = new List<string>();
        if (sun == null) names.AddRange(new[] { nameof(PlanetaryOptions.Module), nameof(PlanetaryOptions.SunTeeth) });
        names.AddRange(new[] { nameof(PlanetaryOptions.PlanetTeeth), nameof(PlanetaryOptions.Planets) });
        if (sun == null) names.AddRange(new[] { nameof(PlanetaryOptions.Width), nameof(PlanetaryOptions.HelixAngle) });
        names.AddRange(new[] { nameof(PlanetaryOptions.RingOuterD), nameof(PlanetaryOptions.RingHoles), nameof(PlanetaryOptions.Carrier) });
        string note = (sun != null ? $"Слънчевото колело е избраното „{sunPart!.Name}“. " : "Слънчевото колело се създава в началото на координатите. ") +
                      "Венецът има zr = zs + 2·zp зъба; сглобява се на равни ъгли, ако (zs + zr) се дели на броя сателити. " +
                      "При неподвижен венец и изход от водилото: i = 1 + zr/zs.";
        if (!FormDialog.Edit(this, "Планетарна предавка", o, note, names.ToArray())) return;
        if (sun == null)
        {
            sun = new GearTemplate { Module = o.Module, Teeth = o.SunTeeth, Width = o.Width, HelixAngle = o.HelixAngle, Keyway = true };
            sun.BoreD = Math.Max(0, Math.Floor(sun.RootD / 2.5 / 5) * 5);
            if (sun.BoreD < 8) { sun.BoreD = 0; sun.Keyway = false; }
            if (sun.Validate() is { } e0) { FeatMessage("Слънчевото колело: " + e0); return; }
        }
        else if (sun.Validate() is { } e0) { FeatMessage("Слънчевото колело: " + e0); return; }
        if (Planetary.Check(sun, o.PlanetTeeth, o.Planets) is { } e1) { FeatMessage("Планетарна предавка: " + e1); return; }

        undo.Push(doc);
        if (sunPart == null) sunPart = AddLinked(sun, Frame3D.Identity, false);
        var sunPose = Frame3D.From(sunPart.GetTransform());
        double sunDir = Templates.ChainAngle(doc, sunPart);
        GearTemplate? first = null;
        FeaturePart? firstPart = null;
        for (int k = 0; k < o.Planets; k++)
        {
            var pl = GearPair.Mate(sun, o.PlanetTeeth);
            pl.Keyway = false;   // сателитът се върти на щифт — без шпонка
            pl.Planet = true;
            if (pl.BoreD < 6) pl.BoreD = Math.Min(6, Math.Floor(pl.RootD / 2));
            pl.MateAngle = Math.Round(sunDir + 360.0 * k / o.Planets, 6);
            var pp = AddLinked(pl, GearPair.Pose(sunPose, sun, pl), false);
            if (k == 0) { first = pl; firstPart = pp; }
        }
        var ring = InternalPair.For(first!, Planetary.RingTeeth(sun.Teeth, o.PlanetTeeth));
        ring.MateAngle = first!.MateAngle + 180;
        ring.PlanetRing = true;
        ring.OuterD = o.RingOuterD;
        ring.Holes = Math.Max(0, o.RingHoles);
        if (ring.Validate() is { } e2)
        {
            ring.Holes = 0;
            if (ring.Validate() is { } e3) { ShowAdded(firstPart!); FeatMessage("Сателитите са добавени, но венецът не: " + e3); return; }
            FeatMessage("Венецът е без отвори: " + e2);
        }
        var rp = AddLinked(ring, InternalPair.Pose(Frame3D.From(firstPart!.GetTransform()), first, ring), true);
        ShowAdded(rp);
        string carrierNote = "";
        if (o.Carrier)
        {
            var c = new CarrierTemplate
            {
                Module = sun.Module, HelixAngle = sun.HelixAngle, SunTeeth = sun.Teeth, PlanetTeeth = o.PlanetTeeth, Planets = o.Planets,
                PinD = first.BoreD, PinLength = 1 + first.Width, Gap = 1, Thickness = Math.Max(6, Math.Round(sun.Module * 4)),
                BoreD = sun.BoreD, FirstAngle = first.MateAngle, MateLink = sun.Link,
            };
            if (c.Validate() != null) c.BoreD = 0;
            if (c.Validate() is { } ec) carrierNote = " Водило няма: " + ec;
            else
            {
                var cp = AddLinked(c, sunPose.Compose(Frame3D.AxisAngle(new System.Windows.Media.Media3D.Vector3D(0, 0, 1), -sun.Spin + c.FirstAngle * Math.PI / 180)), false);
                cp.Evaluate();
                viewer.Rebuild();
                carrierNote = $" Водило: {o.Planets} щифта Ø{Geo.F(c.PinD)} на радиус {Geo.F(Math.Round(c.Radius, 3))}, под колелата.";
            }
        }
        int zr = ring.Teeth;
        double a = GearPair.CenterDistance(sun, first);
        FeatMessage($"Планетарна предавка zs{sun.Teeth} / zp{o.PlanetTeeth} ×{o.Planets} / zr{zr}: i = 1 + zr/zs = {Geo.F(Math.Round(Planetary.Ratio(sun.Teeth, o.PlanetTeeth), 4))} " +
                    $"(венецът неподвижен, изход от водилото); радиус на водилото a = {Geo.F(Math.Round(a, 3))} мм; " +
                    $"εα слънце–сателит {Geo.F(Math.Round(GearPair.ContactRatio(sun, first), 2))}, сателит–венец {Geo.F(Math.Round(InternalPair.ContactRatio(first, ring), 2))}. " +
                    "Сателитите и водилото следват слънчевото колело, венецът — първия сателит (zr = zs + 2·zp и при смяна). ⟳ Завърти предавката — за движение." + carrierNote);
    }

    void Planetary_Click(object sender, RoutedEventArgs e) => PlanetaryCmd();

    // ───────────── 0.26: завъртане на предавката ─────────────

    void GearTurnCmd()
    {
        var root = sel3D is FeaturePart sp ? Templates.ChainRoot(doc, sp) : null;
        if (root == null)
        {
            FeatMessage("Завъртане: изберете колело (или свързан с него детайл — рейка, венец, водило) в 3D, после пак GEARTURN.");
            return;
        }
        var g = (GearTemplate)root.Features[0];
        if (g.Validate() is { } err) { FeatMessage("Колелото има грешка: " + err); return; }
        undo.Push(doc);
        var planet = Templates.PlanetSet(doc, root);
        // режим 0 — водилото стои; 1 — венецът стои, водилото се върти (редуктор)
        // плъзгачът върти входа: режими 0 и 1 — слънчевото; 2 — венеца (слънчевото стои).
        // d — завъртането на слънчевото, c — на водилото (рамката на сателитите)
        double Carrier(double t, int mode) => planet is { } ps ? mode switch { 1 => t * ps.Zs / (ps.Zs + ps.Zr), 2 => t * ps.Zr / (ps.Zs + ps.Zr), _ => 0 } : 0;
        double Sun(double t, int mode) => mode == 2 ? 0 : t;
        void Spin(double t, int mode) => Templates.Turn(doc, root, Sun(t, mode), Carrier(t, mode));
        // всички свързани детайли и началните им места
        var linked = Templates.Turn(doc, root, 0);
        var start = linked.ToDictionary(p => p, p => Frame3D.From(p.GetTransform()));
        double Angle(FeaturePart p)
        {
            var x = start[p].Inverse().Compose(Frame3D.From(p.GetTransform())).Rotate(new System.Windows.Media.Media3D.Vector3D(1, 0, 0));
            return Math.Atan2(x.Y, x.X);
        }
        double Move(FeaturePart p) => (Frame3D.From(p.GetTransform()).T - start[p].T).Length;

        // предавателните отношения за режима: пробно завъртане с малък ъгъл (рад на рад; при рейка — мм на рад)
        var ratios = new Dictionary<int, Dictionary<FeaturePart, double>>();
        Dictionary<FeaturePart, double> Ratios(int mode)
        {
            if (ratios.TryGetValue(mode, out var r)) return r;
            r = GearLoads.Ratios(doc, root, Sun(1, mode), Carrier(1, mode));
            return ratios[mode] = r;
        }
        double turned = 0;
        int lastMode = 0;
        string Status(int mode, double rpm)
        {
            var rr = Ratios(mode);
            var sb = new System.Text.StringBuilder();
            foreach (var p in linked)
            {
                double k = rr[p];
                string name = p.Name.Length > 30 ? p.Name[..30] + "…" : p.Name;
                string what;
                if (p.Features[0] is RackTemplate)
                    what = $"ход {Geo.F(Math.Round(Move(p), 2)),8} мм   v = {Geo.F(Math.Round(Math.Abs(k) * rpm * 2 * Math.PI, 1))} мм/мин";
                else if (Math.Abs(k) < 1e-6)
                    what = "стои";
                else
                {
                    double ang = Angle(p) * 180 / Math.PI;
                    what = $"{(ang >= 0 ? "+" : "")}{ang,7:0.0}°   i = {Geo.F(Math.Round(1 / k, 4)),7}   n = {Geo.F(Math.Round(k * rpm, 2))} об/мин " +
                           (k > 0 ? "(като водещото)" : "(обратно)");
                }
                sb.AppendLine($"{name,-32} {what}");
            }
            if (planet is { } ps)
                sb.AppendLine(mode switch
                {
                    1 => $"Редуктор: вход слънчевото, венецът стои, изход водилото — i = 1 + zr/zs = {Geo.F(Math.Round(1 + (double)ps.Zr / ps.Zs, 4))}",
                    2 => $"Вход венецът, слънчевото стои, изход водилото — i = 1 + zs/zr = {Geo.F(Math.Round(1 + (double)ps.Zs / ps.Zr, 4))} (i спрямо венеца)",
                    _ => $"Водилото стои: вход слънчевото, венецът — i = −zr/zs = {Geo.F(Math.Round(-(double)ps.Zr / ps.Zs, 4))}",
                });
            return sb.ToString().TrimEnd();
        }
        string info = $"Водещо: „{root.Name}“. Плъзгачът върти входа (водещото колело; в режим „слънчевото стои“ — венеца); свързаните колела, рейки и венци се движат според зацепването. " +
                      "Ъглите са спрямо началното положение (+ = обратно на часовника, в рамката на детайла); i = n вход / n детайл (минус = обратна посока).";
        string[]? modes = planet != null
            ? new[] { "Водилото стои — венецът се върти (i = −zr/zs)", "Венецът стои — водилото се върти (редуктор, i = 1 + zr/zs)", "Слънчевото стои — венецът е вход, водилото изход (i = 1 + zs/zr)" }
            : null;
        var w = new GearTurnWindow("⟳ Завърти предавката", info, modes, (deg, mode, rpm) =>
        {
            if (mode != lastMode)
            {
                // смяна на режима: в нулата в стария режим, после новият
                if (Math.Abs(turned) > 1e-12) Spin(-turned * Math.PI / 180, lastMode);
                turned = 0;
                lastMode = mode;
            }
            double d = (deg - turned) * Math.PI / 180;
            if (Math.Abs(d) > 1e-12) Spin(d, mode);
            turned = deg;
            viewer.UpdateTransforms();
            return Status(mode, rpm);
        }) { Owner = this };
        Tabs.SelectedIndex = 1;
        w.ShowDialog();
        if (w.Keep && Math.Abs(turned) > 1e-9)
        {
            MarkDirty();
            viewer.Rebuild();
            FeatMessage($"Предавката е завъртяна: водещото колело с {Geo.F(Math.Round(turned, 2))}°. Ctrl+Z я връща.");
        }
        else
        {
            if (Math.Abs(turned) > 1e-12) Spin(-turned * Math.PI / 180, lastMode);
            undo.Drop();
            viewer.Rebuild();
            FeatMessage("Завъртане: предавката е върната в началното положение.");
        }
    }

    void GearTurn_Click(object sender, RoutedEventArgs e) => GearTurnCmd();

    // ───────────── 0.29: сили и моменти ─────────────

    public class LoadOptions
    {
        [System.ComponentModel.DisplayName("Мощност на входа P (kW)")] public double Power { get; set; } = 1.5;
        [System.ComponentModel.DisplayName("Обороти на входа n (об/мин)")] public double Rpm { get; set; } = 1450;
        [System.ComponentModel.DisplayName("К.п.д. на едно зацепване η")] public double Efficiency { get; set; } = 0.98;
        [System.ComponentModel.DisplayName("Допустимо огъване σF (MPa)")] public double Allow { get; set; } = 150;
        [System.ComponentModel.DisplayName("Планетарна — режим")] public PlanetMode Mode { get; set; } = PlanetMode.RingFixed;
    [System.ComponentModel.DisplayName("Червяк — коефициент на триене μ")] public double Mu { get; set; } = 0.05;
    }

    static LoadOptions? lastLoad;

    void GearLoadCmd()
    {
        var root = sel3D is FeaturePart sp ? Templates.ChainRoot(doc, sp) : null;
        if (root == null)
        {
            FeatMessage("Сили и моменти: изберете колело (или свързан с него детайл) в 3D, после пак GEARLOAD.");
            return;
        }
        if (((GearTemplate)root.Features[0]).Validate() is { } err) { FeatMessage("Колелото има грешка: " + err); return; }
        var planet = Templates.PlanetSet(doc, root);
        var o = lastLoad != null ? CadDocument.Clone(lastLoad) : new LoadOptions();
        var names = new List<string> { nameof(LoadOptions.Power), nameof(LoadOptions.Rpm), nameof(LoadOptions.Efficiency), nameof(LoadOptions.Allow) };
        if (planet != null) names.Add(nameof(LoadOptions.Mode));
        bool worm = doc.Solids.OfType<FeaturePart>().Any(s => s.Features.Count > 0 && s.Features[0] is WormTemplate wt && wt.MateLink == ((GearTemplate)root.Features[0]).Link);
        if (worm) names.Add(nameof(LoadOptions.Mu));
        string note = $"Входът е „{root.Name}“" + (planet != null ? " (при „слънчевото стои“ — венецът)" : "") + (worm ? " (входът е червякът; μ ≈ 0,04–0,06 стомана/бронз със смазка, 0,08–0,1 без шлифоване)" : "") +
                      ". Допустимо огъване (ориентир): стомана C45 нормализирана ≈ 150, подобрена ≈ 220, закалена 40Cr ≈ 300, чугун ≈ 60 MPa. " +
                      "Пресмятането е приблизително (Луис, без динамичен коефициент) — за отговорни предавки проверете по ISO 6336.";
        if (!FormDialog.Edit(this, "Сили и моменти", o, note, names.ToArray())) return;
        if (o.Power <= 0 || o.Rpm <= 0 || o.Efficiency <= 0 || o.Efficiency > 1 || o.Allow <= 0 || o.Mu < 0 || o.Mu > 0.5)
        {
            FeatMessage("Мощността, оборотите и допустимото трябва да са над 0, к.п.д. — от 0 до 1, а μ — от 0 до 0,5.");
            return;
        }
        lastLoad = CadDocument.Clone(o);
        var rep = GearLoads.Compute(doc, root, o.Mode, o.Power, o.Rpm, o.Efficiency, o.Allow, o.Mu);
        viewer.UpdateTransforms();
        string head = $"{root.Name}: P = {Geo.F(o.Power)} kW при {Geo.F(o.Rpm)} об/мин, η = {Geo.F(o.Efficiency)}" +
                      (planet != null ? $", режим: {Describe(o.Mode)}" : "") +
                      (rep.Ok ? " — огъването е под допустимото." : " — има претоварени зъби!");
        new ReportWindow("⚖ Сили и моменти", head, rep.Text(), CAxisGcode.Ascii(root.Name).Replace(' ', '_') + "_sili.txt", rep.Ok) { Owner = this }.ShowDialog();
        var maxS = rep.Meshes.Count > 0 ? rep.Meshes.Max(m => Math.Max(m.SigmaA, m.SigmaB)) : 0;
        FeatMessage($"Сили и моменти: {rep.Meshes.Count} зацепвания, най-голямо огъване {Geo.F(Math.Round(maxS, 1))} MPa от допустими {Geo.F(o.Allow)}" + (rep.Ok ? " ✔" : " ✖"));
    }

    static string Describe(Enum e)
        => e.GetType().GetField(e.ToString())?.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
            .OfType<System.ComponentModel.DescriptionAttribute>().FirstOrDefault()?.Description ?? e.ToString();

    void GearLoad_Click(object sender, RoutedEventArgs e) => GearLoadCmd();
}
