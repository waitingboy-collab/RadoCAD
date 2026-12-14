using System.Windows;
using System.Windows.Media.Media3D;
using Clipper2Lib;

namespace RadoCAD.Model;

/// <summary>0.67: слято и извадено тяло в STEP — от пазените тела (MeshSolid.Operands):
/// призми с еднаква ос и височина се сливат в 2D (един контур), призма върху плоска стена е издатина,
/// а при изваждане призмата (цилиндър, кутия, екструзия) е джоб или проходно изрязване.</summary>
public static partial class StepModel
{
    /// <summary>Тялото като призма: рамка (основата в z = 0, оста по Z), контур, отвори и височина.</summary>
    sealed record PrismCand(Frame3D Frame, List<Point> Outer, List<List<Point>> Holes, double H);

    sealed class BoolItem
    {
        public required Solid3D? Src;
        public required string Name;
        public required List<PrismCand> Cands;
    }

    /// <summary>Възможните призми на тялото (кутията — по трите оси).</summary>
    static List<PrismCand> PrismsOf(Solid3D s, Frame3D? parent = null)
    {
        var fr = Frame3D.From(s.GetTransform());
        if (parent is { } pf) fr = pf.Compose(fr);
        var res = new List<PrismCand>();
        static List<Point> Rect(double a, double b) => new() { new(0, 0), new(a, 0), new(a, b), new(0, b) };
        if (s is BoxSolid b)
        {
            res.Add(new(fr, Rect(b.Width, b.Depth), new(), b.Height));
            res.Add(new(fr.Compose(PolyUtil.Basis(new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Point3D())), Rect(b.Depth, b.Height), new(), b.Width));
            res.Add(new(fr.Compose(PolyUtil.Basis(new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), new Point3D())), Rect(b.Height, b.Width), new(), b.Depth));
        }
        else if (PrismOf(s) is { } p) res.Add(new(fr, p.Outer, p.Holes, p.H));
        return res;
    }

    static BrepSolid FromBoolean(MeshSolid ms)
    {
        var ops = ms.Operands!;
        // 0.72: призми с обща ос (и вложени сливания от тях) — по слоеве, точно; иначе издатини и джобове по стените
        if (Stacked(ms) is { } st) return st;
        if (ms.Op == Csg.Op.Intersect) throw new StepUnsupportedException("Сечение на тела се изнася в STEP само за призми (кутия, цилиндър, екструзия) с успоредни оси.");
        var mesh = new MeshInside(PolyUtil.FromMesh(ms.BuildMesh(), Frame3D.Identity));
        var items = ops.Select(o => new BoolItem { Src = o, Name = string.IsNullOrWhiteSpace(o.Name) ? o.Kind() : o.Name, Cands = PrismsOf(o) }).ToList();
        var solid = ms.Op == Csg.Op.Subtract ? Subtracted(items, mesh) : United(items, mesh);
        solid.Orient();
        return solid;
    }

    static BrepSolid BodyOf(BoolItem it)
    {
        // слята призма или кутия/цилиндър/екструзия — от контура; всичко друго (детайл с история, въртене…) — както самостоятелно
        if (it.Src != null && it.Cands.Count == 0) return FromSolid(it.Src);
        var c = it.Cands[0];
        return PrismCorners(c.Outer, c.Holes, c.H, c.Frame, null);
    }

    static double SizeOf(BoolItem it)
    {
        if (it.Cands.Count == 0) return double.MaxValue;
        var c = it.Cands[0];
        return Math.Abs(Geo.SignedArea(c.Outer)) * c.H;
    }

    // ───────────── Сливане ─────────────

    static BrepSolid United(List<BoolItem> items, MeshInside mesh)
    {
        // 1) призми с обща ос и еднаква височина — един контур
        for (bool again = true; again;)
        {
            again = false;
            for (int i = 0; i < items.Count && !again; i++)
                for (int j = i + 1; j < items.Count && !again; j++)
                    foreach (var ci in items[i].Cands)
                    {
                        foreach (var cj in items[j].Cands)
                            if (Merge2D(ci, cj) is { } m)
                            {
                                items[i] = new BoolItem { Src = null, Name = items[i].Name, Cands = new() { m } };
                                items.RemoveAt(j);
                                again = true;
                                break;
                            }
                        if (again) break;
                    }
        }
        // 2) основата — тялото, което не е призма (може само едно), иначе най-голямата призма
        var nonPrism = items.Where(x => x.Cands.Count == 0).ToList();
        if (nonPrism.Count > 1)
            throw new StepUnsupportedException($"„{nonPrism[1].Name}“ ({nonPrism[1].Src!.Kind()}) не е призма (кутия, цилиндър, екструзия) — в слято тяло се изнася само една такава част, като основа.");
        var baseIt = nonPrism.FirstOrDefault() ?? items.OrderByDescending(SizeOf).First();
        var solid = BodyOf(baseIt);
        var rest = items.Where(x => x != baseIt).ToList();
        // 3) останалите — издатини върху плоските стени (и една върху друга)
        while (rest.Count > 0)
        {
            string why = "";
            BoolItem? done = null;
            foreach (var it in rest)
            {
                foreach (var c in it.Cands)
                {
                    try
                    {
                        AddPrismOp(solid, new BPrismOp(it.Name, c.Frame, c.Outer, c.Holes, 0, c.H, false, true), mesh);
                        done = it;
                        break;
                    }
                    catch (StepUnsupportedException ex) { why = ex.Message; }
                }
                if (done != null) break;
            }
            if (done == null)
                throw new StepUnsupportedException($"„{rest[0].Name}“ не стои върху свободна плоска стена на другите тела и не е до тях със същата височина — такова сливане не се изнася в STEP. ({why})");
            rest.Remove(done);
        }
        return solid;
    }

    /// <summary>Две призми с обща ос и едни и същи равнини на основите → една, с обединения контур; null — не става.</summary>
    static PrismCand? Merge2D(PrismCand a, PrismCand b)
    {
        var za = a.Frame.Rotate(new Vector3D(0, 0, 1)); za.Normalize();
        var zb = b.Frame.Rotate(new Vector3D(0, 0, 1)); zb.Normalize();
        if (Vector3D.CrossProduct(za, zb).Length > 1e-9) return null;
        var inv = a.Frame.Inverse();
        var ob = inv.Transform(b.Frame.Transform(new Point3D()));
        double b0 = Vector3D.DotProduct(za, zb) > 0 ? ob.Z : ob.Z - b.H, b1 = b0 + b.H;
        if (Math.Abs(b0) > 1e-6 || Math.Abs(b1 - a.H) > 1e-6) return null;
        List<Point> Map(List<Point> l) => l.Select(p => { var q = inv.Transform(b.Frame.Transform(new Point3D(p.X, p.Y, 0))); return new Point(q.X, q.Y); }).ToList();
        var bl = b.Holes.Select(Map).Prepend(Map(b.Outer)).ToList();
        var al = a.Holes.Prepend(a.Outer).ToList();
        var res = Clipper.Union(Paths(al), Paths(bl), FillRule.EvenOdd, GroovePrec);
        res = new PathsD(res.Where(p => Math.Abs(Clipper.Area(p)) > 1e-10));
        var outers = res.Where(p => Clipper.Area(p) > 0).ToList();
        if (outers.Count != 1) return null;   // не се допират
        // само ако наистина се допират/застъпват (обединението е по-малко от сбора или контурите се докосват)
        var verts = al.Concat(bl).SelectMany(l => l).ToList();
        var lines = al.Concat(bl).Where(l => l.Count >= 3).SelectMany(Segments).ToList();
        List<Point> Back(PathD p) => p.Select(q => Snap(new Point(q.x, q.y), verts, lines, "Сливането")).ToList();
        var holes = res.Where(p => Clipper.Area(p) < 0).Select(Back).ToList();
        return new PrismCand(a.Frame, Back(outers[0]), holes, a.H);
    }

    // ───────────── Изваждане ─────────────

    static BrepSolid Subtracted(List<BoolItem> items, MeshInside mesh)
    {
        var baseIt = items[0];
        var solid = BodyOf(baseIt);
        var before = new MeshInside(Csg.FromSolid(baseIt.Src!));
        foreach (var it in items.Skip(1))
        {
            if (it.Cands.Count == 0)
                throw new StepUnsupportedException($"„{it.Name}“ ({it.Src!.Kind()}) не е призма — в STEP се изважда само кутия, цилиндър или екструзия.");
            string why = "";
            bool ok = false;
            foreach (var c in it.Cands)
            {
                var n = c.Frame.Rotate(new Vector3D(0, 0, 1)); n.Normalize();
                var origin = c.Frame.Transform(new Point3D());
                foreach (var f in solid.Faces.Where(f => f.S.Kind == BSurfKind.Plane).ToList())
                {
                    double dn = Vector3D.DotProduct(f.MeanN, n);
                    if (Math.Abs(Math.Abs(dn) - 1) > 1e-9) continue;
                    double zf = Vector3D.DotProduct(f.S.O - origin, n);
                    // входът е в стената; частта от инструмента навън от нея трябва да е във въздуха
                    double z0, z1, o0, o1;
                    if (dn > 0 && zf > 1e-6 && zf <= c.H + 1e-6) { (z0, z1, o0, o1) = (0, zf, zf, c.H); }
                    else if (dn < 0 && zf >= -1e-6 && zf < c.H - 1e-6) { (z0, z1, o0, o1) = (zf, c.H, 0, zf); }
                    else continue;
                    if (o1 - o0 > 1e-6 && Touches(before, c, o0, o1)) { why = $"„{it.Name}“ реже тялото и извън стената, от която влиза."; continue; }
                    try
                    {
                        AddPrismOp(solid, new BPrismOp(it.Name, c.Frame, c.Outer, c.Holes, z0, z1, true, true), mesh);
                        ok = true;
                        break;
                    }
                    catch (StepUnsupportedException ex) { why = ex.Message; }
                }
                if (ok) break;
            }
            if (!ok)
                throw new StepUnsupportedException($"„{it.Name}“ не влиза в тялото през една плоска стена — такова изваждане не се изнася в STEP. ({why})");
        }
        return solid;
    }

    /// <summary>Дали призмата между o0 и o1 засяга материал на тялото (по точки малко навътре от контура и в средата).</summary>
    static bool Touches(MeshInside body, PrismCand c, double o0, double o1)
    {
        var pts = new List<Point>();
        var l = c.Outer;
        var cen = new Point(l.Average(p => p.X), l.Average(p => p.Y));
        for (int i = 0; i < l.Count; i++)
        {
            var a = l[i]; var b = l[(i + 1) % l.Count];
            var m = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            pts.Add(m + (cen - m) * 0.02);
            pts.Add(a + (cen - a) * 0.02);
        }
        if (Geo.PointInPolygon(cen, l)) pts.Add(cen);
        foreach (var f in new[] { 0.02, 0.25, 0.5, 0.75, 0.98 })
        {
            double z = o0 + (o1 - o0) * f;
            if (pts.Any(p => body.Inside(c.Frame.Transform(new Point3D(p.X, p.Y, z))))) return true;
        }
        return false;
    }
}
