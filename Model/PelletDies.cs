using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Ред отвори на матрица: положение (Z по пръстена или радиус на диска), брой и ъгъл на първия отвор (°).</summary>
public readonly record struct DieRow(double Pos, int Count, double StartDeg)
{
    public double StepDeg => 360.0 / Count;
    /// <summary>Точните ъгли (°) на отворите — за шарка, внесена от DXF (неравномерна стъпка); null = равна стъпка.</summary>
    public double[]? Angles { get; init; }
    /// <summary>Стъпката не е равна (ъглите са от внесена шарка).</summary>
    public bool Irregular => Angles != null;
    public double Angle(int i) => Angles != null ? Angles[((i % Count) + Count) % Count] + 360.0 * Math.Floor((double)i / Count) : StartDeg + StepDeg * i;
}

/// <summary>Матрица за преса за пелети: отворите се пробиват с въртене по C ос.
/// Отворът: вход (конус) Ø Dk → работна част Ø d → разширение Ø Dr към изхода.</summary>
public interface IPelletDie
{
    /// <summary>true = пръстеновидна (радиални отвори), false = плоска (аксиални).</summary>
    bool Radial { get; }
    List<DieRow> Rows();
    double HoleD { get; }
    double InletD { get; }
    double InletAngle { get; }
    double ReliefD { get; }
    double ReliefDepth { get; }
    /// <summary>Ъгъл на върха на свредлото в дъното на разширението (°, 0 = плоско дъно).</summary>
    double ReliefTip { get; }
    /// <summary>Дебелината на стената по оста на отвора.</summary>
    double Wall { get; }
    string PartName();
}

public static class PelletDie
{
    public static int HoleCount(IPelletDie d) => d.Rows().Sum(r => r.Count);

    /// <summary>Дълбочина на входния конус (по оста на отвора).</summary>
    public static double ConeDepth(IPelletDie d)
        => d.InletD > d.HoleD + 1e-9 ? (d.InletD - d.HoleD) / 2 / Math.Tan(Math.Clamp(d.InletAngle, 10, 170) * Math.PI / 360) : 0;

    public static double Relief(IPelletDie d) => d.ReliefD > d.HoleD + 1e-9 && d.ReliefDepth > 0 ? d.ReliefDepth : 0;

    /// <summary>Дълбочината на конуса от върха на свредлото под разширението (0 = плоско дъно).</summary>
    public static double ReliefCone(IPelletDie d)
        => Relief(d) > 0 && d.ReliefTip > 0 ? (d.ReliefD - d.HoleD) / 2 / Math.Tan(Math.Clamp(d.ReliefTip, 10, 170) * Math.PI / 360) : 0;

    /// <summary>Работна (пресоваща) дължина на отвора.</summary>
    public static double WorkLength(IPelletDie d) => d.Wall - ConeDepth(d) - Relief(d) - ReliefCone(d);

    /// <summary>Степен на компресия L/d.</summary>
    public static double Compression(IPelletDie d) => WorkLength(d) / d.HoleD;

    /// <summary>Най-големият диаметър на отвора (за проверка на разстоянията).</summary>
    public static double MaxD(IPelletDie d)
        => Math.Max(d.HoleD, Math.Max(ConeDepth(d) > 0 ? d.InletD : 0, Relief(d) > 0 ? d.ReliefD : 0));

    /// <summary>Обща проверка на отвора.</summary>
    public static string? ValidateHole(IPelletDie d)
    {
        if (d.HoleD <= 0) return "Диаметърът на отвора трябва да е по-голям от 0.";
        if (d.InletD < 0 || d.ReliefD < 0 || d.ReliefDepth < 0) return "Входът и разширението не могат да са отрицателни (0 = няма).";
        if (d.InletD > 0 && d.InletD < d.HoleD - 1e-9) return "Входът (конусът) трябва да е по-голям от отвора (или 0 = без конус).";
        if (d.ReliefD > 0 && d.ReliefD < d.HoleD - 1e-9) return "Разширението трябва да е по-голямо от отвора (или 0 = без разширение).";
        if (d.InletD > d.HoleD && (d.InletAngle < 20 || d.InletAngle > 150)) return "Ъгълът на входния конус трябва да е от 20° до 150°.";
        if (d.ReliefTip != 0 && (d.ReliefTip < 60 || d.ReliefTip > 150)) return "Ъгълът на върха в дъното на разширението трябва да е от 60° до 150° (свредло — 118°) или 0 = плоско дъно.";
        if (WorkLength(d) < 0.5) return "Входът и разширението заемат цялата стена — няма работна дължина на отвора.";
        return null;
    }

    /// <summary>Профилът на отвора: (разстояние по оста от „входа“, радиус) от входа към изхода;
    /// първата и последната точка са на повърхнините.</summary>
    public static List<(double S, double Rho)> Profile(IPelletDie d)
    {
        double cd = ConeDepth(d), rd = Relief(d), rc = ReliefCone(d), w = d.Wall;
        var l = new List<(double, double)>();
        if (cd > 0) { l.Add((0, d.InletD / 2)); l.Add((cd, d.HoleD / 2)); }
        else l.Add((0, d.HoleD / 2));
        if (rd > 0 && rc > 0) { l.Add((w - rd - rc, d.HoleD / 2)); l.Add((w - rd, d.ReliefD / 2)); l.Add((w, d.ReliefD / 2)); }   // конус от свредлото
        else if (rd > 0) { l.Add((w - rd, d.HoleD / 2)); l.Add((w - rd, d.ReliefD / 2)); l.Add((w, d.ReliefD / 2)); }
        else l.Add((w, d.HoleD / 2));
        return l;
    }

    public static string Describe(IPelletDie d)
    {
        var s = $"отвор Ø{Geo.F(d.HoleD)}";
        if (ConeDepth(d) > 0) s += $", вход Ø{Geo.F(d.InletD)}/{Geo.F(d.InletAngle)}°";
        if (Relief(d) > 0) s += $", разширение Ø{Geo.F(d.ReliefD)}×{Geo.F(d.ReliefDepth)}" + (ReliefCone(d) > 0 ? $" (връх {Geo.F(d.ReliefTip)}°)" : "");
        return s + $"; L = {Geo.F(Math.Round(WorkLength(d), 2))}, компресия 1:{Geo.F(Math.Round(Compression(d), 2))}";
    }

    /// <summary>Отворите в профила на сечението: затворен контур в равнината (a — напречно, s — по оста),
    /// a0 = центърът, s0 = входът, dir = посоката на s.</summary>
    public static List<Point> SectionOutline(IPelletDie d, double a0, double s0, double dir)
    {
        var prof = Profile(d);
        var l = new List<Point>();
        foreach (var (s, r) in prof) l.Add(new Point(a0 + r, s0 + dir * s));
        for (int i = prof.Count - 1; i >= 0; i--) l.Add(new Point(a0 - prof[i].Rho, s0 + dir * prof[i].S));
        return l;
    }
}

/// <summary>
/// Пръстеновидна матрица: пръстен Ø вътре × Ø вън × ширина, с радиални отвори в редове (по желание шахматно).
/// Входът (конусът) е отвътре — там ролките пресоват; разширението е отвън.
/// Отворите на един ред се пробиват с въртене по C ос: стъпка 360°/брой.
/// </summary>
public class RingDieTemplate : TemplateFeature, IPelletDie
{
    [DisplayName("Вътрешен диаметър (мм)")] public double InnerD { get; set; } = 250;
    [DisplayName("Външен диаметър (мм)")] public double OuterD { get; set; } = 330;
    [DisplayName("Ширина на пръстена (мм)")] public double Width { get; set; } = 120;
    [DisplayName("Редове отвори")] public int RowCount { get; set; } = 8;
    [DisplayName("Стъпка между редовете (мм)")] public double RowPitch { get; set; } = 10;
    [DisplayName("Отвори в ред (по C)")] public int PerRow { get; set; } = 72;
    [DisplayName("Шахматно (всеки втори ред с половин стъпка)")] public bool Staggered { get; set; } = true;
    [DisplayName("Отвор (работен) Ø d (мм)")] public double HoleD { get; set; } = 6;
    [DisplayName("Вход — конус Ø отвътре (мм, 0 = няма)")] public double InletD { get; set; } = 9;
    [DisplayName("Ъгъл на входния конус (°)")] public double InletAngle { get; set; } = 60;
    [DisplayName("Разширение Ø отвън (мм, 0 = няма)")] public double ReliefD { get; set; } = 8;
    [DisplayName("Дълбочина на разширението (мм)")] public double ReliefDepth { get; set; } = 12;
    [DisplayName("Разширение — ъгъл на върха (°, 0 = плоско дъно, свредло 118°)")] public double ReliefTip { get; set; }
    [DisplayName("Сегменти на отвор")] public int HoleSegments { get; set; } = 12;
    [DisplayName("Отвори за закрепване по челото (брой, 0 = няма)")] public int FaceHoles { get; set; }
    [DisplayName("Закрепване — Ø на отвора (мм, под резба)")] public double FaceHoleD { get; set; } = 10.2;
    [DisplayName("Закрепване — дълбочина (мм)")] public double FaceHoleDepth { get; set; } = 15;
    [DisplayName("Закрепване — Ø на окръжността (мм, 0 = средата на стената)")] public double FaceCircleD { get; set; }
    [DisplayName("Закрепване — ъгъл на първия (°)")] public double FaceStartDeg { get; set; }
    [DisplayName("Закрепване и на двете чела")] public bool FaceBoth { get; set; }
    [DisplayName("Фаска по вътрешните ръбове (мм × 45°, 0 = няма)")] public double InnerChamfer { get; set; }
    [DisplayName("Фланец (яка) — Ø (мм, 0 = няма)")] public double FlangeD { get; set; }
    [DisplayName("Фланец — дължина по оста (мм)")] public double FlangeLength { get; set; } = 15;
    [DisplayName("Фланец от двете страни")] public bool FlangeBoth { get; set; }

    [JsonIgnore, Browsable(false)] public bool HasFlange => FlangeD > 0 && FlangeLength > 0;
    /// <summary>Радиусът, извън който инструментът минава безопасно по оста на пръстена (над фланеца).</summary>
    [JsonIgnore, Browsable(false)] public double SafeR => HasFlange ? Math.Max(OuterD, FlangeD) / 2 : OuterD / 2;

    [JsonIgnore, Browsable(false)] public bool Radial => true;
    [JsonIgnore, Browsable(false)] public double Wall => (OuterD - InnerD) / 2;

    public override string Kind() => "Шаблон: пръстеновидна матрица";
    public override string Title() => "Матрица за пелети — пръстеновидна (C ос)";
    public override string PartName() => $"Матрица Ø{F(InnerD)}/Ø{F(OuterD)}×{F(Width)}";
    public override string Summary() => $"Ø{F(InnerD)}/Ø{F(OuterD)}×{F(Width)}, {RowCount}×{PerRow} = {RowCount * PerRow} отв. Ø{F(HoleD)}" + (Staggered ? " шахматно" : "")
                                        + $", компресия 1:{F(Math.Round(PelletDie.Compression(this), 2))}";

    /// <summary>Z на първия ред (редовете са центрирани по ширината).</summary>
    double FirstZ => (Width - (RowCount - 1) * RowPitch) / 2;

    public List<DieRow> Rows()
    {
        var l = new List<DieRow>();
        double step = 360.0 / Math.Max(1, PerRow);
        for (int k = 0; k < RowCount; k++)
            l.Add(new DieRow(FirstZ + k * RowPitch, PerRow, Staggered && k % 2 == 1 ? step / 2 : 0));
        return l;
    }

    /// <summary>Отворена площ (сумата от сеченията на отворите / вътрешната повърхнина), %.</summary>
    [JsonIgnore, Browsable(false)] public double OpenArea => PelletDie.HoleCount(this) * Math.PI * HoleD * HoleD / 4 / (Math.PI * InnerD * Width) * 100;

    public override string? Validate()
    {
        if (InnerD <= 0 || OuterD <= InnerD) return "Външният диаметър трябва да е по-голям от вътрешния.";
        if (Width <= 0) return "Ширината трябва да е по-голяма от 0.";
        if (RowCount < 1 || RowCount > 200) return "Редовете трябва да са от 1 до 200.";
        if (PerRow < 3 || PerRow > 2000) return "Отворите в ред трябва да са от 3 до 2000.";
        if (RowCount * PerRow > 30000) return "Твърде много отвори (най-много 30 000).";
        if (HoleSegments < 6 || HoleSegments > 48) return "Сегментите на отвор трябва да са от 6 до 48.";
        if (PelletDie.ValidateHole(this) is { } e) return e;
        double ri = InnerD / 2, ro = OuterD / 2, dm = PelletDie.MaxD(this);
        if (RowCount > 1 && RowPitch < dm + 0.4) return $"Стъпката между редовете е по-малка от най-широката част на отвора (Ø{F(dm)}) — увеличете я.";
        if (FirstZ < dm / 2 + 0.5) return "Редовете не се побират в ширината — намалете редовете или стъпката, или увеличете ширината.";
        double step = 2 * Math.PI / PerRow;
        double inW = PelletDie.ConeDepth(this) > 0 ? InletD : HoleD, outW = PelletDie.Relief(this) > 0 ? ReliefD : HoleD;
        if (inW / 2 >= ri * 0.95 || ri * step - 2 * ri * Math.Asin(inW / 2 / ri) < 0.3)
            return $"Отворите не се побират отвътре: на Ø{F(InnerD)} стъпката е {F(Math.Round(ri * step, 2))} мм — намалете отворите в ред или входа.";
        if (ro * step - 2 * ro * Math.Asin(outW / 2 / ro) < 0.3)
            return "Отворите не се побират отвън — намалете отворите в ред или разширението.";
        // повърхнините на пръстена се извиват: равнините на стъпалата трябва да са вътре в стената
        double sOut = Math.Sqrt(ro * ro - outW * outW / 4);
        if (ro - PelletDie.Relief(this) > sOut - 0.05 && PelletDie.Relief(this) > 0) return "Разширението е твърде плитко за кривината на пръстена — увеличете дълбочината му.";
        if (InnerChamfer < 0) return "Фаската не може да е отрицателна (0 = няма).";
        if (InnerChamfer > 0 && InnerChamfer > Wall / 2) return $"Фаската е твърде голяма — най-много половината стена ({F(Math.Round(Wall / 2, 1))} мм).";
        if (InnerChamfer > 0 && InnerChamfer > FirstZ - inW / 2 - 0.5) return $"Фаската стига до входа на крайния ред отвори — най-много {F(Math.Round(Math.Max(0, FirstZ - inW / 2 - 0.5), 1))} мм.";
        if (FlangeD < 0 || FlangeLength < 0) return "Фланецът не може да е с отрицателни размери (Ø 0 = няма).";
        if (HasFlange)
        {
            if (FlangeD < OuterD + 2) return $"Фланецът трябва да е поне с 2 мм по-голям от външния Ø (над Ø{F(OuterD + 2)}).";
            if (FlangeD > OuterD * 1.6) return $"Фланецът е твърде голям — най-много Ø{F(Math.Floor(OuterD * 1.6))}.";
            if (FlangeLength > FirstZ - outW / 2 - 0.5) return $"Фланецът закрива изходите на крайния ред отвори — дължината му трябва да е до {F(Math.Round(Math.Max(0, FirstZ - outW / 2 - 0.5), 1))} мм.";
        }
        if (FaceHoles < 0 || FaceHoles > 64) return "Отворите за закрепване трябва да са от 0 до 64.";
        if (FaceRow() is { } fr)
        {
            double hd = FaceHoleD / 2;
            // навън — до фланеца, ако е на всяко чело с отвори
            double lim = HasFlange && (FlangeBoth || !FaceBoth) ? FlangeD / 2 : ro;
            if (fr.Pos - hd < ri + Math.Max(0, InnerChamfer) + 1 || fr.Pos + hd > lim - 1) return $"Отворите за закрепване излизат от стената или стигат до фаската — окръжността им трябва да е между Ø{F(InnerD + 2 * Math.Max(0, InnerChamfer) + FaceHoleD + 2)} и Ø{F(2 * lim - FaceHoleD - 2)}.";
            if (fr.Pos + hd > ro - 1 && FaceHoleDepth + 0.3 * FaceHoleD > FlangeLength - 0.5)
                return $"Отворите за закрепване са във фланеца — дълбочината им (с върха на свредлото) трябва да е до {F(Math.Round(FlangeLength - 0.5 - 0.3 * FaceHoleD, 1))} мм, иначе излизат през стъпалото.";
            if (fr.Count > 1 && fr.Pos * Math.Sin(Math.PI / fr.Count) < hd + 0.5) return "Отворите за закрепване се застъпват — намалете броя или диаметъра.";
            if (FaceHoleDepth + 0.3 * FaceHoleD > FirstZ - dm / 2 - 0.5) return $"Отворите за закрепване са твърде дълбоки — стигат до първия ред (най-много {F(Math.Round(FirstZ - dm / 2 - 0.5 - 0.3 * FaceHoleD, 1))} мм).";
        }
        return null;
    }

    protected override List<Csg.Poly> Body()
    {
        double ri = InnerD / 2, ro = OuterD / 2;
        int seg = Math.Clamp(HoleSegments, 6, 48);
        var prof = PelletDie.Profile(this);
        var rows = Rows();
        // пояси по Z: граници по средата между редовете
        var bounds = new List<double> { 0 };
        for (int k = 0; k + 1 < rows.Count; k++) bounds.Add((rows[k].Pos + rows[k + 1].Pos) / 2);
        bounds.Add(Width);
        // фаската по вътрешните ръбове: вътрешният цилиндър е от ch до Width − ch
        double ch = Math.Max(0, InnerChamfer);
        var boundsI = new List<double>(bounds);
        boundsI[0] = ch; boundsI[^1] = Width - ch;
        // фланецът: външният цилиндър (с отворите) е от fl0 до fl1
        double fl0 = HasFlange ? FlangeLength : 0, fl1 = HasFlange && FlangeBoth ? Width - FlangeLength : Width, rfl = FlangeD / 2;
        var boundsO = new List<double>(bounds);
        boundsO[0] = fl0; boundsO[^1] = fl1;

        PerfSurface Surf(double R, bool inward) => new()
        {
            Map3 = (a, z) => new Point3D(R * Math.Cos(a), R * Math.Sin(a), z),
            Map2 = (a, z) => new Point(a * R, z),
            Flip = inward,
            Uniform = 96,
        };
        var inner = Surf(ri, true);
        var outer = Surf(ro, false);
        var kit = new MeshKit();

        for (int k = 0; k < rows.Count; k++)
        {
            var row = rows[k];
            double step = 2 * Math.PI / row.Count, a0 = row.StartDeg * Math.PI / 180;
            var ci = new List<PerfSurface.Cell>();
            var co = new List<PerfSurface.Cell>();
            for (int j = 0; j < row.Count; j++)
            {
                double th = a0 + j * step, zc = row.Pos;
                var c = Math.Cos(th); var s = Math.Sin(th);
                var radial = new Vector3D(c, s, 0); var tang = new Vector3D(-s, c, 0); var ax = new Vector3D(0, 0, 1);
                // пръстен от точки на разстояние sAx по оста на отвора, радиус rho; на повърхнина R — върху цилиндъра
                List<Point3D> Plane(double sAx, double rho) => Enumerable.Range(0, seg).Select(i =>
                {
                    double f = 2 * Math.PI * i / seg;
                    return (Point3D)(radial * sAx + tang * (rho * Math.Cos(f)) + ax * (zc + rho * Math.Sin(f)));
                }).ToList();
                (List<Point3D> P3, List<Point> P2) OnCyl(double R, double rho)
                {
                    var p3 = new List<Point3D>(seg); var p2 = new List<Point>(seg);
                    for (int i = 0; i < seg; i++)
                    {
                        double f = 2 * Math.PI * i / seg;
                        double a = th + Math.Asin(rho * Math.Cos(f) / R), z = zc + rho * Math.Sin(f);
                        p3.Add(new Point3D(R * Math.Cos(a), R * Math.Sin(a), z));
                        p2.Add(new Point(a * R, z));
                    }
                    return (p3, p2);
                }
                var (i3, i2) = OnCyl(ri, prof[0].Rho);
                var (o3, o2) = OnCyl(ro, prof[^1].Rho);
                var tube = new List<List<Point3D>> { i3 };
                for (int p = 1; p + 1 < prof.Count; p++) tube.Add(Plane(ri + prof[p].S, prof[p].Rho));
                tube.Add(o3);
                for (int p = 0; p + 1 < tube.Count; p++) kit.Tube(tube[p], tube[p + 1], true);
                ci.Add(new PerfSurface.Cell(th - step / 2, th + step / 2, i2, i3));
                co.Add(new PerfSurface.Cell(th - step / 2, th + step / 2, o2, o3));
            }
            inner.Bands.Add(new PerfSurface.Band(boundsI[k], boundsI[k + 1], ci));
            outer.Bands.Add(new PerfSurface.Band(boundsO[k], boundsO[k + 1], co));
        }
        // отворите за закрепване: ъглите на клетките им влизат и в ръбовете на цилиндрите
        var faceRow = FaceRow();
        bool front = faceRow != null, back = faceRow != null && FaceBoth;
        List<double> FaceCells()
        {
            var a = new List<double>();
            double st = 2 * Math.PI / faceRow!.Value.Count;
            for (int i = 0; i < faceRow.Value.Count; i++) a.Add(faceRow.Value.Angle(i) * Math.PI / 180 - st / 2);
            return a;
        }
        if (front) { inner.Extra.Add((ch, FaceCells())); outer.Extra.Add((fl0, FaceCells())); }
        if (back) { inner.Extra.Add((Width - ch, FaceCells())); outer.Extra.Add((fl1, FaceCells())); }
        inner.Build(kit);
        outer.Build(kit);
        var up = new Vector3D(0, 0, 1);
        void Face(double z, bool holes, bool down)
        {
            // вътрешният ръб на челото: на ri + ch (фаската — конус от ръба на вътрешния цилиндър)
            double zi = down ? ch : Width - ch, re = ri + ch;
            var edgeA = inner.Samples(zi);
            var edge3 = edgeA.Select(a => new Point3D(re * Math.Cos(a), re * Math.Sin(a), z)).ToList();
            if (ch > 0) kit.Tube(inner.Ring(zi), edge3, !down);
            // външният ръб: цилиндърът с отворите при z, или фланецът (цилиндър + стъпало към цилиндъра при zo)
            double zo = down ? fl0 : fl1;
            bool fl = Math.Abs(zo - z) > 1e-12;
            var outerA = outer.Samples(zo);
            double rOut = fl ? rfl : ro;
            var outer3 = fl ? outerA.Select(a => new Point3D(rfl * Math.Cos(a), rfl * Math.Sin(a), z)).ToList() : outer.Ring(z);
            if (fl)
            {
                var step3 = outerA.Select(a => new Point3D(rfl * Math.Cos(a), rfl * Math.Sin(a), zo)).ToList();
                if (down) kit.Tube(outer3, step3, false); else kit.Tube(step3, outer3, false);
                kit.Strip(outer.Ring(zo), step3, new Point3D(0, 0, zo), up, !down);   // стъпалото към цилиндъра с отворите
            }
            if (!holes) { kit.Strip(edge3, outer3, new Point3D(0, 0, z), up, down); return; }
            var row = faceRow!.Value;
            var face = new PerfSurface
            {
                Map3 = (a, r) => new Point3D(r * Math.Cos(a), r * Math.Sin(a), z),
                Map2 = (a, r) => new Point(r * Math.Cos(a), r * Math.Sin(a)),
                Flip = down,
                Uniform = 96,
            };
            face.Extra.Add((re, edgeA));
            face.Extra.Add((rOut, outerA));
            double st = 2 * Math.PI / row.Count, d = FaceHoleD, depth = FaceHoleDepth, tip = 0.3 * d;
            double sgn = down ? 1 : -1;   // навътре в материала
            var cells = new List<PerfSurface.Cell>();
            for (int i = 0; i < row.Count; i++)
            {
                double th = row.Angle(i) * Math.PI / 180;
                var c = new Point(row.Pos * Math.Cos(th), row.Pos * Math.Sin(th));
                var h2 = Enumerable.Range(0, seg).Select(k => Geo.Polar(c, d / 2, 360.0 * k / seg)).ToList();
                List<Point3D> At(double zz) => h2.Select(p => new Point3D(p.X, p.Y, zz)).ToList();
                var tipRing = Enumerable.Repeat(new Point3D(c.X, c.Y, z + sgn * (depth + tip)), seg).ToList();
                var surf = At(z); var bottom = At(z + sgn * depth);
                if (down) { kit.Tube(surf, bottom, true); kit.Tube(bottom, tipRing, true); }
                else { kit.Tube(tipRing, bottom, true); kit.Tube(bottom, surf, true); }
                cells.Add(new PerfSurface.Cell(th - st / 2, th + st / 2, h2, surf));
            }
            face.Bands.Add(new PerfSurface.Band(re, rOut, cells));
            face.Build(kit);
        }
        Face(0, front, true);
        Face(Width, back, false);
        return kit.ToPolys();
    }

    /// <summary>Отворите за закрепване по челото (радиус, брой, ъгъл на първия) или null.</summary>
    public DieRow? FaceRow()
        => FaceHoles > 0 && FaceHoleD > 0 && FaceHoleDepth > 0
            ? new DieRow(FaceCircleD > 0 ? FaceCircleD / 2 : (InnerD + OuterD) / 4, FaceHoles, FaceStartDeg)
            : null;

    public override List<Entity2D> Drawing()
    {
        double ro = OuterD / 2, ri = InnerD / 2, off = Off(OuterD);
        var o = new Point(0, 0);
        var l = new List<Entity2D>
        {
            new CircleEntity { Center = o, Radius = ro },
            new CircleEntity { Center = o, Radius = ri },
        };
        l.AddRange(Cross(o, ro));
        // осите на отворите от първия ред (стъпката по C)
        var rows = Rows();
        if (rows.Count > 0)
            for (int j = 0; j < rows[0].Count; j++)
            {
                double a = rows[0].Angle(j);
                l.Add(Ln(Geo.Polar(o, ri - 2, a), Geo.Polar(o, ro + 2, a), "Оси"));
            }
        l.Add(DiaDim(new Point(-ro, -ro), new Point(ro, -ro), -off));
        l.Add(DiaDim(new Point(-ri, ro), new Point(ri, ro), off));
        if (InnerChamfer > 0) l.Add(new CircleEntity { Center = o, Radius = ri + InnerChamfer });   // ръбът на фаската
        if (HasFlange) { l.Add(new CircleEntity { Center = o, Radius = FlangeD / 2 }); l.Add(DiaDim(new Point(-FlangeD / 2, -FlangeD / 2), new Point(FlangeD / 2, -FlangeD / 2), -off * 1.6)); }
        if (FaceRow() is { } fr0)   // отворите за закрепване — видими в челото
        {
            l.Add(new CircleEntity { Center = o, Radius = fr0.Pos, Layer = "Оси" });
            for (int i = 0; i < fr0.Count; i++)
            {
                var c = Geo.Polar(o, fr0.Pos, fr0.Angle(i));
                l.Add(new CircleEntity { Center = c, Radius = FaceHoleD / 2 });
                l.AddRange(Cross(c, FaceHoleD / 2));
            }
        }

        // сечение по оста (вдясно): горната стена с профилите на отворите, долната — плътна
        double x0 = ro + 2 * off;
        double chd = Math.Max(0, InnerChamfer);
        if (chd > 0)   // стените с фаските по вътрешните ръбове
            foreach (int s in new[] { 1, -1 })
                l.Add(Poly(new[] { new Point(x0, s * (ri + chd)), new Point(x0, s * ro), new Point(x0 + Width, s * ro), new Point(x0 + Width, s * (ri + chd)), new Point(x0 + Width - chd, s * ri), new Point(x0 + chd, s * ri) }));
        else
        {
            l.Add(Rc(x0, ri, x0 + Width, ro));
            l.Add(Rc(x0, -ro, x0 + Width, -ri));
        }
        if (HasFlange)   // фланецът — над външния цилиндър в сечението
            foreach (int s in new[] { 1, -1 })
            {
                l.Add(Rc(x0, s > 0 ? ro : -FlangeD / 2, x0 + FlangeLength, s > 0 ? FlangeD / 2 : -ro));
                if (FlangeBoth) l.Add(Rc(x0 + Width - FlangeLength, s > 0 ? ro : -FlangeD / 2, x0 + Width, s > 0 ? FlangeD / 2 : -ro));
            }
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + Width + 3, 0), "Оси"));
        foreach (var r in rows)
        {
            l.Add(Poly(PelletDie.SectionOutline(this, x0 + r.Pos, ri, 1)));
            l.Add(Ln(new Point(x0 + r.Pos, ri - 2), new Point(x0 + r.Pos, ro + 2), "Оси"));
        }
        l.Add(Dim(new Point(x0, -ro), new Point(x0 + Width, -ro), -off));
        if (rows.Count > 1) l.Add(Dim(new Point(x0 + rows[0].Pos, ro), new Point(x0 + rows[1].Pos, ro), off * 0.6));
        l.Add(Dim(new Point(x0, ro), new Point(x0 + rows[0].Pos, ro), off * 0.6));
        if (FaceRow() is { } fr1)   // в сечението: глухите отвори от челото (скрити)
        {
            double d = FaceHoleD, dp = FaceHoleDepth, tp = 0.3 * d;
            foreach (var y in new[] { fr1.Pos, -fr1.Pos })
            {
                l.Add(Poly(new[] { new Point(x0, y - d / 2), new Point(x0 + dp, y - d / 2), new Point(x0 + dp + tp, y), new Point(x0 + dp, y + d / 2), new Point(x0, y + d / 2) }, "Скрити"));
                if (FaceBoth)
                    l.Add(Poly(new[] { new Point(x0 + Width, y - d / 2), new Point(x0 + Width - dp, y - d / 2), new Point(x0 + Width - dp - tp, y), new Point(x0 + Width - dp, y + d / 2), new Point(x0 + Width, y + d / 2) }, "Скрити"));
            }
        }

        var lines = new List<string>
        {
            $"{PartName()} — пръстеновидна матрица за пелети",
            $"Отвори: {RowCount} реда × {PerRow} = {PelletDie.HoleCount(this)}" + (Staggered ? ", шахматно (нечетните редове +½ стъпка)" : ""),
            PelletDie.Describe(this)[0..1].ToUpper() + PelletDie.Describe(this)[1..],
            $"C ос: стъпка 360°/{PerRow} = {F(Math.Round(360.0 / PerRow, 4))}°; редове от Z{F(Math.Round(rows[0].Pos, 3))} през {F(RowPitch)}",
            $"Отворена площ {F(Math.Round(OpenArea, 1))}% от вътрешната повърхнина; вход отвътре, разширение отвън",
            FaceRow() is { } fr2 ? $"Закрепване: {fr2.Count} отв. Ø{F(FaceHoleD)}×{F(FaceHoleDepth)} на Ø{F(2 * fr2.Pos)}" + (FaceBoth ? ", от двете чела" : ", от едното чело") : "",
            InnerChamfer > 0 ? $"Фаска {F(InnerChamfer)}×45° по вътрешните ръбове (струг)" : "",
            HasFlange ? $"Фланец Ø{F(FlangeD)} × {F(FlangeLength)}" + (FlangeBoth ? " от двете страни" : " откъм предното чело (Z0)") : "",
        };
        double th = Math.Clamp(OuterD * 0.045, 2.5, 7), ty = -ro - off - Math.Max(6, off * 0.8);
        lines.RemoveAll(string.IsNullOrEmpty);
        for (int i = 0; i < lines.Count; i++) l.Add(Note(-ro, ty - i * th * 1.7, OuterD, lines[i]));
        return l;
    }
}

/// <summary>
/// Плоска матрица: диск Ø вън с централен отвор и аксиални отвори в концентрични редове.
/// Броят отвори в ред се изчислява от стъпката по окръжността; входът (конусът) е отгоре, разширението — отдолу.
/// На машина с C ос (въртяща маса) редът се пробива с въртене, радиусът е по X.
/// </summary>
public class FlatDieTemplate : TemplateFeature, IPelletDie
{
    [DisplayName("Външен диаметър (мм)")] public double OuterD { get; set; } = 300;
    [DisplayName("Централен отвор Ø (мм)")] public double CenterD { get; set; } = 60;
    [DisplayName("Дебелина (мм)")] public double Thickness { get; set; } = 40;
    [DisplayName("Ø на първия (вътрешния) ред (мм)")] public double FirstRowD { get; set; } = 120;
    [DisplayName("Редове отвори")] public int RowCount { get; set; } = 8;
    [DisplayName("Стъпка между редовете (мм, по радиуса)")] public double RowPitch { get; set; } = 10;
    [DisplayName("Стъпка в реда (мм, най-малко)")] public double HolePitch { get; set; } = 10;
    [DisplayName("Шахматно (всеки втори ред с половин стъпка)")] public bool Staggered { get; set; } = true;
    [DisplayName("Отвор (работен) Ø d (мм)")] public double HoleD { get; set; } = 6;
    [DisplayName("Вход — конус Ø отгоре (мм, 0 = няма)")] public double InletD { get; set; } = 9;
    [DisplayName("Ъгъл на входния конус (°)")] public double InletAngle { get; set; } = 60;
    [DisplayName("Разширение Ø отдолу (мм, 0 = няма)")] public double ReliefD { get; set; } = 8;
    [DisplayName("Дълбочина на разширението (мм)")] public double ReliefDepth { get; set; } = 12;
    [DisplayName("Разширение — ъгъл на върха (°, 0 = плоско дъно, свредло 118°)")] public double ReliefTip { get; set; }
    [DisplayName("Сегменти на отвор")] public int HoleSegments { get; set; } = 12;

    [JsonIgnore, Browsable(false)] public bool Radial => false;
    [JsonIgnore, Browsable(false)] public double Wall => Thickness;

    public override string Kind() => "Шаблон: плоска матрица";
    public override string Title() => "Матрица за пелети — плоска (C ос)";
    public override string PartName() => $"Плоска матрица Ø{F(OuterD)}×{F(Thickness)}";
    public override string Summary() => $"Ø{F(OuterD)}×{F(Thickness)}, {RowCount} реда, {PelletDie.HoleCount(this)} отв. Ø{F(HoleD)}" + (Staggered ? " шахматно" : "")
                                        + $", компресия 1:{F(Math.Round(PelletDie.Compression(this), 2))}";

    /// <summary>Редовете: радиус, брой (по стъпката в реда), начален ъгъл.</summary>
    public List<DieRow> Rows()
    {
        var l = new List<DieRow>();
        for (int k = 0; k < RowCount; k++)
        {
            double r = FirstRowD / 2 + k * RowPitch;
            int n = HolePitch > 0 ? Math.Max(3, (int)Math.Floor(2 * Math.PI * r / HolePitch)) : 3;
            l.Add(new DieRow(r, n, Staggered && k % 2 == 1 ? 180.0 / n : 0));
        }
        return l;
    }

    [JsonIgnore, Browsable(false)] public double OpenArea => PelletDie.HoleCount(this) * HoleD * HoleD / 4 / (OuterD * OuterD / 4 - CenterD * CenterD / 4) * 100;

    public override string? Validate()
    {
        if (OuterD <= 0 || Thickness <= 0) return "Диаметърът и дебелината трябва да са по-големи от 0.";
        if (CenterD < 5) return "Централният отвор трябва да е поне Ø5 (за вала).";
        if (CenterD >= OuterD) return "Централният отвор е по-голям от диска.";
        if (RowCount < 1 || RowCount > 200) return "Редовете трябва да са от 1 до 200.";
        if (HolePitch <= 0) return "Стъпката в реда трябва да е по-голяма от 0.";
        if (HoleSegments < 6 || HoleSegments > 48) return "Сегментите на отвор трябва да са от 6 до 48.";
        if (PelletDie.ValidateHole(this) is { } e) return e;
        double dm = PelletDie.MaxD(this);
        if (RowCount > 1 && RowPitch < dm + 0.4) return $"Стъпката между редовете е по-малка от най-широката част на отвора (Ø{F(dm)}) — увеличете я.";
        var rows = Rows();
        if (rows[0].Pos - dm / 2 < CenterD / 2 + 0.5) return "Първият ред е твърде близо до централния отвор — увеличете Ø на първия ред.";
        if (rows[^1].Pos + dm / 2 > OuterD / 2 - 0.5) return $"Последният ред (Ø{F(2 * rows[^1].Pos)}) излиза извън диска — намалете редовете или стъпката.";
        if (rows.Sum(r => r.Count) > 30000) return "Твърде много отвори (най-много 30 000).";
        foreach (var r in rows)
            if (r.Pos * Math.Sin(Math.PI / r.Count) < dm / 2 + 0.2) return $"Отворите в реда Ø{F(2 * r.Pos)} се застъпват — увеличете стъпката в реда.";
        return null;
    }

    protected override List<Csg.Poly> Body()
    {
        double ro = OuterD / 2, rc = CenterD / 2, t = Thickness;
        int seg = Math.Clamp(HoleSegments, 6, 48);
        var prof = PelletDie.Profile(this);   // S от горната страна (входа) надолу
        var rows = Rows();
        var bounds = new List<double> { rc };
        for (int k = 0; k + 1 < rows.Count; k++) bounds.Add((rows[k].Pos + rows[k + 1].Pos) / 2);
        bounds.Add(ro);

        PerfSurface Surf(double z, bool down) => new()
        {
            Map3 = (a, r) => new Point3D(r * Math.Cos(a), r * Math.Sin(a), z),
            Map2 = (a, r) => new Point(r * Math.Cos(a), r * Math.Sin(a)),
            Flip = down,
            Uniform = 120,
        };
        var top = Surf(t, false);
        var bot = Surf(0, true);
        var kit = new MeshKit();
        for (int k = 0; k < rows.Count; k++)
        {
            var row = rows[k];
            double step = 2 * Math.PI / row.Count, a0 = row.StartDeg * Math.PI / 180;
            var ct = new List<PerfSurface.Cell>();
            var cb = new List<PerfSurface.Cell>();
            for (int j = 0; j < row.Count; j++)
            {
                double th = a0 + j * step;
                var c = new Point(row.Pos * Math.Cos(th), row.Pos * Math.Sin(th));
                List<Point> Circ(double rho) => Enumerable.Range(0, seg).Select(i => Geo.Polar(c, rho, 360.0 * i / seg)).ToList();
                List<Point3D> At(List<Point> p, double z) => p.Select(q => new Point3D(q.X, q.Y, z)).ToList();
                // отдолу нагоре: z = t − S
                var tube = new List<List<Point3D>>();
                for (int p = prof.Count - 1; p >= 0; p--) tube.Add(At(Circ(prof[p].Rho), t - prof[p].S));
                for (int p = 0; p + 1 < tube.Count; p++) kit.Tube(tube[p], tube[p + 1], true);
                var top2 = Circ(prof[0].Rho); var bot2 = Circ(prof[^1].Rho);
                ct.Add(new PerfSurface.Cell(th - step / 2, th + step / 2, top2, tube[^1]));
                cb.Add(new PerfSurface.Cell(th - step / 2, th + step / 2, bot2, tube[0]));
            }
            top.Bands.Add(new PerfSurface.Band(bounds[k], bounds[k + 1], ct));
            bot.Bands.Add(new PerfSurface.Band(bounds[k], bounds[k + 1], cb));
        }
        top.Build(kit);
        bot.Build(kit);
        kit.Tube(bot.Ring(ro), top.Ring(ro), false);   // външната стена
        kit.Tube(bot.Ring(rc), top.Ring(rc), true);    // централният отвор
        return kit.ToPolys();
    }

    public override List<Entity2D> Drawing()
    {
        double ro = OuterD / 2, rc = CenterD / 2, off = Off(OuterD);
        var o = new Point(0, 0);
        var l = new List<Entity2D>
        {
            new CircleEntity { Center = o, Radius = ro },
            new CircleEntity { Center = o, Radius = rc },
        };
        l.AddRange(Cross(o, ro));
        var rows = Rows();
        bool cone = PelletDie.ConeDepth(this) > 0;
        foreach (var r in rows)
        {
            l.Add(new CircleEntity { Center = o, Radius = r.Pos, Layer = "Оси" });
            for (int j = 0; j < r.Count; j++)
            {
                var c = Geo.Polar(o, r.Pos, r.Angle(j));
                l.Add(new CircleEntity { Center = c, Radius = HoleD / 2 });
                if (cone) l.Add(new CircleEntity { Center = c, Radius = InletD / 2 });
            }
        }
        l.Add(DiaDim(new Point(-ro, -ro), new Point(ro, -ro), -off));
        l.Add(DiaDim(new Point(-rc, ro), new Point(rc, ro), off));

        // сечение (вдясно): диск с профилите на отворите от двете страни на оста
        double x0 = ro + 2 * off, t = Thickness;
        l.Add(Rc(x0, -ro, x0 + t, ro));
        l.Add(Rc(x0, -rc, x0 + t, rc, "Скрити"));
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + t + 3, 0), "Оси"));
        // в сечението входът е отляво (горната страна на диска), разширението — отдясно
        foreach (var r in rows)
            foreach (var y in new[] { r.Pos, -r.Pos })
            {
                var pts = PelletDie.SectionOutline(this, y, x0, 1).Select(p => new Point(p.Y, p.X)).ToList();
                l.Add(Poly(pts));
            }
        l.Add(Dim(new Point(x0, -ro), new Point(x0 + t, -ro), -off));
        l.Add(DiaDim(new Point(x0 + t, -rows[0].Pos), new Point(x0 + t, rows[0].Pos), off * 0.8));

        var lines = new List<string>
        {
            $"{PartName()} — плоска матрица за пелети, централен Ø{F(CenterD)}",
            $"Отвори: {PelletDie.HoleCount(this)} в {RowCount} реда от Ø{F(FirstRowD)} през {F(RowPitch)} мм (радиално)" + (Staggered ? ", шахматно" : ""),
            PelletDie.Describe(this)[0..1].ToUpper() + PelletDie.Describe(this)[1..],
            "C ос: " + string.Join("; ", rows.Take(4).Select(r => $"Ø{F(2 * r.Pos)}: {r.Count} отв. през {F(Math.Round(r.StepDeg, 4))}°")) + (rows.Count > 4 ? "; …" : ""),
            $"Отворена площ {F(Math.Round(OpenArea, 1))}%; вход отгоре, разширение отдолу",
        };
        double th = Math.Clamp(OuterD * 0.045, 2.5, 7), ty = -ro - off - Math.Max(6, off * 0.8);
        for (int i = 0; i < lines.Count; i++) l.Add(Note(-ro, ty - i * th * 1.7, OuterD, lines[i]));
        return l;
    }
}
