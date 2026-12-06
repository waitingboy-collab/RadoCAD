using System.Windows;

namespace RadoCAD.Model;

/// <summary>
/// Сливане (като JOIN в AutoCAD): линии, дъги и отворени полилинии, които се допират
/// в краищата си, стават една полилиния. Ако веригата се затваря, полилинията е затворена
/// и може да се екструдира или завърти в 3D.
/// </summary>
public static class Join2D
{
    public const double Tolerance = 0.01; // мм

    public sealed record Result(List<PolylineEntity> Created, List<Entity2D> Consumed);

    static List<Point>? Chain(Entity2D e) => e switch
    {
        LineEntity l when Geo.Dist(l.P1, l.P2) > 1e-9 => new List<Point> { l.P1, l.P2 },
        ArcEntity a when a.Radius > 1e-9 && a.Sweep() < 359.999 => a.ToPoints(),
        PolylineEntity p when !p.Closed && p.Points.Count >= 2 => new List<Point>(p.Points),
        _ => null,
    };

    public static Result Join(IEnumerable<Entity2D> selection, double tol = Tolerance)
    {
        var pieces = new List<(Entity2D E, List<Point> Pts)>();
        foreach (var e in selection)
            if (Chain(e) is { } pts) pieces.Add((e, pts));

        var created = new List<PolylineEntity>();
        var consumed = new List<Entity2D>();
        var used = new bool[pieces.Count];
        bool Near(Point a, Point b) => Geo.Dist(a, b) <= tol;

        for (int s = 0; s < pieces.Count; s++)
        {
            if (used[s]) continue;
            used[s] = true;
            var chain = new List<Point>(pieces[s].Pts);
            var members = new List<Entity2D> { pieces[s].E };

            bool grew = true;
            while (grew && !(chain.Count >= 3 && members.Count > 1 && Near(chain[0], chain[^1])))
            {
                grew = false;
                for (int k = 0; k < pieces.Count; k++)
                {
                    if (used[k]) continue;
                    var p = pieces[k].Pts;
                    List<Point>? add = null;
                    bool atEnd = true;
                    if (Near(chain[^1], p[0])) add = p.Skip(1).ToList();
                    else if (Near(chain[^1], p[^1])) add = Enumerable.Reverse(p).Skip(1).ToList();
                    else if (Near(chain[0], p[^1])) { add = p.Take(p.Count - 1).ToList(); atEnd = false; }
                    else if (Near(chain[0], p[0])) { add = Enumerable.Reverse(p).Take(p.Count - 1).ToList(); atEnd = false; }
                    if (add == null) continue;

                    if (atEnd) chain.AddRange(add); else chain.InsertRange(0, add);
                    members.Add(pieces[k].E);
                    used[k] = true;
                    grew = true;
                    break;
                }
            }

            bool closed = chain.Count >= 4 && Near(chain[0], chain[^1]);
            // Единичен обект без промяна (напр. самотна линия) остава какъвто е.
            if (members.Count == 1 && !closed) continue;
            if (closed) chain.RemoveAt(chain.Count - 1);

            created.Add(new PolylineEntity { Points = Dedupe(chain), Closed = closed, Layer = pieces[s].E.Layer });
            consumed.AddRange(members);
        }
        return new Result(created, consumed);
    }

    static List<Point> Dedupe(List<Point> pts)
    {
        var l = new List<Point>(pts.Count);
        foreach (var p in pts)
            if (l.Count == 0 || Geo.Dist(l[^1], p) > 1e-9) l.Add(p);
        return l;
    }
}
