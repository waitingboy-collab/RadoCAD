using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Козметична резба: начало на оста, посока навътре, голям и малък диаметър, дължина.</summary>
public readonly record struct CosmeticThread(Point3D Start, Vector3D Dir, double Major, double Minor, double Length, bool External = false)
{
    public CosmeticThread Transform(Frame3D f) => new(f.Transform(Start), f.Rotate(Dir), Major, Minor, Length, External);
}

/// <summary>Тяло-инструмент на операция (добавя се или се изважда от детайла).</summary>
public sealed class ToolBody
{
    public List<Csg.Poly> Polys = new();
    public List<CosmeticThread> Threads = new();

    public ToolBody Transform(Frame3D f) => new()
    {
        Polys = PolyUtil.Transform(Polys, f),
        Threads = Threads.Select(t => t.Transform(f)).ToList(),
    };
}

/// <summary>Състояние по време на преизчисляване на детайла.</summary>
public sealed class FeatureContext
{
    public List<Csg.Poly> Body = new();
    public List<CosmeticThread> Threads = new();
    public readonly FeaturePart Part;
    public readonly int Index;

    public FeatureContext(FeaturePart part, int index) { Part = part; Index = index; }

    public T Find<T>(string id, string what) where T : Feature
    {
        var f = Part.Features.FirstOrDefault(x => x.Id == id);
        if (f == null) throw new InvalidOperationException($"{what} липсва (изтрита ли е?).");
        if (f is not T t) throw new InvalidOperationException($"{what} е от неподходящ вид.");
        if (Part.Features.IndexOf(f) >= Index) throw new InvalidOperationException($"{what} трябва да е преди тази операция.");
        return t;
    }

    public void Apply(ToolBody tool, bool cut)
    {
        if (tool.Polys.Count == 0) throw new InvalidOperationException("Инструментът е празен (няма затворен контур?).");
        if (cut)
        {
            if (Body.Count == 0) throw new InvalidOperationException("Няма тяло, от което да се изрязва.");
            var r = Csg.Subtract(Body, tool.Polys);
            if (r.Count == 0) throw new InvalidOperationException("Изрязването премахва цялото тяло.");
            Body = r;
        }
        else Body = Body.Count == 0 ? new List<Csg.Poly>(tool.Polys) : Csg.Union(Body, tool.Polys);
        Threads.AddRange(tool.Threads);
    }

    /// <summary>Разстояние от o по d до най-далечния връх на тялото + запас (за „през всичко“).</summary>
    public double Through(Point3D o, Vector3D d) => PolyUtil.Reach(Body, o, d) + 1;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(BaseFeature), "base")]
[JsonDerivedType(typeof(SketchFeature), "sketch")]
[JsonDerivedType(typeof(ExtrudeFeature), "extrude")]
[JsonDerivedType(typeof(RevolveFeature), "revolve")]
[JsonDerivedType(typeof(HoleFeature), "hole")]
[JsonDerivedType(typeof(LinearPatternFeature), "lpattern")]
[JsonDerivedType(typeof(CircularPatternFeature), "cpattern")]
[JsonDerivedType(typeof(MirrorFeature), "mirror")]
[JsonDerivedType(typeof(FilletFeature), "fillet")]
[JsonDerivedType(typeof(ChamferFeature), "chamfer")]
[JsonDerivedType(typeof(SweepFeature), "sweep")]
[JsonDerivedType(typeof(LoftFeature), "loft")]
[JsonDerivedType(typeof(ShellFeature), "shell")]
[JsonDerivedType(typeof(PushPullFeature), "pushpull")]
[JsonDerivedType(typeof(BoxTemplate), "tbox")]
[JsonDerivedType(typeof(BracketTemplate), "tbracket")]
[JsonDerivedType(typeof(FlangeTemplate), "tflange")]
[JsonDerivedType(typeof(ProfileTemplate), "tprofile")]
[JsonDerivedType(typeof(LidTemplate), "tlid")]
[JsonDerivedType(typeof(ShaftTemplate), "tshaft")]
[JsonDerivedType(typeof(BushingTemplate), "tbush")]
[JsonDerivedType(typeof(GearTemplate), "tgear")]
[JsonDerivedType(typeof(RingDieTemplate), "tringdie")]
[JsonDerivedType(typeof(FlatDieTemplate), "tflatdie")]
[JsonDerivedType(typeof(ImportedDieTemplate), "tdxfdie")]
[JsonDerivedType(typeof(RackTemplate), "track")]
[JsonDerivedType(typeof(InternalGearTemplate), "tintgear")]
[JsonDerivedType(typeof(CarrierTemplate), "tcarrier")]
[JsonDerivedType(typeof(WormTemplate), "tworm")]
[JsonDerivedType(typeof(RibTemplate), "trib")]
[JsonDerivedType(typeof(CorpusTemplate), "tcorpus")]
[JsonDerivedType(typeof(ThreadFeature), "thread")]
[JsonDerivedType(typeof(RibFeature), "rib")]
[JsonDerivedType(typeof(BendFeature), "bend")]
[JsonDerivedType(typeof(SheetFeature), "sheet")]
public abstract class Feature
{
    [Browsable(false)] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    [DisplayName("Име")] public string Name { get; set; } = "";
    [DisplayName("Изключена")] public bool Suppressed { get; set; }
    /// <summary>Грешка от последното преизчисляване (null = наред).</summary>
    [JsonIgnore, Browsable(false)] public string? Error { get; set; }

    public abstract string Kind();
    public abstract string Icon();
    public virtual string Summary() => "";
    public abstract void Apply(FeatureContext ctx);

    protected static string F(double v) => Geo.F(v);
}

/// <summary>Операция с тяло-инструмент: може да се повтаря (масив) и огледално копира.</summary>
public abstract class ToolFeature : Feature
{
    [JsonIgnore, Browsable(false)] public abstract bool IsCut { get; }
    public abstract ToolBody BuildTool(FeatureContext ctx);
    public override void Apply(FeatureContext ctx) => ctx.Apply(BuildTool(ctx), IsCut);
}

/// <summary>Начално тяло (кутия, цилиндър, екструзия от 2D…), превърнато в детайл с история.</summary>
public class BaseFeature : ToolFeature
{
    [Browsable(false)] public Solid3D? Solid { get; set; }
    public override bool IsCut => false;
    public override string Kind() => "Основа";
    public override string Icon() => "■";
    public override string Summary() => Solid?.Kind() ?? "";
    public override ToolBody BuildTool(FeatureContext ctx)
    {
        if (Solid == null) throw new InvalidOperationException("Липсва основното тяло.");
        return new ToolBody { Polys = PolyUtil.FromSolid(Solid, Frame3D.Identity) };
    }
}

public enum SketchPlaneKind
{
    [Description("XY (хоризонтална)")] XY,
    [Description("XZ (фронтална)")] XZ,
    [Description("YZ (странична)")] YZ,
    [Description("Стена на детайла")] Face,
}

/// <summary>Скица: 2D обекти върху работна равнина или стена.</summary>
public class SketchFeature : Feature
{
    [DisplayName("Равнина")] public SketchPlaneKind Plane { get; set; }
    [DisplayName("Отместване (мм)")] public double Offset { get; set; }
    /// <summary>За стена: точка, нормала навън и посока X на скицата.</summary>
    [Browsable(false)] public Point3D Origin { get; set; }
    [Browsable(false)] public Vector3D Normal { get; set; } = new(0, 0, 1);
    [Browsable(false)] public Vector3D XDir { get; set; } = new(1, 0, 0);
    [Browsable(false)] public List<Entity2D> Entities { get; set; } = new();

    public override string Kind() => "Скица";
    public override string Icon() => "✏";
    public override string Summary()
    {
        string pl = Plane == SketchPlaneKind.Face ? "стена" : Plane.ToString();
        return Offset != 0 ? $"{pl}, отм. {F(Offset)}" : pl;
    }
    public override void Apply(FeatureContext ctx) { }

    /// <summary>Работна равнина през точка o с нормала n; посоките на скицата се избират „естествено“.</summary>
    public static (Vector3D X, Vector3D Y) AxesFor(Vector3D n)
    {
        n.Normalize();
        Vector3D x, y;
        if (Math.Abs(n.Z) < 0.9)
        {
            y = new Vector3D(0, 0, 1) - n * n.Z; y.Normalize();
            x = Vector3D.CrossProduct(y, n);
        }
        else
        {
            x = new Vector3D(1, 0, 0) - n * n.X; x.Normalize();
            y = Vector3D.CrossProduct(n, x);
        }
        return (x, y);
    }

    public static SketchFeature OnFace(Point3D p, Vector3D n)
    {
        n.Normalize();
        var (x, _) = AxesFor(n);
        return new SketchFeature { Plane = SketchPlaneKind.Face, Origin = p, Normal = n, XDir = x };
    }

    /// <summary>Преобразуване от 2D координатите на скицата (x, y, 0) към координатите на детайла.</summary>
    public Frame3D Frame()
    {
        switch (Plane)
        {
            case SketchPlaneKind.XY: return PolyUtil.Basis(new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new Point3D(0, 0, Offset));
            case SketchPlaneKind.XZ: return PolyUtil.Basis(new(1, 0, 0), new(0, 0, 1), new(0, -1, 0), new Point3D(0, Offset, 0));
            case SketchPlaneKind.YZ: return PolyUtil.Basis(new(0, 1, 0), new(0, 0, 1), new(1, 0, 0), new Point3D(Offset, 0, 0));
            default:
                var n = Normal; n.Normalize();
                var x = XDir - n * Vector3D.DotProduct(XDir, n);
                if (x.LengthSquared < 1e-12) x = AxesFor(n).X;
                x.Normalize();
                return PolyUtil.Basis(x, Vector3D.CrossProduct(n, x), n, Origin + n * Offset);
        }
    }

    public Vector3D PlaneNormal() { var f = Frame(); return f.Rotate(new Vector3D(0, 0, 1)); }

    IEnumerable<Entity2D> Profile() => Entities.Leaves().Where(e => e.Layer != "Оси" && e.Layer != SketchRefLayer);

    public const string SketchRefLayer = "Справка";

    /// <summary>Затворените контури на скицата (линиите и дъгите, които се допират, се свързват).</summary>
    public List<List<Point>> Loops()
    {
        var loops = new List<List<Point>>();
        var rest = new List<Entity2D>();
        foreach (var e in Profile())
        {
            if (e is ArcEntity a && a.Sweep() >= 359.999) loops.Add(Geo.CirclePoints(a.Center, a.Radius));
            else if (e.Outline() is { Count: >= 3 } o) loops.Add(o);
            else rest.Add(e);
        }
        var j = Join2D.Join(rest);
        loops.AddRange(j.Created.Where(p => p.Closed && p.Points.Count >= 3).Select(p => p.Points));
        return loops.Where(l => Math.Abs(Geo.SignedArea(l)) > 1e-9).ToList();
    }

    /// <summary>Отворените вериги (път за SWEEP).</summary>
    public List<List<Point>> Paths()
    {
        var rest = Profile().Where(e => e.Outline() == null && !(e is ArcEntity a && a.Sweep() >= 359.999)).ToList();
        var j = Join2D.Join(rest);
        var res = j.Created.Where(p => !p.Closed).Select(p => p.Points).ToList();
        foreach (var e in rest.Except(j.Consumed))
            switch (e)
            {
                case LineEntity l when Geo.Dist(l.P1, l.P2) > 1e-9: res.Add(new() { l.P1, l.P2 }); break;
                case ArcEntity a: res.Add(a.ToPoints()); break;
                case PolylineEntity p when !p.Closed && p.Points.Count >= 2: res.Add(new(p.Points)); break;
            }
        return res;
    }

    /// <summary>Области: външен контур с отворите в него (вложеност по четност).</summary>
    public List<(List<Point> Outer, List<List<Point>> Holes)> Regions()
    {
        var loops = Loops().OrderByDescending(l => Math.Abs(Geo.SignedArea(l))).ToList();
        int n = loops.Count;
        var parent = new int[n];
        var depth = new int[n];
        for (int i = 0; i < n; i++)
        {
            parent[i] = -1;
            for (int k = i - 1; k >= 0; k--)
                if (Geo.PointInPolygon(loops[i][0], loops[k])) { parent[i] = k; break; }
            depth[i] = parent[i] < 0 ? 0 : depth[parent[i]] + 1;
        }
        var res = new List<(List<Point>, List<List<Point>>)>();
        var map = new Dictionary<int, int>();
        for (int i = 0; i < n; i++)
            if (depth[i] % 2 == 0) { map[i] = res.Count; res.Add((loops[i], new())); }
        for (int i = 0; i < n; i++)
            if (depth[i] % 2 == 1 && map.TryGetValue(parent[i], out int r)) res[r].Item2.Add(loops[i]);
        return res;
    }

    /// <summary>Ос за завъртане: линия на слой „Оси“ (или null).</summary>
    public (Point A, Vector U)? AxisLine()
    {
        var l = Entities.Leaves().OfType<LineEntity>().FirstOrDefault(e => e.Layer == "Оси" && Geo.Dist(e.P1, e.P2) > 1e-9);
        if (l == null) return null;
        return (l.P1, Geo.Unit(l.P2 - l.P1));
    }

    /// <summary>Призма от областите на скицата между z0 и z1 по нормалата на равнината.</summary>
    public List<Csg.Poly> Prism(double z0, double z1, double inset = 0)
    {
        if (z1 < z0) (z0, z1) = (z1, z0);
        var regions = Regions();
        if (regions.Count == 0) throw new InvalidOperationException("Скицата няма затворен контур.");
        var frame = Frame();
        var res = new List<Csg.Poly>();
        foreach (var (outer, holes) in regions)
        {
            var o = Ccw(outer, true);
            var hs = holes.Select(h => Ccw(h, false)).ToList();
            if (inset > 0)
            {
                o = PolyUtil.Inset(o, inset) ?? throw new InvalidOperationException("Дебелината е твърде голяма за контура.");
                hs = hs.Select(h => PolyUtil.Inset(h, inset) ?? throw new InvalidOperationException("Дебелината е твърде голяма за отвора.")).ToList();
            }
            var ex = new ExtrudeSolid { Outline = o, Holes = hs, Height = z1 - z0 };
            res.AddRange(PolyUtil.FromMesh(ex.BuildMesh(), frame.Compose(Frame3D.Translation(new Vector3D(0, 0, z0)))));
        }
        return res;
    }

    static List<Point> Ccw(List<Point> l, bool ccw)
    {
        var r = new List<Point>(l);
        if (Geo.SignedArea(r) > 0 != ccw) r.Reverse();
        return r;
    }

    /// <summary>Точки за лъчи (върхове на контурите + среди) в координатите на детайла.</summary>
    public List<Point3D> SamplePoints()
    {
        var f = Frame();
        var res = new List<Point3D>();
        foreach (var (outer, holes) in Regions())
        {
            int step = Math.Max(1, outer.Count / 24);
            for (int i = 0; i < outer.Count; i += step)
            {
                // малко навътре от контура, за да не уцелим ръб
                var c = outer.Aggregate(new Vector(), (s, p) => s + (Vector)p) / outer.Count;
                var p = outer[i] + ((Point)c - outer[i]) * 0.02;
                if (holes.All(h => !Geo.PointInPolygon(p, h))) res.Add(f.Transform(new Point3D(p.X, p.Y, 0)));
            }
            var cc = outer.Aggregate(new Vector(), (s, p) => s + (Vector)p) / outer.Count;
            if (Geo.PointInPolygon((Point)cc, outer) && holes.All(h => !Geo.PointInPolygon((Point)cc, h)))
                res.Add(f.Transform(new Point3D(cc.X, cc.Y, 0)));
        }
        return res;
    }
}

public enum ExtrudeEnd
{
    [Description("На дълбочина")] Depth,
    [Description("До следващата стена")] ToNext,
    [Description("През всичко")] ThroughAll,
}

public enum ExtrudeSide
{
    [Description("Напред")] Forward,
    [Description("Обратно")] Reverse,
    [Description("В двете посоки")] Both,
}

/// <summary>Екструдиране на скица (добавяне или изрязване).</summary>
public class ExtrudeFeature : ToolFeature
{
    [Browsable(false)] public string SketchId { get; set; } = "";
    [DisplayName("Изрязване")] public bool Cut { get; set; }
    [DisplayName("Край")] public ExtrudeEnd End { get; set; }
    [DisplayName("Посока")] public ExtrudeSide Side { get; set; }
    [DisplayName("Дълбочина (мм)")] public double Depth { get; set; } = 10;
    [DisplayName("Дълбочина обратно (мм)")] public double Depth2 { get; set; } = 10;

    public override bool IsCut => Cut;
    public override string Kind() => Cut ? "Изрязване" : "Екструзия";
    public override string Icon() => Cut ? "⬇" : "⬆";
    public override string Summary() => End switch
    {
        ExtrudeEnd.ThroughAll => "през всичко",
        ExtrudeEnd.ToNext => "до следващата стена",
        _ => Side == ExtrudeSide.Both ? $"{F(Depth)} + {F(Depth2)} мм" : $"{F(Depth)} мм",
    } + (Side == ExtrudeSide.Reverse ? ", обратно" : "");

    /// <summary>Интервалът по нормалата на скицата [z0, z1], който заема инструментът.</summary>
    public (double Z0, double Z1) Span(FeatureContext ctx, SketchFeature sk)
    {
        var n = sk.PlaneNormal();
        double sign = (Cut ? -1 : 1) * (Side == ExtrudeSide.Reverse ? -1 : 1);
        var d = n * sign;
        var o = sk.Frame().Transform(new Point3D());
        double a, b; // по посоката d: от −a до b
        switch (End)
        {
            case ExtrudeEnd.ThroughAll:
                if (ctx.Body.Count == 0) throw new InvalidOperationException("„През всичко“ изисква вече съществуващо тяло.");
                b = ctx.Through(o, d);
                a = Side == ExtrudeSide.Both ? ctx.Through(o, -d) : 0;
                break;
            case ExtrudeEnd.ToNext:
                if (ctx.Body.Count == 0) throw new InvalidOperationException("„До следващата стена“ изисква вече съществуващо тяло.");
                b = NextHit(ctx, sk, d) ?? throw new InvalidOperationException("Няма следваща стена в посоката на екструдирането.");
                a = Side == ExtrudeSide.Both ? NextHit(ctx, sk, -d) ?? 0 : 0;
                break;
            default:
                if (Depth <= 0) throw new InvalidOperationException("Дълбочината трябва да е положителна.");
                b = Depth;
                a = Side == ExtrudeSide.Both ? Math.Max(0, Depth2) : 0;
                break;
        }
        // изрязването започва малко извън равнината, за да не остават тънки „кожи“
        if (Cut && a == 0) a = 0.01;
        return sign > 0 ? (-a, b) : (-b, a);
    }

    double? NextHit(FeatureContext ctx, SketchFeature sk, Vector3D d)
    {
        var hits = new List<double>();
        foreach (var p in sk.SamplePoints())
        {
            var h = PolyUtil.RayHits(ctx.Body, p, d, 1e-3);
            if (h.Count > 0) hits.Add(h[0]);
        }
        if (hits.Count == 0) return null;
        return Cut ? hits.Max() + 0.01 : hits.Min();
    }

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        var sk = ctx.Find<SketchFeature>(SketchId, "Скицата");
        var (z0, z1) = Span(ctx, sk);
        return new ToolBody { Polys = sk.Prism(z0, z1) };
    }
}

/// <summary>Завъртане на скица около ос (добавяне или изрязване).</summary>
public class RevolveFeature : ToolFeature
{
    [Browsable(false)] public string SketchId { get; set; } = "";
    [DisplayName("Изрязване")] public bool Cut { get; set; }
    [DisplayName("Ъгъл°")] public double Angle { get; set; } = 360;
    [DisplayName("Обратна посока")] public bool Reverse { get; set; }
    [DisplayName("Сегменти")] public int Segments { get; set; } = 64;

    public override bool IsCut => Cut;
    public override string Kind() => Cut ? "Изрязване със завъртане" : "Завъртане";
    public override string Icon() => "⟳";
    public override string Summary() => $"{F(Angle)}°";

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        var sk = ctx.Find<SketchFeature>(SketchId, "Скицата");
        var (a, u) = sk.AxisLine() ?? (new Point(0, 0), new Vector(0, 1));
        if (Reverse) u = -u;
        var regions = sk.Regions();
        if (regions.Count == 0) throw new InvalidOperationException("Скицата няма затворен профил.");
        var all = regions.SelectMany(r => r.Holes.Prepend(r.Outer)).SelectMany(l => l).ToList();
        var cr = all.Select(p => Geo.Cross(u, p - a)).ToList();
        if (cr.Min() < -1e-6 && cr.Max() > 1e-6) throw new InvalidOperationException("Профилът пресича оста на завъртане.");
        double side = cr.Max() > 1e-6 ? 1 : -1;
        var w = new Vector(-u.Y, u.X) * side; // към профила

        var f = sk.Frame();
        var z3 = f.Rotate(new Vector3D(u.X, u.Y, 0));
        var x3 = f.Rotate(new Vector3D(w.X, w.Y, 0));
        var frame = PolyUtil.Basis(x3, Vector3D.CrossProduct(z3, x3), z3, f.Transform(new Point3D(a.X, a.Y, 0)));

        List<Csg.Poly> Rev(List<Point> loop)
        {
            var prof = loop.Select(p => new Point(Math.Abs(Geo.Cross(u, p - a)), (p - a) * u)).ToList();
            var rs = new RevolveSolid { Profile = prof, Angle = Math.Clamp(Angle, 1, 360), Segments = Math.Clamp(Segments, 8, 512) };
            return PolyUtil.FromMesh(rs.BuildMesh(), frame);
        }

        var res = new List<Csg.Poly>();
        foreach (var (outer, holes) in regions)
        {
            var body = Rev(outer);
            foreach (var h in holes) body = Csg.Subtract(body, Rev(h));
            res = res.Count == 0 ? body : Csg.Union(res, body);
        }
        return new ToolBody { Polys = res };
    }
}

public enum HoleType
{
    [Description("Прост")] Simple,
    [Description("Със зенкер за глава (цилиндричен)")] Counterbore,
    [Description("Със зенкер (конус 90°)")] Countersink,
    [Description("С резба (козметична)")] Tapped,
}

public enum MetricSize { M3, M4, M5, M6, M8, M10, M12, M14, M16, M18, M20, M22, M24 }

/// <summary>Размери на отворите по ISO: d, стъпка P, отвор за болт (ISO 273, средна точност),
/// цилиндричен зенкер за винт с вътрешен шестостен (ISO 4762) и конусен зенкер 90° (ISO 10642).</summary>
public static class HoleTable
{
    public readonly record struct Row(double D, double Pitch, double Clearance, double CbD, double CbDepth, double CsD);

    static readonly Dictionary<MetricSize, Row> rows = new()
    {
        [MetricSize.M3] = new(3, 0.5, 3.4, 6.5, 3.3, 6.72),
        [MetricSize.M4] = new(4, 0.7, 4.5, 8, 4.4, 8.96),
        [MetricSize.M5] = new(5, 0.8, 5.5, 10, 5.4, 11.2),
        [MetricSize.M6] = new(6, 1, 6.6, 11, 6.4, 13.44),
        [MetricSize.M8] = new(8, 1.25, 9, 15, 8.6, 17.92),
        [MetricSize.M10] = new(10, 1.5, 11, 18, 10.6, 22.4),
        [MetricSize.M12] = new(12, 1.75, 13.5, 20, 12.6, 26.88),
        [MetricSize.M14] = new(14, 2, 15.5, 24, 14.6, 30.8),
        [MetricSize.M16] = new(16, 2, 17.5, 26, 16.6, 33.6),
        [MetricSize.M18] = new(18, 2.5, 20, 30, 18.6, 36),
        [MetricSize.M20] = new(20, 2.5, 22, 33, 20.6, 40.32),
        [MetricSize.M22] = new(22, 2.5, 24, 36, 22.6, 44),
        [MetricSize.M24] = new(24, 3, 26, 40, 24.8, 48),
    };

    public static Row Get(MetricSize s) => rows[s];
    /// <summary>Свредло за резба: d − P, закръглено до 0.1 (M8 → 6.8, M12 → 10.2).</summary>
    public static double TapDrill(MetricSize s) => Math.Round(rows[s].D - rows[s].Pitch, 1, MidpointRounding.ToEven);
}

/// <summary>Точка на отвор върху стена: център и нормала навън.</summary>
public class HoleSpot
{
    public Point3D P { get; set; }
    public Vector3D N { get; set; } = new(0, 0, 1);
}

/// <summary>Отвор(и) по ISO, поставени с щракване върху стена.</summary>
public class HoleFeature : ToolFeature
{
    [DisplayName("Вид")] public HoleType Type { get; set; } = HoleType.Simple;
    [DisplayName("Размер")] public MetricSize Size { get; set; } = MetricSize.M8;
    [DisplayName("През всичко")] public bool ThroughAll { get; set; } = true;
    [DisplayName("Дълбочина (мм, ако не е през всичко)")] public double Depth { get; set; } = 20;
    [DisplayName("Диаметър (0 = по стандарта)")] public double Diameter { get; set; }
    [DisplayName("Дължина на резбата (0 = цялата)")] public double ThreadLength { get; set; }
    [DisplayName("Сегменти")] public int Segments { get; set; } = 48;
    [Browsable(false)] public List<HoleSpot> Spots { get; set; } = new();

    /// <summary>Центровете като текст „x,y,z; x,y,z“ (за точна редакция в „Свойства“).</summary>
    [JsonIgnore, DisplayName("Центрове x,y,z; x,y,z …")]
    public string SpotsText
    {
        get => string.Join("; ", Spots.Select(s => $"{F(s.P.X)},{F(s.P.Y)},{F(s.P.Z)}"));
        set
        {
            var n = Spots.Count > 0 ? Spots[0].N : new Vector3D(0, 0, 1);
            var list = new List<HoleSpot>();
            foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var c = part.Split(',', StringSplitOptions.TrimEntries);
                if (c.Length != 3 || !Geo.TryNum(c[0], out var x) || !Geo.TryNum(c[1], out var y) || !Geo.TryNum(c[2], out var z)) return;
                var old = Spots.Count > list.Count ? Spots[list.Count].N : n;
                list.Add(new HoleSpot { P = new Point3D(x, y, z), N = old });
            }
            if (list.Count > 0) Spots = list;
        }
    }

    public override bool IsCut => true;
    public override string Kind() => "Отвор";
    public override string Icon() => "◎";
    public override string Summary()
    {
        string t = Type switch
        {
            HoleType.Counterbore => "зенк.",
            HoleType.Countersink => "конус",
            HoleType.Tapped => "резба",
            _ => "Ø" + F(DrillD()),
        };
        return $"{Size} {t} ×{Spots.Count}" + (ThroughAll ? ", през" : $", {F(Depth)} мм");
    }

    public double DrillD()
    {
        if (Diameter > 0) return Diameter;
        return Type == HoleType.Tapped ? HoleTable.TapDrill(Size) : HoleTable.Get(Size).Clearance;
    }

    /// <summary>Профил (r, z) на отвора; z расте навътре в материала от стената.</summary>
    public List<Point> Profile(double length)
    {
        var row = HoleTable.Get(Size);
        double r = DrillD() / 2, e = 0.01;
        double tip = ThroughAll ? 0 : r / Math.Tan(59 * Math.PI / 180); // връх 118°
        var p = new List<Point> { new(0, -e) };
        switch (Type)
        {
            case HoleType.Counterbore:
                double rc = Math.Max(row.CbD / 2, r + 0.1), hc = Math.Min(row.CbDepth, length - 0.1);
                p.Add(new(rc, -e)); p.Add(new(rc, hc)); p.Add(new(r, hc));
                break;
            case HoleType.Countersink:
                double rs = Math.Max(row.CsD / 2, r + 0.1);
                p.Add(new(rs + e, -e)); p.Add(new(r, rs - r));
                break;
            default:
                p.Add(new(r, -e));
                break;
        }
        p.Add(new(r, length));
        p.Add(new(0, length + tip));
        return p;
    }

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        if (Spots.Count == 0) throw new InvalidOperationException("Няма поставени отвори.");
        if (!ThroughAll && Depth <= 0) throw new InvalidOperationException("Дълбочината трябва да е положителна.");
        var tb = new ToolBody();
        var row = HoleTable.Get(Size);
        foreach (var s in Spots)
        {
            var n = s.N; n.Normalize();
            var z = -n;
            double len = ThroughAll ? Math.Max(1, ctx.Through(s.P, z)) : Depth;
            if (Type == HoleType.Counterbore && row.CbDepth >= len) throw new InvalidOperationException("Зенкерът е по-дълбок от отвора.");
            var x = Frame3D.AnyPerpendicular(z);
            var frame = PolyUtil.Basis(x, Vector3D.CrossProduct(z, x), z, s.P);
            var rs = new RevolveSolid { Profile = Profile(len), Angle = 360, Segments = Math.Clamp(Segments, 8, 256) };
            tb.Polys.AddRange(PolyUtil.FromMesh(rs.BuildMesh(), frame));
            if (Type == HoleType.Tapped)
            {
                double tl = ThreadLength > 0 ? Math.Min(ThreadLength, len) : len;
                tb.Threads.Add(new CosmeticThread(s.P, z, row.D, DrillD(), tl));
            }
        }
        return tb;
    }
}

public enum Axis3 { X, Y, Z }

/// <summary>Повторение на операции (масив).</summary>
public abstract class PatternFeature : Feature
{
    [Browsable(false)] public List<string> TargetIds { get; set; } = new();

    protected abstract IEnumerable<Frame3D> Copies();

    /// <summary>Преместванията на копията (без оригинала).</summary>
    public IEnumerable<Frame3D> Frames() => Copies();

    public override void Apply(FeatureContext ctx)
    {
        if (TargetIds.Count == 0) throw new InvalidOperationException("Не е избрана операция за повторение.");
        foreach (var id in TargetIds)
        {
            var f = ctx.Find<Feature>(id, "Повтаряната операция");
            if (f is not ToolFeature t) throw new InvalidOperationException($"„{f.Name}“ ({f.Kind()}) не може да се повтаря.");
            if (t.Suppressed) continue;
            var tool = t.BuildTool(ctx);
            foreach (var fr in Copies()) ctx.Apply(tool.Transform(fr), t.IsCut);
        }
    }

    protected static Vector3D Dir(Axis3 a) => a switch { Axis3.X => new(1, 0, 0), Axis3.Y => new(0, 1, 0), _ => new(0, 0, 1) };
}

public class LinearPatternFeature : PatternFeature
{
    [DisplayName("Посока 1")] public Axis3 Dir1 { get; set; } = Axis3.X;
    [DisplayName("Брой 1")] public int Count1 { get; set; } = 2;
    [DisplayName("Стъпка 1 (мм, със знак)")] public double Spacing1 { get; set; } = 20;
    [DisplayName("Посока 2")] public Axis3 Dir2 { get; set; } = Axis3.Y;
    [DisplayName("Брой 2")] public int Count2 { get; set; } = 1;
    [DisplayName("Стъпка 2 (мм, със знак)")] public double Spacing2 { get; set; } = 20;

    public override string Kind() => "Правоъгълен масив";
    public override string Icon() => "▦";
    public override string Summary() => Count2 > 1 ? $"{Count1}×{Count2}" : $"{Count1} по {Dir1}";

    protected override IEnumerable<Frame3D> Copies()
    {
        int c1 = Math.Clamp(Count1, 1, 200), c2 = Math.Clamp(Count2, 1, 200);
        for (int i = 0; i < c1; i++)
            for (int j = 0; j < c2; j++)
                if (i != 0 || j != 0)
                    yield return Frame3D.Translation(Dir(Dir1) * (Spacing1 * i) + Dir(Dir2) * (Spacing2 * j));
    }
}

public class CircularPatternFeature : PatternFeature
{
    [DisplayName("Ос")] public Axis3 Axis { get; set; } = Axis3.Z;
    [DisplayName("Център X")] public double CX { get; set; }
    [DisplayName("Център Y")] public double CY { get; set; }
    [DisplayName("Център Z")] public double CZ { get; set; }
    [DisplayName("Брой")] public int Count { get; set; } = 4;
    [DisplayName("Общ ъгъл° (360 = равномерно)")] public double Angle { get; set; } = 360;

    public override string Kind() => "Кръгов масив";
    public override string Icon() => "✺";
    public override string Summary() => $"{Count} около {Axis}";

    protected override IEnumerable<Frame3D> Copies()
    {
        int n = Math.Clamp(Count, 1, 360);
        double step = Math.Abs(Math.Abs(Angle) - 360) < 1e-9 ? 360.0 / n : Angle / Math.Max(1, n - 1);
        for (int i = 1; i < n; i++)
            yield return Frame3D.AxisAngleAt(new Point3D(CX, CY, CZ), Dir(Axis), step * i * Math.PI / 180);
    }
}

public enum MirrorPlane
{
    [Description("YZ (X = отместване)")] YZ,
    [Description("XZ (Y = отместване)")] XZ,
    [Description("XY (Z = отместване)")] XY,
}

/// <summary>Огледално копие на операции.</summary>
public class MirrorFeature : PatternFeature
{
    [DisplayName("Равнина")] public MirrorPlane Plane { get; set; } = MirrorPlane.YZ;
    [DisplayName("Отместване (мм)")] public double Offset { get; set; }

    public override string Kind() => "Огледало";
    public override string Icon() => "⇋";
    public override string Summary() => $"{Plane}" + (Offset != 0 ? $" @ {F(Offset)}" : "");

    public Frame3D Matrix() => Plane switch
    {
        MirrorPlane.YZ => PolyUtil.Mirror(new Point3D(Offset, 0, 0), new Vector3D(1, 0, 0)),
        MirrorPlane.XZ => PolyUtil.Mirror(new Point3D(0, Offset, 0), new Vector3D(0, 1, 0)),
        _ => PolyUtil.Mirror(new Point3D(0, 0, Offset), new Vector3D(0, 0, 1)),
    };

    protected override IEnumerable<Frame3D> Copies() { yield return Matrix(); }
}

/// <summary>Резултат от преизчисляването на детайла.</summary>
public sealed class FeatureResult
{
    public string Key = "";
    public List<Csg.Poly> Body = new();
    public List<CosmeticThread> Threads = new();
    public string?[] Errors = Array.Empty<string?>();
}

/// <summary>Кеш на междинните резултати по верижен ключ (префикс на историята).</summary>
public static class FeatureCache
{
    const int Capacity = 256;
    static readonly object gate = new();
    static readonly Dictionary<string, LinkedListNode<FeatureResult>> map = new();
    static readonly LinkedList<FeatureResult> lru = new();

    /// <summary>Брой изчислени операции (за тестовете на бързината).</summary>
    public static int Evaluations { get; internal set; }

    public static bool TryGet(string key, out FeatureResult r)
    {
        lock (gate)
        {
            if (map.TryGetValue(key, out var node))
            {
                lru.Remove(node); lru.AddFirst(node);
                r = node.Value;
                return true;
            }
        }
        r = null!;
        return false;
    }

    public static void Put(FeatureResult r)
    {
        lock (gate)
        {
            if (map.ContainsKey(r.Key)) return;
            map[r.Key] = lru.AddFirst(r);
            while (map.Count > Capacity) { map.Remove(lru.Last!.Value.Key); lru.RemoveLast(); }
        }
    }

    public static void Clear() { lock (gate) { map.Clear(); lru.Clear(); } }
}

/// <summary>
/// Детайл, пазен като последователност от операции (скица → екструзия, отвор, масив…).
/// Всяка операция може да се редактира, изключи или изтрие; детайлът се преизчислява
/// от първата променена операция нататък (по-ранните резултати са в кеша).
/// </summary>
public class FeaturePart : Solid3D
{
    [Browsable(false)] public List<Feature> Features { get; set; } = new();

    public override string Kind() => "Детайл с история";

    public override string GeometryKey() => "feat|" + Evaluate().Key;

    protected override void Build(MeshBuilder mb)
    {
        foreach (var p in Evaluate().Body)
        {
            if (p.V.Count < 3) continue;
            var ids = p.V.Select(v => mb.V(v.P, v.N.LengthSquared > 1e-18 ? v.N : p.Plane.Normal)).ToList();
            for (int i = 1; i + 1 < ids.Count; i++) mb.Tri(ids[0], ids[i], ids[i + 1]);
        }
    }

    public string NextName(string kind)
    {
        int n = 1;
        while (Features.Any(f => f.Name == $"{kind} {n}")) n++;
        return $"{kind} {n}";
    }

    public static FeaturePart FromSolid(Solid3D s)
    {
        var copy = CadDocument.Clone(s);
        copy.X = copy.Y = copy.Z = 0;
        copy.RotZ = copy.RotX = copy.RotY = 0;
        var fp = new FeaturePart
        {
            Name = s.Name, Color = s.Color, X = s.X, Y = s.Y, Z = s.Z, RotZ = s.RotZ, RotX = s.RotX, RotY = s.RotY,
            Material = s.Material, Density = s.Density,
        };
        fp.Features.Add(new BaseFeature { Name = "Основа: " + s.Kind(), Solid = copy });
        return fp;
    }

    string[] ChainKeys()
    {
        var keys = new string[Features.Count];
        string prev = "";
        using var sha = SHA1.Create();
        for (int i = 0; i < Features.Count; i++)
        {
            var json = KeyJson(Features[i]);
            var h = sha.ComputeHash(Encoding.UTF8.GetBytes(prev + "\n" + json));
            prev = Convert.ToHexString(h);
            keys[i] = prev;
        }
        return keys;
    }

    /// <summary>JSON на операцията за ключа на кеша — без данните, които не влияят на тялото
    /// (връзката и мястото на 2D чертежа на шаблона), за да не се преизчислява след обновяване на чертежа.</summary>
    static string KeyJson(Feature f)
    {
        if (f is not TemplateFeature) return JsonSerializer.Serialize(f, CadDocument.Opts);
        var node = JsonSerializer.SerializeToNode(f, CadDocument.Opts)!.AsObject();
        foreach (var k in new[] { nameof(TemplateFeature.Link), nameof(TemplateFeature.DrawX), nameof(TemplateFeature.DrawY),
                                  nameof(TemplateFeature.DrawMinX), nameof(TemplateFeature.DrawMinY), nameof(LidTemplate.BoxLink) })
            node.Remove(k);
        return node.ToJsonString();
    }

    static readonly FeatureResult Empty = new() { Key = "empty" };

    /// <summary>Тялото след всички операции. Грешките се записват в Feature.Error.</summary>
    public FeatureResult Evaluate()
    {
        int n = Features.Count;
        if (n == 0) return Empty;
        var keys = ChainKeys();
        int j = n - 1;
        FeatureResult? snap = null;
        while (j >= 0 && !FeatureCache.TryGet(keys[j], out snap)) j--;
        if (j == n - 1)
        {
            SetErrors(snap!.Errors);
            return snap;
        }

        var errors = new string?[n];
        if (snap != null) Array.Copy(snap.Errors, errors, Math.Min(snap.Errors.Length, n));
        var body = snap?.Body ?? new List<Csg.Poly>();
        var threads = snap?.Threads ?? new List<CosmeticThread>();
        FeatureResult last = snap ?? Empty;

        Csg.RunWithBigStack(() =>
        {
            for (int i = j + 1; i < n; i++)
            {
                var f = Features[i];
                errors[i] = null;
                if (!f.Suppressed)
                {
                    var ctx = new FeatureContext(this, i) { Body = body, Threads = new List<CosmeticThread>(threads) };
                    try
                    {
                        f.Apply(ctx);
                        body = ctx.Body;
                        threads = ctx.Threads;
                    }
                    catch (Exception ex) { errors[i] = ex.Message; }
                    FeatureCache.Evaluations++;
                }
                last = new FeatureResult { Key = keys[i], Body = body, Threads = threads, Errors = errors[..(i + 1)] };
                FeatureCache.Put(last);
            }
        });
        SetErrors(last.Errors);
        return last;
    }

    /// <summary>Тялото точно преди операцията с индекс index (от кеша на веригата или наново).</summary>
    public List<Csg.Poly> BodyBefore(int index)
    {
        var full = Evaluate();
        if (index <= 0) return new();
        if (index >= Features.Count) return full.Body;
        var keys = ChainKeys();
        if (FeatureCache.TryGet(keys[index - 1], out var r) && r != null) return r.Body;
        var body = new List<Csg.Poly>();
        var threads = new List<CosmeticThread>();
        Csg.RunWithBigStack(() =>
        {
            for (int i = 0; i < index; i++)
            {
                if (Features[i].Suppressed) continue;
                var ctx = new FeatureContext(this, i) { Body = body, Threads = new List<CosmeticThread>(threads) };
                try { Features[i].Apply(ctx); body = ctx.Body; threads = ctx.Threads; }
                catch (Exception) { }
            }
        });
        return body;
    }

    void SetErrors(string?[] errors)
    {
        for (int i = 0; i < Features.Count; i++) Features[i].Error = i < errors.Length ? errors[i] : null;
    }

    /// <summary>Козметичните резби в координатите на детайла.</summary>
    public List<CosmeticThread> Threads() => Evaluate().Threads;

    /// <summary>Броят на операциите с грешка.</summary>
    public int ErrorCount() { Evaluate(); return Features.Count(f => f.Error != null); }
}
