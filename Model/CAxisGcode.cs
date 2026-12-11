using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace RadoCAD.Model;

public enum DrillCycle
{
    [Description("G83 — с изтегляне на стъпки")] G83,
    [Description("G81 — пробиване наведнъж")] G81,
    [Description("G73 — с чупене на стружката")] G73,
    [Description("G87 — радиално на струг (странично)")] G87,
    [Description("Явни G0/G1 (всяка машина)")] Explicit,
}

public enum MachineAxis { X, Y, Z }
public enum RotaryAxis { C, A, B }

/// <summary>Настройки на програмата за пробиване с C ос (редактират се във формата преди генерирането).</summary>
public class CAxisOptions
{
    [DisplayName("Номер на програмата (O)")] public int Program { get; set; } = 1000;
    [DisplayName("Цикъл")] public DrillCycle Cycle { get; set; } = DrillCycle.G83;
    [DisplayName("Въртяща ос")] public RotaryAxis Rotary { get; set; } = RotaryAxis.C;
    [DisplayName("Ос на пробиване")] public MachineAxis DrillAxis { get; set; } = MachineAxis.Z;
    [DisplayName("Ос на реда (Z по пръстена / радиус на диска)")] public MachineAxis RowAxis { get; set; } = MachineAxis.X;
    [DisplayName("Струг: X в диаметър, инструмент T0101")] public bool Lathe { get; set; }
    [DisplayName("Безопасно разстояние R (мм)")] public double Clearance { get; set; } = 2;
    [DisplayName("Стъпка на изтегляне Q (мм)")] public double Peck { get; set; } = 3;
    [DisplayName("Преминаване след отвора (мм)")] public double Overrun { get; set; } = 1;
    [DisplayName("Обороти S")] public int Speed { get; set; } = 1500;
    [DisplayName("Подаване F (мм/мин)")] public double Feed { get; set; } = 80;
    [DisplayName("Инструмент за отвора (T)")] public int ToolDrill { get; set; } = 1;
    [DisplayName("Разширение — инструмент (T, 0 = без)")] public int ToolRelief { get; set; } = 2;
    [DisplayName("Вход/конус — инструмент (T, 0 = без)")] public int ToolCone { get; set; } = 3;
    [DisplayName("Закрепване по челото — инструмент (T, 0 = без)")] public int ToolFace { get; set; } = 4;
    [DisplayName("Бърз ход за оценка на времето (мм/мин)")] public double Rapid { get; set; } = 5000;
    [DisplayName("Начални кодове (разделени с |)")] public string StartCode { get; set; } = "";
    [DisplayName("Включи шпиндела (M3 / M13 / …)")] public string SpindleOn { get; set; } = "M3";
    [DisplayName("Крайни кодове (разделени с |)")] public string EndCode { get; set; } = "";
    [DisplayName("Подпрограми за еднаквите редове (M98/M99)")] public bool Subprograms { get; set; }

    /// <summary>Готовите настройки за машина: заглавие и как се прилагат върху опциите.</summary>
    public static (string Name, Action<CAxisOptions> Apply)[] Presets(IPelletDie die) => new (string, Action<CAxisOptions>)[]
    {
        ("Струг Fanuc с C ос и жива глава (X в диаметър)", o =>
        {
            o.Lathe = true; o.Rotary = RotaryAxis.C;
            if (die.Radial) { o.DrillAxis = MachineAxis.X; o.RowAxis = MachineAxis.Z; o.Cycle = DrillCycle.G87; }
            else { o.DrillAxis = MachineAxis.Z; o.RowAxis = MachineAxis.X; o.Cycle = DrillCycle.G83; }
            o.StartCode = "(VKLUCHETE C OSTA - M KOD NA MASHINATA)|G28 C0";
            o.SpindleOn = "M3 (ZHIVA GLAVA - PROVERETE M KODA)";
            o.EndCode = "(IZKLUCHETE C OSTA)";
        }),
        (die.Radial ? "Фреза с 4-та ос A (пръстенът по X, пробиване по Z)" : "Фреза с въртяща маса C (пробиване по Z)", o =>
        {
            o.Lathe = false; o.Cycle = DrillCycle.G83;
            if (die.Radial) { o.Rotary = RotaryAxis.A; o.DrillAxis = MachineAxis.Z; o.RowAxis = MachineAxis.X; }
            else { o.Rotary = RotaryAxis.C; o.DrillAxis = MachineAxis.Z; o.RowAxis = MachineAxis.X; }
            o.StartCode = "G17 G54";
            o.SpindleOn = "M3";
            o.EndCode = "G28 G91 Z0|G90";
        }),
        ("Всяка машина — явни G0/G1, без цикли", o =>
        {
            o.Cycle = DrillCycle.Explicit;
            o.StartCode = "";
            o.EndCode = "";
        }),
    };

    /// <summary>Редовете от поле с „|“ — само ASCII.</summary>
    public static IEnumerable<string> Lines(string? s)
        => (s ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(CAxisGcode.AsciiCode).Where(x => x.Length > 0);

    /// <summary>Подходящите оси за вида матрица: пръстен — пробиване по X, ред по Z; диск — пробиване по Z, ред по X.</summary>
    public static CAxisOptions For(IPelletDie die) => die.Radial
        ? new CAxisOptions { DrillAxis = MachineAxis.X, RowAxis = MachineAxis.Z }
        : new CAxisOptions { DrillAxis = MachineAxis.Z, RowAxis = MachineAxis.X };
}

/// <summary>Една операция: всички отвори с един инструмент от start до end по оста на пробиване.
/// Axial = отворите по челото на пръстена: пробиват се по оста на реда, а положението им е по оста на пробиване (радиус).</summary>
public sealed record DrillOp(string Name, double Diameter, int Tool, double Start, double End, string? Note, bool Axial = false, DieRow? Row = null);

/// <summary>
/// G-код за пробиване на отворите на матрица с C ос: за всеки ред — позиция по оста на реда,
/// за всеки отвор — завъртане по C и цикъл на пробиване. Коментарите са с латиница (контролерите не приемат кирилица).
/// Нулата: пръстен — оста на пръстена (X = радиус) и челото Z0; диск — горната страна Z0, центърът X0.
/// </summary>
public static class CAxisGcode
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string N(double v) => Math.Round(v, 3).ToString("0.0##", Inv);

    /// <summary>Операциите (в координати по оста на пробиване, преди умножение по 2 за струг).</summary>
    public static List<DrillOp> Ops(IPelletDie die, CAxisOptions o)
    {
        double d = die.HoleD, tip = 0.3 * d;   // връх на свредло 118°
        double cd = PelletDie.ConeDepth(die), rd = PelletDie.Relief(die), rcn = PelletDie.ReliefCone(die);   // rcn — върхът на свредлото под разширението
        double coneTip = cd > 0 ? die.InletD / 2 / Math.Tan(die.InletAngle * Math.PI / 360) : 0;   // зенкерът по върха
        var l = new List<DrillOp>();
        if (die is RingDieTemplate ring)
        {
            double ri = ring.InnerD / 2, ro = ring.OuterD / 2;
            l.Add(new DrillOp("PROBIVANE", d, o.ToolDrill, ro + o.Clearance, ri - tip - o.Overrun, "OTVAN KAM OSTA"));
            if (rd > 0 && o.ToolRelief > 0)
                l.Add(new DrillOp("RAZSHIRENIE", die.ReliefD, o.ToolRelief, ro + o.Clearance, ro - rd - rcn, rcn > 0 ? "OTVAN, DO VARHA NA SVREDLOTO" : "OTVAN, DO DANOTO"));
            if (cd > 0 && o.ToolCone > 0)
                l.Add(new DrillOp("VHOD KONUS", die.InletD, o.ToolCone, ri - o.Clearance, ri + coneTip, "OTVATRE NAVAN - PROVERETE POSOKATA"));
            if (ring.FaceRow() is { } fr && o.ToolFace > 0)
            {
                // по челото: Z0 = челото, материалът е към −Z; глух отвор до върха на свредлото
                double end = -(ring.FaceHoleDepth + 0.3 * ring.FaceHoleD);
                l.Add(new DrillOp("ZAKREPVANE CHELO", ring.FaceHoleD, o.ToolFace, o.Clearance, end, "PREDNO CHELO, GLUHI", true, fr));
                if (ring.FaceBoth)
                    l.Add(new DrillOp("ZAKREPVANE CHELO 2", ring.FaceHoleD, o.ToolFace, o.Clearance, end, "OBARNETE DETAILA, Z0 = ZADNOTO CHELO", true, fr));
            }
        }
        else
        {
            double t = die.Wall;
            l.Add(new DrillOp("PROBIVANE", d, o.ToolDrill, o.Clearance, -t - tip - o.Overrun, "OTGORE, Z0 = GORNATA STRANA"));
            if (cd > 0 && o.ToolCone > 0)
                l.Add(new DrillOp("VHOD KONUS", die.InletD, o.ToolCone, o.Clearance, -coneTip, "ZENKER, Z PO VARHA"));
            if (rd > 0 && o.ToolRelief > 0)
                l.Add(new DrillOp("RAZSHIRENIE", die.ReliefD, o.ToolRelief, o.Clearance, -rd - rcn, "OBARNETE DETAILA, Z0 = DOLNATA STRANA"));
        }
        return l;
    }

    public static string Generate(IPelletDie die, CAxisOptions o)
    {
        var sb = new StringBuilder();
        void L(string s) => sb.Append(s).Append('\n');
        string dax = o.DrillAxis.ToString(), rax = o.RowAxis.ToString(), cax = o.Rotary.ToString();
        double Lin(MachineAxis a, double v) => o.Lathe && a == MachineAxis.X ? 2 * v : v;   // на струг X е в диаметър
        var rows = die.Rows();
        int holes = rows.Sum(r => r.Count);

        L("%");
        L($"O{Math.Clamp(o.Program, 1, 9999):0000} ({Ascii(die.PartName())})");
        L($"(RADOCAD - {(die.Radial ? "PRASTENOVIDNA" : "PLOSKA")} MATRICA ZA PELETI)");
        L($"(OTVORI {holes} V {rows.Count} REDA, D{N(die.HoleD)})");
        L(die.Radial ? "(NULA: OSTA NA PRASTENA = " + dax + "0, CHELOTO = " + rax + "0, MATERIALAT KAM -" + rax + ")" : "(NULA: CENTARAT = " + rax + "0, GORNATA STRANA = " + dax + "0)");
        if (o.Lathe) L("(X E V DIAMETAR)");
        L($"(VREME OKOLO {Math.Ceiling(Minutes(die, o))} MIN)");
        L("(PROVERETE PROGRAMATA NA MASHINATA PREDI RABOTA)");
        L("G21 G90 G40 G80");
        foreach (var s in CAxisOptions.Lines(o.StartCode)) L(s);

        var ops = Ops(die, o);
        var subNo = new Dictionary<string, int>();
        var subs = new StringBuilder();
        int n = 0;
        foreach (var op in ops)
        {
            n++;
            L("");
            L($"(OPERACIA {n}: {op.Name} D{N(op.Diameter)} T{op.Tool}{(op.Note != null ? " - " + op.Note : "")})");
            if (op.Note != null && op.Note.StartsWith("OBARNETE")) L("M0 (OBARNETE DETAILA)");
            L(o.Lathe ? $"T{op.Tool:00}{op.Tool:00}" : $"T{op.Tool} M6");
            L($"S{Math.Max(1, o.Speed)} {(CAxisOptions.Lines(o.SpindleOn).FirstOrDefault() ?? "M3")}");
            // при отворите по челото осите се разменят: пробиване по оста на реда, положение по радиуса
            var drill = op.Axial ? o.RowAxis : o.DrillAxis;
            var place = op.Axial ? o.DrillAxis : o.RowAxis;
            string da = drill.ToString(), pa = place.ToString();
            double start = Lin(drill, op.Start), end = Lin(drill, op.End);
            var cycle = op.Axial && o.Cycle == DrillCycle.G87 ? DrillCycle.G83 : o.Cycle;   // G87 е само за радиално
            // пръстен с фланец: отвън по оста се минава над фланеца, после се слиза до R при реда
            double? safe = die is RingDieTemplate rg && rg.HasFlange && !op.Axial && op.Start > rg.InnerD / 2 ? Lin(drill, rg.SafeR + o.Clearance) : null;
            L($"G0 {da}{N(safe ?? start)}");
            if (safe != null) L("(NAD FLANECA)");
            var opRows = op.Row is { } one ? new List<DieRow> { one } : rows;
            for (int k = 0; k < opRows.Count; k++)
            {
                var row = opRows[k];
                // пръстен: редовете са по −Z от челото (материалът е към −Z)
                double pos = die.Radial && !op.Axial ? -row.Pos : row.Pos;
                L(row.Irregular ? $"(RED {k + 1}: {row.Count} OTVORA, NERAVNOMERNA STAPKA - VAGLI OT DXF)" : $"(RED {k + 1}: {row.Count} OTVORA, STAPKA {cax}{N(row.StepDeg)})");
                L($"G0 {pa}{N(Lin(place, pos))}");
                if (safe != null && k == 0) L($"G0 {da}{N(start)}");
                if (o.Subprograms)
                {
                    // еднаквите редове (брой, начален ъгъл) в една операция — една подпрограма
                    string key = $"{n}|{row.Count}|{N(row.StartDeg)}" + (row.Angles is { } ang ? "|" + string.Join(",", ang.Select(N)) : "");
                    if (!subNo.TryGetValue(key, out var num))
                    {
                        num = Math.Clamp(o.Program, 1, 9999 - 100) + 1 + subNo.Count;
                        subNo[key] = num;
                        var sub = new StringBuilder();
                        void S(string s) => sub.Append(s).Append('\n');
                        S("");
                        S($"O{num:0000} (OPERACIA {n} - {row.Count} OTVORA)");
                        for (int j = 0; j < row.Count; j++)
                        {
                            S($"G0 {cax}{N(Norm360(row.Angle(j)))}");
                            Hole(S, o, cycle, da, start, end);
                        }
                        if (cycle != DrillCycle.Explicit) S("G80");
                        S("M99");
                        subs.Append(sub);
                    }
                    L($"M98 P{num:0000}");
                    continue;
                }
                for (int j = 0; j < row.Count; j++)
                {
                    double a = Norm360(row.Angle(j));
                    L($"G0 {cax}{N(a)}");
                    Hole(L, o, cycle, da, start, end);
                }
                if (cycle != DrillCycle.Explicit) L("G80");
            }
            L($"G0 {da}{N(start)}");
            if (safe != null) L($"G0 {da}{N(safe.Value)}");
            L("M5");
        }
        L("");
        foreach (var s in CAxisOptions.Lines(o.EndCode)) L(s);
        L("M30");
        if (subs.Length > 0) sb.Append(subs);
        L("%");
        return sb.ToString();
    }

    static void Hole(Action<string> L, CAxisOptions o, DrillCycle cycle, string ax, double start, double end)
    {
        string f = $"F{N(o.Feed)}";
        switch (cycle)
        {
            case DrillCycle.G81: L($"G81 {ax}{N(end)} R{N(start)} {f}"); break;
            case DrillCycle.G83: L($"G83 {ax}{N(end)} R{N(start)} Q{N(Math.Max(0.1, o.Peck))} {f}"); break;
            case DrillCycle.G73: L($"G73 {ax}{N(end)} R{N(start)} Q{N(Math.Max(0.1, o.Peck))} {f}"); break;
            case DrillCycle.G87: L($"G87 {ax}{N(end)} R{N(start)} Q{N(Math.Max(0.1, o.Peck))} {f}"); break;
            default:
                double dir = Math.Sign(end - start), q = o.Peck > 0 ? o.Peck : Math.Abs(end - start);
                double cur = start;
                while (true)
                {
                    double next = cur + dir * q;
                    if ((end - next) * dir <= 1e-9) next = end;
                    L($"G1 {ax}{N(next)} {f}");
                    if (next == end) break;
                    L($"G0 {ax}{N(start)}");
                    L($"G0 {ax}{N(next - dir * 0.5)}");
                    cur = next;
                }
                L($"G0 {ax}{N(start)}");
                break;
        }
    }

    static double Norm360(double a) { a %= 360; if (a < 0) a += 360; return a; }

    /// <summary>Приблизително време (мин): подаване по дълбочината, изтеглянията на стъпки и бързите ходове,
    /// плюс по 1 с на отвор за завъртането по C и по 30 с за смяна на инструмент.</summary>
    public static double Minutes(IPelletDie die, CAxisOptions o)
    {
        double feed = Math.Max(1, o.Feed), rapid = Math.Max(100, o.Rapid), t = 0;
        int rows = die.Rows().Sum(r => r.Count);
        foreach (var op in Ops(die, o))
        {
            int n = op.Row is { } r ? r.Count : rows;
            double len = Math.Abs(op.End - op.Start);
            bool pecks = o.Cycle is DrillCycle.G83 or DrillCycle.G87 or DrillCycle.Explicit && o.Peck > 0;
            int k = pecks && o.Peck > 0 ? (int)Math.Ceiling(len / o.Peck) : 1;
            // подаване + изтегляне (при стъпки — назад и напред за всяка стъпка, средно половината дълбочина)
            double rapidLen = pecks ? k * len : len;
            t += n * (len / feed + rapidLen / rapid + 1.0 / 60) + 0.5;
        }
        return t;
    }

    /// <summary>Само ASCII (за коментар в G-кода): кирилицата — с латиница, Ø → D, × → X.</summary>
    public static string Ascii(string s) => Ascii(s, false);

    /// <summary>Ред код от потребителя: само ASCII, скобите (коментарите) остават.</summary>
    public static string AsciiCode(string s) => Ascii(s, true).Trim();

    static string Ascii(string s, bool keepParens)
    {
        string[] bg = { "а","a","б","b","в","v","г","g","д","d","е","e","ж","zh","з","z","и","i","й","y","к","k","л","l","м","m","н","n","о","o","п","p",
                        "р","r","с","s","т","t","у","u","ф","f","х","h","ц","ts","ч","ch","ш","sh","щ","sht","ъ","a","ь","y","ю","yu","я","ya" };
        var map = new Dictionary<char, string>();
        for (int i = 0; i < bg.Length; i += 2) { map[bg[i][0]] = bg[i + 1]; map[char.ToUpperInvariant(bg[i][0])] = bg[i + 1].ToUpperInvariant(); }
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (map.TryGetValue(ch, out var t)) sb.Append(t);
            else if (ch == 'Ø' || ch == 'ø') sb.Append('D');
            else if (ch == '×') sb.Append('X');
            else if (!keepParens && (ch == '(' || ch == ')')) sb.Append(' ');
            else if (ch < 128) sb.Append(ch);
        }
        return sb.ToString().ToUpperInvariant();
    }
}
