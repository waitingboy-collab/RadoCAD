using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

public enum PushRegion
{
    [Description("Цялата стена")] Face,
    [Description("Правоъгълник от стената")] Rect,
    [Description("Кръг от стената")] Circle,
    [Description("Многоъгълник от стената")] Polygon,
}

public enum PushSurface
{
    [Description("Плоска стена")] Plane,
    [Description("Цилиндър (вал или отвор)")] Cylinder,
    [Description("Конус (конусен вал, зенкер)")] Cone,
}

/// <summary>Кръгъл конус (пресечен): ос през Center с посока Axis, радиус R0 при T0 и R1 при T1 (по оста).</summary>
public sealed record ConeInfo(Point3D Center, Vector3D Axis, double T0, double R0, double T1, double R1, bool IsHole)
{
    /// <summary>Радиусът при параметър t по оста.</summary>
    public double RadiusAt(double t) => R0 + (R1 - R0) * (t - T0) / (T1 - T0);

    /// <summary>С колко се сменя радиусът, когато стената се премести с d по нормалата си (навън = +).</summary>
    public double Shift(double d)
    {
        // образуващата в равнината (r, z) и нормалата ѝ навън от материала
        double er = R1 - R0, ez = T1 - T0, len = Math.Sqrt(er * er + ez * ez);
        double nr = ez / len;                       // r-компонентата на нормалата (за вал > 0)
        return (IsHole ? -d : d) / Math.Abs(nr);
    }

    /// <summary>Половината от ъгъла при върха (°).</summary>
    public double HalfAngle() => Math.Atan2(Math.Abs(R1 - R0), Math.Abs(T1 - T0)) * 180 / Math.PI;
}

/// <summary>Цилиндрична повърхност (цял вал или отвор): ос, радиус, обхват по оста, отвор ли е.</summary>
public sealed record CylinderInfo(Point3D Center, Vector3D Axis, double R, double T0, double T1, bool IsHole)
{
    /// <summary>Новият радиус при разстояние d по нормалата навън от материала.</summary>
    public double NewRadius(double d) => IsHole ? R - d : R + d;
}

/// <summary>Плоско лице на тяло: равнина (координатна система на стената) и контурите в 2D.</summary>
public sealed class FaceRegion
{
    /// <summary>Координатите на стената: x, y в равнината, z = нормалата навън.</summary>
    public Frame3D Frame;
    public List<Point> Outer = new();
    public List<List<Point>> Holes = new();
    /// <summary>Отместване на равнината спрямо търсената (0 = точно същата).</summary>
    public double Shift;

    public double Area() => Math.Abs(Geo.SignedArea(Outer)) - Holes.Sum(h => Math.Abs(Geo.SignedArea(h)));

    /// <summary>Контурите в координатите на детайла (за подсветка).</summary>
    public List<List<Point3D>> Loops3D(double z = 0)
        => Holes.Prepend(Outer).Select(l => l.Select(p => Frame.Transform(new Point3D(p.X, p.Y, z))).ToList()).ToList();
}

/// <summary>
/// Издърпване/натискане на плоско лице (PUSH): цялата стена или правоъгълник от нея
/// се екструдира по нормалата. Положително разстояние = навън (добавя материал),
/// отрицателно = навътре (изрязва). Лицето се намира наново при всяко преизчисляване
/// по точка и нормала; ако по-ранна операция го е преместила по нормалата, се взема
/// най-близкото успоредно лице през същата точка.
/// </summary>
public class PushPullFeature : ToolFeature
{
    [DisplayName("Разстояние (мм; + навън, − навътре)")] public double Distance { get; set; } = 10;
    [DisplayName("Повърхност")] public PushSurface Surface { get; set; } = PushSurface.Plane;
    [DisplayName("Област (плоска стена)")] public PushRegion Region { get; set; } = PushRegion.Face;
    [DisplayName("Наклон на стените (°; + стеснява)")] public double Draft { get; set; }
    [DisplayName("Правоъгълник: X1 (по стената)")] public double X1 { get; set; }
    [DisplayName("Правоъгълник: Y1")] public double Y1 { get; set; }
    [DisplayName("Правоъгълник: X2")] public double X2 { get; set; }
    [DisplayName("Правоъгълник: Y2")] public double Y2 { get; set; }
    [DisplayName("Кръг: център X (по стената)")] public double CX { get; set; }
    [DisplayName("Кръг: център Y")] public double CY { get; set; }
    [DisplayName("Кръг: радиус")] public double CR { get; set; }
    /// <summary>Върховете на многоъгълника (в координатите на стената).</summary>
    [Browsable(false)] public List<Point> Pts { get; set; } = new();
    /// <summary>Точка върху лицето и нормалата му навън (в координатите на детайла).</summary>
    [Browsable(false)] public Point3D P { get; set; }
    [Browsable(false)] public Vector3D N { get; set; } = new(0, 0, 1);

    [JsonIgnore, Browsable(false)] public override bool IsCut => Distance < 0;
    public override string Kind() => Distance < 0 ? "Натискане" : "Издърпване";
    public override string Icon() => Distance < 0 ? "⇓" : "⇑";
    public override string Summary()
    {
        string d = (Distance < 0 ? "−" : "+") + F(Math.Abs(Distance)) + " мм";
        if (Surface == PushSurface.Cylinder) return d + " по радиуса (цилиндър)";
        if (Surface == PushSurface.Cone) return d + " по нормалата (конус)";
        string part = Region switch
        {
            PushRegion.Rect => $", част {F(Math.Abs(X2 - X1))}×{F(Math.Abs(Y2 - Y1))}",
            PushRegion.Circle => $", кръг Ø{F(2 * CR)}",
            PushRegion.Polygon => $", многоъгълник ({Pts.Count} върха)",
            _ => "",
        };
        return d + part + (Math.Abs(Draft) > 1e-9 ? $", наклон {F(Draft)}°" : "");
    }

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        if (Math.Abs(Distance) < 1e-9) throw new InvalidOperationException("Разстоянието е 0.");
        if (ctx.Body.Count == 0) throw new InvalidOperationException("Няма тяло, чиято стена да се издърпа.");
        if (Surface == PushSurface.Cylinder)
        {
            var (cyl, err) = PushPull.FindCylinder(ctx.Body, P, N);
            if (cyl == null) throw new InvalidOperationException(err ?? "Цилиндърът не е намерен.");
            return new ToolBody { Polys = PushPull.CylinderTool(cyl, Distance) };
        }
        if (Surface == PushSurface.Cone)
        {
            var (cone, err) = PushPull.FindCone(ctx.Body, P, N);
            if (cone == null) throw new InvalidOperationException(err ?? "Конусът не е намерен.");
            return new ToolBody { Polys = PushPull.ConeTool(cone, Distance) };
        }
        var face = PushPull.FindFace(ctx.Body, P, N)
                   ?? throw new InvalidOperationException("Стената не е намерена (детайлът е променен преди тази операция?) — изтрийте операцията и я направете отново.");
        return new ToolBody { Polys = PushPull.Tool(face, Distance, RegionLoop(), Draft) };
    }

    /// <summary>Частта от стената (правоъгълник или кръг) в координатите на стената; null = цялата стена.</summary>
    public List<Point>? RegionLoop() => Region switch
    {
        PushRegion.Rect => PushPull.RectLoop(new Rect(new Point(X1, Y1), new Point(X2, Y2))),
        PushRegion.Circle => CR > 0 ? Geo.CirclePoints(new Point(CX, CY), CR, 64) : throw new InvalidOperationException("Радиусът на кръга трябва да е положителен."),
        PushRegion.Polygon => PushPull.CheckPolygon(Pts) is string e ? throw new InvalidOperationException(e) : Pts,
        _ => null,
    };
}

/// <summary>Геометрията на PUSH — без WPF (тестове на Linux).</summary>
public static class PushPull
{
    const double PlaneTol = 1e-4;

    /// <summary>Координатите на стена с нормала n през точка p: началото е проекцията на началото на детайла,
    /// x и y — както при скица върху стена (за хоризонтална стена x, y на стената = X, Y на детайла).</summary>
    public static Frame3D FaceFrame(Point3D p, Vector3D n)
    {
        n.Normalize();
        var o = (Point3D)(n * Vector3D.DotProduct((Vector3D)p, n));
        return SketchFeature.OnFace(o, n).Frame();
    }

    /// <summary>
    /// Плоското лице на тялото през точка p с нормала n (навън). Ако в равнината през p няма такова лице,
    /// се търси най-близкото успоредно лице, което съдържа проекцията на p.
    /// </summary>
    public static FaceRegion? FindFace(List<Csg.Poly> body, Point3D p, Vector3D n)
    {
        if (n.LengthSquared < 1e-18) return null;
        n.Normalize();
        double w0 = Vector3D.DotProduct((Vector3D)p, n);
        // равнините с тази нормала, по отместване
        var groups = new List<(double W, List<Csg.Poly> Polys)>();
        foreach (var poly in body)
        {
            if (Vector3D.DotProduct(poly.Plane.Normal, n) < 0.99999) continue;
            double w = poly.Plane.W;
            var g = groups.FindIndex(x => Math.Abs(x.W - w) < PlaneTol);
            if (g < 0) groups.Add((w, new List<Csg.Poly> { poly }));
            else groups[g].Polys.Add(poly);
        }
        foreach (var (w, polys) in groups.OrderBy(g => Math.Abs(g.W - w0)))
        {
            var q = p + n * (w - w0);
            var frame = FaceFrame(q, n);
            var inv = frame.Inverse();
            var loops = BoundaryLoops(polys.Select(x => x.V.Select(v => { var l = inv.Transform(v.P); return new Point(l.X, l.Y); }).ToList()).ToList());
            var l2 = inv.Transform(q);
            var region = Pick(loops, new Point(l2.X, l2.Y));
            if (region == null) continue;
            return new FaceRegion { Frame = frame, Outer = region.Value.Outer, Holes = region.Value.Holes, Shift = w - w0 };
        }
        return null;
    }

    /// <summary>
    /// Контурите на обединението на съседни изпъкнали многоъгълници (CCW): ръбовете, които нямат
    /// обратен двойник. Т-съединенията от CSG се разделят по върховете, които лежат върху ръба.
    /// </summary>
    public static List<List<Point>> BoundaryLoops(List<List<Point>> polys)
    {
        double size = 1;
        foreach (var pl in polys) foreach (var p in pl) size = Math.Max(size, Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
        double q = size * 1e-8 + 1e-9, tol = size * 1e-7 + 1e-8;
        var weld = new Dictionary<(long, long), int>();
        var pts = new List<Point>();
        int Id(Point p)
        {
            var k = ((long)Math.Round(p.X / q / 64), (long)Math.Round(p.Y / q / 64));
            if (weld.TryGetValue(k, out int id)) return id;
            // съседните клетки (закръгляне на границата)
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (weld.TryGetValue((k.Item1 + dx, k.Item2 + dy), out id) && (pts[id] - p).Length < q * 64) return id;
            id = pts.Count; pts.Add(p); weld[k] = id;
            return id;
        }
        var edges = new List<(int A, int B)>();
        foreach (var pl in polys)
        {
            if (pl.Count < 3) continue;
            var ids = pl.Select(Id).ToList();
            if (Geo.SignedArea(pl) < 0) ids.Reverse();
            for (int i = 0; i < ids.Count; i++)
            {
                int a = ids[i], b = ids[(i + 1) % ids.Count];
                if (a != b) edges.Add((a, b));
            }
        }
        // разделяне по Т-съединенията
        var split = new List<(int A, int B)>();
        foreach (var (a, b) in edges)
        {
            var pa = pts[a]; var d = pts[b] - pa; double len2 = d.LengthSquared;
            if (len2 < 1e-24) continue;
            var on = new List<(double T, int Id)>();
            for (int k = 0; k < pts.Count; k++)
            {
                if (k == a || k == b) continue;
                var r = pts[k] - pa;
                double t = (r * d) / len2;
                if (t <= 1e-9 || t >= 1 - 1e-9) continue;
                if (Math.Abs(Geo.Cross(d, r)) / Math.Sqrt(len2) > tol) continue;
                on.Add((t, k));
            }
            if (on.Count == 0) { split.Add((a, b)); continue; }
            on.Sort((x, y) => x.T.CompareTo(y.T));
            int prev = a;
            foreach (var (_, k) in on) { split.Add((prev, k)); prev = k; }
            split.Add((prev, b));
        }
        // ръбовете без обратен двойник
        var count = new Dictionary<(int, int), int>();
        foreach (var e in split) count[e] = count.TryGetValue(e, out int c) ? c + 1 : 1;
        var outgoing = new Dictionary<int, List<int>>();
        foreach (var ((a, b), c) in count)
        {
            int net = c - (count.TryGetValue((b, a), out int r) ? r : 0);
            for (int i = 0; i < net; i++)
                (outgoing.TryGetValue(a, out var l) ? l : outgoing[a] = new()).Add(b);
        }
        var loops = new List<List<Point>>();
        foreach (int start in outgoing.Keys.ToList())
        {
            while (outgoing.TryGetValue(start, out var l0) && l0.Count > 0)
            {
                var loop = new List<int> { start };
                int cur = start, guard = 0;
                while (guard++ < 100000)
                {
                    var outs = outgoing[cur];
                    if (outs.Count == 0) break;
                    int next = outs[^1]; outs.RemoveAt(outs.Count - 1);
                    if (next == start) break;
                    loop.Add(next);
                    cur = next;
                    if (!outgoing.ContainsKey(cur)) break;
                }
                var simple = Simplify(loop.Select(i => pts[i]).ToList(), tol);
                if (simple.Count >= 3 && Math.Abs(Geo.SignedArea(simple)) > tol * tol) loops.Add(simple);
            }
        }
        return loops;
    }

    /// <summary>Маха върховете, които лежат на права между съседите си.</summary>
    static List<Point> Simplify(List<Point> l, double tol)
    {
        bool changed = true;
        while (changed && l.Count > 3)
        {
            changed = false;
            for (int i = 0; i < l.Count && l.Count > 3; i++)
            {
                var a = l[(i + l.Count - 1) % l.Count]; var b = l[i]; var c = l[(i + 1) % l.Count];
                var d = c - a;
                bool dup = (b - a).Length < tol || (c - b).Length < tol;
                bool line = d.Length > tol && Math.Abs(Geo.Cross(d, b - a)) / d.Length < tol && (b - a) * d > 0 && (c - b) * d > 0;
                if (dup || line) { l.RemoveAt(i); changed = true; i--; }
            }
        }
        return l;
    }

    /// <summary>Областта (външен контур + отворите му), която съдържа точката.</summary>
    public static (List<Point> Outer, List<List<Point>> Holes)? Pick(List<List<Point>> loops, Point p)
    {
        var outers = loops.Where(l => Geo.SignedArea(l) > 0).OrderBy(l => Geo.SignedArea(l)).ToList();
        var holes = loops.Where(l => Geo.SignedArea(l) < 0).ToList();
        foreach (var o in outers)
        {
            if (!Geo.PointInPolygon(p, o) && !OnBoundary(p, o)) continue;
            // отворите на този контур: в него, но не в по-малък външен контур, който е вътре в него
            var inner = outers.Where(x => x != o && Geo.SignedArea(x) < Geo.SignedArea(o) && Geo.PointInPolygon(x[0], o)).ToList();
            var hs = holes.Where(h => Geo.PointInPolygon(Mid(h), o) && !inner.Any(x => Geo.PointInPolygon(Mid(h), x))).ToList();
            if (hs.Any(h => Geo.PointInPolygon(p, h))) continue;
            return (o, hs);
        }
        return null;
    }

    static Point Mid(List<Point> l) => Geo.Mid(l[0], l[1]);

    static bool OnBoundary(Point p, List<Point> l)
    {
        for (int i = 0; i < l.Count; i++)
            if (Geo.DistToSegment(p, l[i], l[(i + 1) % l.Count]) < 1e-6) return true;
        return false;
    }

    public static List<Point> RectLoop(Rect r) => new() { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };

    /// <summary>
    /// Тялото-инструмент: призма от лицето (или от част от него — правоъгълник/кръг) по нормалата.
    /// draftDeg ≠ 0: стените на частта (или на цялото лице) са наклонени — далечният край е отместен
    /// навътре с |distance|·tan(наклон) (отрицателен наклон = разширява).
    /// </summary>
    public static List<Csg.Poly> Tool(FaceRegion face, double distance, List<Point>? part = null, double draftDeg = 0)
    {
        if (Math.Abs(draftDeg) >= 60) throw new InvalidOperationException("Наклонът трябва да е между −60° и 60°.");
        // изрязването започва малко извън стената, за да не остават тънки „кожи“
        double z0 = distance > 0 ? 0 : distance, z1 = distance > 0 ? distance : 0.01;
        double far = Math.Abs(distance) * Math.Tan(draftDeg * Math.PI / 180);
        // отместването на края z0 и на края z1 (далечният край е при z = distance)
        // при джоба горният край е на 0.01 над стената — наклонът продължава там леко навън, за да е точен при стената
        double tan = Math.Tan(draftDeg * Math.PI / 180);
        double in0 = distance > 0 ? 0 : far, in1 = distance > 0 ? far : -0.01 * tan;
        bool draft = Math.Abs(far) > 1e-9;
        if (part == null)
            return draft ? Tapered(face.Frame, face.Outer, face.Holes, z0, z1, in0, in1) : Prism(face.Frame, face.Outer, face.Holes, z0, z1);
        if (part.Count < 3 || Math.Abs(Geo.SignedArea(part)) < 1e-9) throw new InvalidOperationException("Частта от стената е с нулев размер.");
        var prism = Prism(face.Frame, face.Outer, face.Holes, z0, z1);
        var piece = draft ? Tapered(face.Frame, part, new(), z0, z1, in0, in1) : Prism(face.Frame, part, new(), z0, z1);
        List<Csg.Poly> res = null!;
        Csg.RunWithBigStack(() => res = Csg.Intersect(prism, piece));
        if (res.Count == 0) throw new InvalidOperationException("Частта е извън стената.");
        return res;
    }

    static List<Csg.Poly> Prism(Frame3D frame, List<Point> outer, List<List<Point>> holes, double z0, double z1)
    {
        var ex = new ExtrudeSolid { Outline = outer, Holes = holes, Height = z1 - z0 };
        return PolyUtil.FromMesh(ex.BuildMesh(), frame.Compose(Frame3D.Translation(new Vector3D(0, 0, z0))));
    }

    /// <summary>Контур, отместен с наклона (за предварителния изглед): външният навътре, отворите навън. null = обърнат.</summary>
    public static List<Point>? DraftLoop(List<Point> loop, bool hole, double inset)
    {
        if (Math.Abs(inset) < 1e-12) return loop;
        var l = new List<Point>(loop);
        if (Geo.SignedArea(l) > 0 == hole) l.Reverse();
        var r = PolyUtil.Inset(l, inset);
        if (r == null || r.Count != l.Count) return null;
        for (int i = 0; i < l.Count; i++)
        {
            int j = (i + 1) % l.Count;
            if ((l[j] - l[i]) * (r[j] - r[i]) <= 1e-9) return null;
        }
        return r;
    }

    /// <summary>Призма с наклонени стени: контурите при z0 са отместени навътре с in0, при z1 — с in1.</summary>
    public static List<Csg.Poly> Tapered(Frame3D frame, List<Point> outer, List<List<Point>> holes, double z0, double z1, double in0, double in1)
    {
        List<Point> Orient(List<Point> l, bool ccw) { var r = new List<Point>(l); if (Geo.SignedArea(r) > 0 != ccw) r.Reverse(); return r; }
        const string tooBig = "Наклонът е твърде голям за тази стена и височина — намалете го.";
        List<Point> Off(List<Point> l, double d)
        {
            if (Math.Abs(d) < 1e-12) return l;
            var r = PolyUtil.Inset(l, d) ?? throw new InvalidOperationException(tooBig);
            // всеки отместен ръб трябва да запази посоката си — иначе контурът се е обърнал
            if (r.Count != l.Count) throw new InvalidOperationException(tooBig);
            for (int i = 0; i < l.Count; i++)
            {
                int j = (i + 1) % l.Count;
                if ((l[j] - l[i]) * (r[j] - r[i]) <= 1e-9) throw new InvalidOperationException(tooBig);
            }
            return r;
        }
        var loops = holes.Select(h => Orient(h, false)).Prepend(Orient(outer, true)).ToList();
        var lo = loops.Select(l => Off(l, in0)).ToList();
        var hi = loops.Select(l => Off(l, in1)).ToList();
        var res = new List<Csg.Poly>();
        void Tri(Point3D a, Point3D b, Point3D c)
        {
            a = frame.Transform(a); b = frame.Transform(b); c = frame.Transform(c);
            if (Csg.Plane.From(a, b, c) is not Csg.Plane pl) return;
            res.Add(new Csg.Poly(new List<Csg.Vtx> { new(a, pl.Normal), new(b, pl.Normal), new(c, pl.Normal) }, pl));
        }
        Point3D P3(Point p, double z) => new(p.X, p.Y, z);
        double zl = Math.Min(z0, z1), zh = Math.Max(z0, z1);
        var low = z0 <= z1 ? lo : hi; var high = z0 <= z1 ? hi : lo;
        foreach (var t in Triangulator.Triangulate(low[0], low.Skip(1).ToList())) Tri(P3(t[0], zl), P3(t[2], zl), P3(t[1], zl));  // дъно — надолу
        foreach (var t in Triangulator.Triangulate(high[0], high.Skip(1).ToList())) Tri(P3(t[0], zh), P3(t[1], zh), P3(t[2], zh));
        for (int k = 0; k < loops.Count; k++)
        {
            var a = low[k]; var b = high[k];
            for (int i = 0; i < a.Count; i++)
            {
                int j = (i + 1) % a.Count;
                Tri(P3(a[i], zl), P3(a[j], zl), P3(b[j], zh));
                Tri(P3(a[i], zl), P3(b[j], zh), P3(b[i], zh));
            }
        }
        return res;
    }

    // ───────────── Цилиндър (вал или отвор) ─────────────

    /// <summary>
    /// Цялата цилиндрична повърхност през точка p (нормала n навън от материала): ос, радиус и обхват по оста.
    /// (null, причина), ако там няма цял цилиндър — плоска стена, сфера, част от цилиндър (закръгление).
    /// </summary>
    public static (CylinderInfo? Cyl, string? Error) FindCylinder(List<Csg.Poly> body, Point3D p, Vector3D n)
    {
        n.Normalize();
        var g = PartGeometry.FromTriangles(PolyUtil.Tris(body));
        int best = -1; double bd = double.MaxValue;
        double tol = g.Size * 1e-3 + 0.05;
        for (int t = 0; t < g.Count; t++)
        {
            if (Vector3D.DotProduct(g.N[t], n) < 0.8) continue;
            double d = Math.Abs(Vector3D.DotProduct(g.N[t], p - g.A[t]));
            if (d > tol || d >= bd) continue;
            if (!InTriangle(p - g.N[t] * Vector3D.DotProduct(g.N[t], p - g.A[t]), g.A[t], g.B[t], g.C[t], tol)) continue;
            bd = d; best = t;
        }
        if (best < 0) return (null, "Повърхността не е намерена (детайлът е променен преди тази операция?).");
        return CylinderAt(g, best, p, n);
    }

    /// <summary>Цял цилиндър през триъгълника best на g (p — точка върху него, n — нормалата навън).</summary>
    public static (CylinderInfo? Cyl, string? Error) CylinderAt(PartGeometry g, int best, Point3D p, Vector3D n)
    {
        n.Normalize();
        if (IsPlanar(g, best)) return (null, "Стената е плоска.");
        var ax = g.Axis(best, p);
        if (ax == null || ax.Radius <= 0) return (null, "Извитата повърхност не е цял цилиндър (напр. закръгление или сфера) — издърпването работи за цял вал или отвор.");
        var axis = ax.N; axis.Normalize();
        var radial = p - ax.P; radial -= axis * Vector3D.DotProduct(radial, axis);
        if (Math.Abs(radial.Length - ax.Radius) > ax.Radius * 0.05 + 0.05 || Math.Abs(Vector3D.DotProduct(n, axis)) > 0.2)
            return (null, "Извитата повърхност не е цял цилиндър (напр. закръгление или сфера) — издърпването работи за цял вал или отвор.");
        var region = g.SmoothRegion(best);
        // обхват по оста и покритие по ъгъла (цял цилиндър, не закръгление)
        var u = Frame3D.AnyPerpendicular(axis); var w = Vector3D.CrossProduct(axis, u);
        double t0 = double.MaxValue, t1 = double.MinValue;
        var angles = new List<double>();
        foreach (int t in region)
            foreach (var v in new[] { g.A[t], g.B[t], g.C[t] })
            {
                var r = v - ax.P;
                double z = Vector3D.DotProduct(r, axis);
                t0 = Math.Min(t0, z); t1 = Math.Max(t1, z);
                angles.Add(Math.Atan2(Vector3D.DotProduct(r, w), Vector3D.DotProduct(r, u)));
            }
        angles.Sort();
        double gap = angles.Count == 0 ? 2 * Math.PI : angles[0] + 2 * Math.PI - angles[^1];
        for (int i = 1; i < angles.Count; i++) gap = Math.Max(gap, angles[i] - angles[i - 1]);
        if (gap > 40 * Math.PI / 180)
            return (null, "Това е само част от цилиндър (напр. закръгление) — издърпването работи за цял вал или отвор.");
        if (t1 - t0 < 1e-6) return (null, "Цилиндърът е с нулева височина.");
        bool hole = Vector3D.DotProduct(radial, n) < 0;
        return (new CylinderInfo(ax.P, axis, ax.Radius, t0, t1, hole), null);
    }

    static bool InTriangle(Point3D q, Point3D a, Point3D b, Point3D c, double tol)
    {
        var n = Vector3D.CrossProduct(b - a, c - a);
        double area = n.Length;
        if (area < 1e-18) return false;
        n /= area;
        double e = tol * 0.5;
        foreach (var (x, y) in new[] { (a, b), (b, c), (c, a) })
        {
            var edge = y - x; double len = edge.Length;
            if (len < 1e-12) continue;
            if (Vector3D.DotProduct(Vector3D.CrossProduct(edge, q - x), n) / len < -e) return false;
        }
        return true;
    }

    /// <summary>
    /// Инструментът за цилиндър: d &gt; 0 добавя материал (валът става по-дебел, отворът — по-тесен),
    /// d &lt; 0 изрязва (валът става по-тънък, отворът — по-широк).
    /// </summary>
    // ───────────── Многоъгълник ─────────────

    /// <summary>null = многоъгълникът става за част от стената, иначе причината.</summary>
    public static string? CheckPolygon(IList<Point> pts)
    {
        if (pts.Count < 3) return "Многоъгълникът трябва да има поне 3 върха.";
        int n = pts.Count;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                if (j == i + 1 || (i == 0 && j == n - 1)) continue;   // съседни страни
                if (SegCross(pts[i], pts[(i + 1) % n], pts[j], pts[(j + 1) % n])) return "Страните на многоъгълника се пресичат — щракнете върховете по реда на контура.";
            }
        if (Math.Abs(Geo.SignedArea(pts.ToList())) < 0.01) return "Многоъгълникът е с нулева площ.";
        return null;
    }

    static bool SegCross(Point a, Point b, Point c, Point d)
    {
        static double Cr(Point o, Point p, Point q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        double d1 = Cr(c, d, a), d2 = Cr(c, d, b), d3 = Cr(a, b, c), d4 = Cr(a, b, d);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    // ───────────── Конус ─────────────

    /// <summary>Цял кръгъл конус (вал или отвор) през точка p с нормала n; иначе (null, причина).</summary>
    public static (ConeInfo? Cone, string? Error) FindCone(List<Csg.Poly> body, Point3D p, Vector3D n)
    {
        n.Normalize();
        var g = PartGeometry.FromTriangles(PolyUtil.Tris(body));
        int best = -1; double bd = double.MaxValue;
        double tol = g.Size * 1e-3 + 0.05;
        for (int t = 0; t < g.Count; t++)
        {
            if (Vector3D.DotProduct(g.N[t], n) < 0.8) continue;
            double d = Math.Abs(Vector3D.DotProduct(g.N[t], p - g.A[t]));
            if (d > tol || d >= bd) continue;
            if (!InTriangle(p - g.N[t] * Vector3D.DotProduct(g.N[t], p - g.A[t]), g.A[t], g.B[t], g.C[t], tol)) continue;
            bd = d; best = t;
        }
        if (best < 0) return (null, "Повърхността не е намерена (детайлът е променен преди тази операция?).");
        return ConeAt(g, best, n);
    }

    const string NotCone = "Извитата повърхност не е цял цилиндър или конус (напр. закръгление или сфера) — издърпването работи за цял вал, отвор или конус.";

    /// <summary>Цял конус през триъгълника best: оста — от нормалите (лежат на окръжност върху единичната сфера),
    /// точката на оста — от проекциите на нормалите, радиусът — линейна функция по оста.</summary>
    public static (ConeInfo? Cone, string? Error) ConeAt(PartGeometry g, int best, Vector3D n)
    {
        n.Normalize();
        if (IsPlanar(g, best)) return (null, "Стената е плоска.");
        var region = g.SmoothRegion(best);
        if (region.Count < 6) return (null, NotCone);
        // 1) оста: равнината, в която лежат краищата на нормалите
        double wsum = 0; var m = new Vector3D();
        var ws = new List<(Vector3D N, Point3D C, double W)>();
        foreach (int t in region)
        {
            double w = Vector3D.CrossProduct(g.B[t] - g.A[t], g.C[t] - g.A[t]).Length / 2;
            if (w < 1e-12) continue;
            ws.Add((g.N[t], g.Centroid(t), w));
            m += g.N[t] * w; wsum += w;
        }
        if (wsum < 1e-12) return (null, NotCone);
        m /= wsum;
        var cov = new double[3, 3];
        foreach (var (nn, _, w) in ws)
        {
            var d = nn - m;
            double[] v = { d.X, d.Y, d.Z };
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) cov[i, j] += w * v[i] * v[j];
        }
        var (vals, vecs) = PartGeometry.Eigen3(cov);
        if (vals[1] < 1e-6 * wsum) return (null, NotCone);          // нормалите не обикалят оста
        var axis = vecs[0]; axis.Normalize();
        if (Vector3D.DotProduct(axis, m) < 0) axis = -axis;
        // 2) точка на оста: в равнината ⊥ оста всички нормали минават през нея
        var u = Frame3D.AnyPerpendicular(axis); var wv = Vector3D.CrossProduct(axis, u);
        double a11 = 0, a12 = 0, a22 = 0, b1 = 0, b2 = 0;
        foreach (var (nn, c, w) in ws)
        {
            double dx = Vector3D.DotProduct(nn, u), dy = Vector3D.DotProduct(nn, wv), l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-6) continue;
            dx /= l; dy /= l;
            double px = Vector3D.DotProduct((Vector3D)c, u), py = Vector3D.DotProduct((Vector3D)c, wv);
            double m11 = 1 - dx * dx, m12 = -dx * dy, m22 = 1 - dy * dy;
            a11 += w * m11; a12 += w * m12; a22 += w * m22;
            b1 += w * (m11 * px + m12 * py); b2 += w * (m12 * px + m22 * py);
        }
        double det = a11 * a22 - a12 * a12;
        if (Math.Abs(det) < 1e-12) return (null, NotCone);
        double X = (b1 * a22 - b2 * a12) / det, Y = (a11 * b2 - a12 * b1) / det;
        var center = new Point3D(0, 0, 0) + u * X + wv * Y;
        // 3) радиус по оста: r = r0 + k·z
        var zs = new List<(double Z, double R)>();
        var angles = new List<double>();
        foreach (int t in region)
            foreach (var v in new[] { g.A[t], g.B[t], g.C[t] })
            {
                var r = v - center;
                double z = Vector3D.DotProduct(r, axis);
                var perp = r - axis * z;
                zs.Add((z, perp.Length));
                angles.Add(Math.Atan2(Vector3D.DotProduct(perp, wv), Vector3D.DotProduct(perp, u)));
            }
        double sz = 0, sr = 0, szz = 0, szr = 0; int cnt = zs.Count;
        foreach (var (z, r) in zs) { sz += z; sr += r; szz += z * z; szr += z * r; }
        double den = cnt * szz - sz * sz;
        if (Math.Abs(den) < 1e-12) return (null, NotCone);
        double k = (cnt * szr - sz * sr) / den, r0 = (sr - k * sz) / cnt;
        double rms = Math.Sqrt(zs.Sum(q => (q.R - (r0 + k * q.Z)) * (q.R - (r0 + k * q.Z))) / cnt);
        double t0 = zs.Min(q => q.Z), t1 = zs.Max(q => q.Z);
        double rmax = Math.Max(r0 + k * t0, r0 + k * t1);
        if (Math.Abs(k) < 0.02) return (null, NotCone);                         // почти цилиндър
        if (rms > rmax * 0.02 + 0.02 || t1 - t0 < 1e-6) return (null, NotCone);
        angles.Sort();
        double gap = angles[0] + 2 * Math.PI - angles[^1];
        for (int i = 1; i < angles.Count; i++) gap = Math.Max(gap, angles[i] - angles[i - 1]);
        if (gap > 40 * Math.PI / 180) return (null, "Това е само част от конус — издърпването работи за цял конус (вал, отвор, зенкер).");
        double R0 = r0 + k * t0, R1 = r0 + k * t1;
        if (Math.Min(R0, R1) < -0.05) return (null, NotCone);
        // отвор: нормалата на щракнатата стена гледа към оста
        var pc = g.Centroid(best) - center; pc -= axis * Vector3D.DotProduct(pc, axis);
        bool hole = Vector3D.DotProduct(pc, n) < 0;
        return (new ConeInfo(center, axis, t0, Math.Max(0, R0), t1, Math.Max(0, R1), hole), null);
    }

    /// <summary>Тяло за конуса: стената се мести с d по нормалата (навън = +), конусът остава успореден.</summary>
    public static List<Csg.Poly> ConeTool(ConeInfo c, double d, int seg = 96)
    {
        double s = c.Shift(d);
        double n0 = c.R0 + s, n1 = c.R1 + s;
        if (Math.Min(n0, n1) < -1e-9 || Math.Max(n0, n1) <= 0.05)
            throw new InvalidOperationException(c.IsHole ? "Отворът би се затворил — намалете разстоянието." : "Конусът би изчезнал — намалете разстоянието.");
        double rmax = Math.Max(c.R0, c.R1);
        double inside = Math.Max(0.3, rmax * 0.03), margin = Math.Max(1, rmax * 0.05), e = 0.01;
        double Old(double t) => c.RadiusAt(t);
        double New(double t) => Math.Max(0, c.RadiusAt(t) + s);
        double a = c.T0, b = c.T1;
        List<Point> prof;
        bool cut = c.IsHole ? s > 0 : s < 0;
        if (cut)
        {
            a -= e; b += e;
            prof = c.IsHole
                ? new() { new(0, a), new(New(a), a), new(New(b), b), new(0, b) }
                : new() { new(New(a), a), new(Old(a) + margin, a), new(Old(b) + margin, b), new(New(b), b) };
        }
        else
        {
            prof = c.IsHole
                ? new() { new(New(a), a), new(Old(a) + inside, a), new(Old(b) + inside, b), new(New(b), b) }
                : new() { new(Math.Max(0, Old(a) - inside), a), new(New(a), a), new(New(b), b), new(Math.Max(0, Old(b) - inside), b) };
        }
        var u = Frame3D.AnyPerpendicular(c.Axis);
        var frame = PolyUtil.Basis(u, Vector3D.CrossProduct(c.Axis, u), c.Axis, c.Center);
        return PolyUtil.FromMesh(new RevolveSolid { Profile = prof, Segments = seg }.BuildMesh(), frame);
    }

    public static List<Csg.Poly> CylinderTool(CylinderInfo c, double d, int seg = 96)
    {
        double R = c.R, nr = c.NewRadius(d);
        if (nr <= 0.05) throw new InvalidOperationException(c.IsHole ? "Отворът би се затворил изцяло — намалете разстоянието." : "Валът би изчезнал — намалете разстоянието.");
        double inside = Math.Max(0.3, R * 0.03);  // застъпване с материала (многоъгълниците са вписани)
        double rin, rout, t0 = c.T0, t1 = c.T1;
        if (d > 0) { rin = c.IsHole ? nr : R - inside; rout = c.IsHole ? R + inside : nr; }
        else { rin = c.IsHole ? 0 : nr; rout = c.IsHole ? nr : R + Math.Max(1, R * 0.05); t0 -= 0.01; t1 += 0.01; }
        var x = Frame3D.AnyPerpendicular(c.Axis);
        var frame = PolyUtil.Basis(x, Vector3D.CrossProduct(c.Axis, x), c.Axis, c.Center + c.Axis * t0);
        var holes = rin > 1e-9 ? new List<List<Point>> { Geo.CirclePoints(new Point(0, 0), rin, seg) } : new();
        return Prism(frame, Geo.CirclePoints(new Point(0, 0), rout, seg), holes, 0, t1 - t0);
    }

    /// <summary>
    /// Нивата за привличане по нормалата: разстоянията (със знак) от стената до върховете на тялото
    /// (горни ръбове, стъпала, дъна на джобове), без 0. Всяко ниво — с един представителен връх.
    /// </summary>
    public static List<(double T, Point3D V)> Levels(List<Csg.Poly> body, Point3D p, Vector3D n, int max = 400)
    {
        n.Normalize();
        var map = new SortedDictionary<long, (double T, Point3D V)>();
        foreach (var poly in body)
            foreach (var v in poly.V)
            {
                double t = Vector3D.DotProduct(v.P - p, n);
                if (Math.Abs(t) < 1e-4) continue;
                long k = (long)Math.Round(t * 1000);
                if (!map.ContainsKey(k)) map[k] = (Math.Round(t, 4), v.P);
                if (map.Count >= max) return map.Values.ToList();
            }
        return map.Values.ToList();
    }

    /// <summary>
    /// Разстояние, въведено с клавиатурата по време на влаченето: число без знак = в посоката на мишката
    /// (навън, ако още няма движение), „−число“ = навътре, „+число“ = навън. Приема запетая и знака „−“.
    /// null = не е число (тогава е обикновена команда).
    /// </summary>
    public static double? ParseDistance(string s, double current)
    {
        var t = s.Trim().Replace(" ", "").Replace('−', '-').Replace(',', '.');
        if (t.Length == 0) return null;
        int sign = t[0] == '-' ? -1 : t[0] == '+' ? 1 : current < 0 ? -1 : 1;
        if (!Geo.TryNum(t.TrimStart('+', '-'), out var v) || double.IsNaN(v) || double.IsInfinity(v)) return null;
        return sign * Math.Abs(v);
    }

    /// <summary>Привличане на разстоянието: към ниво в допуска tol, иначе закръглено до стъпката.</summary>
    public static (double D, int Level) Snap(double d, IList<(double T, Point3D V)> levels, double tol, double step = 0.5)
    {
        int best = -1; double bd = tol;
        for (int i = 0; i < levels.Count; i++)
        {
            double e = Math.Abs(levels[i].T - d);
            if (e <= bd) { bd = e; best = i; }
        }
        if (best >= 0) return (levels[best].T, best);
        return (step > 0 ? Math.Round(d / step) * step : d, -1);
    }

    /// <summary>
    /// Параметърът t на точката от правата o + t·d, най-близка до лъча (ro, rd) — разстоянието при влачене.
    /// null, ако лъчът е почти успореден на правата (гледа се точно по нормалата).
    /// </summary>
    public static double? AxisParam(Point3D o, Vector3D d, Point3D ro, Vector3D rd)
    {
        d.Normalize(); rd.Normalize();
        double b = Vector3D.DotProduct(d, rd);
        double den = 1 - b * b;
        if (den < 1e-6) return null;
        var w = o - ro;
        double dd = Vector3D.DotProduct(d, w), e = Vector3D.DotProduct(rd, w);
        return (b * e - dd) / den;
    }

    /// <summary>Пресичане на лъч с равнина (точка или null).</summary>
    public static Point3D? RayPlane(Point3D ro, Vector3D rd, Point3D p, Vector3D n)
    {
        double den = Vector3D.DotProduct(rd, n);
        if (Math.Abs(den) < 1e-9) return null;
        double t = Vector3D.DotProduct(p - ro, n) / den;
        return t < 0 ? null : ro + rd * t;
    }

    /// <summary>
    /// Плоско ли е лицето около триъгълника (по PartGeometry): гладката област около него
    /// има само една нормала. Цилиндър, сфера, закръгление → false.
    /// </summary>
    public static bool IsPlanar(PartGeometry g, int tri)
    {
        if (tri < 0 || tri >= g.Count) return false;
        var n = g.N[tri];
        return g.SmoothRegion(tri).All(t => Vector3D.DotProduct(g.N[t], n) > 0.9999);
    }
}
