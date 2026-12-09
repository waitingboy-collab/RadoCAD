using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Застъпване между два компонента.</summary>
public sealed record Interference(AsmComponent A, AsmComponent B, double Volume);

/// <summary>Проверки и документация на сглобката: застъпване, разглобен изглед, спецификация, изгледи.</summary>
public static class AssemblyOps
{
    /// <summary>Положението на компонента с допълнително отместване (разглобен изглед).</summary>
    public static Frame3D WorldFrame(AsmComponent c, IReadOnlyDictionary<string, Vector3D>? explode = null)
    {
        var f = c.Pose();
        return explode != null && explode.TryGetValue(c.Id, out var d) ? f.WithT(f.T + d) : f;
    }

    public static IEnumerable<(Point3D A, Point3D B, Point3D C)> WorldTriangles(Assembly asm, AsmComponent c, IReadOnlyDictionary<string, Vector3D>? explode = null)
    {
        var p = asm.PartOf(c);
        if (p == null) yield break;
        var f = WorldFrame(c, explode);
        foreach (var s in p.Solids)
            foreach (var t in MeshOps.WorldTriangles(s, f)) yield return t;
    }

    public static Rect3D Bounds(Assembly asm, AsmComponent c, IReadOnlyDictionary<string, Vector3D>? explode = null)
    {
        var p = asm.PartOf(c);
        if (p == null) return Rect3D.Empty;
        // габаритите на детайла, преместени с положението (8 ъгъла) — без обхождане на мрежата
        var b = PartGeometry.Of(p).Bounds;
        if (b.IsEmpty) return b;
        var f = WorldFrame(c, explode);
        var r = Rect3D.Empty;
        for (int i = 0; i < 8; i++)
            r.Union(f.Transform(new Point3D(b.X + ((i & 1) != 0 ? b.SizeX : 0), b.Y + ((i & 2) != 0 ? b.SizeY : 0), b.Z + ((i & 4) != 0 ? b.SizeZ : 0))));
        return r;
    }

    public static Rect3D Bounds(Assembly asm, IReadOnlyDictionary<string, Vector3D>? explode = null)
    {
        var r = Rect3D.Empty;
        foreach (var c in asm.Components.Where(c => c.Visible)) r.Union(Bounds(asm, c, explode));
        return r;
    }

    static bool Overlap(Rect3D a, Rect3D b, double eps)
        => a.X + a.SizeX - eps > b.X && b.X + b.SizeX - eps > a.X &&
           a.Y + a.SizeY - eps > b.Y && b.Y + b.SizeY - eps > a.Y &&
           a.Z + a.SizeZ - eps > b.Z && b.Z + b.SizeZ - eps > a.Z;

    static List<Csg.Poly> Polys(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris)
    {
        var l = new List<Csg.Poly>();
        foreach (var (a, b, c) in tris)
        {
            if (Csg.Plane.From(a, b, c) is not Csg.Plane pl) continue;
            l.Add(new Csg.Poly(new List<Csg.Vtx> { new(a, pl.Normal), new(b, pl.Normal), new(c, pl.Normal) }, pl));
        }
        return l;
    }

    static double PolyVolume(List<Csg.Poly> polys)
    {
        double v = 0;
        foreach (var p in polys)
            for (int i = 1; i + 1 < p.V.Count; i++)
                v += Vector3D.DotProduct((Vector3D)p.V[0].P, Vector3D.CrossProduct((Vector3D)p.V[i].P, (Vector3D)p.V[i + 1].P)) / 6;
        return v;
    }

    /// <summary>
    /// Застъпване между всеки два видими компонента: бърз филтър по габаритите, после CSG сечение
    /// и обем на общата част. Допиращи се лица (обем ≈ 0) не се броят.
    /// </summary>
    public static List<Interference> Interferences(Assembly asm, double minVolume = 1e-3)
    {
        var comps = asm.Components.Where(c => c.Visible && asm.PartOf(c) != null).ToList();
        var boxes = comps.Select(c => Bounds(asm, c)).ToList();
        var polys = new Dictionary<string, List<Csg.Poly>>();
        List<Csg.Poly> P(AsmComponent c) => polys.TryGetValue(c.Id, out var l) ? l : polys[c.Id] = Polys(WorldTriangles(asm, c));
        var res = new List<Interference>();
        Csg.RunWithBigStack(() =>
        {
            for (int i = 0; i < comps.Count; i++)
                for (int j = i + 1; j < comps.Count; j++)
                {
                    double size = Math.Min(Size(boxes[i]), Size(boxes[j]));
                    if (!Overlap(boxes[i], boxes[j], size * 1e-6)) continue;
                    double v = PolyVolume(Csg.Intersect(P(comps[i]), P(comps[j])));
                    if (v > Math.Max(minVolume, size * size * size * 1e-7)) res.Add(new Interference(comps[i], comps[j], v));
                }
        });
        return res;
    }

    static double Size(Rect3D b) => b.IsEmpty ? 0 : Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ));

    /// <summary>
    /// Разглобен изглед: всеки компонент се отдалечава от компонента, към който е ограничен
    /// (по нормалата на лицето или по оста), с натрупване по веригата. factor = 0…1.
    /// Сглобката не се променя — връща само отместванията за изобразяване.
    /// </summary>
    public static Dictionary<string, Vector3D> Explode(Assembly asm, double factor)
    {
        var res = asm.Components.ToDictionary(c => c.Id, _ => new Vector3D());
        if (factor <= 0 || asm.Components.Count < 2) return res;
        var whole = Bounds(asm);
        double step = Math.Max(10, Size(whole) * 0.6) * factor;
        var center = whole.IsEmpty ? new Point3D() : new Point3D(whole.X + whole.SizeX / 2, whole.Y + whole.SizeY / 2, whole.Z + whole.SizeZ / 2);

        var mates = asm.Mates.Where(m => m.Enabled && asm.Comp(m.CompA) != null && asm.Comp(m.CompB) != null && m.Type != MateType.Angle).ToList();
        var roots = asm.Components.Where(c => c.Fixed).Select(c => c.Id).ToList();
        if (roots.Count == 0) roots.Add(asm.Components[0].Id);
        var done = new HashSet<string>(roots);
        var q = new Queue<string>(roots);
        var poses = asm.Components.ToDictionary(c => c.Id, c => c.Pose());
        while (q.Count > 0)
        {
            var id = q.Dequeue();
            // за всяко дете — най-подходящото ограничение: лице към лице, разстояние, подравни, съосност
            var links = mates.Select(m => (M: m, Child: m.CompA == id ? m.CompB : m.CompB == id ? m.CompA : null))
                .Where(x => x.Child != null && !done.Contains(x.Child))
                .GroupBy(x => x.Child!)
                .Select(g => g.OrderBy(x => x.M.Type switch { MateType.Mate => 0, MateType.Distance => 1, MateType.Flush => 2, _ => 3 }).First());
            foreach (var (m, ch) in links.ToList())
            {
                string child = ch!;
                var parentRef = (m.CompA == id ? m.RefA : m.RefB).World(poses[id]);
                var childRef = (m.CompA == id ? m.RefB : m.RefA).World(poses[child]);
                var n = parentRef.N / parentRef.N.Length;
                Vector3D dir;
                if (m.Type == MateType.Concentric)
                {
                    var cc = Center(Bounds(asm, asm.Comp(child)!)) - Center(Bounds(asm, asm.Comp(id)!));
                    double s = Vector3D.DotProduct(cc, n);
                    dir = Math.Abs(s) < 1e-9 ? n : n * Math.Sign(s);
                }
                else
                {
                    double s = Vector3D.DotProduct(childRef.P - parentRef.P, n);
                    // лице към лице: нормалата на лицето сочи към другия компонент
                    dir = m.Type == MateType.Mate || Math.Abs(s) < 1e-9 ? n : n * Math.Sign(s);
                }
                res[child] = res[id] + dir * step;
                done.Add(child);
                q.Enqueue(child);
            }
        }
        // компоненти без ограничения: навън от центъра на сглобката
        foreach (var c in asm.Components.Where(c => !done.Contains(c.Id)))
        {
            var d = Center(Bounds(asm, c)) - center;
            if (d.LengthSquared < 1e-12) d = new Vector3D(0, 0, 1);
            res[c.Id] = d / d.Length * step;
        }
        return res;
    }

    static Point3D Center(Rect3D b) => b.IsEmpty ? new Point3D() : new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);

    /// <summary>Детайлите с поне едно копие, в реда на позициите (1, 2, …).</summary>
    public static List<(int Pos, PartDef Part, int Qty)> Positions(Assembly asm)
    {
        var l = new List<(int, PartDef, int)>();
        int pos = 0;
        foreach (var p in asm.Parts)
        {
            int n = asm.CopiesOf(p);
            if (n > 0) l.Add((++pos, p, n));
        }
        // 0.43: възлите — след детайлите, един ред на възел („изпеченият“ детайл; Part.Node е възелът)
        foreach (var d in asm.SubAsms)
        {
            int n = asm.CopiesOf(d);
            if (n > 0) l.Add((++pos, d.Proxy(), n));
        }
        return l;
    }

    static BomItem Row(PartDef p, BomItem? old)
    {
        if (p.Node is AsmDef d)
            return new BomItem { Name = p.Name, Material = !string.IsNullOrWhiteSpace(old?.Material) ? old!.Material : "възел", Mass = Math.Round(SubAssembly.Mass(d), 3) };
        string mat = !string.IsNullOrWhiteSpace(p.Material) ? p.Material
            : !string.IsNullOrWhiteSpace(old?.Material) ? old!.Material
            : p.Solids.Count > 0 ? Materials.Name(p.Solids[0].Material) : "";
        double mass = p.Solids.Count > 0 ? Math.Round(MassCalc.Of(p).Mass, 3) : old?.Mass ?? 0;
        return new BomItem { Name = p.Name, Material = mat, Mass = mass };
    }

    /// <summary>
    /// Спецификация от сглобката: брой копия на всеки детайл. Съществуващите редове със
    /// същото наименование се обновяват (брой, позиция), материалът се пази; останалите остават след тях.
    /// </summary>
    public static List<BomItem> MergeBom(Assembly asm, IList<BomItem> existing)
    {
        var res = new List<BomItem>();
        var used = new HashSet<BomItem>();
        foreach (var (pos, p, n) in Positions(asm))
        {
            var old = existing.FirstOrDefault(b => !used.Contains(b) && b.Sub == 0 && b.Name == p.Name);
            if (old != null) used.Add(old);
            var row = Row(p, old);
            row.Pos = pos; row.Qty = n;
            res.Add(row);
            // под-спецификация на възела: детайлите му (брой в един възел), под реда на възела
            if (p.Node is AsmDef d)
                foreach (var (sp, ip, iq) in Positions(d.Inner))
                {
                    var oldSub = existing.FirstOrDefault(b => !used.Contains(b) && b.Sub > 0 && b.Name == ip.Name);
                    if (oldSub != null) used.Add(oldSub);
                    var sr = Row(ip, oldSub);
                    sr.Pos = pos; sr.Sub = sp; sr.Qty = iq;
                    res.Add(sr);
                }
        }
        int next = res.Count == 0 ? 0 : res.Max(r => r.Pos);
        // ръчните редове остават след тях (старите редове на под-спецификации — не: те се правят наново)
        foreach (var b in existing.Where(b => !used.Contains(b) && b.Sub == 0).OrderBy(b => b.Pos))
            res.Add(new BomItem { Pos = ++next, Name = b.Name, Qty = b.Qty, Material = b.Material, Mass = b.Mass });
        return res;
    }

    /// <summary>Разглобен изглед само на възела node: отместванията на вътрешните му компоненти (в рамката на възела).</summary>
    public static Dictionary<string, Vector3D> ExplodeNode(Assembly asm, AsmComponent node, double factor)
        => asm.SubOf(node) is AsmDef d ? Explode(d.Inner, factor) : new();

    /// <summary>Триъгълниците на видимите компоненти — за 2D изгледите (VIEWS).</summary>
    public static List<ViewGenerator.Tri> CollectTriangles(Assembly asm, IEnumerable<AsmComponent>? only = null)
    {
        var list = new List<ViewGenerator.Tri>();
        foreach (var c in (only ?? asm.Components).Where(c => c.Visible))
            foreach (var (a, b, cc) in WorldTriangles(asm, c))
            {
                var n = Vector3D.CrossProduct(b - a, cc - a);
                if (n.Length < 1e-14) continue;
                list.Add(new ViewGenerator.Tri { A = a, B = b, C = cc, N = n / n.Length });
            }
        return list;
    }

    /// <summary>
    /// Точките за балончетата в изгледа отпред (X, Z): за всеки детайл — центърът на видимата
    /// част на първото му копие (най-високата точка по оста на гледане е най-отпред).
    /// </summary>
    public static List<(int Pos, Point Target)> BalloonTargets(Assembly asm, IEnumerable<AsmComponent>? only = null)
    {
        var set = only?.ToHashSet();
        var res = new List<(int, Point)>();
        foreach (var (pos, p, _) in Positions(asm))
        {
            var c = asm.Components.FirstOrDefault(x => x.PartId == p.Id && x.Visible && (set == null || set.Contains(x)));
            if (c == null) continue;
            var b = Bounds(asm, c);
            if (b.IsEmpty) continue;
            res.Add((pos, new Point(b.X + b.SizeX / 2, b.Z + b.SizeZ / 2)));
        }
        return res;
    }

    /// <summary>
    /// Балончетата над изгледа: подредени по X, на разстояние поне 2.6 радиуса едно от друго,
    /// на ред над горния ръб на изгледа (bounds — в координатите на чертежа).
    /// </summary>
    public static List<BalloonEntity> PlaceBalloons(IList<(int Pos, Point Target)> targets, Rect viewBounds, double textHeight, string layer)
    {
        var res = new List<BalloonEntity>();
        double r = textHeight * 1.1 + textHeight * 0.5, y = viewBounds.Bottom + textHeight * 4 + r, lastX = double.NegativeInfinity;
        foreach (var (pos, t) in targets.OrderBy(x => x.Target.X))
        {
            double x = Math.Max(t.X, lastX + r * 2.6);
            lastX = x;
            res.Add(new BalloonEntity { Number = pos.ToString(), Target = t, Position = new Point(x, y), TextHeight = textHeight, Layer = layer });
        }
        return res;
    }
}
