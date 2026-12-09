using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadoCAD.Model;

/// <summary>Настройки на програмата за фрезоване на зъбите с дискова модулна фреза (делене по C/A или по линейна ос при рейка).</summary>
public class GearCutOptions
{
    [DisplayName("Номер на програмата (O)")] public int Program { get; set; } = 2000;
    [DisplayName("Делителна (въртяща) ос")] public RotaryAxis Rotary { get; set; } = RotaryAxis.A;
    [DisplayName("Ос на хода по ширината")] public MachineAxis FeedAxis { get; set; } = MachineAxis.X;
    [DisplayName("Ос на дълбочината (радиус)")] public MachineAxis DepthAxis { get; set; } = MachineAxis.Z;
    [DisplayName("Рейка: ос на деленето (стъпка πm)")] public MachineAxis IndexAxis { get; set; } = MachineAxis.X;
    [DisplayName("Струг: X в диаметър, инструмент T0101")] public bool Lathe { get; set; }
    [DisplayName("Дискова фреза Ø (мм)")] public double CutterD { get; set; } = 63;
    [DisplayName("Инструмент (T)")] public int Tool { get; set; } = 1;
    [DisplayName("Обороти S")] public int Speed { get; set; } = 120;
    [DisplayName("Подаване F (мм/мин)")] public double Feed { get; set; } = 40;
    [DisplayName("Дълбочина на минаване (мм)")] public double DepthStep { get; set; } = 2;
    [DisplayName("Безопасно разстояние (мм)")] public double Clearance { get; set; } = 3;
    [DisplayName("Бърз ход за оценка на времето (мм/мин)")] public double Rapid { get; set; } = 5000;
    [DisplayName("Начални кодове (разделени с |)")] public string StartCode { get; set; } = "";
    [DisplayName("Включи шпиндела (M3 / M13 / …)")] public string SpindleOn { get; set; } = "M3";
    [DisplayName("Крайни кодове (разделени с |)")] public string EndCode { get; set; } = "";

    public static GearCutOptions For(TemplateFeature t) => t is RackTemplate
        ? new GearCutOptions { IndexAxis = MachineAxis.X, FeedAxis = MachineAxis.Y, DepthAxis = MachineAxis.Z }
        : new GearCutOptions();

    public static (string Name, Action<GearCutOptions> Apply)[] Presets(TemplateFeature t) => t is RackTemplate
        ? new (string, Action<GearCutOptions>)[]
        {
            ("Фреза: делене по X, ход по Y, дълбочина по Z", o =>
            {
                o.Lathe = false; o.IndexAxis = MachineAxis.X; o.FeedAxis = MachineAxis.Y; o.DepthAxis = MachineAxis.Z;
                o.StartCode = "G17 G54"; o.SpindleOn = "M3"; o.EndCode = "G28 G91 Z0|G90";
            }),
        }
        : new (string, Action<GearCutOptions>)[]
        {
            ("Фреза с 4-та ос A (колелото по X, дълбочина по Z)", o =>
            {
                o.Lathe = false; o.Rotary = RotaryAxis.A; o.FeedAxis = MachineAxis.X; o.DepthAxis = MachineAxis.Z;
                o.StartCode = "G17 G54"; o.SpindleOn = "M3"; o.EndCode = "G28 G91 Z0|G90";
            }),
            ("Струг Fanuc с C ос и жива глава (ход по Z, X в диаметър)", o =>
            {
                o.Lathe = true; o.Rotary = RotaryAxis.C; o.FeedAxis = MachineAxis.Z; o.DepthAxis = MachineAxis.X;
                o.StartCode = "(VKLUCHETE C OSTA - M KOD NA MASHINATA)|G28 C0";
                o.SpindleOn = "M3 (ZHIVA GLAVA - PROVERETE M KODA)"; o.EndCode = "(IZKLUCHETE C OSTA)";
            }),
        };
}

/// <summary>Един ход на фрезата по ширината: положение по дълбочината, делене (ъгъл или линейно), начало и край на хода,
/// завъртането по време на хода (при косозъбо) и редът в програмата.</summary>
public sealed record GearStroke(double Place, double Index, double Start, double End, double Turn, int Line);

/// <summary>
/// G-код за фрезоване на зъбите една по една впадина с дискова модулна фреза: делене по въртящата ос (колело)
/// или по линейна ос (рейка), минавания по дълбочина, при косозъбо — едновременно завъртане по време на хода.
/// Нула: колело — оста му (дълбочина 0) и предното чело (ход 0), материалът към −хода, A0/C0 = първата впадина;
/// рейка — левият край (делене 0, впадина), върховете на зъбите (дълбочина 0) и предната страна (ход 0).
/// </summary>
public static class GearCut
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string N(double v) => Math.Round(v, 3).ToString("0.0##", Inv);
    static double R3(double v) => Math.Round(v, 3);

    /// <summary>Номерът на модулната фреза от комплект 8 бр. (европейска номерация: № 1 за z 12–13 … № 8 за z ≥ 135 и рейка)
    /// за еквивалентния брой зъби zv = z / cos³β; и обхватът му.</summary>
    public static (int No, string Range) CutterNo(double zv)
    {
        int[] from = { 12, 14, 17, 21, 26, 35, 55, 135 };
        string[] r = { "12-13", "14-16", "17-20", "21-25", "26-34", "35-54", "55-134", "135+ I REIKA" };
        int k = 0;
        while (k < 7 && zv >= from[k + 1]) k++;
        return (k + 1, r[k]);
    }

    public static double VirtualTeeth(TemplateFeature t) => t is GearTemplate g
        ? g.Teeth / Math.Pow(Math.Cos(g.HelixAngle * Math.PI / 180), 3)
        : 1e9;

    /// <summary>Пълната дълбочина на впадината (мм).</summary>
    public static double Depth(TemplateFeature t) => t is GearTemplate g ? (g.TipD - g.RootD) / 2 : 2.25 * ((RackTemplate)t).Module;

    static double Width(TemplateFeature t) => t is GearTemplate g ? g.Width : ((RackTemplate)t).Width;

    /// <summary>Броят впадини: колело — z; рейка — z + 1 (крайните са половин впадини).</summary>
    public static int Spaces(TemplateFeature t) => t is GearTemplate g ? g.Teeth : ((RackTemplate)t).Teeth + 1;

    /// <summary>Дълбочините на минаванията (последната — пълната).</summary>
    public static List<double> Passes(TemplateFeature t, GearCutOptions o)
    {
        double h = Depth(t);
        int n = Math.Clamp((int)Math.Ceiling(h / Math.Max(0.05, o.DepthStep) - 1e-9), 1, 50);
        return Enumerable.Range(1, n).Select(k => h * k / n).ToList();
    }

    /// <summary>Подходът/изходът по хода: половината хорда на фрезата на пълна дълбочина.</summary>
    public static double Lead(TemplateFeature t, GearCutOptions o)
    {
        double h = Depth(t), d = Math.Max(o.CutterD, 2 * h);
        return Math.Sqrt(h * (d - h));
    }

    static bool Rack(TemplateFeature t) => t is RackTemplate;
    static double Lin(GearCutOptions o, MachineAxis a, double v) => o.Lathe && a == MachineAxis.X ? 2 * v : v;

    /// <summary>Положението по дълбочината (в координати на машината) при дълбочина d от върховете.</summary>
    public static double PlaceAt(TemplateFeature t, GearCutOptions o, double d)
        => t is GearTemplate g ? Lin(o, o.DepthAxis, g.TipD / 2 - d) : -d;

    /// <summary>Безопасното положение по дълбочината.</summary>
    public static double Safe(TemplateFeature t, GearCutOptions o)
        => t is GearTemplate g ? Lin(o, o.DepthAxis, g.TipD / 2 + o.Clearance) : o.Clearance;

    /// <summary>Делението на впадина i: ъгъл (°) или линейно положение (мм).</summary>
    public static double IndexAt(TemplateFeature t, int i)
        => t is GearTemplate g ? 360.0 * i / g.Teeth : i * ((RackTemplate)t).Pitch;

    /// <summary>Завъртането (°) на мм ход към материала (−ход) при косозъбо; 0 при право и рейка.</summary>
    public static double TurnPerMm(TemplateFeature t)
        => t is GearTemplate g && g.Width > 0 ? g.Twist * 180 / Math.PI / g.Width : 0;

    public static (double Start, double End) Travel(TemplateFeature t, GearCutOptions o)
    {
        double lead = Lead(t, o);
        return (o.Clearance + lead, -(Width(t) + o.Clearance + lead));
    }

    public static string? Validate(TemplateFeature t, GearCutOptions o)
    {
        if (o.Feed <= 0) return "Подаването трябва да е над 0.";
        if (o.DepthStep <= 0) return "Дълбочината на минаване трябва да е над 0.";
        if (o.Clearance < 0) return "Безопасното разстояние не може да е отрицателно.";
        double h = Depth(t);
        if (o.CutterD <= 2 * h + 10) return $"Фрезата е твърде малка: Ø трябва да е над 2·h + 10 = {Geo.F(Math.Round(2 * h + 10, 2))} мм (дълбочина h = {Geo.F(Math.Round(h, 3))}).";
        if (Rack(t))
        {
            if (o.IndexAxis == o.FeedAxis || o.IndexAxis == o.DepthAxis) return "Оста на деленето трябва да е различна от осите на хода и на дълбочината.";
        }
        if (o.FeedAxis == o.DepthAxis) return "Оста на хода и оста на дълбочината трябва да са различни.";
        return null;
    }

    public static string Generate(TemplateFeature t, GearCutOptions o)
    {
        var sb = new StringBuilder();
        void L(string s) => sb.Append(s).Append('\n');
        bool rack = Rack(t);
        string fa = o.FeedAxis.ToString(), da = o.DepthAxis.ToString();
        string ia = rack ? o.IndexAxis.ToString() : o.Rotary.ToString();
        var passes = Passes(t, o);
        var (s, e) = Travel(t, o);
        double safe = Safe(t, o), turn = TurnPerMm(t), h = Depth(t);
        int z = Spaces(t);
        var (no, range) = CutterNo(VirtualTeeth(t));
        double m = t is GearTemplate g0 ? g0.Module : ((RackTemplate)t).Module;
        double alpha = t is GearTemplate g1 ? g1.PressureAngle : ((RackTemplate)t).PressureAngle;

        L("%");
        L($"O{Math.Clamp(o.Program, 1, 9999):0000} ({CAxisGcode.Ascii(t.PartName())})");
        L(rack ? "(RADOCAD - FREZOVANE NA ZABNA REIKA)" : "(RADOCAD - FREZOVANE NA ZABITE S DELITELNA OS)");
        L($"(M{N(m)} ALFA{N(alpha)} - {z} VPADINI" + (t is GearTemplate gb && Math.Abs(gb.HelixAngle) > 1e-9 ? $", BETA{N(gb.HelixAngle)} ZV{N(Math.Round(VirtualTeeth(t), 1))}" : "") + ")");
        L($"(MODULNA FREZA M{N(m)} NO {no} ZA Z {range}, D{N(o.CutterD)})");
        L($"(DALBOCHINA H{N(h)} V {passes.Count} MINAVANIA)");
        L(rack
            ? $"(NULA: LEVIAT KRAI = {ia}0 (VPADINA), VARHOVETE = {da}0, PREDNATA STRANA = {fa}0, MATERIALAT KAM -{fa})"
            : $"(NULA: OSTA NA KOLELOTO = {da}0, PREDNOTO CHELO = {fa}0, MATERIALAT KAM -{fa}, {ia}0 = PARVATA VPADINA)");
        if (o.Lathe) L("(X E V DIAMETAR)");
        if (Math.Abs(turn) > 1e-12 && t is GearTemplate gh)
        {
            L($"(KOSOZABO: NAKLONETE FREZATA NA {N(Math.Abs(gh.HelixAngle))} GRADUSA, {ia} SE VARTI PO VREME NA HODA)");
            L($"(F E OBSHTO PODAVANE - PROVERETE POSOKATA NA {ia} I REZHIMA G94/G93)");
        }
        L($"(VREME OKOLO {Math.Ceiling(Minutes(t, o))} MIN)");
        L("(PROVERETE PROGRAMATA NA MASHINATA PREDI RABOTA)");
        L("G21 G90 G40 G80 G94");
        foreach (var x in CAxisOptions.Lines(o.StartCode)) L(x);
        L(o.Lathe ? $"T{o.Tool:00}{o.Tool:00}" : $"T{o.Tool} M6");
        L($"S{Math.Max(1, o.Speed)} {(CAxisOptions.Lines(o.SpindleOn).FirstOrDefault() ?? "M3")}");
        L($"G0 {da}{N(safe)}");
        L($"G0 {fa}{N(s)}");
        for (int p = 0; p < passes.Count; p++)
        {
            L("");
            L($"(MINAVANE {p + 1}: DALBOCHINA {N(passes[p])})");
            double place = PlaceAt(t, o, passes[p]);
            for (int i = 0; i < z; i++)
            {
                // при косозъбо началото е завъртяно с хода над челото (s > 0 е извън материала)
                double i0 = IndexAt(t, i) - turn * s, i1 = i0 + turn * (s - e);
                if (!rack) { i0 = Norm360(i0); i1 = i0 + turn * (s - e); }
                L($"G0 {ia}{N(i0)}");
                L($"G0 {da}{N(place)}");
                L(Math.Abs(turn) > 1e-12 ? $"G1 {fa}{N(e)} {ia}{N(i1)} F{N(o.Feed)}" : $"G1 {fa}{N(e)} F{N(o.Feed)}");
                L($"G0 {da}{N(safe)}");
                L($"G0 {fa}{N(s)}");
            }
        }
        L("M5");
        L("");
        foreach (var x in CAxisOptions.Lines(o.EndCode)) L(x);
        L("M30");
        L("%");
        return sb.ToString();
    }

    static double Norm360(double a) { a %= 360; if (a < 0) a += 360; return a >= 360 - 1e-9 ? 0 : a; }

    /// <summary>Приблизително време (мин): ходовете с подаване, връщането и приближаването на бърз ход, по 1 с за деленето.</summary>
    public static double Minutes(TemplateFeature t, GearCutOptions o)
    {
        var (s, e) = Travel(t, o);
        double feed = Math.Max(1, o.Feed), rapid = Math.Max(100, o.Rapid), len = s - e;
        double up = Math.Abs(Safe(t, o) - PlaceAt(t, o, Depth(t)));
        int strokes = Spaces(t) * Passes(t, o).Count;
        return strokes * (len / feed + (len + 2 * up) / rapid + 1.0 / 60) + 0.5;
    }

    // ───────────── проверка ─────────────

    static readonly Regex Word = new(@"([A-Z])\s*([-+]?(?:\d+\.?\d*|\.\d+))", RegexOptions.Compiled);

    /// <summary>Ходовете с подаване по оста на хода в програмата (G1 с промяна по хода).</summary>
    public static List<GearStroke> Parse(string code, char feed, char depth, char index, List<string>? warnings = null)
    {
        var l = new List<GearStroke>();
        var pos = new Dictionary<char, double> { ['X'] = 0, ['Y'] = 0, ['Z'] = 0, ['A'] = 0, ['B'] = 0, ['C'] = 0 };
        int motion = 0;
        bool warned = false;
        var lines = code.Replace("\r", "").Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            var s = Regex.Replace(lines[li], @"\([^)]*\)", " ");
            int sc = s.IndexOf(';');
            if (sc >= 0) s = s[..sc];
            s = s.ToUpperInvariant();
            if (s.Trim() == "%") continue;
            var gs = new List<int>();
            var w = new Dictionary<char, double>();
            foreach (Match mt in Word.Matches(s))
            {
                char c = mt.Groups[1].Value[0];
                double v = double.Parse(mt.Groups[2].Value, Inv);
                if (c == 'G') gs.Add((int)Math.Round(v));
                else if (c is 'N' or 'O') continue;
                else w[c] = v;
            }
            if (w.TryGetValue('M', out var mv) && (int)Math.Round(mv) is 30 or 2) break;
            if (w.TryGetValue('M', out var m98) && (int)Math.Round(m98) == 98 && !warned)
            { warnings?.Add($"ред {li + 1}: подпрограми (M98) не се поддържат при проверката на зъбите."); warned = true; }
            if (gs.Contains(91) && !gs.Contains(28) && !warned) { warnings?.Add($"ред {li + 1}: G91 (относителни координати) не се поддържа при проверката."); warned = true; }
            if (gs.Contains(0)) motion = 0;
            if (gs.Contains(1)) motion = 1;
            if (gs.Any(g => g is 2 or 3)) motion = 2;
            var axes = w.Keys.Where(pos.ContainsKey).ToList();
            if (axes.Count == 0) continue;
            if (motion == 1 && w.TryGetValue(feed, out var fv) && Math.Abs(fv - pos[feed]) > 1e-9)
            {
                double i0 = pos[index];
                double place = w.TryGetValue(depth, out var dv) ? dv : pos[depth];
                double i1 = w.TryGetValue(index, out var iv) ? iv : i0;
                l.Add(new GearStroke(R3(place), R3(i0), R3(pos[feed]), R3(fv), R3(i1 - i0), li + 1));
            }
            foreach (var c in axes) pos[c] = w[c];
        }
        return l;
    }

    /// <summary>Сравнява програмата с впадините на колелото/рейката: всяка впадина трябва да има ход на пълна дълбочина
    /// през цялата ширина (при косозъбо — с правилното завъртане); по-плитките ходове на същото място са грубите минавания.</summary>
    public static GcodeReport Check(TemplateFeature t, GearCutOptions o, string code)
    {
        bool rack = Rack(t);
        char fa = o.FeedAxis.ToString()[0], da = o.DepthAxis.ToString()[0];
        char ia = rack ? o.IndexAxis.ToString()[0] : o.Rotary.ToString()[0];
        var rep = new GcodeReport { Unit = "впадини", HitsUnit = "хода", Wrong = "непълен ход", IndexName = ia, LinearIndex = rack };
        var got = Parse(code, fa, da, ia, rep.Warnings);
        double full = PlaceAt(t, o, Depth(t)), top = PlaceAt(t, o, 0), b = Width(t), turn = TurnPerMm(t);
        bool down = full < top;   // посоката навътре по дълбочината
        const double Tol = 0.01;
        bool Cutting(GearStroke s) => down ? s.Place < top - Tol : s.Place > top + Tol;
        bool TooDeep(GearStroke s) => down ? s.Place < full - Tol : s.Place > full + Tol;
        bool Full(GearStroke s) => Math.Abs(s.Place - full) <= Tol;
        bool Covers(GearStroke s) => Math.Max(s.Start, s.End) >= -Tol && Math.Min(s.Start, s.End) <= -b + Tol;
        // мястото на хода при челото (ход 0): при косозъбо — завъртано до челото
        double IndexAtFace(GearStroke s) => s.Index + (Math.Abs(s.End - s.Start) > 1e-9 ? s.Turn * (s.Start - 0) / (s.Start - s.End) : 0);
        bool TurnOk(GearStroke s) => Math.Abs(s.Turn - turn * (s.Start - s.End)) <= Math.Max(0.01, 0.005 * Math.Abs(s.Turn));
        double Dist(double a, double c)
        {
            double d = Math.Abs(a - c);
            if (!rack) { d %= 360; d = Math.Min(d, 360 - d); }
            return d;
        }
        HoleHit Hit(GearStroke s) => new(fa, da, s.Place, rack ? s.Index : Norm360(IndexAtFace(s)), s.End, o.Tool, s.Line);

        int z = Spaces(t);
        var cut = got.Where(Cutting).ToList();
        var byIndex = new List<GearStroke>[z];
        for (int i = 0; i < z; i++) byIndex[i] = new();
        foreach (var s in cut)
        {
            double at = IndexAtFace(s);
            int k = -1;
            for (int i = 0; i < z && k < 0; i++) if (Dist(at, IndexAt(t, i)) <= Tol) k = i;
            var hit = Hit(s);
            rep.Hits.Add(hit);
            if (k < 0) { rep.Extra++; rep.ExtraHoles.Add(hit); continue; }
            byIndex[k].Add(s);
            if (TooDeep(s) || !TurnOk(s)) rep.DepthHoles.Add(hit);
            else rep.Good.Add(hit);
        }
        rep.Expected = z;
        for (int i = 0; i < z; i++)
        {
            var l = byIndex[i];
            if (l.Count == 0)
            {
                rep.Missing++;
                rep.MissingHoles.Add(new HoleHit(fa, da, R3(full), R3(IndexAt(t, i)), R3(-b), o.Tool, 0));
            }
            else if (l.Any(s => Full(s) && Covers(s) && TurnOk(s)) && !l.Any(s => TooDeep(s) || !TurnOk(s))) rep.Matched++;
            else rep.WrongDepth++;
        }
        if (got.Count > cut.Count) rep.Warnings.Add($"{got.Count - cut.Count} хода с подаване са над върховете (без рязане) — не се броят.");
        return rep;
    }
}
