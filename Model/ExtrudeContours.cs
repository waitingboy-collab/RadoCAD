using System.Windows;

namespace RadoCAD.Model;

/// <summary>Затворените контури на избора, подредени за екструдиране: външен контур + отворите му.</summary>
public sealed class ExtrudeContours
{
    public List<(List<Point> Outer, List<List<Point>> Holes)> Groups { get; } = new();
    /// <summary>Пропуснати контури от спомагателни слоеве (оси, скрити, размери).</summary>
    public int Construction { get; private set; }
    /// <summary>Отвори с концентрични окръжности (напр. Ø6 с вход Ø9): екструдира се най-малката (проходната).</summary>
    public int Stepped { get; private set; }
    /// <summary>Еднакви контури, начертани два пъти.</summary>
    public int Duplicates { get; private set; }

    /// <summary>Линии, дъги и незатворени полилинии от избора: не са контури и не се екструдират.</summary>
    public int Open { get; private set; }

    public bool IsEmpty => Groups.Count == 0;

    /// <summary>
    /// Влагане по четност: контур в нищо е тяло, в тяло — отвор, в отвор — ново тяло (остров) и т.н.
    /// Концентрични окръжности в отвор не са остров, а стъпаловиден отвор: остава по-малката.
    /// Контурите от спомагателните слоеве (осеви окръжности и т.н.) се пропускат, освен ако са само те.
    /// </summary>
    public static ExtrudeContours Build(IEnumerable<Entity2D> ents, Func<string, Layer> layer)
    {
        var res = new ExtrudeContours();
        var leaves = ents.Leaves().ToList();
        res.Open = leaves.Count(e => e is LineEntity or ArcEntity or PolylineEntity && e.Outline() == null && !DiePattern.Construction(layer(e.Layer)));
        var all = leaves.Select(e => (E: e, O: e.Outline())).Where(x => x.O is { Count: >= 3 }).ToList();
        var main = all.Where(x => !DiePattern.Construction(layer(x.E.Layer))).ToList();
        if (main.Count > 0) { res.Construction = all.Count - main.Count; all = main; }
        res.Group(all.Select(x => x.O!).ToList());
        return res;
    }

    /// <summary>Групиране на готови контури (без филтър по слой).</summary>
    public static ExtrudeContours FromOutlines(IEnumerable<List<Point>> outlines)
    {
        var res = new ExtrudeContours();
        res.Group(outlines.Where(o => o.Count >= 3).ToList());
        return res;
    }

    sealed class C
    {
        public List<Point> Pts = null!;
        public double Area;
        public Rect Box;
        public (Point C, double R)? Round;
        public int Depth;
        /// <summary>За тяло: индекс на групата; за отвор: (група, индекс на отвора).</summary>
        public int Group = -1, Hole = -1;
    }

    void Group(List<List<Point>> outlines)
    {
        var cs = outlines.Select(o => new C
        {
            Pts = o,
            Area = Math.Abs(Geo.SignedArea(o)),
            Box = Geo.BoundsOf(o),
            Round = DiePattern.RoundOutline(o),
        }).Where(c => c.Area > 1e-9).OrderByDescending(c => c.Area).ToList();

        var kept = new List<C>();
        foreach (var c in cs)
        {
            // най-малкият вече обработен контур, който съдържа този (контурите са по намаляваща площ)
            C? parent = null;
            bool dup = false;
            for (int j = kept.Count - 1; j >= 0; j--)
            {
                var p = kept[j];
                if (!Inside(c.Box, p.Box)) continue;
                if (Same(c, p)) { dup = true; break; }
                if (!Geo.PointInPolygon(Probe(c), p.Pts)) continue;
                parent = p;
                break;
            }
            if (dup) { Duplicates++; continue; }

            c.Depth = parent == null ? 0 : parent.Depth + 1;
            if (c.Depth % 2 == 0 && parent != null && Concentric(c, parent))
            {
                // стъпаловиден отвор: по-малката окръжност заменя отвора
                var g = Groups[parent.Group];
                g.Holes[parent.Hole] = c.Pts;
                c.Depth = parent.Depth;
                c.Group = parent.Group; c.Hole = parent.Hole;
                Stepped++;
            }
            else if (c.Depth % 2 == 0)
            {
                Groups.Add((c.Pts, new List<List<Point>>()));
                c.Group = Groups.Count - 1;
            }
            else
            {
                var g = Groups[parent!.Group];
                g.Holes.Add(c.Pts);
                c.Group = parent.Group; c.Hole = g.Holes.Count - 1;
            }
            kept.Add(c);
        }
    }

    static bool Inside(Rect a, Rect b) =>
        a.Left >= b.Left - 1e-6 && a.Right <= b.Right + 1e-6 && a.Top >= b.Top - 1e-6 && a.Bottom <= b.Bottom + 1e-6;

    static bool Same(C a, C b) =>
        Math.Abs(a.Area - b.Area) <= 1e-6 * Math.Max(1, b.Area) &&
        Math.Abs(a.Box.Left - b.Box.Left) < 1e-6 && Math.Abs(a.Box.Top - b.Box.Top) < 1e-6 &&
        Math.Abs(a.Box.Right - b.Box.Right) < 1e-6 && Math.Abs(a.Box.Bottom - b.Box.Bottom) < 1e-6;

    static bool Concentric(C inner, C outer) =>
        inner.Round is { } a && outer.Round is { } b && Geo.Dist(a.C, b.C) <= Math.Max(0.01, 0.001 * b.R);

    /// <summary>Точка за проверка „вътре ли е“: средата на първото ребро (не попада в общ връх с друг контур).</summary>
    static Point Probe(C c) => new((c.Pts[0].X + c.Pts[1].X) / 2, (c.Pts[0].Y + c.Pts[1].Y) / 2);
}
