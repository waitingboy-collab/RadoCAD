using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Media3D;
using static RadoCAD.Model.Geo;

namespace RadoCAD.Model;

/// <summary>
/// Шпонкови канали и връзка с колело за стъпаления вал (0.38): затворени канали по DIN 6885 със закръглени краища
/// отгоре (+Y), позиции „от-до“ по оста X от левия край. Свързан с колело (MateLink) — оста X на вала е оста Z на колелото,
/// левият край е на Start мм по нея, и валът се върти с колелото.
/// </summary>
public partial class ShaftTemplate
{
    [DisplayName("Шпонкови канали: от-до по оста (мм от левия край; през „;“)")] public string Keyways { get; set; } = "";
    [DisplayName("Ляв краен лагер: ISO 6200–6212 / 6300–6312")] public string BearingLeft { get; set; } = "";
    [DisplayName("Десен краен лагер: ISO 6200–6212 / 6300–6312")] public string BearingRight { get; set; } = "";
    [DisplayName("Лява резба: M6–M24")] public string ThreadLeft { get; set; } = "";
    [DisplayName("Дължина на лявата резба (мм)")] public double ThreadLengthLeft { get; set; }
    [DisplayName("Дясна резба: M6–M24")] public string ThreadRight { get; set; } = "";
    [DisplayName("Дължина на дясната резба (мм)")] public double ThreadLengthRight { get; set; }
    [DisplayName("Зегеркови канали: позиции по оста (мм от левия край; през „;“)")] public string SnapGrooves { get; set; } = "";

    /// <summary>Колелото, на чиято ос е валът.</summary>
    [Browsable(false)] public string? MateLink { get; set; }
    /// <summary>Левият край на вала по оста на колелото (мм).</summary>
    [Browsable(false)] public double Start { get; set; }

    /// <summary>Шпонковите канали (от, до) по оста или грешка.</summary>
    public string? ParseKeys(out List<(double A, double B)> keys)
    {
        keys = new();
        foreach (var part in (Keyways ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ab = part.Replace('–', '-').Split('-');
            if (ab.Length != 2 || !TryNum(ab[0].Trim().Replace(',', '.'), out var a) || !TryNum(ab[1].Trim().Replace(',', '.'), out var b))
                return $"Каналът „{part}“ не е във вида от-до (напр. 40-70).";
            if (b <= a) return $"Каналът „{part}“: краят трябва да е след началото.";
            keys.Add((a, b));
        }
        if (keys.Count > 20) return "Най-много 20 шпонкови канала.";
        return null;
    }

    static StdParts.Bearing? FindBearing(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name!.Trim().ToUpperInvariant();
        return StdParts.Bearings62.Concat(StdParts.Bearings63).FirstOrDefault(b => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
    }

    static bool TryThread(string? name, out double diameter, out double pitch)
    {
        diameter = 0;
        pitch = 0;
        if (string.IsNullOrWhiteSpace(name)) return true;
        var n = name.Trim().ToUpperInvariant().Replace(" ", "");
        if (!n.StartsWith("M", StringComparison.Ordinal)) return false;
        if (!double.TryParse(n.Substring(1).Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedDiameter)) return false;
        diameter = parsedDiameter;
        var m = StdParts.Sizes.FirstOrDefault(x => x.D == parsedDiameter);
        if (m == null) return false;
        pitch = m.P;
        return true;
    }

    public string? ParseSnapGrooves(out List<double> positions)
    {
        positions = new();
        foreach (var part in (SnapGrooves ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryNum(part.Replace(',', '.'), out var x)) return $"Зегерковият канал „{part}“ няма валидна позиция.";
            positions.Add(x);
        }
        if (positions.Count > 20) return "Най-много 20 зегеркови канала.";
        return null;
    }

    /// <summary>Дълбочина на канала във вала t1 по DIN 6885 за ширина b.</summary>
    public static double ShaftDepth(double b) => b switch
    {
        <= 2 => 1.2, <= 3 => 1.8, <= 4 => 2.5, <= 5 => 3, <= 6 => 3.5, <= 8 => 4, <= 10 => 5, <= 12 => 5, <= 14 => 5.5, <= 16 => 6,
        <= 18 => 7, <= 20 => 7.5, <= 22 => 9, <= 25 => 9, <= 28 => 10, <= 32 => 11, <= 36 => 12, <= 40 => 13, <= 45 => 15, _ => 17,
    };

    /// <summary>Стъпалото (индекс, Ø, начало, край), в което лежи участъкът [a, b], или null.</summary>
    public (int I, double D, double X0, double X1)? StepOf(double a, double b)
    {
        if (Parse() is not { } st) return null;
        double x = 0;
        for (int i = 0; i < st.Count; i++)
        {
            if (a >= x - 1e-9 && b <= x + st[i].L + 1e-9) return (i, st[i].D, x, x + st[i].L);
            x += st[i].L;
        }
        return null;
    }

    string? KeyValidate()
    {
        if (ParseKeys(out var keys) is { } ek) return ek;
        var st = Parse()!;
        double len = st.Sum(x => x.L), c = Math.Max(0, Chamfer);
        var used = new List<(double A, double B)>();
        foreach (var (a, b) in keys)
        {
            if (StepOf(a, b) is not { } s) return $"Каналът {F(a)}-{F(b)} трябва да е изцяло в едно стъпало.";
            if (GearTemplate.KeyFor(s.D) is not { } k) return $"Каналът {F(a)}-{F(b)}: за Ø{F(s.D)} няма шпонка по DIN 6885 (от Ø6 до Ø230).";
            if (b - a < k.B + 1) return $"Каналът {F(a)}-{F(b)} е по-къс от ширината на шпонката + 1 мм ({F(k.B + 1)} мм).";
            if (a < c + 0.5 || b > len - c - 0.5) return $"Каналът {F(a)}-{F(b)} стига до фаската в края на вала.";
            if (used.Any(u => a < u.B && b > u.A)) return $"Каналът {F(a)}-{F(b)} се застъпва с друг канал.";
            used.Add((a, b));
        }
        for (int i = 0; i < 2; i++)
        {
            var name = i == 0 ? BearingLeft : BearingRight;
            var step = i == 0 ? st[0] : st[^1];
            if (!string.IsNullOrWhiteSpace(name) && FindBearing(name) is null)
                return $"Лагерът „{name}“ е неизвестен — изберете 6200–6212 или 6300–6312.";
            if (FindBearing(name) is { } bearing)
            {
                if (bearing.d > step.D) return $"Лагерът „{bearing.Name}“ не се побира в крайното стъпало Ø{F(step.D)}.";
                if (bearing.B > step.L) return $"Лагерът „{bearing.Name}“ е по-широк ({F(bearing.B)} мм) от крайното стъпало.";
            }
        }
        if (!TryThread(ThreadLeft, out _, out _) || !TryThread(ThreadRight, out _, out _))
            return "Резбата се задава като M6, M8, M10 и т.н. до M24.";
        if (ThreadLengthLeft < 0 || ThreadLengthRight < 0)
            return "Дължината на резбата не може да е отрицателна.";
        if (ThreadLengthLeft > st[0].L || ThreadLengthRight > st[^1].L)
            return "Дължината на резбата е по-голяма от крайното стъпало.";
        if (TryThread(ThreadLeft, out var dl, out _) && dl > 0 &&
            st[0].D <= dl)
            return "Лявата резба е по-голяма от крайното стъпало.";
        if (TryThread(ThreadRight, out var dr, out _) && dr > 0 &&
            st[^1].D <= dr)
            return "Дясната резба е по-голяма от крайното стъпало.";
        if (ParseSnapGrooves(out var snap) is { } es) return es;
        foreach (var x in snap)
        {
            if (StepOf(x - 1, x + 1) is not { } s) return $"Зегерковият канал на позиция {F(x)} трябва да е в едно стъпало.";
            if (x < c + 1 || x > len - c - 1) return $"Зегерковият канал на позиция {F(x)} стига до фаската.";
        }
        return null;
    }

    /// <summary>Контурът на канала (x по оста, w по ширината) — „хапче“ с ширина kb от a до b, обратно на часовниковата.</summary>
    static List<Point> Slot(double a, double b, double kb, int n = 12)
    {
        double rr = kb / 2;
        var p = new List<Point>();
        for (int i = 0; i <= n; i++) { double f = -Math.PI / 2 + Math.PI * i / n; p.Add(new Point(b - rr + rr * Math.Cos(f), rr * Math.Sin(f))); }
        for (int i = 0; i <= n; i++) { double f = Math.PI / 2 + Math.PI * i / n; p.Add(new Point(a + rr + rr * Math.Cos(f), rr * Math.Sin(f))); }
        return p;
    }

    List<Csg.Poly> CutKeyways(List<Csg.Poly> body)
    {
        if (ParseKeys(out var keys) != null) return body;
        foreach (var (a, b) in keys)
        {
            var s = StepOf(a, b)!.Value;
            var (kb, _) = GearTemplate.KeyFor(s.D)!.Value;
            double t1 = ShaftDepth(kb), R = s.D / 2;
            // каналът: от y = R + 1 надолу (−Y) до y = R − t1; контурът в (X, Z) — рамката X, Z, −Y е дясна
            var frame = PolyUtil.Basis(new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0), new Point3D(0, R + 1, 0));
            body = Minus(body, Prism(Slot(a, b, kb), new(), t1 + 1, frame));
        }
        return body;
    }

    /// <summary>Пръстен по оста: от x0 до x1 материалът до радиус Out се маха, после до Core се връща
    /// (резба — сърцевината ѝ; зегеркови канали — дъното им). Сърцевината не излиза извън краищата на вала (0.71).</summary>
    internal readonly record struct RingCut(double X0, double X1, double Out, double C0, double C1, double Core);

    /// <summary>Резбите и зегерковите канали по реда, в който се режат.</summary>
    internal List<RingCut> RingCuts()
    {
        var res = new List<RingCut>();
        var st = Parse();
        if (st == null) return res;
        double total = st.Sum(x => x.L);
        foreach (var left in new[] { true, false })
        {
            var name = left ? ThreadLeft : ThreadRight;
            var length = left ? ThreadLengthLeft : ThreadLengthRight;
            if (!TryThread(name, out var diameter, out _) || diameter <= 0 || length <= 0) continue;
            double x0 = left ? 0 : total - length;
            double stepR = (left ? st[0] : st[^1]).D / 2;
            var metric = StdParts.Sizes.First(m => m.D == diameter);
            double coreR = Math.Max(0.1, StdParts.Minor(metric) / 2);
            res.Add(new(x0 - 1, x0 + length + 1, stepR + 1, Math.Max(0, x0 - 1), Math.Min(total, x0 + length + 1), coreR));
        }
        if (ParseSnapGrooves(out var positions) == null)
            foreach (var x in positions)
            {
                if (StepOf(x - 1, x + 1) is not { } s) continue;
                double R = s.D / 2;
                res.Add(new(x - 1.5, x + 1.5, R + 1, Math.Max(0, x - 1.5), Math.Min(total, x + 1.5), R - 1.2));
            }
        return res;
    }

    public List<Csg.Poly> CutShaftDetails(List<Csg.Poly> body)
    {
        foreach (var c in RingCuts())
        {
            body = Minus(body, Cylinder(new Point3D(c.X0, 0, 0), new Vector3D(1, 0, 0), c.Out, c.X1 - c.X0, Segments));
            if (c.C1 - c.C0 > 1e-9) body = Csg.Union(body, Cylinder(new Point3D(c.C0, 0, 0), new Vector3D(1, 0, 0), c.Core, c.C1 - c.C0, Segments));
        }
        return body;
    }

    void KeyDrawing(List<Entity2D> l, double y, double w)
    {
        if (ParseKeys(out var keys) != null) return;
        int row = 1;
        foreach (var (a, b) in keys)
        {
            if (StepOf(a, b) is not { } s || GearTemplate.KeyFor(s.D) is not { } k) continue;
            // изглед отгоре по оста: каналът се вижда като „хапче“ около оста, дъното му — скрита линия отстрани
            l.Add(Poly(Slot(a, b, k.B, 8)));
            double yb = s.D / 2 - ShaftDepth(k.B);
            l.Add(Ln(new Point(a, yb), new Point(b, yb), "Скрити"));
            l.Add(Note(0, y - row * Math.Max(6, w * 0.04), w, $"Шпонков канал {F(k.B)} N9 × {F(b - a)}, t1 = {F(ShaftDepth(k.B))} (DIN 6885), от {F(a)} до {F(b)}"));
            row++;
        }
    }

    public void ShaftDetailsDrawing(List<Entity2D> l, double y, double w)
    {
        int row = 1;
        var st = Parse();
        if (st == null) return;
        double len = st.Sum(x => x.L);
        foreach (var (name, length, left) in new[]
        {
            (BearingLeft, 0d, true),
            (BearingRight, 0d, false)
        })
        {
            if (string.IsNullOrWhiteSpace(name) || FindBearing(name) is not { } b) continue;
            double x = left ? 0 : len - b.B;
            l.Add(Ln(new Point(x, -b.D / 2), new Point(x, b.D / 2), "Тънки"));
            l.Add(Ln(new Point(x + b.B, -b.D / 2), new Point(x + b.B, b.D / 2), "Тънки"));
            l.Add(Note(0, y - row * Math.Max(6, w * 0.04), w, $"Лагер {b.Name}: d {F(b.d)} × D {F(b.D)} × B {F(b.B)}"));
            row++;
        }
        foreach (var (name, length, left) in new[]
        {
            (ThreadLeft, ThreadLengthLeft, true),
            (ThreadRight, ThreadLengthRight, false)
        })
        {
            if (!TryThread(name, out var d, out var pitch) || length <= 0) continue;
            double x = left ? 0 : len - length;
            var metric = StdParts.Sizes.First(m => m.D == d);
            double r = StdParts.Minor(metric) / 2;
            l.Add(Ln(new Point(x, r), new Point(x + length, r), "Тънки"));
            l.Add(Ln(new Point(x, -r), new Point(x + length, -r), "Тънки"));
            l.Add(Note(0, y - row * Math.Max(6, w * 0.04), w, $"Резба M{F(d)}×{F(pitch)} × {F(length)}"));
            row++;
        }
        if (ParseSnapGrooves(out var grooves) == null)
        {
            foreach (var x in grooves)
            {
                l.Add(Ln(new Point(x - 1.5, -st.Max(s => s.D) / 2), new Point(x - 1.5, -st.Max(s => s.D) / 2 + 1.2), "Тънки"));
                l.Add(Ln(new Point(x + 1.5, -st.Max(s => s.D) / 2), new Point(x + 1.5, -st.Max(s => s.D) / 2 + 1.2), "Тънки"));
                l.Add(Note(0, y - row * Math.Max(6, w * 0.04), w, $"Зегерков канал на {F(x)} мм"));
                row++;
            }
        }
    }

    /// <summary>Положението на свързания вал спрямо рамката на колелото: X на вала → Z на колелото, +Y остава +Y (каналите съвпадат).</summary>
    public static Frame3D OnGear(Frame3D gearPose, double start)
        => gearPose.Compose(Frame3D.Translation(new Vector3D(0, 0, start)))
                   .Compose(PolyUtil.Basis(new Vector3D(0, 0, 1), new Vector3D(0, 1, 0), new Vector3D(-1, 0, 0), new Point3D()));
}

/// <summary>Вал за предавката: през отвора на колелото и на всички колела на същия вал, с шийки за лагери.</summary>
public static class ShaftMaker
{
    static readonly double[] BearingBores = { 10, 12, 15, 17, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95, 100, 105, 110, 120, 130, 140, 150 };

    static FeaturePart? ByLink(CadDocument doc, string? link)
        => link == null ? null : doc.Solids.OfType<FeaturePart>().FirstOrDefault(p => p.Features.Count > 0 && p.Features[0] is GearTemplate g && g.Link == link);

    /// <summary>Основното колело на вала (нагоре по „на същия вал“) и всички колела на същия вал.</summary>
    public static (FeaturePart Base, List<FeaturePart> Gears) Group(CadDocument doc, FeaturePart part)
    {
        var b = part;
        for (int i = 0; i < 32 && b.Features[0] is GearTemplate { Coaxial: true } g && ByLink(doc, g.MateLink) is { } up; i++) b = up;
        var list = new List<FeaturePart> { b };
        for (int i = 0; i < list.Count && i < 64; i++)
        {
            var link = ((GearTemplate)list[i].Features[0]).Link;
            if (link == null) continue;
            list.AddRange(doc.Solids.OfType<FeaturePart>().Where(p => p.Features.Count > 0 && p.Features[0] is GearTemplate { Coaxial: true } c && c.MateLink == link && !list.Contains(p)));
        }
        return (b, list);
    }

    static string Fx(double v) => Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Валът за колелото part (или грешка): шийки за лагери отляво и отдясно, седалка с Ø на отвора под колелата,
    /// шпонкови канали под колелата с канал в отвора.</summary>
    public static (ShaftTemplate? Shaft, FeaturePart? Base, string? Error) For(CadDocument doc, FeaturePart part)
    {
        if (part.Features.Count == 0 || part.Features[0] is not GearTemplate) return (null, null, "Изберете зъбно колело.");
        var (b, gears) = Group(doc, part);
        var bg = (GearTemplate)b.Features[0];
        if (bg.Link == null) return (null, null, "Колелото няма връзка — направете го наново от шаблона.");
        var inv = Frame3D.From(b.GetTransform()).Inverse();
        double d = double.MaxValue, z0 = double.MaxValue, z1 = double.MinValue;
        var seats = new List<(double Z0, double Z1, GearTemplate G)>();
        foreach (var p in gears)
        {
            var g = (GearTemplate)p.Features[0];
            if (g.BoreD <= 0) return (null, null, $"„{p.Name}“ няма отвор за вал — задайте „Отвор за вал Ø“.");
            d = Math.Min(d, g.BoreD);
            var box = PolyUtil.Bounds(p.Evaluate().Body);
            double off = inv.Transform((Point3D)Frame3D.From(p.GetTransform()).T).Z;
            seats.Add((off + box.Z, off + box.Z + box.SizeZ, g));
            z0 = Math.Min(z0, off + box.Z); z1 = Math.Max(z1, off + box.Z + box.SizeZ);
        }
        double dj = BearingBores.Where(x => x <= d - 4).DefaultIfEmpty(d).Max(), lj = Math.Max(12, Math.Round(0.8 * dj));
        double span = z1 - z0;
        string steps = dj < d ? $"{Fx(dj)}×{Fx(lj)}; {Fx(d)}×{Fx(span)}; {Fx(dj)}×{Fx(lj)}" : $"{Fx(d)}×{Fx(span + 2 * lj)}";
        double start = z0 - lj;
        var keys = new List<string>();
        foreach (var (s0, s1, g) in seats.OrderBy(s => s.Z0))
        {
            if (!g.Keyway || GearTemplate.KeyFor(g.BoreD) is not { } k || GearTemplate.KeyFor(d) is not { } ks || ks.B != k.B) continue;
            double a = s0 - start + 3, e = s1 - start - 3;
            if (e - a >= k.B + 1) keys.Add($"{Fx(a)}-{Fx(e)}");
        }
        var sh = new ShaftTemplate { Steps = steps, Keyways = string.Join("; ", keys), Chamfer = dj >= 20 ? 1.5 : 1, MateLink = bg.Link, Start = Math.Round(start, 6) };
        return (sh, b, null);
    }
}
