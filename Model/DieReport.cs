using System.Text;

namespace RadoCAD.Model;

/// <summary>
/// Матрица за пелети (0.34): задаване на компресията L/d (с дълбочината на разширението) и отчет — отвори, профил,
/// отворена площ, мостове между отворите, маса, пробиване и инструменти.
/// </summary>
public static class DieReport
{
    static string F(double v, int dec = 2) => Geo.F(Math.Round(v, dec));

    /// <summary>Най-голямата възможна компресия (без разширение): (стената − входния конус)/d.</summary>
    public static double MaxCompression(IPelletDie d) => (d.Wall - PelletDie.ConeDepth(d)) / d.HoleD;

    /// <summary>
    /// Задава компресията L/d = ratio, като сменя дълбочината на разширението (входът и стената остават).
    /// Ако няма разширение, Ø му става d + 2 мм. При L = стената − входа разширението се маха.
    /// Връща грешка (и не сменя нищо) или null.
    /// </summary>
    public static string? SetCompression(IPelletDie die, double ratio)
    {
        if (die is not RingDieTemplate && die is not FlatDieTemplate && die is not ImportedDieTemplate) return "Непознат вид матрица.";
        if (ratio <= 0) return "Компресията трябва да е по-голяма от 0.";
        double d = die.HoleD, cd = PelletDie.ConeDepth(die), max = MaxCompression(die);
        if (ratio > max + 1e-9) return $"Най-голямата компресия при тази стена и вход е 1:{F(max)} (без разширение) — увеличете стената или намалете входа.";
        double reliefD = die.ReliefD > d + 1e-9 ? die.ReliefD : d + 2, depth;
        if (Math.Abs(ratio - max) < 1e-9) { reliefD = die.ReliefD; depth = 0; }
        else
        {
            double tip = die.ReliefTip > 0 ? (reliefD - d) / 2 / Math.Tan(Math.Clamp(die.ReliefTip, 10, 170) * Math.PI / 360) : 0;
            depth = die.Wall - cd - tip - ratio * d;
            if (depth < 0.5) return $"Разширението би било по-плитко от 0,5 мм — за 1:{F(ratio)} махнете разширението (компресия 1:{F(max)}) или изберете по-малка.";
        }
        var t = (TemplateFeature)die;
        double oldD = die.ReliefD, oldDepth = die.ReliefDepth;
        void Set(double rD, double dep)
        {
            switch (t)
            {
                case RingDieTemplate r: r.ReliefD = rD; r.ReliefDepth = dep; break;
                case FlatDieTemplate f: f.ReliefD = rD; f.ReliefDepth = dep; break;
                case ImportedDieTemplate m: m.ReliefD = rD; m.ReliefDepth = dep; break;
            }
        }
        Set(reliefD, Math.Round(depth, 3));
        if (t.Validate() is { } err)
        {
            Set(oldD, oldDepth);
            return "С тази компресия матрицата има грешка: " + err;
        }
        return null;
    }

    /// <summary>Най-тесните мостове (мм): по реда (между съседни отвори) и между редовете — по входа и по изхода.</summary>
    public static (double InRow, double BetweenRows) Bridges(IPelletDie die)
    {
        double inW = PelletDie.ConeDepth(die) > 0 ? die.InletD : die.HoleD;
        double outW = PelletDie.Relief(die) > 0 ? die.ReliefD : die.HoleD;
        var rows = die.Rows();
        double inRow = double.MaxValue, between = double.MaxValue;
        switch (die)
        {
            case RingDieTemplate r:
            {
                double ri = r.InnerD / 2, ro = r.OuterD / 2, st = 2 * Math.PI / r.PerRow;
                inRow = Math.Min(2 * ri * Math.Sin(st / 2) - inW, 2 * ro * Math.Sin(st / 2) - outW);
                if (rows.Count > 1)
                {
                    // съседните редове: при шахматно — отместени с половин стъпка
                    double sIn = r.Staggered ? ri * Math.Sin(st / 2) : 0, sOut = r.Staggered ? ro * Math.Sin(st / 2) : 0;
                    between = Math.Min(Math.Sqrt(r.RowPitch * r.RowPitch + sIn * sIn) - inW, Math.Sqrt(r.RowPitch * r.RowPitch + sOut * sOut) - outW);
                }
                break;
            }
            case FlatDieTemplate f:
            {
                double w = Math.Max(inW, outW);
                foreach (var row in rows) inRow = Math.Min(inRow, 2 * row.Pos * Math.Sin(Math.PI / row.Count) - w);
                // между редовете: най-близките центрове на два съседни реда (по ъглите им)
                for (int k = 0; k + 1 < rows.Count; k++)
                {
                    var a = rows[k]; var b = rows[k + 1];
                    double best = double.MaxValue;
                    for (int i = 0; i < a.Count; i++)
                    {
                        double ta = a.Angle(i) * Math.PI / 180;
                        // най-близкият отвор от реда b по ъгъл
                        double j = Math.Round((a.Angle(i) - b.StartDeg) / b.StepDeg);
                        for (int dj = -1; dj <= 1; dj++)
                        {
                            double tb = b.Angle((int)j + dj) * Math.PI / 180;
                            double dist = Math.Sqrt(a.Pos * a.Pos + b.Pos * b.Pos - 2 * a.Pos * b.Pos * Math.Cos(ta - tb));
                            best = Math.Min(best, dist);
                        }
                    }
                    between = Math.Min(between, best - w);
                }
                break;
            }
            case ImportedDieTemplate:
            {
                // произволна шарка: най-близките центрове (по реда и между редовете)
                double w = Math.Max(inW, outW);
                var (same, other) = DiePattern.MinCenterDistance(rows, 3 * w);
                inRow = double.IsInfinity(same) ? double.MaxValue : same - w;
                between = double.IsInfinity(other) ? double.MaxValue : other - w;
                break;
            }
        }
        return (inRow, rows.Count > 1 ? between : double.NaN);
    }

    /// <summary>Отчетът (текст).</summary>
    public static string Text(IPelletDie die, Solid3D part, CAxisOptions o)
    {
        var sb = new StringBuilder();
        void L(string s = "") => sb.AppendLine(s);
        var rows = die.Rows();
        int n = PelletDie.HoleCount(die);
        double d = die.HoleD, cd = PelletDie.ConeDepth(die), rd = PelletDie.Relief(die), rc = PelletDie.ReliefCone(die), wl = PelletDie.WorkLength(die);
        L(part.Name);
        switch (die)
        {
            case RingDieTemplate r:
                L($"Пръстеновидна: Ø{F(r.InnerD)} вътре / Ø{F(r.OuterD)} вън × {F(r.Width)} ширина, стена {F(r.Wall)} мм" + (r.InnerChamfer > 0 ? $", фаски {F(r.InnerChamfer)}×45°" : "") + (r.HasFlange ? $", фланец Ø{F(r.FlangeD)}×{F(r.FlangeLength)}" + (r.FlangeBoth ? " ×2" : "") : ""));
                L($"Отвори: {r.RowCount} реда × {r.PerRow} = {n}" + (r.Staggered ? ", шахматно" : "") + $"; стъпка по C 360°/{r.PerRow} = {F(360.0 / r.PerRow, 4)}°, между редовете {F(r.RowPitch)} мм");
                L($"Работна (вътрешна) повърхнина: {F(Math.PI * r.InnerD * r.Width / 100, 1)} см², отворена площ {F(r.OpenArea, 1)} %");
                break;
            case FlatDieTemplate f:
                L($"Плоска: Ø{F(f.OuterD)} × {F(f.Thickness)} дебелина, централен отвор Ø{F(f.CenterD)}");
                L($"Отвори: {rows.Count} реда, общо {n}" + (f.Staggered ? ", шахматно" : ""));
                foreach (var row in rows) L($"   ред Ø{F(2 * row.Pos)}: {row.Count} отв., стъпка {F(2 * Math.PI * row.Pos / row.Count)} мм ({F(row.StepDeg, 4)}°)");
                L($"Работна повърхнина: {F(Math.PI * (f.OuterD * f.OuterD - f.CenterD * f.CenterD) / 400, 1)} см², отворена площ {F(f.OpenArea, 1)} %");
                break;
            case ImportedDieTemplate m:
                L($"Плоска от DXF шарка" + (m.SourceName != null ? $" „{m.SourceName}“" : "") + $": Ø{F(m.OuterD)} × {F(m.Thickness)} дебелина, централен отвор Ø{F(m.CenterD)}");
                L($"Отвори: {rows.Count} реда (по радиус, толеранс {F(m.RowTolerance, 3)} мм), общо {n}; най-голямо отклонение от радиуса на реда {F(m.MaxDeviation, 3)} мм");
                foreach (var row in rows.Take(40))
                    L($"   ред Ø{F(2 * row.Pos, 3)}: {row.Count} отв." + (row.Irregular ? " — неравномерна стъпка (ъглите от DXF)" : $", стъпка {F(2 * Math.PI * row.Pos / row.Count)} мм ({F(row.StepDeg, 4)}°)"));
                if (rows.Count > 40) L($"   … още {rows.Count - 40} реда");
                L($"Работна повърхнина: {F(Math.PI * (m.OuterD * m.OuterD - m.CenterD * m.CenterD) / 400, 1)} см², отворена площ {F(m.OpenArea, 1)} %");
                break;
        }
        L();
        L("Профил на отвора (от входа към изхода):");
        if (cd > 0) L($"   вход — конус Ø{F(die.InletD)} / {F(die.InletAngle)}°, дълбочина {F(cd, 3)} мм");
        L($"   работна част Ø{F(d)} × L = {F(wl, 3)} мм");
        if (rd > 0) L($"   разширение Ø{F(die.ReliefD)} × {F(rd, 3)} мм" + (rc > 0 ? $" + конус от свредлото {F(die.ReliefTip)}° ({F(rc, 3)} мм)" : " (плоско дъно)"));
        L($"Компресия L/d = 1:{F(wl / d)}   (най-голямата при тази стена и вход — 1:{F(MaxCompression(die))})");
        var (inRow, between) = Bridges(die);
        L();
        L($"Най-тесен мост по реда: {F(inRow)} мм" + (inRow < 1.5 ? "  ⚠ под 1,5 мм — рискът от пукнатини е голям" : ""));
        if (!double.IsNaN(between)) L($"Най-тесен мост между редовете: {F(between)} мм" + (between < 1.5 ? "  ⚠ под 1,5 мм" : ""));
        var mp = MassCalc.Of(part);
        L();
        L($"Обем {F(mp.Volume / 1000, 1)} см³, маса {F(mp.Mass, 2)} кг ({(part.Material == MaterialKind.Custom ? $"плътност {F(part.Density, 0)} kg/m³" : Materials.Name(part.Material))})");
        L();
        L("Пробиване (с подразбиращите се настройки на G-кода):");
        double total = 0;
        foreach (var op in CAxisGcode.Ops(die, o))
        {
            int k = op.Row is { } fr ? fr.Count : n;
            double len = Math.Abs(op.End - op.Start) * k / 1000;
            total += len;
            L($"   T{op.Tool} Ø{F(op.Diameter)} {op.Name}: {k} × {F(Math.Abs(op.End - op.Start), 1)} мм = {F(len, 1)} м");
        }
        L($"Общо {F(total, 1)} м ход с подаване, около {Math.Ceiling(CAxisGcode.Minutes(die, o))} мин машинно време (F{F(o.Feed, 0)}).");
        return sb.ToString();
    }
}
