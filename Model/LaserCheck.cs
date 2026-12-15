using System.Windows;
using RadoCAD.IO;

namespace RadoCAD.Model;

public enum LaserIssueKind { Duplicate, Overlap, Gap, OpenContour, Micro }

/// <summary>Един проблем за лазера: вид, място (за маркера), текст и обектът (null — ако са няколко).</summary>
public sealed record LaserIssue(LaserIssueKind Kind, Point At, string Text, Entity2D? Entity);

/// <summary>Резултатът от проверката.</summary>
public sealed class LaserReport
{
    public List<LaserIssue> Issues { get; } = new();
    /// <summary>Затворените контури за рязане (окръжности, правоъгълници, затворени полилинии и затворени вериги).</summary>
    public int ClosedContours { get; set; }
    /// <summary>Точките за червените маркери (и двата края на отворения контур).</summary>
    public List<Point> Marks { get; } = new();
    public bool Clean => Issues.Count == 0;
    public int Count(LaserIssueKind k) => Issues.Count(i => i.Kind == k);

    public string Summary()
    {
        if (Clean) return $"няма проблеми · затворени контури: {ClosedContours}";
        var p = new List<string>();
        void Add(LaserIssueKind k, string name) { int n = Count(k); if (n > 0) p.Add($"{name}: {n}"); }
        Add(LaserIssueKind.Duplicate, "двойни обекти");
        Add(LaserIssueKind.Overlap, "застъпвания");
        Add(LaserIssueKind.Gap, "процепи");
        Add(LaserIssueKind.OpenContour, "отворени контури");
        Add(LaserIssueKind.Micro, "микро обекти");
        return string.Join(" · ", p);
    }
}

/// <summary>Какво направи автоматичната поправка.</summary>
public sealed record LaserFixResult(List<Entity2D> Removed, List<Entity2D> Added, List<string> Done, LaserReport After);

/// <summary>
/// 0.76 — проверка на 2D чертежа преди DXF за лазер (CypCut/CypNest): само контурите за рязане (линии, окръжности,
/// дъги, правоъгълници и полилинии на слой „Контур“ — каквото DXF износът слага на слой за рязане; „Огъване“ не).
/// Търси двойни обекти, застъпени отсечки и дъги, отворени краища и процепи, микро обекти. Поправката пипа само
/// обекти на най-горно ниво (не в групи): маха двойните и микро обектите, слива застъпени линии, затваря процепите.
/// </summary>
public static class LaserCheck
{
    /// <summary>Двойни: еднакви до толкова (мм).</summary>
    public const double DupTol = 0.001;
    /// <summary>Застъпване: колинеарни отсечки, застъпени на повече от толкова (мм).</summary>
    public const double OverlapTol = 0.01;
    /// <summary>Краищата на толкова (мм) са свързани — като „Слей“.</summary>
    public const double JoinTol = Join2D.Tolerance;
    /// <summary>Краищата трябва да съвпадат до толкова, за да ги свърже DXF износът в един контур.</summary>
    public const double ExactTol = 1e-4;
    /// <summary>Процеп: два отворени края до толкова (мм) — поправя се.</summary>
    public const double GapTol = 0.1;
    /// <summary>Микро обект: дължина или радиус под толкова (мм).</summary>
    public const double MicroTol = 0.01;

    const string GroupNote = " (в група — разбийте я, за да се поправи)";

    /// <summary>Режат ли се обектите: контур на слой „Контур“ (като слоя за рязане при DXF износа).</summary>
    public static bool IsCut(Entity2D e) => DxfExporter.LaserLayer(e) == DxfExportOptions.CutLayer;

    // ───────────── Обектите ─────────────

    sealed class Item
    {
        public required Entity2D E;
        public bool InGroup;
        public int Index;
        public string Note => InGroup ? GroupNote : "";
    }

    static List<Item> Collect(IEnumerable<Entity2D> topLevel)
    {
        var res = new List<Item>();
        void Walk(IEnumerable<Entity2D> ents, bool inGroup)
        {
            foreach (var e in ents)
            {
                if (e is GroupEntity g) Walk(g.Children, true);
                else if (IsCut(e)) res.Add(new Item { E = e, InGroup = inGroup, Index = res.Count });
            }
        }
        Walk(topLevel, false);
        return res;
    }

    static string Name(Entity2D e) => e switch
    {
        LineEntity => "линия", CircleEntity => "окръжност", ArcEntity => "дъга", RectEntity => "правоъгълник", PolylineEntity => "полилиния", _ => "обект",
    };

    static Point ArcStart(ArcEntity a) => Geo.Polar(a.Center, a.Radius, a.StartAngle);
    static Point ArcEnd(ArcEntity a) => Geo.Polar(a.Center, a.Radius, a.StartAngle + a.Sweep());
    static bool FullArc(ArcEntity a) => a.Sweep() >= 359.999;

    /// <summary>Точките на полилинията без повторения една след друга (затворена — без повторен първи връх в края).</summary>
    static List<Point> Pts(PolylineEntity p)
    {
        var l = new List<Point>();
        foreach (var q in p.Points) if (l.Count == 0 || Geo.Dist(l[^1], q) > 1e-12) l.Add(q);
        if (p.Closed && l.Count > 1 && Geo.Dist(l[0], l[^1]) <= DupTol) l.RemoveAt(l.Count - 1);
        return l;
    }

    static double Length(Entity2D e) => e switch
    {
        LineEntity l => Geo.Dist(l.P1, l.P2),
        PolylineEntity p => Segs(p).Sum(s => Geo.Dist(s.A, s.B)),
        RectEntity r => Geo.Dist(r.P1, r.P2),
        CircleEntity c => c.Radius,
        ArcEntity a => a.Radius,
        _ => double.MaxValue,
    };

    static bool IsMicro(Entity2D e) => Length(e) < MicroTol;

    static Point Mid(Entity2D e) => e switch
    {
        LineEntity l => new Point((l.P1.X + l.P2.X) / 2, (l.P1.Y + l.P2.Y) / 2),
        CircleEntity c => Geo.Polar(c.Center, c.Radius, 0),
        ArcEntity a => Geo.Polar(a.Center, a.Radius, a.StartAngle + a.Sweep() / 2),
        RectEntity r => r.Corners()[0],
        PolylineEntity p when p.Points.Count > 0 => p.Points[0],
        _ => e.Bounds().TopLeft,
    };

    /// <summary>Правите отсечки: линия, страните на правоъгълника, сегментите на полилинията.</summary>
    static IEnumerable<(Point A, Point B)> Segs(Entity2D e)
    {
        switch (e)
        {
            case LineEntity l: yield return (l.P1, l.P2); break;
            case RectEntity r:
            {
                var c = r.Corners();
                for (int i = 0; i < 4; i++) yield return (c[i], c[(i + 1) % 4]);
                break;
            }
            case PolylineEntity p:
            {
                var pts = Pts(p);
                for (int i = 0; i + 1 < pts.Count; i++) yield return (pts[i], pts[i + 1]);
                if (p.Closed && pts.Count > 2) yield return (pts[^1], pts[0]);
                break;
            }
        }
    }

    // ───────────── Двойни ─────────────

    static bool Same(Point a, Point b) => Geo.Dist(a, b) <= DupTol;

    static bool SameList(List<Point> a, List<Point> b, bool closed)
    {
        if (a.Count != b.Count || a.Count == 0) return false;
        int n = a.Count;
        bool Try(int shift, bool rev)
        {
            for (int i = 0; i < n; i++)
            {
                int j = rev ? ((shift - i) % n + n) % n : (shift + i) % n;
                if (!Same(a[i], b[j])) return false;
            }
            return true;
        }
        if (!closed) return Try(0, false) || Try(n - 1, true);
        for (int s = 0; s < n; s++)
            if (Same(a[0], b[s]) && (Try(s, false) || Try(s, true))) return true;
        return false;
    }

    static bool Duplicate(Entity2D a, Entity2D b) => (a, b) switch
    {
        (LineEntity x, LineEntity y) => Same(x.P1, y.P1) && Same(x.P2, y.P2) || Same(x.P1, y.P2) && Same(x.P2, y.P1),
        (CircleEntity x, CircleEntity y) => Same(x.Center, y.Center) && Math.Abs(x.Radius - y.Radius) <= DupTol,
        (ArcEntity x, ArcEntity y) => Same(x.Center, y.Center) && Math.Abs(x.Radius - y.Radius) <= DupTol
                                      && (FullArc(x) && FullArc(y) || !FullArc(x) && !FullArc(y) && Same(ArcStart(x), ArcStart(y)) && Same(ArcEnd(x), ArcEnd(y))),
        (RectEntity x, RectEntity y) => x.Corners().Zip(y.Corners()).All(t => Same(t.First, t.Second)),
        (PolylineEntity x, PolylineEntity y) => x.Closed == y.Closed && SameList(Pts(x), Pts(y), x.Closed),
        _ => false,
    };

    /// <summary>Двойките (първият, повтореният) — по реда в чертежа; кандидатите — по габарит.</summary>
    static List<(Item First, Item Dup)> Duplicates(List<Item> items)
    {
        var res = new List<(Item, Item)>();
        var dup = new HashSet<Item>();
        var sorted = items.Select(i => (I: i, B: i.E.Bounds())).OrderBy(t => t.B.Left).ToList();
        for (int a = 0; a < sorted.Count; a++)
            for (int b = a + 1; b < sorted.Count && sorted[b].B.Left - sorted[a].B.Left <= DupTol; b++)
            {
                var (x, y) = (sorted[a].I, sorted[b].I);
                if (x.E.GetType() != y.E.GetType() || dup.Contains(x) || dup.Contains(y)) continue;
                if (Math.Abs(sorted[a].B.Right - sorted[b].B.Right) > DupTol || Math.Abs(sorted[a].B.Top - sorted[b].B.Top) > DupTol
                    || Math.Abs(sorted[a].B.Bottom - sorted[b].B.Bottom) > DupTol) continue;
                if (!Duplicate(x.E, y.E)) continue;
                var (first, second) = x.Index < y.Index ? (x, y) : (y, x);
                dup.Add(second);
                res.Add((first, second));
            }
        return res;
    }

    // ───────────── Застъпване ─────────────

    /// <summary>Застъпването на две колинеарни отсечки (дължина по общата права); 0 — ако не са колинеарни.</summary>
    static double Overlap((Point A, Point B) s, (Point A, Point B) t)
    {
        var d = s.B - s.A;
        double len = d.Length;
        if (len < 1e-12 || (t.B - t.A).Length < 1e-12) return 0;
        d /= len;
        double Off(Point p) => Math.Abs(Vector.CrossProduct(d, p - s.A));
        if (Off(t.A) > JoinTol || Off(t.B) > JoinTol) return 0;
        double u0 = (t.A - s.A) * d, u1 = (t.B - s.A) * d;
        return Math.Min(len, Math.Max(u0, u1)) - Math.Max(0, Math.Min(u0, u1));
    }

    static (double Start, double Sweep) Range(Entity2D e) => e is ArcEntity a && !FullArc(a) ? (a.StartAngle, a.Sweep()) : (0, 360);

    static bool AnglesOverlap((double S, double W) a, (double S, double W) b)
    {
        if (a.W >= 359.999 || b.W >= 359.999) return true;
        double Rel(double x, double s) => Geo.NormDeg(x - s);
        // застъпват се, ако началото на едната е строго вътре в другата (над 1e-6°)
        return Rel(b.S, a.S) < a.W - 1e-6 || Rel(a.S, b.S) < b.W - 1e-6;
    }

    /// <summary>Застъпените колинеарни отсечки от различни обекти (по веднъж за двойка обекти).</summary>
    static List<(Item X, (Point A, Point B) XS, Item Y, (Point A, Point B) YS, double Ov)> OverlapPairs(List<Item> live)
    {
        var segs = live.SelectMany(i => Segs(i.E).Select(s => (I: i, S: s))).Where(t => Geo.Dist(t.S.A, t.S.B) > 1e-12)
                       .Select(t => (t.I, t.S, X0: Math.Min(t.S.A.X, t.S.B.X), X1: Math.Max(t.S.A.X, t.S.B.X))).OrderBy(t => t.X0).ToList();
        var res = new List<(Item, (Point, Point), Item, (Point, Point), double)>();
        var seen = new HashSet<(Item, Item)>();
        for (int a = 0; a < segs.Count; a++)
            for (int b = a + 1; b < segs.Count && segs[b].X0 <= segs[a].X1 + JoinTol; b++)
            {
                var (x, y) = (segs[a], segs[b]);
                if (x.I == y.I) continue;
                double ov = Overlap(x.S, y.S);
                if (ov <= OverlapTol || !seen.Add(x.I.Index < y.I.Index ? (x.I, y.I) : (y.I, x.I))) continue;
                res.Add((x.I, x.S, y.I, y.S, ov));
            }
        return res;
    }

    /// <summary>Краищата, които лежат върху застъпената отсечка на другия обект — не са „висящи“, проблемът е застъпването.</summary>
    static HashSet<(Item, Point)> Covered(List<Item> live)
    {
        var res = new HashSet<(Item, Point)>();
        static bool On(Point p, (Point A, Point B) s)
        {
            var d = s.B - s.A; double len = d.Length; d /= len;
            double u = (p - s.A) * d;
            return u >= -JoinTol && u <= len + JoinTol && Math.Abs(Vector.CrossProduct(d, p - s.A)) <= JoinTol;
        }
        foreach (var (x, xs, y, ys, _) in OverlapPairs(live))
        {
            foreach (var p in new[] { xs.A, xs.B }) if (On(p, ys)) res.Add((x, p));
            foreach (var p in new[] { ys.A, ys.B }) if (On(p, xs)) res.Add((y, p));
        }
        return res;
    }

    // ───────────── Краищата ─────────────

    /// <summary>Край на отворено парче: обектът и кой край (0 — начало, 1 — край).</summary>
    sealed record End(Item Owner, int Which, Point P);

    static IEnumerable<End> Ends(Item it)
    {
        switch (it.E)
        {
            case LineEntity l: yield return new(it, 0, l.P1); yield return new(it, 1, l.P2); break;
            case ArcEntity a when !FullArc(a): yield return new(it, 0, ArcStart(a)); yield return new(it, 1, ArcEnd(a)); break;
            case PolylineEntity p when !p.Closed && p.Points.Count >= 2: yield return new(it, 0, p.Points[0]); yield return new(it, 1, p.Points[^1]); break;
        }
    }

    /// <summary>Групи от краища на JoinTol един от друг (обхождане в ширина по подредените по X краища).</summary>
    static List<List<End>> Clusters(List<End> ends)
    {
        var sorted = ends.OrderBy(e => e.P.X).ToList();
        var seen = new bool[sorted.Count];
        var res = new List<List<End>>();
        for (int i = 0; i < sorted.Count; i++)
        {
            if (seen[i]) continue;
            seen[i] = true;
            var cl = new List<End> { sorted[i] };
            for (int k = 0; k < cl.Count; k++)
            {
                var p = cl[k].P;
                int lo = LowerBound(sorted, p.X - JoinTol);
                for (int j = lo; j < sorted.Count && sorted[j].P.X <= p.X + JoinTol; j++)
                    if (!seen[j] && Geo.Dist(sorted[j].P, p) <= JoinTol) { seen[j] = true; cl.Add(sorted[j]); }
            }
            res.Add(cl);
        }
        return res;
    }

    static int LowerBound(List<End> s, double x)
    {
        int lo = 0, hi = s.Count;
        while (lo < hi) { int m = (lo + hi) / 2; if (s[m].P.X < x) lo = m + 1; else hi = m; }
        return lo;
    }

    static double Spread(List<End> cl) => cl.Max(a => cl.Max(b => Geo.Dist(a.P, b.P)));

    sealed class Graph
    {
        public required List<Item> Pieces;
        public required List<List<End>> Clusters;
        public required List<End> Open;                   // краища без друг край до тях
        public required List<(End A, End B)> Gaps;        // поправими процепи
        public required List<List<End>> Loose;            // свързани, но не точно (над ExactTol)
        public required int[] Comp;                       // компонент на всяко парче (по индекс в Pieces)
    }

    static Graph Analyze(List<Item> pieces)
    {
        var covered = Covered(pieces);
        var ends = pieces.SelectMany(Ends).ToList();
        var clusters = Clusters(ends);
        var idx = pieces.Select((p, i) => (p, i)).ToDictionary(t => t.p, t => t.i);
        var parent = Enumerable.Range(0, pieces.Count).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        foreach (var cl in clusters)
            for (int k = 1; k < cl.Count; k++) parent[Find(idx[cl[k].Owner])] = Find(idx[cl[0].Owner]);
        var open = clusters.Where(c => c.Count == 1 && !covered.Contains((c[0].Owner, c[0].P))).Select(c => c[0]).ToList();
        // процепи: най-близките двойки отворени краища до GapTol
        var cand = new List<(End A, End B, double D)>();
        var os = open.OrderBy(e => e.P.X).ToList();
        for (int i = 0; i < os.Count; i++)
            for (int j = i + 1; j < os.Count && os[j].P.X - os[i].P.X <= GapTol; j++)
            {
                if (os[i].Owner == os[j].Owner && os[i].Owner.E is LineEntity) continue;   // къса линия не е процеп сама със себе си
                double d = Geo.Dist(os[i].P, os[j].P);
                if (d <= GapTol) cand.Add((os[i], os[j], d));
            }
        var used = new HashSet<End>();
        var gaps = new List<(End, End)>();
        foreach (var (a, b, _) in cand.OrderBy(c => c.D))
        {
            if (used.Contains(a) || used.Contains(b)) continue;
            used.Add(a); used.Add(b);
            gaps.Add((a, b));
        }
        var loose = clusters.Where(c => c.Count > 1 && Spread(c) > ExactTol).ToList();
        return new Graph
        {
            Pieces = pieces, Clusters = clusters, Open = open.Where(e => !used.Contains(e)).ToList(), Gaps = gaps, Loose = loose,
            Comp = Enumerable.Range(0, pieces.Count).Select(Find).ToArray(),
        };
    }

    // ───────────── Проверката ─────────────

    /// <summary>Проверява контурите за рязане (обектите на най-горно ниво и в групите).</summary>
    public static LaserReport Check(IEnumerable<Entity2D> topLevel)
    {
        var items = Collect(topLevel);
        var rep = new LaserReport();
        void Add(LaserIssueKind k, Point at, string text, Entity2D? e) { rep.Issues.Add(new LaserIssue(k, at, text, e)); rep.Marks.Add(at); }

        var micro = items.Where(i => IsMicro(i.E)).ToList();
        foreach (var m in micro) Add(LaserIssueKind.Micro, Mid(m.E), $"Микро обект ({Name(m.E)} под {Geo.F(MicroTol)} мм){m.Note}", m.E);
        var live = items.Except(micro).ToList();

        var dups = Duplicates(live);
        foreach (var (first, d) in dups) Add(LaserIssueKind.Duplicate, Mid(d.E), $"Двойна {Name(d.E)} — лазерът ще реже два пъти{d.Note}", d.E);
        var dupSet = dups.Select(t => t.Dup).ToHashSet();
        live = live.Where(i => !dupSet.Contains(i)).ToList();

        // застъпени отсечки (от различни обекти)
        foreach (var (x, _, y, ys, ov) in OverlapPairs(live))
        {
            var at = new Point((ys.A.X + ys.B.X) / 2, (ys.A.Y + ys.B.Y) / 2);
            Add(LaserIssueKind.Overlap, at, $"Застъпени отсечки ({Geo.F(Math.Round(ov, 3))} мм) — {Name(x.E)} и {Name(y.E)}{(x.InGroup || y.InGroup ? GroupNote : "")}", y.E);
        }
        // застъпени дъги и окръжности (един център и радиус)
        var round = live.Where(i => i.E is CircleEntity or ArcEntity).ToList();
        for (int a = 0; a < round.Count; a++)
            for (int b = a + 1; b < round.Count; b++)
            {
                var (x, y) = (round[a], round[b]);
                var (cx, rx) = x.E is CircleEntity c1 ? (c1.Center, c1.Radius) : (((ArcEntity)x.E).Center, ((ArcEntity)x.E).Radius);
                var (cy, ry) = y.E is CircleEntity c2 ? (c2.Center, c2.Radius) : (((ArcEntity)y.E).Center, ((ArcEntity)y.E).Radius);
                if (!Same(cx, cy) || Math.Abs(rx - ry) > DupTol || !AnglesOverlap(Range(x.E), Range(y.E))) continue;
                Add(LaserIssueKind.Overlap, Mid(y.E), $"Застъпени {Name(x.E)} и {Name(y.E)} с общ център и радиус — поправете на ръка{(x.InGroup || y.InGroup ? GroupNote : "")}", y.E);
            }

        // краищата
        var g = Analyze(live);
        foreach (var (a, b) in g.Gaps)
            Add(LaserIssueKind.Gap, new Point((a.P.X + b.P.X) / 2, (a.P.Y + b.P.Y) / 2),
                $"Процеп {Geo.F(Math.Round(Geo.Dist(a.P, b.P), 4))} мм — контурът не е затворен{(a.Owner.InGroup || b.Owner.InGroup ? GroupNote : "")}", a.Owner.E);
        foreach (var cl in g.Loose)
            Add(LaserIssueKind.Gap, cl[0].P, $"Краищата не съвпадат точно ({Geo.F(Math.Round(Spread(cl), 4))} мм) — в DXF контурът остава отворен{(cl.Any(e => e.Owner.InGroup) ? GroupNote : "")}", cl[0].Owner.E);
        foreach (var grp in g.Open.GroupBy(e => g.Comp[g.Pieces.IndexOf(e.Owner)]))
        {
            var l = grp.ToList();
            Add(LaserIssueKind.OpenContour, l[0].P, $"Отворен контур — няма друг край до {Geo.F(GapTol)} мм; затворете го на ръка{(l.Any(e => e.Owner.InGroup) ? GroupNote : "")}", l[0].Owner.E);
            foreach (var e in l.Skip(1)) rep.Marks.Add(e.P);
        }

        // затворени контури: окръжности, правоъгълници, затворени полилинии и вериги без отворени краища
        rep.ClosedContours = live.Count(i => i.E is CircleEntity or RectEntity || i.E is ArcEntity a && FullArc(a) || i.E is PolylineEntity p && p.Closed);
        var openComps = g.Open.Select(e => g.Comp[g.Pieces.IndexOf(e.Owner)])
                         .Concat(g.Gaps.SelectMany(t => new[] { t.A, t.B }).Select(e => g.Comp[g.Pieces.IndexOf(e.Owner)])).ToHashSet();
        var chainComps = new HashSet<int>();
        for (int i = 0; i < g.Pieces.Count; i++) if (Ends(g.Pieces[i]).Any()) chainComps.Add(g.Comp[i]);
        rep.ClosedContours += chainComps.Count(c => !openComps.Contains(c));
        return rep;
    }

    // ───────────── Поправката ─────────────

    /// <summary>
    /// Поправя каквото може в обектите на най-горно ниво (topLevel се променя): маха двойните (оставя първия) и микро обектите,
    /// слива застъпени колинеарни линии, затваря процепите (премества края на линия/отворена полилиния; между две дъги —
    /// къса линия; полилиния с близки краища — затворена). Застъпените дъги и обектите в групи само се съобщават.
    /// </summary>
    public static LaserFixResult Fix(List<Entity2D> topLevel)
    {
        var removed = new List<Entity2D>();
        var added = new List<Entity2D>();
        var done = new List<string>();
        bool Top(Item i) => !i.InGroup;
        void Remove(Entity2D e) { topLevel.Remove(e); removed.Add(e); }

        // 1. микро обекти и двойни
        var items = Collect(topLevel);
        var micro = items.Where(i => Top(i) && IsMicro(i.E)).ToList();
        foreach (var m in micro) Remove(m.E);
        if (micro.Count > 0) done.Add($"махнати микро обекти: {micro.Count}");
        items = Collect(topLevel);
        var dups = Duplicates(items.Where(i => !IsMicro(i.E)).ToList()).Where(t => Top(t.Dup)).ToList();
        foreach (var (_, d) in dups) Remove(d.E);
        if (dups.Count > 0) done.Add($"махнати двойни обекти: {dups.Count}");

        // 2. застъпени колинеарни линии → една линия от край до край
        int merged = 0;
        for (bool again = true; again;)
        {
            again = false;
            var lines = topLevel.OfType<LineEntity>().Where(IsCut).Where(l => !IsMicro(l)).ToList();
            for (int a = 0; a < lines.Count && !again; a++)
                for (int b = a + 1; b < lines.Count && !again; b++)
                {
                    var (x, y) = (lines[a], lines[b]);
                    if (Overlap((x.P1, x.P2), (y.P1, y.P2)) <= OverlapTol) continue;
                    var d = x.P2 - x.P1; d.Normalize();
                    var pts = new[] { x.P1, x.P2, y.P1, y.P2 }.OrderBy(p => (p - x.P1) * d).ToList();
                    x.P1 = pts[0]; x.P2 = pts[^1];
                    Remove(y);
                    merged++;
                    again = true;
                }
        }
        if (merged > 0) done.Add($"слети застъпени линии: {merged}");

        // 3. процепи и неточни краища
        items = Collect(topLevel).Where(i => !IsMicro(i.E)).ToList();
        var g = Analyze(items);
        int moved = 0, bridged = 0, closedPl = 0, aligned = 0;
        bool Movable(End e) => Top(e.Owner) && e.Owner.E is LineEntity or PolylineEntity;
        void MoveEnd(End e, Point to)
        {
            switch (e.Owner.E)
            {
                case LineEntity l: if (e.Which == 0) l.P1 = to; else l.P2 = to; break;
                case PolylineEntity p: p.Points[e.Which == 0 ? 0 : p.Points.Count - 1] = to; break;
            }
        }
        foreach (var (a, b) in g.Gaps)
        {
            if (a.Owner == b.Owner && a.Owner.E is PolylineEntity pl)
            {
                if (!Top(a.Owner)) continue;
                CloseSelf(pl);
                closedPl++;
            }
            else if (Movable(a)) { MoveEnd(a, b.P); moved++; }
            else if (Movable(b)) { MoveEnd(b, a.P); moved++; }
            else if (Top(a.Owner) && Top(b.Owner) && Geo.Dist(a.P, b.P) >= MicroTol)
            {
                var ln = new LineEntity { P1 = a.P, P2 = b.P, Layer = "Контур" };
                topLevel.Add(ln);
                added.Add(ln);
                bridged++;
            }
        }
        foreach (var cl in g.Loose)
        {
            // краищата на една точка: подвижните отиват в неподвижен край (дъга) или в първия
            var anchor = cl.FirstOrDefault(e => !Movable(e)) ?? cl[0];
            bool all = true;
            foreach (var e in cl)
                if (e != anchor && Geo.Dist(e.P, anchor.P) > 0)
                {
                    if (Movable(e)) MoveEnd(e, anchor.P); else all = false;
                }
            if (all) aligned++;
            // полилиния с двата си края в една точка — затворена
            if (cl.Count == 2 && cl[0].Owner == cl[1].Owner && cl[0].Owner.E is PolylineEntity sp && Top(cl[0].Owner)) { CloseSelf(sp); closedPl++; }
        }
        foreach (var cl in g.Clusters.Where(c => c.Count == 2 && c[0].Owner == c[1].Owner && c[0].Owner.E is PolylineEntity && Top(c[0].Owner) && !g.Loose.Contains(c)))
        {
            CloseSelf((PolylineEntity)cl[0].Owner.E);
            closedPl++;
        }
        if (moved > 0) done.Add($"затворени процепи (преместен край): {moved}");
        if (bridged > 0) done.Add($"процепи между дъги — добавена къса линия: {bridged}");
        if (closedPl > 0) done.Add($"затворени полилинии: {closedPl}");
        if (aligned > 0) done.Add($"изравнени краища: {aligned}");
        return new LaserFixResult(removed, added, done, Check(topLevel));
    }

    /// <summary>Затваря полилинията; последната точка отпада, ако съвпада с първата (до JoinTol).</summary>
    static void CloseSelf(PolylineEntity p)
    {
        if (p.Points.Count > 2 && Geo.Dist(p.Points[0], p.Points[^1]) <= JoinTol) p.Points.RemoveAt(p.Points.Count - 1);
        p.Closed = true;
    }
}
