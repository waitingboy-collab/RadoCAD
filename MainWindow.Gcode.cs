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
        var found = FindDie();
        if (found == null)
        {
            int n = doc.Solids.OfType<FeaturePart>().Count(p => p.Features.Count > 0 && p.Features[0] is IPelletDie);
            FeatMessage(n == 0
                ? "G-код за C ос: няма матрица. „★ Шаблони“ → „Матрица за пелети — пръстеновидна“ или „— плоска“, после пак GCODE."
                : "G-код за C ос: изберете матрицата в 3D (щракване върху нея), после пак GCODE.");
            return;
        }
        var (part, die) = found.Value;
        if ((die as TemplateFeature)?.Validate() is { } err) { FeatMessage("Матрицата има грешка: " + err); return; }

        var o = lastCAxis.TryGetValue(die.Radial, out var prev) ? CadDocument.Clone(prev) : CAxisOptions.For(die);
        string note = die.Radial
            ? "Пръстен: нулата е оста на пръстена (X = радиус) и предното чело (Z0), материалът е към −Z; редовете са по Z, отворите — с въртене по C, пробиване отвън към оста (на струг — G87). Отворите по челото се пробиват по Z."
            : "Диск: нулата е центърът (X0) и горната страна (Z0); редовете са по X (радиус), отворите — с въртене по C. Разширението се прави след обръщане (M0).";
        if (!FormDialog.Edit(this, "G-код за C ос — " + part.Name, o, note,
                nameof(CAxisOptions.Program), nameof(CAxisOptions.Cycle), nameof(CAxisOptions.Rotary), nameof(CAxisOptions.DrillAxis),
                nameof(CAxisOptions.RowAxis), nameof(CAxisOptions.Lathe), nameof(CAxisOptions.Clearance), nameof(CAxisOptions.Peck),
                nameof(CAxisOptions.Overrun), nameof(CAxisOptions.Speed), nameof(CAxisOptions.Feed),
                nameof(CAxisOptions.ToolDrill), nameof(CAxisOptions.ToolRelief), nameof(CAxisOptions.ToolCone),
                nameof(CAxisOptions.ToolFace), nameof(CAxisOptions.Rapid)))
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
        new GcodeWindow("G-код за C ос — " + part.Name, info, code, file) { Owner = this }.ShowDialog();
        FeatMessage("G-код: " + info);
    }

    void Gcode_Click(object sender, RoutedEventArgs e) => GcodeCmd();
}
