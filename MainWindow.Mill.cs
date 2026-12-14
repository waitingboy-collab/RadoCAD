using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>Етап 0.59 — MILL / POCKET: 2.5D фрезоване (G-код за CNC фреза) по избраните затворени 2D контури.</summary>
public partial class MainWindow
{
    static MillOptions? lastMill;

    void MillCmd(MillOperation? operation = null)
    {
        var sel = Canvas2D.Selected();
        var contours = Mill25D.Contours(sel, doc.GetLayer);
        if (contours.IsEmpty)
        {
            MessageBox.Show(this,
                "Фрезоване: изберете в 2D поне един затворен контур — правоъгълник, окръжност или затворена полилиния.\n" +
                "Контурите вътре в друг контур са отвори (при изрязване) или острови (при джоб).\n" +
                "Отделни линии и дъги първо се слепват в полилиния (J).",
                "Фрезоване", MessageBoxButton.OK, MessageBoxImage.Information);
            if (Tabs.SelectedIndex != 0) Tabs.SelectedIndex = 0;
            return;
        }

        var o = lastMill != null ? CadDocument.Clone(lastMill) : new MillOptions();
        if (operation is { } op) o.Operation = op;
        int holes = contours.Groups.Sum(g => g.Holes.Count);
        int n = contours.Groups.Count;
        string note = $"Избран{(n == 1 ? "" : "и")}: {n} {(n == 1 ? "контур" : "контура")}" + (holes > 0 ? $" с {holes} {(holes == 1 ? "вътрешен" : "вътрешни")}" : "") + ". " +
                      "Z0 е горната страна на заготовката, фрезата слиза до −дълбочината на стъпки. " +
                      "Джоб: вътрешните контури остават (острови); изрязване: контурът отвън, отворите отвътре. " +
                      "Мостчетата (за изрязване и контурите) задържат детайла на последните милиметри.";
        while (true)
        {
            if (!FormDialog.Edit(this, "Фрезоване — джоб / контур (G-код)", o, note,
                    nameof(MillOptions.Operation), nameof(MillOptions.ToolDiameter), nameof(MillOptions.Depth), nameof(MillOptions.StepDown),
                    nameof(MillOptions.StepOverPercent), nameof(MillOptions.FinishAllowance), nameof(MillOptions.Direction),
                    nameof(MillOptions.Feed), nameof(MillOptions.PlungeFeed), nameof(MillOptions.Speed), nameof(MillOptions.RampAngle),
                    nameof(MillOptions.Tabs), nameof(MillOptions.TabWidth), nameof(MillOptions.TabHeight),
                    nameof(MillOptions.SafeZ), nameof(MillOptions.ZeroAtCorner), nameof(MillOptions.Arcs), nameof(MillOptions.Coolant),
                    nameof(MillOptions.Tool), nameof(MillOptions.ToolChange), nameof(MillOptions.Program), nameof(MillOptions.StartCode), nameof(MillOptions.SpindleOn),
                    nameof(MillOptions.EndCode), nameof(MillOptions.Rapid)))
                return;
            if (o.Validate() is not { } err) break;
            MessageBox.Show(this, err, "Фрезоване", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        lastMill = CadDocument.Clone(o);

        MillResult r;
        MillCheck chk;
        var groups = contours.Groups.ToList();
        try
        {
            r = Mill25D.Generate(groups, o);
            chk = Mill25D.Check(groups, o, r);
        }
        catch (Exception ex)
        {
            FeatMessage("Фрезоване: " + ex.Message);
            return;
        }
        int open = sel.Leaves().Count(e => e is LineEntity or ArcEntity or PolylineEntity && e.Outline() == null && !DiePattern.Construction(doc.GetLayer(e.Layer)));
        if (open > 0) r.Warnings.Add(open == 1 ? "1 незатворена линия/дъга е пропусната (слепете с J)." : $"{open} незатворени линии/дъги са пропуснати (слепете ги с J).");
        if (r.Moves.Count < 2)
        {
            FeatMessage("Фрезоване: няма път за фрезата — " + (r.Warnings.Count > 0 ? r.Warnings[0] : "контурите са по-малки от фрезата."));
            return;
        }

        string opName = o.Operation switch
        {
            MillOperation.CutOut => "изрязване",
            MillOperation.Pocket => "джоб",
            MillOperation.ProfileInside => "контур отвътре",
            MillOperation.ProfileOutside => "контур отвън",
            _ => "по линията",
        };
        string info = $"{char.ToUpper(opName[0])}{opName[1..]}: фреза Ø{Geo.F(o.ToolDiameter)}, дълбочина {Geo.F(o.Depth)} мм на {r.Levels} нива, " +
                      $"{r.Loops} хода; рязане {Geo.F(Math.Round(r.FeedLength))} мм, около {Math.Ceiling(r.Minutes)} мин; " +
                      $"{r.Code.Count(c => c == '\n')} реда програма." + (chk.Checked ? (chk.Ok ? " Проверка: ✔" : " Проверка: ✖ вижте вдясно") : "");
        string file = $"frezovane_{o.Operation.ToString().ToLowerInvariant()}.nc";
        if (!RequireLicense("G-код за фрезоване")) return;
        new MillWindow("Фрезоване — " + opName, info, r, chk, file) { Owner = this }.ShowDialog();
        FeatMessage("Фрезоване: " + info);
    }

    void Mill_Click(object sender, RoutedEventArgs e) => MillCmd();
    void Pocket_Click(object sender, RoutedEventArgs e) => MillCmd(MillOperation.Pocket);
}
