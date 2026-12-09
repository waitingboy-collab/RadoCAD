using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RadoCAD.Model;

/// <summary>Един пробит отвор в машинни координати: ос на пробиване, ос и стойност на положението, ъгъл по въртящата ос, крайна дълбочина.</summary>
public sealed record HoleHit(char DrillAxis, char PlaceAxis, double Place, double C, double End, int Tool, int Line);

/// <summary>Резултатът от проверката на програма спрямо модела.</summary>
public sealed class GcodeReport
{
    public int Expected, Matched, WrongDepth, Missing, Extra;
    public List<HoleHit> Hits = new();          // всички отвори от програмата
    public List<HoleHit> MissingHoles = new();  // очаквани, но липсващи
    public List<HoleHit> ExtraHoles = new();    // в програмата, но не в модела
    public List<HoleHit> DepthHoles = new();    // на място, но с друга дълбочина
    public HashSet<HoleHit> Good = new(ReferenceEqualityComparer.Instance);
    public List<string> Warnings = new();
    /// <summary>Какво се брои (отвора / впадини), какво е намереното в програмата, как се казва грешката „на място, но не както трябва“ и делителната ос.</summary>
    public string Unit = "отвора", HitsUnit = "отвора", Wrong = "друга дълбочина";
    public char IndexName = 'C';
    /// <summary>Деленето е линейно (рейка), а не ъгъл 0–360°.</summary>
    public bool LinearIndex;
    public bool Ok => Missing == 0 && Extra == 0 && WrongDepth == 0 && Expected > 0;

    public string Text()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Ok ? $"✔ Всички {Expected} {Unit} съвпадат с модела." : $"✖ Програмата не съвпада с модела.");
        sb.AppendLine($"Очаквани {Expected} {Unit}, в програмата {Hits.Count} {HitsUnit}: съвпадат {Matched}, {Wrong} {WrongDepth}, липсват {Missing}, излишни {Extra}.");
        string H(HoleHit h) => $"ред {h.Line}: {h.PlaceAxis}{Geo.F(Math.Round(h.Place, 3))} {IndexName}{Geo.F(Math.Round(h.C, 3))} → {h.DrillAxis}{Geo.F(Math.Round(h.End, 3))}";
        foreach (var (title, list) in new[] { ("Липсват", MissingHoles), (char.ToUpper(Wrong[0]) + Wrong[1..], DepthHoles), ("Излишни", ExtraHoles) })
            if (list.Count > 0)
                sb.AppendLine($"{title}: " + string.Join("; ", list.Take(6).Select(h => title == "Липсват" ? H(h)[(H(h).IndexOf(':') + 2)..] : H(h))) + (list.Count > 6 ? $"; … (+{list.Count - 6})" : ""));
        foreach (var w in Warnings) sb.AppendLine("⚠ " + w);
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Проверка на G-код за C ос: чете програмата (G0/G1, модални цикли G81/G83/G73/G87 до G80 или G0/G1,
/// коментари в скоби и след „;“) и сравнява пробитите отвори с отворите на матрицата при същите настройки и нула.
/// </summary>
public static class GcodeCheck
{
    const double TolLin = 0.01, TolDeg = 0.01;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static double R3(double v) => Math.Round(v, 3);
    static double Norm360(double a) { a %= 360; if (a < 0) a += 360; return a >= 360 - 1e-9 ? 0 : a; }

    /// <summary>Отворите, които програмата трябва да пробие (както ги пише CAxisGcode.Generate).</summary>
    public static List<HoleHit> Expected(IPelletDie die, CAxisOptions o)
    {
        double Lin(MachineAxis a, double v) => o.Lathe && a == MachineAxis.X ? 2 * v : v;
        var l = new List<HoleHit>();
        var rows = die.Rows();
        foreach (var op in CAxisGcode.Ops(die, o))
        {
            var drill = op.Axial ? o.RowAxis : o.DrillAxis;
            var place = op.Axial ? o.DrillAxis : o.RowAxis;
            foreach (var row in op.Row is { } one ? new List<DieRow> { one } : rows)
            {
                double pos = die.Radial && !op.Axial ? -row.Pos : row.Pos;
                for (int j = 0; j < row.Count; j++)
                    l.Add(new HoleHit(drill.ToString()[0], place.ToString()[0], R3(Lin(place, pos)), R3(Norm360(row.Angle(j))), R3(Lin(drill, op.End)), op.Tool, 0));
            }
        }
        return l;
    }

    static readonly Regex Word = new(@"([A-Z])\s*([-+]?(?:\d+\.?\d*|\.\d+))", RegexOptions.Compiled);

    /// <summary>Отворите в програмата. rotary — буквата на въртящата ос.</summary>
    public static List<HoleHit> Parse(string code, char rotary, List<string>? warnings = null)
    {
        var hits = new List<HoleHit>();
        var pos = new Dictionary<char, double> { ['X'] = 0, ['Y'] = 0, ['Z'] = 0, [rotary] = 0 };
        int motion = 0;          // 0, 1 или кодът на цикъла (81, 83, 73, 87)
        char cycAxis = 'Z';
        double cycEnd = 0;
        int tool = 0;
        bool incWarned = false;
        // явно пробиване: ос, начало и най-далечната точка при текущото положение
        (char Axis, double Start, double Far, int Line)? plunge = null;

        void Flush()
        {
            if (plunge is not { } p) return;
            if (Math.Abs(p.Far - p.Start) > 1e-6)
            {
                char place = Place(p.Axis);
                hits.Add(new HoleHit(p.Axis, place, R3(pos[place]), R3(Norm360(pos[rotary])), R3(p.Far), tool, p.Line));
            }
            plunge = null;
        }
        // положението: оста, която не е на пробиване и е различна от нула (при равенство — X, после Z)
        char Place(char drill)
        {
            var cand = new[] { 'X', 'Z', 'Y' }.Where(c => c != drill).ToList();
            return cand.FirstOrDefault(c => Math.Abs(pos[c]) > 1e-9, cand[0]);
        }

        var lines = code.Replace("\r", "").Split('\n');
        // разбор на всички редове предварително; O<номер> → началото на подпрограмата
        var parsed = new (List<int> G, Dictionary<char, double> W, int O)[lines.Length];
        var subs = new Dictionary<int, int>();
        for (int li = 0; li < lines.Length; li++)
        {
            var s = Regex.Replace(lines[li], @"\([^)]*\)", " ");
            int sc = s.IndexOf(';');
            if (sc >= 0) s = s[..sc];
            s = s.ToUpperInvariant();
            var gs = new List<int>();
            var words = new Dictionary<char, double>();
            int o = -1;
            if (s.Trim() != "%")
                foreach (Match m in Word.Matches(s))
                {
                    char c = m.Groups[1].Value[0];
                    double v = double.Parse(m.Groups[2].Value, Inv);
                    if (c == 'G') gs.Add((int)Math.Round(v));
                    else if (c == 'O') o = (int)Math.Round(v);
                    else if (c == 'N') continue;
                    else words[c] = v;
                }
            if (o >= 0) subs.TryAdd(o, li + 1);
            parsed[li] = (gs, words, o);
        }

        bool stop = false;
        // изпълнява от ред start до M99 (подпрограма) или M30/M02 (край)
        void Run(int start, int depth)
        {
            for (int li = start; li < lines.Length && !stop; li++)
            {
                var (gs, words, _) = parsed[li];
                if (gs.Count == 0 && words.Count == 0) continue;
                int mc = words.TryGetValue('M', out var mv) ? (int)Math.Round(mv) : -1;
                if (mc == 98)
                {
                    int pn = words.TryGetValue('P', out var pv) ? (int)Math.Round(pv) : -1;
                    int rep = words.TryGetValue('L', out var lv) ? (int)Math.Round(lv) : words.TryGetValue('K', out var kv) ? (int)Math.Round(kv) : 1;
                    // Fanuc: P0030010 = 3 пъти O0010
                    if (pn > 9999 && rep == 1) { rep = pn / 10000; pn %= 10000; }
                    if (!subs.TryGetValue(pn, out var at)) { warnings?.Add($"ред {li + 1}: няма подпрограма O{pn}."); continue; }
                    if (depth > 8) { warnings?.Add($"ред {li + 1}: твърде много вложени подпрограми."); continue; }
                    for (int r = 0; r < Math.Max(1, rep) && !stop; r++) Run(at, depth + 1);
                    continue;
                }
                if (mc == 99) { if (depth > 0) return; continue; }
                if (mc is 30 or 2) { Flush(); stop = true; return; }
                Step(li, gs, words);
            }
        }

        void Step(int li, List<int> gs, Dictionary<char, double> words)
        {
            if (gs.Contains(91) && !gs.Contains(28) && !incWarned) { warnings?.Add($"ред {li + 1}: G91 (относителни координати) не се поддържа при проверката."); incWarned = true; }
            if (words.TryGetValue('T', out var tv)) { Flush(); int t = (int)Math.Round(tv); tool = t >= 100 ? t / 100 : t; }
            if (words.ContainsKey('M') && (int)Math.Round(words['M']) is 0 or 1 or 6) Flush();

            int cyc = gs.FirstOrDefault(g => g is 81 or 83 or 73 or 87 or 82 or 85);
            if (gs.Contains(80)) motion = 0;
            if (gs.Contains(0) || gs.Contains(1)) motion = gs.Contains(1) ? 1 : 0;
            var axes = words.Keys.Where(c => c is 'X' or 'Y' or 'Z' || c == rotary).ToList();

            if (cyc != 0)
            {
                Flush();
                var lin = axes.Where(c => c != rotary).ToList();
                cycAxis = lin.Count == 1 ? lin[0] : cyc == 87 ? 'X' : 'Z';
                cycEnd = words.TryGetValue(cycAxis, out var e) ? e : pos[cycAxis];
                motion = cyc;
                foreach (var c in axes) if (c != cycAxis) pos[c] = words[c];
                char place = Place(cycAxis);
                hits.Add(new HoleHit(cycAxis, place, R3(pos[place]), R3(Norm360(pos[rotary])), R3(cycEnd), tool, li + 1));
                return;
            }
            if (motion >= 70 && axes.Count > 0 && !gs.Contains(0) && !gs.Contains(1))
            {
                // модален цикъл: нов отвор на новото положение (оста на пробиване сменя само дълбочината)
                foreach (var c in axes) if (c != cycAxis) pos[c] = words[c];
                if (words.TryGetValue(cycAxis, out var e)) cycEnd = e;
                char place = Place(cycAxis);
                hits.Add(new HoleHit(cycAxis, place, R3(pos[place]), R3(Norm360(pos[rotary])), R3(cycEnd), tool, li + 1));
                return;
            }
            if (axes.Count == 0) return;
            if (motion == 1 && axes.Count == 1 && axes[0] != rotary)
            {
                char a = axes[0];
                double v = words[a];
                if (plunge is { } p && p.Axis == a)
                {
                    if (Math.Abs(v - p.Start) > Math.Abs(p.Far - p.Start)) plunge = (a, p.Start, v, p.Line);
                }
                else { Flush(); plunge = (a, pos[a], v, li + 1); }
                pos[a] = v;
                return;
            }
            // G0 по оста на текущото пробиване — изтегляне/приближаване на същото място
            if (motion == 0 && plunge is { } q && axes.Count == 1 && axes[0] == q.Axis) { pos[q.Axis] = words[q.Axis]; return; }
            Flush();
            foreach (var c in axes) pos[c] = words[c];
        }

        Run(0, 0);
        Flush();
        return hits;
    }

    /// <summary>Сравнява програмата с отворите на матрицата.</summary>
    public static GcodeReport Check(IPelletDie die, CAxisOptions o, string code)
    {
        var rep = new GcodeReport { IndexName = o.Rotary.ToString()[0] };
        var exp = Expected(die, o);
        var got = Parse(code, o.Rotary.ToString()[0], rep.Warnings);
        rep.Hits = got;
        rep.Expected = exp.Count;
        static bool SamePlace(HoleHit a, HoleHit b)
        {
            double dc = Math.Abs(a.C - b.C);
            dc = Math.Min(dc, 360 - dc);
            return a.DrillAxis == b.DrillAxis && a.PlaceAxis == b.PlaceAxis && Math.Abs(a.Place - b.Place) <= TolLin && dc <= TolDeg;
        }
        // по (ос, положение, ъгъл) → индекс за бързо търсене
        string Key(HoleHit h) => $"{h.DrillAxis}{h.PlaceAxis}{Math.Round(h.Place, 1).ToString(Inv)}|{Math.Round(Norm360(h.C), 1).ToString(Inv)}";
        var index = new Dictionary<string, List<HoleHit>>();
        foreach (var g in got)
        {
            if (!index.TryGetValue(Key(g), out var lst)) index[Key(g)] = lst = new();
            lst.Add(g);
        }
        IEnumerable<HoleHit> Near(HoleHit e)
        {
            // съседните клетки на закръглянето (за допуска)
            foreach (var dp in new[] { -0.1, 0, 0.1 })
                foreach (var dc in new[] { -0.1, 0, 0.1 })
                {
                    var k = $"{e.DrillAxis}{e.PlaceAxis}{Math.Round(e.Place + dp, 1).ToString(Inv)}|{Math.Round(Norm360(e.C + dc), 1).ToString(Inv)}";
                    if (index.TryGetValue(k, out var l)) foreach (var h in l) yield return h;
                }
        }
        var used = new HashSet<HoleHit>(ReferenceEqualityComparer.Instance);
        var pending = new List<HoleHit>();
        foreach (var e in exp)
        {
            var m = Near(e).Distinct().FirstOrDefault(h => !used.Contains(h) && SamePlace(e, h) && Math.Abs(h.End - e.End) <= TolLin);
            if (m != null) { used.Add(m); rep.Good.Add(m); rep.Matched++; }
            else pending.Add(e);
        }
        foreach (var e in pending)
        {
            var m = Near(e).Distinct().FirstOrDefault(h => !used.Contains(h) && SamePlace(e, h));
            if (m != null) { used.Add(m); rep.WrongDepth++; rep.DepthHoles.Add(m); }
            else { rep.Missing++; rep.MissingHoles.Add(e); }
        }
        foreach (var g in got)
            if (!used.Contains(g)) { rep.Extra++; rep.ExtraHoles.Add(g); }
        return rep;
    }
}
