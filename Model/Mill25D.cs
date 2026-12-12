using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using Clipper2Lib;

namespace RadoCAD.Model;

/// <summary>Вид фрезоване (2.5D): по контурите на избраните затворени 2D обекти.</summary>
public enum MillOperation
{
    [Description("Изрязване на детайла — контурът отвън, отворите отвътре")] CutOut,
    [Description("Джоб — изчистване на вътрешността (вътрешните контури са острови)")] Pocket,
    [Description("Контур отвътре (прозорец) — само външният; за отворите: Изрязване")] ProfileInside,
    [Description("Контур отвън — само външният; за отворите: Изрязване")] ProfileOutside,
    [Description("По линията (гравиране, без отместване)")] OnLine,
}

public enum MillDirection
{
    [Description("Срещу (climb) — препоръчва се за CNC")] Climb,
    [Description("Обикновено (conventional)")] Conventional,
}

public enum MillMoveKind { Rapid, Feed, Plunge }

/// <summary>Една точка от пътя на центъра на фрезата (връхчето ѝ): бърз ход, работен ход в равнината или по Z.</summary>
public readonly record struct MillMove(double X, double Y, double Z, MillMoveKind Kind);

/// <summary>Настройки на 2.5D фрезоването (редактират се във формата преди генерирането).</summary>
public class MillOptions
{
    [DisplayName("Номер на програмата (O)")] public int Program { get; set; } = 2000;
    [DisplayName("Операция")] public MillOperation Operation { get; set; } = MillOperation.CutOut;
    [DisplayName("Инструмент (T)")] public int Tool { get; set; } = 1;
    [DisplayName("Смяна на инструмента T… M6 (изключете за GRBL)")] public bool ToolChange { get; set; } = true;
    [DisplayName("Диаметър на фрезата D (мм)")] public double ToolDiameter { get; set; } = 6;
    [DisplayName("Обща дълбочина (мм, Z0 = горната страна)")] public double Depth { get; set; } = 5;
    [DisplayName("Стъпка по дълбочина (мм)")] public double StepDown { get; set; } = 1;
    [DisplayName("Стъпка встрани за джоба (% от D)")] public double StepOverPercent { get; set; } = 40;
    [DisplayName("Припуск за довършване на стената (мм, 0 = без)")] public double FinishAllowance { get; set; } = 0.2;
    [DisplayName("Посока")] public MillDirection Direction { get; set; } = MillDirection.Climb;
    [DisplayName("Безопасна височина Z (мм)")] public double SafeZ { get; set; } = 5;
    [DisplayName("Обороти S")] public int Speed { get; set; } = 8000;
    [DisplayName("Подаване F (мм/мин)")] public double Feed { get; set; } = 600;
    [DisplayName("Подаване по Z (мм/мин)")] public double PlungeFeed { get; set; } = 150;
    [DisplayName("Влизане с наклон (°, 0 = право надолу)")] public double RampAngle { get; set; } = 0;
    [DisplayName("Мостчета — брой на контур (0 = без)")] public int Tabs { get; set; } = 0;
    [DisplayName("Мостчета — ширина (мм)")] public double TabWidth { get; set; } = 5;
    [DisplayName("Мостчета — височина (мм)")] public double TabHeight { get; set; } = 1.5;
    [DisplayName("Нула в долния ляв ъгъл на контурите")] public bool ZeroAtCorner { get; set; }
    [DisplayName("Дъгите като G2/G3 (иначе само G1)")] public bool Arcs { get; set; } = true;
    [DisplayName("Охлаждане (M8)")] public bool Coolant { get; set; }
    [DisplayName("Начални кодове (разделени с |)")] public string StartCode { get; set; } = "G17 G54";
    [DisplayName("Включи шпиндела (M3 / …)")] public string SpindleOn { get; set; } = "M3";
    [DisplayName("Крайни кодове (разделени с |)")] public string EndCode { get; set; } = "G28 G91 Z0|G90";
    [DisplayName("Бърз ход за оценка на времето (мм/мин)")] public double Rapid { get; set; } = 5000;

    [Browsable(false)] public double R => ToolDiameter / 2;
    [Browsable(false)] public bool Through => Operation is MillOperation.CutOut or MillOperation.ProfileOutside or MillOperation.ProfileInside;

    /// <summary>Описанието на грешка в настройките или null.</summary>
    public string? Validate()
    {
        if (!(ToolDiameter > 0)) return "Диаметърът на фрезата трябва да е над 0.";
        if (!(Depth > 0)) return "Дълбочината трябва да е над 0.";
        if (!(StepDown > 0)) return "Стъпката по дълбочина трябва да е над 0.";
        if (Depth / StepDown > 1000) return "Твърде много нива по дълбочина (над 1000) — увеличете стъпката.";
        if (Operation == MillOperation.Pocket && (StepOverPercent < 5 || StepOverPercent > 50))
            return "Стъпката встрани е между 5 и 50 % от диаметъра (при повече остава материал между ходовете).";
        if (FinishAllowance < 0 || FinishAllowance >= R) return "Припускът е от 0 до по-малко от радиуса на фрезата.";
        if (!(SafeZ > 0)) return "Безопасната височина трябва да е над 0 (над детайла).";
        if (!(Feed > 0) || !(PlungeFeed > 0) || !(Rapid > 0)) return "Подаванията трябва да са над 0.";
        if (RampAngle < 0 || RampAngle > 45) return "Наклонът при влизане е от 0 до 45°.";
        if (Tabs < 0 || Tabs > 20) return "Мостчетата са от 0 до 20 на контур.";
        if (Tabs > 0 && (!(TabWidth > 0) || !(TabHeight > 0) || TabHeight >= Depth)) return "Мостчетата: ширина над 0, височина над 0 и по-малка от дълбочината.";
        return null;
    }
}

/// <summary>Готовата програма: пътят, G-кодът и сведенията за прегледа.</summary>
public sealed class MillResult
{
    public List<MillMove> Moves { get; } = new();
    public string Code { get; set; } = "";
    public List<string> Warnings { get; } = new();
    /// <summary>Контурите в координатите на програмата (след преместване на нулата) — за прегледа.</summary>
    public List<List<Point>> Contours { get; } = new();
    public Vector Shift { get; set; }
    public int Levels { get; set; }
    /// <summary>Стъпките по дълбочина (Z на всяко ниво, от плиткото към дълбокото) — за прегледа по нива.</summary>
    public List<double> LevelZ { get; } = new();
    public int Loops { get; set; }
    public double FeedLength { get; set; }
    public double RapidLength { get; set; }
    public double Minutes { get; set; }
}

/// <summary>Проверка на пътя спрямо контурите (на пълната дълбочина).</summary>
public sealed class MillCheck
{
    /// <summary>Площ (мм²), в която фрезата влиза в материал, който трябва да остане.</summary>
    public double GougeArea { get; set; }
    /// <summary>Площ (мм²) на джоба, която не е изчистена (без ъглите, недостъпни за фреза с този радиус).</summary>
    public double UncutArea { get; set; }
    public bool Checked { get; set; }
    public List<string> Lines { get; } = new();
    public bool Ok => GougeArea < MillCheckTolerance && UncutArea < MillCheckTolerance;
    public const double MillCheckTolerance = 0.05;
}

/// <summary>
/// Етап 0.59 — 2.5D фрезоване по 2D контурите: изрязване на детайл (отвън + отворите отвътре), джоб с острови,
/// контур отвътре/отвън и гравиране по линията. Отместванията са с Clipper2 (кръгли ъгли), джобът — с
/// концентрични ходове от средата навън, по нива по Z. Има припуск за довършване, наклонено влизане и мостчета.
/// Нулата: Z0 е горната страна на заготовката, XY — както в чертежа (или долният ляв ъгъл на контурите).
/// </summary>
public static class Mill25D
{
    const double S = 1000;              // мм → µm (целочислените координати на Clipper)
    const double ArcTol = 5;            // µm: отклонение на дъгите при отместване
    const double Clear = 1;             // мм над предишното ниво при бързо спускане

    // ---------- вход ----------

    /// <summary>Затворените контури на избора (окръжностите — по-гъсто от екрана, за гладка повърхност).</summary>
    public static ExtrudeContours Contours(IEnumerable<Entity2D> ents, Func<string, Layer> layer)
    {
        var leaves = ents.Leaves().ToList();
        var main = leaves.Where(e => !DiePattern.Construction(layer(e.Layer))).ToList();
        if (main.Count == 0) main = leaves;
        var outlines = new List<List<Point>>();
        foreach (var e in main)
        {
            var o = e is CircleEntity c && c.Radius > 0 ? Circle(c.Center, c.Radius) : e.Outline();
            if (o is { Count: >= 3 }) outlines.Add(o);
        }
        return ExtrudeContours.FromOutlines(outlines);
    }

    /// <summary>Окръжност с отклонение на хордата до 2 µm.</summary>
    public static List<Point> Circle(Point c, double r)
    {
        int n = (int)Math.Ceiling(Math.PI / Math.Acos(Math.Max(-1, 1 - 0.002 / r)));
        return Geo.CirclePoints(c, r, Math.Clamp(n, 72, 1440));
    }

    // ---------- генериране ----------

    sealed class Loop
    {
        public List<Point> Pts = null!;
        public bool Tabs;
    }

    /// <summary>Един обект за обработка (контур или джоб): ходовете на всяко ниво + областта за преходите на дълбочина.</summary>
    sealed class Job
    {
        public string Name = "";
        /// <summary>Номерът на детайла (групата): отворите му се правят преди външния контур.</summary>
        public int Group;
        public bool Outer;
        public List<Loop> Rough = new();
        public List<Loop> Finish = new();
        /// <summary>Където центърът на фрезата може да мине на дълбочина, без да реже стената (джоб; null = само късите преходи).</summary>
        public Paths64? Free;
        /// <summary>Преход на дълбочина до толкова мм (между грубия и довършващия ход на контур).</summary>
        public double ShortLink;
        /// <summary>Средите на мостчетата (точки по първия ход): всички ходове на обекта ги заобикалят на едно и също място.</summary>
        public List<Point>? TabCenters;
    }

    public static MillResult Generate(IReadOnlyList<(List<Point> Outer, List<List<Point>> Holes)> groups, MillOptions o)
    {
        if (o.Validate() is { } err) throw new InvalidOperationException(err);
        var res = new MillResult();
        var shift = new Vector();
        if (o.ZeroAtCorner && groups.Count > 0)
        {
            var all = groups.SelectMany(g => g.Outer).ToList();
            shift = new Vector(-all.Min(p => p.X), -all.Min(p => p.Y));
        }
        res.Shift = shift;
        var gs = groups.Select(g => (Outer: g.Outer.Select(p => p + shift).ToList(), Holes: g.Holes.Select(h => h.Select(p => p + shift).ToList()).ToList())).ToList();
        foreach (var g in gs) { res.Contours.Add(g.Outer); res.Contours.AddRange(g.Holes); }

        var jobs = new List<Job>();
        int n = 0;
        foreach (var g in gs)
        {
            n++;
            int before = jobs.Count;
            string name = gs.Count == 1 ? "Контурът" : $"Контур {n}";
            switch (o.Operation)
            {
                case MillOperation.Pocket:
                    AddJob(jobs, res, PocketJob(Region(g.Outer, g.Holes), o, name));
                    break;
                case MillOperation.ProfileInside:
                    AddJob(jobs, res, InsideJob(Region(g.Outer, new()), o, name, tabs: true));
                    break;
                case MillOperation.ProfileOutside:
                    AddJob(jobs, res, OutsideJob(g.Outer, o, name));
                    break;
                case MillOperation.CutOut:
                    int k = 0;
                    foreach (var h in g.Holes)
                        AddJob(jobs, res, InsideJob(Region(h, new()), o, $"{name}, отвор {++k}", tabs: false));
                    AddJob(jobs, res, OutsideJob(g.Outer, o, name));
                    break;
                case MillOperation.OnLine:
                    foreach (var c in g.Holes.Concat(new[] { g.Outer }))
                        jobs.Add(new Job { Name = name, Rough = { new Loop { Pts = c.ToList() } } });
                    break;
            }
            for (int i = before; i < jobs.Count; i++) jobs[i].Group = n;
            if (jobs.Count > before && o.Operation is MillOperation.CutOut or MillOperation.ProfileOutside) jobs[^1].Outer = true;
        }
        if (o.Operation is MillOperation.ProfileInside or MillOperation.ProfileOutside && gs.Sum(g => g.Holes.Count) is var nh and > 0)
            res.Warnings.Add((nh == 1 ? "1 вътрешен контур не е обработен" : $"{nh} вътрешни контура не са обработени") +
                             " — контурът отвътре/отвън реже само външния; за отворите изберете „Изрязване на детайла“.");
        if (o.Operation == MillOperation.Pocket)
            res.Warnings.Add($"Вътрешните ъгли на джоба остават закръглени с R{Geo.F(o.R)} (радиусът на фрезата).");

        jobs = Order(jobs);
        Emit(jobs, o, res);
        res.Code = Gcode(res, o);
        return res;
    }

    static void AddJob(List<Job> jobs, MillResult res, (Job? Job, string? Warn) j)
    {
        if (j.Warn != null) res.Warnings.Add(j.Warn);
        if (j.Job != null) jobs.Add(j.Job);
    }

    /// <summary>Външен контур CCW + отворите CW, в µm.</summary>
    static Paths64 Region(List<Point> outer, List<List<Point>> holes)
    {
        var r = new Paths64 { ToPath(outer, ccw: true) };
        foreach (var h in holes) r.Add(ToPath(h, ccw: false));
        return Clipper.Union(r, FillRule.Positive);
    }

    static Path64 ToPath(List<Point> pts, bool ccw)
    {
        var p = new Path64(pts.Count);
        foreach (var q in pts) p.Add(new Point64(Math.Round(q.X * S), Math.Round(q.Y * S)));
        if (Clipper.IsPositive(p) != ccw) p.Reverse();
        return p;
    }

    static List<Point> ToPoints(Path64 p) => p.Select(q => new Point(q.X / S, q.Y / S)).ToList();

    static Paths64 Offset(Paths64 region, double mm)
    {
        if (Math.Abs(mm) < 1e-9) return new Paths64(region);
        var r = Clipper.InflatePaths(region, mm * S, JoinType.Round, EndType.Polygon, 2, ArcTol);
        r = Clipper.SimplifyPaths(r, 1, true);
        r.RemoveAll(p => p.Count < 3 || Math.Abs(Clipper.Area(p)) < 1);
        return r;
    }

    /// <summary>Посоката: при climb (M3) материалът е вдясно от хода — около острова/детайла по часовника, в джоба/отвора обратно.</summary>
    static List<Point> Orient(Path64 p, bool materialInside, MillOptions o)
    {
        bool cw = materialInside == (o.Direction == MillDirection.Climb);
        var pts = ToPoints(p);
        if ((Geo.SignedArea(pts) < 0) != cw) pts.Reverse();
        return pts;
    }

    /// <summary>Ходове по границите на областта на центъра: положителните пътища ограждат празното (материалът е отвън), отрицателните — острови.</summary>
    static List<Loop> Loops(Paths64 paths, MillOptions o, bool tabs)
        => paths.Select(p => new Loop { Pts = Orient(p, materialInside: !Clipper.IsPositive(p), o), Tabs = tabs }).ToList();

    static (Job?, string?) OutsideJob(List<Point> outer, MillOptions o, string name)
    {
        var part = new Paths64 { ToPath(outer, ccw: true) };
        double a = o.FinishAllowance;
        var job = new Job { Name = name, ShortLink = a * 1.5 + 0.05 };
        // отвън: пътят огражда детайла, материалът (детайлът) е вътре
        foreach (var p in Offset(part, o.R + a).Where(Clipper.IsPositive))
            job.Rough.Add(new Loop { Pts = Orient(p, materialInside: true, o), Tabs = true });
        if (a > 0)
            foreach (var p in Offset(part, o.R).Where(Clipper.IsPositive))
                job.Finish.Add(new Loop { Pts = Orient(p, materialInside: true, o), Tabs = true });
        return (job, null);
    }

    static (Job?, string?) InsideJob(Paths64 region, MillOptions o, string name, bool tabs)
    {
        double a = o.FinishAllowance;
        var rough = Offset(region, -(o.R + a));
        if (rough.Count == 0)
        {
            var b = Clipper.GetBounds(region);
            return (null, $"{name}: по-тесен от фрезата Ø{Geo.F(o.ToolDiameter)} ({Geo.F(b.Width / S)} × {Geo.F(b.Height / S)} мм) — пропуснат.");
        }
        var job = new Job { Name = name, ShortLink = a * 1.5 + 0.05, Rough = Loops(rough, o, tabs) };
        if (a > 0) job.Finish = Loops(Offset(region, -o.R), o, tabs);
        return (job, null);
    }

    static (Job?, string?) PocketJob(Paths64 region, MillOptions o, string name)
    {
        double a = o.FinishAllowance, step = o.ToolDiameter * o.StepOverPercent / 100;
        var rings = new List<Paths64>();
        for (int k = 0; k < 100000; k++)
        {
            var r = Offset(region, -(o.R + a + k * step));
            if (r.Count == 0) break;
            rings.Add(r);
        }
        if (rings.Count == 0)
        {
            var b = Clipper.GetBounds(region);
            return (null, $"{name}: джобът е по-тесен от фрезата Ø{Geo.F(o.ToolDiameter)} ({Geo.F(b.Width / S)} × {Geo.F(b.Height / S)} мм) — пропуснат.");
        }
        var job = new Job { Name = name, Free = Offset(region, -(o.R + a) + 0.001) };
        // от средата навън: най-вътрешните пръстени първи
        for (int k = rings.Count - 1; k >= 0; k--) job.Rough.AddRange(Loops(rings[k], o, tabs: false));
        if (a > 0) job.Finish = Loops(Offset(region, -o.R), o, tabs: false);
        return (job, null);
    }

    /// <summary>Подреждане по близост: детайлите (групите) един след друг, в детайла — отворите по близост, външният контур накрая.</summary>
    static List<Job> Order(List<Job> jobs)
    {
        var res = new List<Job>();
        var left = jobs.Where(j => j.Rough.Count > 0).ToList();
        var at = new Point(0, 0);
        while (left.Count > 0)
        {
            int group = left.OrderBy(x => Geo.Dist(at, x.Rough[0].Pts[0])).First().Group;
            var mine = left.Where(x => x.Group == group).ToList();
            var inner = mine.Where(x => !x.Outer).ToList();
            while (inner.Count > 0)
            {
                var j = inner.OrderBy(x => Geo.Dist(at, x.Rough[0].Pts[0])).First();
                res.Add(j); inner.Remove(j); left.Remove(j);
                at = j.Rough[^1].Pts[0];
            }
            foreach (var j in mine.Where(x => x.Outer)) { res.Add(j); left.Remove(j); at = j.Rough[^1].Pts[0]; }
        }
        return res;
    }

    // ---------- път ----------

    /// <summary>Нивата по Z: −стъпка, −2·стъпка, … до −дълбочина.</summary>
    public static List<double> Levels(MillOptions o)
    {
        var l = new List<double>();
        int n = Math.Max(1, (int)Math.Ceiling(o.Depth / o.StepDown - 1e-9));
        for (int i = 1; i <= n; i++) l.Add(-Math.Min(o.Depth, i * o.StepDown));
        return l;
    }

    static void Emit(List<Job> jobs, MillOptions o, MillResult res)
    {
        var levels = Levels(o);
        res.Levels = levels.Count;
        res.LevelZ.Clear();
        res.LevelZ.AddRange(levels);
        var m = res.Moves;
        double tabTop = -o.Depth + o.TabHeight;
        bool tabsOn = o.Tabs > 0 && o.Through;
        var tabWarned = new HashSet<string>();
        var rampWarned = new HashSet<string>();
        if (jobs.Count == 0) return;
        Point pos = jobs[0].Rough[0].Pts[0];
        double z = o.SafeZ;
        m.Add(new MillMove(pos.X, pos.Y, z, MillMoveKind.Rapid));
        double tanA = Math.Tan(o.RampAngle * Math.PI / 180);

        foreach (var job in jobs)
        {
            double prevZ = 0;
            foreach (var lz in levels)
            {
                var todo = job.Rough.ToList();
                var cut = new List<List<Point>>();   // грубите ходове, изрязани на това ниво (без мостчета) — там отдолу е празно
                int fin = 0;
                while (todo.Count > 0 || fin < job.Finish.Count)
                {
                    Loop loop;
                    Point? via = null;
                    if (todo.Count > 0) { (loop, via) = NextRough(todo, cut, job, pos, z, lz, prevZ, o, res, rampWarned); todo.Remove(loop); }
                    else loop = job.Finish[fin++];
                    // началото — най-близката до фрезата точка от хода (при продължение на същия ход — точно там)
                    loop.Pts = Rotate(loop.Pts, via ?? pos);
                    var pts = loop.Pts;
                    var start = pts[0];
                    double d = Geo.Dist(pos, start);
                    bool atDepth = z <= prevZ + 1e-9;   // фрезата е в материала (на това или предишното ниво)
                    if (via is { } v)
                    {
                        // влизане през вече изрязан на това ниво ход: право надолу в празното, после на дълбочина до хода — без наклон
                        if (z < o.SafeZ - 1e-9) m.Add(new MillMove(pos.X, pos.Y, o.SafeZ, MillMoveKind.Rapid));
                        m.Add(new MillMove(v.X, v.Y, o.SafeZ, MillMoveKind.Rapid));
                        m.Add(new MillMove(v.X, v.Y, Math.Min(o.SafeZ, prevZ + Clear), MillMoveKind.Rapid));
                        m.Add(new MillMove(v.X, v.Y, lz, MillMoveKind.Plunge));
                        if (Geo.Dist(v, start) > 1e-6) m.Add(new MillMove(start.X, start.Y, lz, MillMoveKind.Feed));
                        z = lz;
                    }
                    else if (d < 1e-6 && atDepth)
                    {
                        // същото място — направо надолу
                    }
                    else if (atDepth && (d <= job.ShortLink || job.Free != null && LinkOk(job.Free, pos, start, o)))
                    {
                        m.Add(new MillMove(start.X, start.Y, z, MillMoveKind.Feed));      // преход на дълбочина
                    }
                    else
                    {
                        if (z < o.SafeZ - 1e-9) m.Add(new MillMove(pos.X, pos.Y, o.SafeZ, MillMoveKind.Rapid));
                        if (d > 1e-6) m.Add(new MillMove(start.X, start.Y, o.SafeZ, MillMoveKind.Rapid));
                        z = Math.Min(o.SafeZ, prevZ + Clear);
                        m.Add(new MillMove(start.X, start.Y, z, MillMoveKind.Rapid));
                        if (o.RampAngle > 0) { m.Add(new MillMove(start.X, start.Y, prevZ, MillMoveKind.Plunge)); z = prevZ; }
                    }
                    List<(double, double)>? tabs = null;
                    if (tabsOn && loop.Tabs)
                    {
                        job.TabCenters ??= TabCenters(pts, o, job.Name, res, tabWarned);
                        if (job.TabCenters.Count > 0) tabs = Spans(pts, job.TabCenters, (o.TabWidth + o.ToolDiameter) / 2);
                    }
                    double zFrom = Math.Max(z, lz);
                    double rampLen = o.RampAngle > 0 && zFrom > lz + 1e-9 ? (zFrom - lz) / tanA : 0;
                    var walk = Walk(pts, zFrom, lz, rampLen, tabs, tabTop);
                    if (Math.Abs(z - walk[0].Z) > 1e-9) m.Add(new MillMove(start.X, start.Y, walk[0].Z, MillMoveKind.Plunge));
                    for (int i = 1; i < walk.Count; i++)
                    {
                        var (q, qz) = walk[i];
                        var prev = walk[i - 1];
                        bool vertical = Geo.Dist(q, prev.P) < 1e-9;
                        if (vertical && Math.Abs(qz - prev.Z) < 1e-9) continue;
                        m.Add(new MillMove(q.X, q.Y, qz, vertical ? MillMoveKind.Plunge : MillMoveKind.Feed));
                    }
                    pos = walk[^1].P;
                    z = walk[^1].Z;
                    res.Loops++;
                    if (tabs == null && job.Rough.Contains(loop)) cut.Add(pts);
                }
                prevZ = lz;
            }
            m.Add(new MillMove(pos.X, pos.Y, o.SafeZ, MillMoveKind.Rapid));
            z = o.SafeZ;
        }

        for (int i = 1; i < m.Count; i++)
        {
            double d = Math.Sqrt(Sq(m[i].X - m[i - 1].X) + Sq(m[i].Y - m[i - 1].Y) + Sq(m[i].Z - m[i - 1].Z));
            switch (m[i].Kind)
            {
                case MillMoveKind.Rapid: res.RapidLength += d; res.Minutes += d / o.Rapid; break;
                case MillMoveKind.Plunge: res.FeedLength += d; res.Minutes += d / o.PlungeFeed; break;
                default: res.FeedLength += d; res.Minutes += d / o.Feed; break;
            }
        }
    }

    static double Sq(double v) => v * v;

    /// <summary>
    /// Най-късият ход, по който се влиза с наклон: центърът на фрезата обикаля поне кръг с диаметър D/2 (π·D/2).
    /// По-тесен пръстен е почти право врязване — фреза, която не реже с центъра, не може да влезе така.
    /// </summary>
    public static double MinRampLoop(MillOptions o) => Math.PI * o.ToolDiameter / 2;

    static double LoopLength(List<Point> pts)
    {
        double l = 0;
        for (int i = 0; i < pts.Count; i++) l += Geo.Dist(pts[i], pts[(i + 1) % pts.Count]);
        return l;
    }

    /// <summary>
    /// Следващият груб ход на нивото lz. Без наклон — поред. С наклон: ако фрезата вече е на нивото — поред, когато се стига
    /// на дълбочина, иначе всеки ход, до който се стига (късите пръстени се правят от вече изрязан съсед); ако трябва
    /// наклон (началото на нивото или ново влизане) — първият достатъчно дълъг ход (за предпочитане до който се стига
    /// по предишното ниво); къс ход до вече изрязан на нивото — право надолу в изрязаното (via) и преход на дълбочина;
    /// иначе — поред, с предупреждение.
    /// </summary>
    static (Loop, Point?) NextRough(List<Loop> todo, List<List<Point>> cut, Job job, Point pos, double z, double lz, double prevZ, MillOptions o, MillResult res, HashSet<string> warned)
    {
        if (o.RampAngle <= 0) return (todo[0], null);
        bool Link(Point a, Point b)
        {
            double d = Geo.Dist(a, b);
            return d < 1e-6 || d <= job.ShortLink || job.Free != null && LinkOk(job.Free, a, b, o);
        }
        bool Reach(Loop l) => Link(pos, Project(l.Pts, pos).Q);
        if (z <= lz + 1e-9)
        {
            if (Reach(todo[0])) return (todo[0], null);
            foreach (var l in todo)
                if (Reach(l)) return (l, null);
        }
        double min = MinRampLoop(o);
        var longs = todo.Where(l => LoopLength(l.Pts) >= min).ToList();
        if (z <= prevZ + 1e-9)
            foreach (var l in longs)
                if (Reach(l)) return (l, null);
        // къс ход до вече изрязан на това ниво: влизане право надолу в изрязаното и преход на дълбочина
        foreach (var l in todo.Where(l => !longs.Contains(l)))
        {
            Point? best = null;
            double bd = double.MaxValue;
            foreach (var c in cut)
                foreach (var p in l.Pts)
                {
                    var q = Project(c, p).Q;
                    double d = Geo.Dist(p, q);
                    if (d < bd) { bd = d; best = q; }
                }
            if (best is { } v && Link(v, Project(l.Pts, v).Q)) return (l, v);
        }
        if (longs.Count > 0) return (longs[0], null);
        if (warned.Add(job.Name))
            res.Warnings.Add($"{job.Name}: тесен участък за наклонено влизане (пръстен под {Geo.F(Math.Round(min, 1))} мм) — " +
                             "фрезата влиза почти право; ползвайте фреза, която реже с центъра.");
        return (todo[0], null);
    }

    /// <summary>Затвореният път, започващ от най-близката до p точка по него (без да сменя посоката).</summary>
    static List<Point> Rotate(List<Point> pts, Point p)
    {
        var (i, q, _) = Project(pts, p);
        int n = pts.Count;
        var a = pts[i]; var b = pts[(i + 1) % n];
        var res = new List<Point>(n + 1);
        if (Geo.Dist(q, b) < 1e-9) { for (int k = 1; k <= n; k++) res.Add(pts[(i + k) % n]); return res; }
        if (Geo.Dist(q, a) < 1e-9) { for (int k = 0; k < n; k++) res.Add(pts[(i + k) % n]); return res; }
        res.Add(q);
        for (int k = 1; k <= n; k++) res.Add(pts[(i + k) % n]);
        return res;
    }

    /// <summary>Най-близката точка от затворения път: отсечката (от върха i), точката и дължината по пътя до нея.</summary>
    static (int Seg, Point Q, double S) Project(List<Point> pts, Point p)
    {
        int n = pts.Count, best = 0;
        double bd = double.MaxValue, bs = 0, run = 0;
        Point bq = pts[0];
        for (int i = 0; i < n; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % n];
            var ab = b - a;
            double len2 = ab.LengthSquared, t = len2 < 1e-18 ? 0 : Math.Clamp(((p - a) * ab) / len2, 0, 1);
            var q = a + ab * t;
            double d = Geo.Dist(p, q);
            if (d < bd - 1e-12) { bd = d; best = i; bq = q; bs = run + Math.Sqrt(len2) * t; }
            run += Math.Sqrt(len2);
        }
        return (best, bq, bs);
    }

    /// <summary>Преход на дълбочина: къс (до 2·D) и изцяло в областта, където центърът не реже стената.</summary>
    static bool LinkOk(Paths64 free, Point a, Point b, MillOptions o)
    {
        double len = Geo.Dist(a, b);
        if (len > 2 * o.ToolDiameter) return false;
        int n = Math.Max(2, (int)Math.Ceiling(len / 0.1));
        for (int i = 0; i <= n; i++)
        {
            var q = a + (b - a) * ((double)i / n);
            if (!Inside(free, q)) return false;
        }
        return true;
    }

    /// <summary>Точката е в областта (по правилото за ненулев навой — положителните пътища са области, отрицателните — дупки).</summary>
    static bool Inside(Paths64 region, Point q)
    {
        var pt = new Point64(Math.Round(q.X * S), Math.Round(q.Y * S));
        int wind = 0;
        foreach (var p in region)
        {
            var r = Clipper.PointInPolygon(pt, p);
            if (r == PointInPolygonResult.IsOn) return true;
            if (r == PointInPolygonResult.IsInside) wind += Clipper.IsPositive(p) ? 1 : -1;
        }
        return wind > 0;
    }

    /// <summary>Средите на мостчетата — равномерно по пътя (първият ход на обекта); празно, ако пътят е къс.</summary>
    static List<Point> TabCenters(List<Point> pts, MillOptions o, string name, MillResult res, HashSet<string> warned)
    {
        double len = Length(pts);
        double span = o.TabWidth + o.ToolDiameter, pitch = len / o.Tabs;
        if (span >= pitch * 0.8)
        {
            if (warned.Add(name)) res.Warnings.Add($"{name}: твърде къс за {o.Tabs} мостчета ({Geo.F(len)} мм път) — без мостчета.");
            return new();
        }
        return Enumerable.Range(0, o.Tabs).Select(i => PointAt(pts, (i + 0.5) * pitch)).ToList();
    }

    /// <summary>Интервалите на мостчетата по дължината на този ход: около проекциите на средите ± половин (ширина + D).</summary>
    static List<(double A, double B)> Spans(List<Point> pts, List<Point> centers, double half)
    {
        double L = Length(pts);
        var l = new List<(double, double)>();
        foreach (var c in centers)
        {
            double s = Project(pts, c).S, a = s - half, b = s + half;
            if (a < 0) { l.Add((a + L, L)); l.Add((0, b)); }
            else if (b > L) { l.Add((a, L)); l.Add((0, b - L)); }
            else l.Add((a, b));
        }
        return l;
    }

    static Point PointAt(List<Point> pts, double s)
    {
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            double d = Geo.Dist(a, b);
            if (s <= d || i == pts.Count - 1) return a + (b - a) * (d < 1e-12 ? 0 : Math.Min(1, s / d));
            s -= d;
        }
        return pts[0];
    }

    static double Length(List<Point> pts)
    {
        double s = 0;
        for (int i = 0; i < pts.Count; i++) s += Geo.Dist(pts[i], pts[(i + 1) % pts.Count]);
        return s;
    }

    /// <summary>
    /// Обикаляне на затворения път на ниво z: наклон от zFrom по дължина rampLen (може и няколко обиколки),
    /// после цяла обиколка на дълбочина; над мостчетата Z не слиза под tabTop. Връща точките с Z (вертикалните
    /// стъпки при мостчетата са две точки на едно място).
    /// </summary>
    static List<(Point P, double Z)> Walk(List<Point> pts, double zFrom, double z, double rampLen, List<(double A, double B)>? tabs, double tabTop)
    {
        int n = pts.Count;
        var cum = new double[n + 1];
        for (int i = 0; i < n; i++) cum[i + 1] = cum[i] + Geo.Dist(pts[i], pts[(i + 1) % n]);
        double L = cum[n];
        double total = rampLen + L;

        var ev = new SortedSet<double> { 0, total };
        if (rampLen > 0) ev.Add(rampLen);
        int wraps = (int)Math.Ceiling(total / L) + 1;
        for (int w = 0; w < wraps; w++)
        {
            for (int i = 0; i <= n; i++) Add(w * L + cum[i]);
            if (tabs != null) foreach (var (a, b) in tabs) { Add(w * L + a); Add(w * L + b); }
        }
        void Add(double t) { if (t > 1e-9 && t < total - 1e-9) ev.Add(t); }

        double Base(double t) => rampLen > 0 && t < rampLen ? zFrom + (z - zFrom) * t / rampLen : z;
        bool InTab(double s, bool right)
        {
            if (tabs == null) return false;
            foreach (var (a, b) in tabs)
                if (right ? s >= a - 1e-9 && s < b - 1e-9 : s > a + 1e-9 && s <= b + 1e-9) return true;
            return false;
        }
        double Zat(double t, bool right)
        {
            double s = t - Math.Floor(t / L) * L;
            if (right && L - s < 1e-9) s = 0;
            if (!right && s < 1e-9 && t > 1e-9) s = L;
            double zz = Base(t);
            return InTab(s, right) ? Math.Max(zz, tabTop) : zz;
        }
        Point At(double t)
        {
            double s = t - Math.Floor(t / L) * L;
            int i = Array.BinarySearch(cum, s);
            if (i >= 0) return pts[i % n];
            i = ~i - 1;
            double f = (s - cum[i]) / (cum[i + 1] - cum[i]);
            var a = pts[i]; var b = pts[(i + 1) % n];
            return a + (b - a) * f;
        }

        var res = new List<(Point, double)>();
        foreach (var t in ev)
        {
            var p = At(t);
            double zl = Zat(t, right: false), zr = Zat(t, right: true);
            if (t <= 1e-9) { res.Add((p, zr)); continue; }
            if (t >= total - 1e-9) { res.Add((p, zl)); continue; }
            res.Add((p, zl));
            if (Math.Abs(zr - zl) > 1e-9) res.Add((p, zr));
        }
        return res;
    }

    // ---------- проверка ----------

    /// <summary>
    /// Следата на фрезата на пълната дълбочина спрямо контурите: врязване в материала, който остава, и (за джоб и
    /// контур отвътре) неизчистена площ, която фреза с този радиус може да достигне.
    /// </summary>
    public static MillCheck Check(IReadOnlyList<(List<Point> Outer, List<List<Point>> Holes)> groups, MillOptions o, MillResult r)
    {
        var c = new MillCheck();
        if (o.Operation == MillOperation.OnLine) return c;
        c.Checked = true;
        var gs = groups.Select(g => (Outer: g.Outer.Select(p => p + r.Shift).ToList(), Holes: g.Holes.Select(h => h.Select(p => p + r.Shift).ToList()).ToList())).ToList();

        // следата на дъното
        double bottom = -o.Depth + 1e-6;
        var open = new Paths64();
        Path64? cur = null;
        for (int i = 1; i < r.Moves.Count; i++)
        {
            var a = r.Moves[i - 1]; var b = r.Moves[i];
            bool cut = b.Kind != MillMoveKind.Rapid && a.Z <= bottom && b.Z <= bottom;
            if (!cut) { cur = null; continue; }
            if (cur == null) { cur = new Path64 { new Point64(Math.Round(a.X * S), Math.Round(a.Y * S)) }; open.Add(cur); }
            cur.Add(new Point64(Math.Round(b.X * S), Math.Round(b.Y * S)));
        }
        var swept = open.Count == 0 ? new Paths64() : Clipper.InflatePaths(open, o.R * S, JoinType.Round, EndType.Round, 2, ArcTol);
        const double band = 0.01;  // мм: допуск на дискретизацията

        var keep = new Paths64();      // материалът, който трябва да остане
        var target = new Paths64();    // каквото трябва да се изчисти
        foreach (var g in gs)
        {
            switch (o.Operation)
            {
                case MillOperation.Pocket:
                    target.AddRange(Region(g.Outer, g.Holes));
                    break;
                case MillOperation.ProfileInside:
                    target.AddRange(Region(g.Outer, new()));
                    break;
                case MillOperation.ProfileOutside:
                    keep.AddRange(Region(g.Outer, new()));
                    break;
                case MillOperation.CutOut:
                    keep.AddRange(Region(g.Outer, g.Holes));
                    break;
            }
        }
        if (target.Count > 0)
        {
            target = Clipper.Union(target, FillRule.Positive);
            var gouge = Clipper.Difference(swept, Offset(target, band), FillRule.NonZero);
            c.GougeArea = Math.Abs(Clipper.Area(gouge)) / (S * S);
        }
        if (target.Count > 0 && o.Operation == MillOperation.Pocket)
        {
            // достъпното за фреза с радиус R: отваряне на областта (свиване и разширяване с R)
            var reach = Offset(Offset(target, -o.R), o.R - band);
            var uncut = Clipper.Difference(reach, swept, FillRule.NonZero);
            c.UncutArea = Math.Abs(Clipper.Area(uncut)) / (S * S);
        }
        if (keep.Count > 0)
        {
            keep = Clipper.Union(keep, FillRule.Positive);
            var gouge = Clipper.Intersect(swept, Offset(keep, -band), FillRule.NonZero);
            c.GougeArea = Math.Abs(Clipper.Area(gouge)) / (S * S);
        }
        c.Lines.Add(c.GougeArea < MillCheck.MillCheckTolerance
            ? "✔ Фрезата не влиза в материала, който остава."
            : $"✖ Фрезата влиза в материала, който остава: {Geo.F(c.GougeArea)} мм².");
        if (o.Operation == MillOperation.Pocket)
            c.Lines.Add(c.UncutArea < MillCheck.MillCheckTolerance
                ? "✔ Цялата площ е изчистена на пълна дълбочина (без ъглите, по-малки от радиуса на фрезата)."
                : $"✖ Остава неизчистен материал: {Geo.F(c.UncutArea)} мм² — намалете стъпката встрани.");
        if (o.Tabs > 0 && o.Through)
            c.Lines.Add($"Мостчетата остават с височина {Geo.F(o.TabHeight)} мм — изрежете ги след сваляне на детайла.");
        return c;
    }

    // ---------- G-код ----------

    static string N(double v)
    {
        v = Math.Round(v, 3);
        if (v == 0) v = 0;  // без „-0“
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Отклонение на точките от дъгата при G2/G3 (мм).</summary>
    public const double ArcFitTolerance = 0.005;

    /// <summary>
    /// Най-дългата дъга от точка s нататък: работни ходове, поне 4 отсечки, всички точки на окръжността (до 5 µm),
    /// завиване в една посока, под 350°; Z или е постоянно, или се мени равномерно по дължината (винтова линия
    /// при наклоненото влизане). Null, ако няма такава.
    /// </summary>
    public static (int End, Point C, bool Cw)? FitArc(IReadOnlyList<MillMove> mv, int s)
    {
        if (s < 0 || s + 4 >= mv.Count) return null;
        Point P(int i) => new(mv[i].X, mv[i].Y);
        (int, Point, bool)? best = null;
        var cum = new List<double> { 0 };
        for (int j = s + 1; j < mv.Count && j - s <= 2000; j++)
        {
            if (mv[j].Kind != MillMoveKind.Feed) break;
            double seg = Geo.Dist(P(j), P(j - 1));
            if (seg < 1e-9) break;
            cum.Add(cum[^1] + seg);
            if (j < s + 4) continue;
            // при кратки дъги центърът от три точки е неточен (закръгляне до 1 µm) — продължаваме с по-дълги
            if (best == null ? j - s > 60 : j - best.Value.Item1 > 60) break;
            // Z: постоянно или равномерно по дължината
            double z0 = mv[s].Z, z1 = mv[j].Z, total = cum[^1];
            bool zOk = true;
            for (int k = s + 1; k < j && zOk; k++)
                if (Math.Abs(mv[k].Z - (z0 + (z1 - z0) * cum[k - s] / total)) > 0.002) zOk = false;
            if (!zOk) { if (best != null) break; continue; }
            var a = P(s); var b = P((s + j) / 2); var c = P(j);
            if (Circumcenter(a, b, c) is not { } cc) continue;
            double r = Geo.Dist(a, cc);
            if (r < 0.05 || r > 2000) continue;
            bool ok = true, cw = false, first = true, turn = true;
            double sweep = 0;
            for (int k = s + 1; k <= j && ok; k++)
            {
                var p = P(k); var q = P(k - 1);
                if (Math.Abs(Geo.Dist(p, cc) - r) > ArcFitTolerance) { ok = false; break; }
                // средата на отсечката също е близо до окръжността (хордата не реже навътре)
                if (r - Geo.Dist(Geo.Mid(p, q), cc) > ArcFitTolerance) { ok = false; break; }
                double cross = (q.X - cc.X) * (p.Y - cc.Y) - (q.Y - cc.Y) * (p.X - cc.X);
                double dot = (q.X - cc.X) * (p.X - cc.X) + (q.Y - cc.Y) * (p.Y - cc.Y);
                double ang = Math.Atan2(cross, dot);
                if (Math.Abs(ang) < 1e-12) { ok = false; turn = false; break; }
                if (first) { cw = ang < 0; first = false; }
                else if (ang < 0 != cw) { ok = false; turn = false; break; }
                sweep += Math.Abs(ang);
            }
            if (sweep > 350 * Math.PI / 180) break;
            if (!ok) { if (!turn && best != null) break; continue; }
            best = (j, cc, cw);
        }
        return best;
    }

    static Point? Circumcenter(Point a, Point b, Point c)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-12) return null;
        double a2 = a.X * a.X + a.Y * a.Y, b2 = b.X * b.X + b.Y * b.Y, c2 = c.X * c.X + c.Y * c.Y;
        return new Point((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d,
                         (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
    }

    public static string Gcode(MillResult r, MillOptions o)
    {
        var sb = new StringBuilder();
        string op = o.Operation switch
        {
            MillOperation.CutOut => "IZRYAZVANE NA DETAYLA",
            MillOperation.Pocket => "DZHOB",
            MillOperation.ProfileInside => "KONTUR OTVATRE",
            MillOperation.ProfileOutside => "KONTUR OTVAN",
            _ => "PO LINIYATA",
        };
        sb.AppendLine("%");
        sb.AppendLine($"O{o.Program} (RADOCAD - FREZOVANE: {op})");
        sb.AppendLine($"(FREZA T{o.Tool} D{N(o.ToolDiameter)}, DALBOCHINA {N(o.Depth)} NA STAPKI PO {N(o.StepDown)})");
        sb.AppendLine("(Z0 = GORNATA STRANA NA ZAGOTOVKATA" + (o.ZeroAtCorner ? ", X0 Y0 = DOLNIYAT LYAV AGAL)" : ", XY KAKTO V CHERTEZHA)"));
        sb.AppendLine("G21 G90 G94 G40 G49 G80");
        foreach (var l in CAxisOptions.Lines(o.StartCode)) sb.AppendLine(l);
        sb.AppendLine(o.ToolChange ? $"T{o.Tool} M6" : $"(FREZA T{o.Tool} - SMENETE YA RACHNO PREDI PUSKANE)");
        sb.AppendLine($"S{o.Speed} {CAxisGcode.AsciiCode(o.SpindleOn)}".TrimEnd());
        if (o.Coolant) sb.AppendLine("M8");

        sb.AppendLine("G0 Z" + N(o.SafeZ));
        double? x = null, y = null, z = o.SafeZ, f = null;
        string? g = "G0";
        var mv = r.Moves;
        int k = 0;
        while (k < mv.Count)
        {
            var m = mv[k];
            if (o.Arcs && k > 0 && FitArc(mv, k - 1) is { } arc)
            {
                var e = mv[arc.End];
                var st = mv[k - 1];
                string code = arc.Cw ? "G2" : "G3";
                var parts = new List<string>();
                if (code != g) parts.Add(code);
                parts.Add("X" + N(e.X));
                parts.Add("Y" + N(e.Y));
                if (z == null || Math.Abs(e.Z - z.Value) > 5e-4) parts.Add("Z" + N(e.Z));
                parts.Add("I" + N(arc.C.X - st.X));
                parts.Add("J" + N(arc.C.Y - st.Y));
                if (f == null || Math.Abs(o.Feed - f.Value) > 1e-9) { parts.Add("F" + N(o.Feed)); f = o.Feed; }
                sb.AppendLine(string.Join(" ", parts));
                g = code; x = e.X; y = e.Y; z = e.Z;
                k = arc.End + 1;
                continue;
            }
            {
                string code = m.Kind == MillMoveKind.Rapid ? "G0" : "G1";
                var parts = new List<string>();
                if (x == null || Math.Abs(m.X - x.Value) > 5e-4) parts.Add("X" + N(m.X));
                if (y == null || Math.Abs(m.Y - y.Value) > 5e-4) parts.Add("Y" + N(m.Y));
                if (z == null || Math.Abs(m.Z - z.Value) > 5e-4) parts.Add("Z" + N(m.Z));
                k++;
                if (parts.Count == 0) continue;
                if (code != g) parts.Insert(0, code);
                if (m.Kind != MillMoveKind.Rapid)
                {
                    double fv = m.Kind == MillMoveKind.Plunge ? o.PlungeFeed : o.Feed;
                    if (f == null || Math.Abs(fv - f.Value) > 1e-9) { parts.Add("F" + N(fv)); f = fv; }
                }
                g = code;
                x = m.X; y = m.Y; z = m.Z;
                sb.AppendLine(string.Join(" ", parts));
            }
        }
        if (o.Coolant) sb.AppendLine("M9");
        sb.AppendLine("M5");
        foreach (var l in CAxisOptions.Lines(o.EndCode)) sb.AppendLine(l);
        sb.AppendLine("M30");
        sb.AppendLine("%");
        return sb.ToString();
    }
}
