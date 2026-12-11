using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Отвор от внесена шарка: център, работен Ø (най-малката окръжност) и Ø на най-голямата концентрична (вход), 0 = няма.</summary>
public sealed record PatternHole(Point C, double D, double RingD);

/// <summary>Резултатът от разпознаването на шарка на матрица в DXF.</summary>
public sealed class DiePatternResult
{
    public string? Error;
    public Point Center;
    public double OuterD, CenterD;
    /// <summary>Отворите на матрицата (с преобладаващия диаметър).</summary>
    public List<PatternHole> Holes = new();
    /// <summary>Други окръжности с различен диаметър (напр. за закрепване) — не се пробиват с профила.</summary>
    public List<PatternHole> Other = new();
    /// <summary>Всички диаметри на отвори и броят им (най-честият е първи).</summary>
    public List<(double D, int Count)> Diameters = new();
    /// <summary>Работният Ø d и входът (най-честата концентрична окръжност около отворите, 0 = няма).</summary>
    public double HoleD, InletD;
    /// <summary>Окръжности, разпознати от затворени полилинии.</summary>
    public int RoundPolylines;
    public List<string> Notes = new();

    /// <summary>Центровете спрямо центъра на матрицата.</summary>
    public List<Point> Relative() => Holes.Select(h => new Point(h.C.X - Center.X, h.C.Y - Center.Y)).ToList();
}

/// <summary>
/// Матрица от DXF шарка (0.54): разпознава окръжностите (CIRCLE, пълна ARC и затворени кръгли полилинии) като отвори,
/// най-голямата — като външен контур, най-малката концентрична с него — като централен отвор; групира отворите по радиус в редове.
/// </summary>
public static class DiePattern
{
    /// <summary>Затворена полилиния, която е окръжност (поне 8 върха на еднакво разстояние от центъра) → център и радиус.</summary>
    public static (Point C, double R)? RoundOutline(IList<Point> pts)
    {
        if (pts.Count < 8) return null;
        var b = Geo.BoundsOf(pts);
        if (b.Width < 1e-6 || Math.Abs(b.Width - b.Height) > Math.Max(0.02, 0.01 * b.Width)) return null;
        var c = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        double r = pts.Average(p => Geo.Dist(p, c));
        double tol = Math.Max(0.02, 0.005 * r);
        if (pts.Any(p => Math.Abs(Geo.Dist(p, c) - r) > tol)) return null;
        // върховете трябва да обикалят окръжността (не дъга): най-голямата празнина по ъгъл < 90°
        var ang = pts.Select(p => Geo.NormDeg(Geo.AngleDeg(c, p))).OrderBy(a => a).ToList();
        double gap = 360 - ang[^1] + ang[0];
        for (int i = 1; i < ang.Count; i++) gap = Math.Max(gap, ang[i] - ang[i - 1]);
        return gap < 90 ? (c, r) : null;
    }

    /// <summary>Обекти от спомагателни слоеве (оси, размери, прекъснати/осови линии) не са отвори.</summary>
    public static bool Construction(Layer l) => l.LineType != "solid" || l.Name is "Оси" or "Размери";

    /// <summary>Окръжностите в чертежа (без спомагателните слоеве).</summary>
    public static List<(Point C, double R)> Circles(IEnumerable<Entity2D> ents, Func<string, Layer> layer, out int roundPolys)
    {
        roundPolys = 0;
        var l = new List<(Point, double)>();
        foreach (var e in ents.Leaves())
        {
            if (Construction(layer(e.Layer))) continue;
            switch (e)
            {
                case CircleEntity c when c.Radius > 1e-6: l.Add((c.Center, c.Radius)); break;
                case ArcEntity a when a.Sweep() >= 359.9 && a.Radius > 1e-6: l.Add((a.Center, a.Radius)); break;
                case PolylineEntity p when p.Closed && RoundOutline(p.Points) is { } rc: l.Add(rc); roundPolys++; break;
            }
        }
        return l;
    }

    public static DiePatternResult Analyze(IEnumerable<Entity2D> ents, IList<Layer> layers)
    {
        var res = new DiePatternResult();
        Layer Lay(string n) => layers.FirstOrDefault(x => x.Name == n) ?? new Layer { Name = n };
        var list = ents.Leaves().ToList();
        var circles = Circles(list, Lay, out res.RoundPolylines);
        if (circles.Count < 3)
        {
            res.Error = "В DXF няма достатъчно окръжности: нужни са външният контур, централният отвор и поне един отвор на матрицата (CIRCLE или затворена кръгла полилиния).";
            return res;
        }
        var outer = circles.OrderByDescending(c => c.R).First();
        // затворен некръгъл контур (правоъгълник, неправилен), който обхваща най-голямата окръжност → лицето не е кръгло
        // (контурите на други изгледи встрани — напр. сечение — не пречат)
        var ob = new Rect(outer.C.X - outer.R, outer.C.Y - outer.R, 2 * outer.R, 2 * outer.R);
        bool enclosed = false;
        foreach (var e in list)
            if (!Construction(Lay(e.Layer)) && e.Outline() is { } o && e is not CircleEntity && RoundOutline(o) == null)
            {
                var bb = Geo.BoundsOf(o);
                // рамка на листа (много по-голяма) не е контур на матрицата
                if (bb.Left <= ob.Left + 0.01 && bb.Right >= ob.Right - 0.01 && bb.Top <= ob.Top + 0.01 && bb.Bottom >= ob.Bottom - 0.01
                    && bb.Width <= 1.5 * ob.Width && bb.Height <= 1.5 * ob.Height) enclosed = true;
            }
        if (enclosed)
        {
            res.Error = "Външният контур не е окръжност. Внася се само кръгла плоска матрица (външна окръжност, централен отвор и отворите).";
            return res;
        }
        res.Center = outer.C;
        res.OuterD = 2 * outer.R;
        double cTol = Math.Max(0.05, outer.R * 1e-4);
        var concentric = circles.Where(c => Geo.Dist(c.C, outer.C) <= cTol && c.R < outer.R - 0.01).OrderBy(c => c.R).ToList();
        if (concentric.Count == 0)
        {
            res.Error = "Няма централен отвор — окръжност със същия център като външния контур.";
            return res;
        }
        res.CenterD = 2 * concentric[0].R;
        if (concentric.Count > 1) res.Notes.Add($"Още {concentric.Count - 1} окръжности около центъра (напр. стъпало) — не са отвори.");

        // отворите: окръжностите извън центъра, събрани по център (концентричните = вход/разширение)
        var rest = circles.Where(c => Geo.Dist(c.C, outer.C) > cTol && Geo.Dist(c.C, outer.C) + c.R < outer.R - 1e-6).ToList();
        int outside = circles.Count(c => Geo.Dist(c.C, outer.C) > cTol && Geo.Dist(c.C, outer.C) + c.R >= outer.R - 1e-6);
        if (outside > 0) res.Notes.Add(outside == 1 ? "1 окръжност извън външния контур (друг изглед) е пропусната." : $"{outside} окръжности извън външния контур (други изгледи) са пропуснати.");
        const double hTol = 0.01;
        var grid = new Dictionary<(long, long), List<int>>();
        var groups = new List<List<(Point C, double R)>>();
        (long, long) Key(Point p) => ((long)Math.Floor(p.X / 0.05), (long)Math.Floor(p.Y / 0.05));
        foreach (var c in rest)
        {
            var (kx, ky) = Key(c.C);
            int found = -1;
            for (long dx = -1; dx <= 1 && found < 0; dx++)
                for (long dy = -1; dy <= 1 && found < 0; dy++)
                    if (grid.TryGetValue((kx + dx, ky + dy), out var gl))
                        foreach (var gi in gl)
                            if (Geo.Dist(groups[gi][0].C, c.C) <= hTol) { found = gi; break; }
            if (found < 0)
            {
                found = groups.Count;
                groups.Add(new());
                if (!grid.TryGetValue((kx, ky), out var nl)) grid[(kx, ky)] = nl = new();
                nl.Add(found);
            }
            groups[found].Add(c);
        }
        var holes = groups.Select(g =>
        {
            double rMin = g.Min(x => x.R), rMax = g.Max(x => x.R);
            var c = new Point(g.Average(x => x.C.X), g.Average(x => x.C.Y));
            return new PatternHole(c, 2 * rMin, rMax > rMin + 1e-3 ? 2 * rMax : 0);
        }).ToList();
        if (holes.Count == 0)
        {
            res.Error = "Освен външния контур и централния отвор няма други окръжности — няма отвори на матрицата.";
            return res;
        }
        res.Diameters = holes.GroupBy(h => Math.Round(h.D, 2)).Select(g => (g.Key, g.Count()))
                             .OrderByDescending(x => x.Item2).ThenBy(x => x.Key).ToList();
        double d = res.Diameters[0].D;
        res.HoleD = d;
        foreach (var h in holes)
            (Math.Abs(Math.Round(h.D, 2) - d) < 1e-9 ? res.Holes : res.Other).Add(h);
        var rings = res.Holes.Where(h => h.RingD > 0).GroupBy(h => Math.Round(h.RingD, 2)).OrderByDescending(g => g.Count()).FirstOrDefault();
        res.InletD = rings?.Key ?? 0;
        if (res.Other.Count > 0)
            res.Notes.Add((res.Other.Count == 1 ? "1 окръжност с друг диаметър (" : $"{res.Other.Count} окръжности с друг диаметър (")
                + string.Join(", ", res.Diameters.Skip(1).Select(x => $"Ø{Geo.F(x.D)} × {x.Count}"))
                + (res.Other.Count == 1 ? ") не е отвор на матрицата — не се пробива с профила." : ") не са отвори на матрицата — те не се пробиват с профила."));
        if (res.RoundPolylines > 0) res.Notes.Add(res.RoundPolylines == 1 ? "1 окръжност е разпозната от затворена полилиния." : $"{res.RoundPolylines} окръжности са разпознати от затворени полилинии.");
        return res;
    }

    /// <summary>Групира центровете (спрямо центъра на матрицата) по радиус в редове: нов ред, когато разликата
    /// до предишния радиус е над tol. Ред с равна стъпка (до 0,001°) получава StartDeg + стъпка, иначе точните ъгли.</summary>
    public static List<DieRow> Rows(IEnumerable<Point> centers, double tol, out double maxDev)
    {
        var polar = centers.Select(p => (R: Math.Sqrt(p.X * p.X + p.Y * p.Y), A: Geo.NormDeg(Math.Atan2(p.Y, p.X) * 180 / Math.PI)))
                           .OrderBy(x => x.R).ToList();
        var rows = new List<DieRow>();
        maxDev = 0;
        int i = 0;
        while (i < polar.Count)
        {
            int j = i + 1;
            while (j < polar.Count && polar[j].R - polar[j - 1].R <= tol) j++;
            var grp = polar.GetRange(i, j - i);
            double pos = grp.Average(x => x.R);
            maxDev = Math.Max(maxDev, grp.Max(x => Math.Abs(x.R - pos)));
            var ang = grp.Select(x => x.A >= 360 - 1e-9 ? 0 : x.A).OrderBy(a => a).ToArray();
            int n = ang.Length;
            double step = 360.0 / n;
            bool even = ang.Select((a, k) => Math.Abs(Geo.NormDeg(a - ang[0] - step * k + 180) - 180)).All(e => e < 1e-3);
            rows.Add(even ? new DieRow(pos, n, ang[0]) : new DieRow(pos, n, ang[0]) { Angles = ang });
            i = j;
        }
        return rows;
    }

    /// <summary>Най-малкото разстояние между центрове: в един ред и между различни редове (∞, ако няма).</summary>
    public static (double SameRow, double OtherRow) MinCenterDistance(List<DieRow> rows, double cell)
    {
        var pts = new List<(Point P, int Row)>();
        for (int k = 0; k < rows.Count; k++)
            for (int j = 0; j < rows[k].Count; j++)
                pts.Add((Geo.Polar(new Point(0, 0), rows[k].Pos, rows[k].Angle(j)), k));
        cell = Math.Max(cell, 0.5);
        var grid = new Dictionary<(long, long), List<int>>();
        (long, long) Key(Point p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell));
        for (int i = 0; i < pts.Count; i++)
        {
            var k = Key(pts[i].P);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new();
            l.Add(i);
        }
        double same = double.PositiveInfinity, other = double.PositiveInfinity;
        for (int i = 0; i < pts.Count; i++)
        {
            var (kx, ky) = Key(pts[i].P);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (grid.TryGetValue((kx + dx, ky + dy), out var l))
                        foreach (var j in l)
                        {
                            if (j <= i) continue;
                            double dd = Geo.Dist(pts[i].P, pts[j].P);
                            if (pts[i].Row == pts[j].Row) same = Math.Min(same, dd); else other = Math.Min(other, dd);
                        }
        }
        return (same, other);
    }
}

/// <summary>
/// Плоска матрица със шарка от DXF (0.54): центровете на отворите идват от внесения чертеж (за шарки, които
/// параметричният шаблон не повтаря), профилът (вход, работна част, разширение) е общ за всички.
/// Редовете са групите по радиус — с тях работят G-кодът за C ос и проверката му.
/// </summary>
public class ImportedDieTemplate : TemplateFeature, IPelletDie
{
    [DisplayName("Външен диаметър (мм)")] public double OuterD { get; set; } = 300;
    [DisplayName("Централен отвор Ø (мм)")] public double CenterD { get; set; } = 60;
    [DisplayName("Дебелина (мм)")] public double Thickness { get; set; } = 40;
    [DisplayName("Отвор (работен) Ø d (мм)")] public double HoleD { get; set; } = 6;
    [DisplayName("Вход — конус Ø отгоре (мм, 0 = няма)")] public double InletD { get; set; } = 9;
    [DisplayName("Ъгъл на входния конус (°)")] public double InletAngle { get; set; } = 60;
    [DisplayName("Разширение Ø отдолу (мм, 0 = няма)")] public double ReliefD { get; set; } = 8;
    [DisplayName("Дълбочина на разширението (мм)")] public double ReliefDepth { get; set; } = 12;
    [DisplayName("Разширение — ъгъл на върха (°, 0 = плоско дъно, свредло 118°)")] public double ReliefTip { get; set; }
    [DisplayName("Толеранс за редовете (мм, по радиуса)")] public double RowTolerance { get; set; } = 0.05;
    [DisplayName("Сегменти на отвор")] public int HoleSegments { get; set; } = 12;
    /// <summary>Центровете на отворите спрямо центъра на матрицата (от DXF).</summary>
    [Browsable(false)] public List<Point> Centers { get; set; } = new();
    /// <summary>Името на внесения DXF файл.</summary>
    [Browsable(false)] public string? SourceName { get; set; }

    [JsonIgnore, Browsable(false)] public bool Radial => false;
    [JsonIgnore, Browsable(false)] public double Wall => Thickness;

    public override string Kind() => "Шаблон: матрица от DXF шарка";
    public override string Title() => "Матрица за пелети — от DXF шарка (C ос)";
    public override string PartName() => $"Матрица от DXF Ø{F(OuterD)}×{F(Thickness)}";
    public override string Summary() => $"Ø{F(OuterD)}×{F(Thickness)}, {Rows().Count} реда, {Centers.Count} отв. Ø{F(HoleD)} от DXF"
                                        + $", компресия 1:{F(Math.Round(PelletDie.Compression(this), 2))}";

    /// <summary>Попълва размерите и центровете от разпознатата шарка.</summary>
    public static ImportedDieTemplate From(DiePatternResult p, string? source)
    {
        var t = new ImportedDieTemplate
        {
            OuterD = Math.Round(p.OuterD, 3), CenterD = Math.Round(p.CenterD, 3), HoleD = Math.Round(p.HoleD, 3),
            Centers = p.Relative().Select(c => new Point(Math.Round(c.X, 4), Math.Round(c.Y, 4))).ToList(),
            SourceName = source,
        };
        t.InletD = p.InletD > p.HoleD ? Math.Round(p.InletD, 3) : Math.Round(p.HoleD * 1.5, 1);
        t.ReliefD = Math.Round(p.HoleD + 2, 1);
        return t;
    }

    List<DieRow>? rowsCache;
    string? rowsKey;

    public List<DieRow> Rows()
    {
        string key = $"{RowTolerance}|{Centers.Count}|{(Centers.Count > 0 ? Centers.Sum(c => c.X * 1.37 + c.Y) : 0):R}";
        if (rowsCache != null && key == rowsKey) return rowsCache;
        rowsCache = DiePattern.Rows(Centers, Math.Max(1e-6, RowTolerance), out var dev);
        MaxDeviation = dev;
        rowsKey = key;
        return rowsCache;
    }

    /// <summary>Най-голямото отклонение на отвор от радиуса на реда си (мм) — G-кодът пробива на радиуса на реда.</summary>
    [JsonIgnore, Browsable(false)] public double MaxDeviation { get; private set; }

    [JsonIgnore, Browsable(false)] public double OpenArea => Centers.Count * HoleD * HoleD / (OuterD * OuterD - CenterD * CenterD) * 100;

    /// <summary>Разделянето на челото за 3D: пояси по радиус (съседни редове, които се застъпват, са в един пояс)
    /// и клетки по ъгъл около всеки отвор. Грешка, ако отвор не се побира в клетката си.</summary>
    (List<(double V0, double V1, List<(Point C, double Th, double A0, double A1)> Cells)> Bands, string? Error) Layout()
    {
        double rc = CenterD / 2, ro = OuterD / 2, h = PelletDie.MaxD(this) / 2 + 0.3;
        var holes = Centers.Select(c => (C: c, R: Math.Sqrt(c.X * c.X + c.Y * c.Y), Th: Math.Atan2(c.Y, c.X))).OrderBy(x => x.R).ToList();
        var clusters = new List<List<(Point C, double R, double Th)>>();
        foreach (var x in holes)
        {
            if (clusters.Count > 0 && x.R - h <= clusters[^1].Max(y => y.R) + h) clusters[^1].Add(x);
            else clusters.Add(new() { x });
        }
        var bands = new List<(double, double, List<(Point, double, double, double)>)>();
        for (int k = 0; k < clusters.Count; k++)
        {
            var cl = clusters[k];
            double v0 = k == 0 ? rc : (clusters[k - 1].Max(y => y.R) + cl.Min(y => y.R)) / 2;
            double v1 = k == clusters.Count - 1 ? ro : (cl.Max(y => y.R) + clusters[k + 1].Min(y => y.R)) / 2;
            var s = cl.OrderBy(y => y.Th).ToList();
            var cells = new List<(Point, double, double, double)>();
            for (int i = 0; i < s.Count; i++)
            {
                double th = s[i].Th;
                double prev = i > 0 ? s[i - 1].Th : s[^1].Th - 2 * Math.PI;
                double next = i + 1 < s.Count ? s[i + 1].Th : s[0].Th + 2 * Math.PI;
                double a0 = s.Count == 1 ? th - Math.PI : (prev + th) / 2, a1 = s.Count == 1 ? th + Math.PI : (th + next) / 2;
                double half = Math.Asin(Math.Min(1, (h - 0.2) / s[i].R));
                if (s.Count > 1 && (th - a0 < half || a1 - th < half))
                    return (bands, $"Отворите около ({F(Math.Round(s[i].C.X, 2))}; {F(Math.Round(s[i].C.Y, 2))}) са твърде близо един до друг за 3D модела — проверете шарката или намалете входа/разширението.");
                cells.Add((s[i].C, th, a0, a1));
            }
            bands.Add((v0, v1, cells));
        }
        return (bands, null);
    }

    public override string? Validate()
    {
        if (OuterD <= 0 || Thickness <= 0) return "Диаметърът и дебелината трябва да са по-големи от 0.";
        if (CenterD <= 0) return "Централният отвор трябва да е по-голям от 0.";
        if (CenterD >= OuterD) return "Централният отвор е по-голям от диска.";
        if (Centers.Count == 0) return "Няма отвори — внесете шарката от DXF (команда DIEDXF).";
        if (Centers.Count > 30000) return "Твърде много отвори (най-много 30 000).";
        if (RowTolerance <= 0 || RowTolerance > 5) return "Толерансът за редовете трябва да е над 0 и до 5 мм.";
        if (HoleSegments < 6 || HoleSegments > 48) return "Сегментите на отвор трябва да са от 6 до 48.";
        if (PelletDie.ValidateHole(this) is { } e) return e;
        double dm = PelletDie.MaxD(this), rc = CenterD / 2, ro = OuterD / 2;
        foreach (var c in Centers)
        {
            double r = Math.Sqrt(c.X * c.X + c.Y * c.Y);
            if (r - dm / 2 < rc + 0.5) return $"Отворът при ({F(Math.Round(c.X, 2))}; {F(Math.Round(c.Y, 2))}) е твърде близо до централния отвор (Ø{F(dm)} с входа/разширението).";
            if (r + dm / 2 > ro - 0.5) return $"Отворът при ({F(Math.Round(c.X, 2))}; {F(Math.Round(c.Y, 2))}) излиза извън диска (Ø{F(dm)} с входа/разширението).";
        }
        var (same, other) = DiePattern.MinCenterDistance(Rows(), dm + 0.2);
        if (Math.Min(same, other) < dm + 0.2) return $"Отвори се застъпват: най-малкото разстояние между центровете е {F(Math.Round(Math.Min(same, other), 2))} мм при най-широка част Ø{F(dm)} — намалете входа или разширението.";
        return Layout().Error;
    }

    protected override List<Csg.Poly> Body()
    {
        double ro = OuterD / 2, rc = CenterD / 2, t = Thickness;
        int seg = Math.Clamp(HoleSegments, 6, 48);
        var prof = PelletDie.Profile(this);   // S от горната страна (входа) надолу
        var (bands, err) = Layout();
        if (err != null) throw new InvalidOperationException(err);

        PerfSurface Surf(double z, bool down) => new()
        {
            Map3 = (a, r) => new Point3D(r * Math.Cos(a), r * Math.Sin(a), z),
            Map2 = (a, r) => new Point(r * Math.Cos(a), r * Math.Sin(a)),
            Flip = down,
            Uniform = 240,
        };
        var top = Surf(t, false);
        var bot = Surf(0, true);
        var kit = new MeshKit();
        foreach (var (v0, v1, cells) in bands)
        {
            var ct = new List<PerfSurface.Cell>();
            var cb = new List<PerfSurface.Cell>();
            foreach (var (c, _, a0, a1) in cells)
            {
                List<Point> Circ(double rho) => Enumerable.Range(0, seg).Select(i => Geo.Polar(c, rho, 360.0 * i / seg)).ToList();
                List<Point3D> At(List<Point> p, double z) => p.Select(q => new Point3D(q.X, q.Y, z)).ToList();
                var tube = new List<List<Point3D>>();
                for (int p = prof.Count - 1; p >= 0; p--) tube.Add(At(Circ(prof[p].Rho), t - prof[p].S));
                for (int p = 0; p + 1 < tube.Count; p++) kit.Tube(tube[p], tube[p + 1], true);
                ct.Add(new PerfSurface.Cell(a0, a1, Circ(prof[0].Rho), tube[^1]));
                cb.Add(new PerfSurface.Cell(a0, a1, Circ(prof[^1].Rho), tube[0]));
            }
            top.Bands.Add(new PerfSurface.Band(v0, v1, ct));
            bot.Bands.Add(new PerfSurface.Band(v0, v1, cb));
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
        if (rows.Count <= 60)
            foreach (var r in rows) l.Add(new CircleEntity { Center = o, Radius = r.Pos, Layer = "Оси" });
        foreach (var c in Centers)
        {
            l.Add(new CircleEntity { Center = c, Radius = HoleD / 2 });
            if (cone) l.Add(new CircleEntity { Center = c, Radius = InletD / 2 });
        }
        l.Add(DiaDim(new Point(-ro, -ro), new Point(ro, -ro), -off));
        l.Add(DiaDim(new Point(-rc, ro), new Point(rc, ro), off));

        // сечение (вдясно): диск с профилите на отворите на всеки ред
        double x0 = ro + 2 * off, t = Thickness;
        l.Add(Rc(x0, -ro, x0 + t, ro));
        l.Add(Rc(x0, -rc, x0 + t, rc, "Скрити"));
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + t + 3, 0), "Оси"));
        if (rows.Count <= 60)
            foreach (var r in rows)
                foreach (var y in new[] { r.Pos, -r.Pos })
                    l.Add(Poly(PelletDie.SectionOutline(this, y, x0, 1).Select(p => new Point(p.Y, p.X)).ToList()));
        l.Add(Dim(new Point(x0, -ro), new Point(x0 + t, -ro), -off));

        var lines = new List<string>
        {
            $"{PartName()} — плоска матрица за пелети, централен Ø{F(CenterD)}",
            $"Шарка от DXF" + (SourceName != null ? $" „{SourceName}“" : "") + $": {Centers.Count} отв. в {rows.Count} реда (толеранс {F(RowTolerance)} мм)",
            PelletDie.Describe(this)[0..1].ToUpper() + PelletDie.Describe(this)[1..],
            "C ос: " + string.Join("; ", rows.Take(4).Select(r => $"Ø{F(Math.Round(2 * r.Pos, 3))}: {r.Count} отв." + (r.Irregular ? " (неравномерно)" : $" през {F(Math.Round(r.StepDeg, 4))}°"))) + (rows.Count > 4 ? "; …" : ""),
            $"Отворена площ {F(Math.Round(OpenArea, 1))}%; вход отгоре, разширение отдолу",
        };
        double th = Math.Clamp(OuterD * 0.045, 2.5, 7), ty = -ro - off - Math.Max(6, off * 0.8);
        for (int i = 0; i < lines.Count; i++) l.Add(Note(-ro, ty - i * th * 1.7, OuterD, lines[i]));
        return l;
    }
}
