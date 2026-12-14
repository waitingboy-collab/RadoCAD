using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>0.58: формули за огъване на ламарина.</summary>
public static class SheetMetal
{
    /// <summary>Слоят на линиите на огъване в развивката (пунктир; при DXF за лазер не се реже и не се гравира).</summary>
    public const string BendLayer = "Огъване";

    public static Layer NewBendLayer() => new() { Name = BendLayer, Color = "#7C3AED", Thickness = 1, LineType = "dashed" };

    /// <summary>K (част от дебелината от вътрешната страна до неутралния слой) по DIN 6935:
    /// k = 0,65 + 0,5·lg(R/t) спрямо t/2, при R/t ≥ 5 — по средата.</summary>
    public static double DinK(double r, double t)
    {
        if (t <= 0 || r <= 0) return 0.5;
        double q = r / t;
        if (q >= 5) return 0.5;
        return Math.Clamp((0.65 + 0.5 * Math.Log10(q)) / 2, 0.1, 0.5);
    }

    /// <summary>Дължина на неутралния слой в огъвката (BA): (R + K·t)·A.</summary>
    public static double Allowance(double r, double t, double k, double angleDeg) => (r + k * t) * Math.Abs(angleDeg) * Math.PI / 180;

    /// <summary>Външно отстъпление (OSSB): от края на огъвката до върха на външните стени, (R + t)·tg(A/2).</summary>
    public static double Setback(double r, double t, double angleDeg) => (r + t) * Math.Tan(Math.Abs(angleDeg) * Math.PI / 360);

    /// <summary>Приспадане (BD) за външни размери: 2·OSSB − BA.</summary>
    public static double Deduction(double r, double t, double k, double angleDeg) => 2 * Setback(r, t, angleDeg) - Allowance(r, t, k, angleDeg);

    public static List<double> ParseList(string s)
    {
        var res = new List<double>();
        foreach (var part in s.Split(new[] { ';', ' ', '\t', '\n', '\r', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(part.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
                throw new InvalidOperationException($"„{part}“ не е число.");
            res.Add(v);
        }
        return res;
    }

    public static string FormatList(IEnumerable<double> v) => string.Join("; ", v.Select(Geo.F));
}

/// <summary>Линия на огъване в развивката (средата на огъвката).</summary>
public class SheetBendLine
{
    public Point A { get; set; }
    public Point B { get; set; }
}

/// <summary>
/// 0.58: детайл от ламарина — развивка (контур с отвори) с дебелина и линии на огъване.
/// Два начина: „профил“ от външни размери на рамената (развивката се смята) или развивка, начертана в 2D.
/// Всяка линия огъва по-малката част (фланеца) спрямо по-голямата (основата); + = фланецът нагоре (+Z).
/// </summary>
public partial class SheetFeature : Feature
{
    [DisplayName("Дебелина t (мм)")] public double Thickness { get; set; } = 2;
    [DisplayName("Вътрешен радиус R (мм)")] public double Radius { get; set; } = 2;
    [DisplayName("K (0 = по DIN 6935)")] public double K { get; set; }
    [DisplayName("Рамена — външни размери (мм, през ;)")] public string LegsText { get; set; } = "";
    [DisplayName("Ширина (мм)")] public double Width { get; set; } = 40;
    [Browsable(false)] public List<double> Angles { get; set; } = new();
    /// <summary>Развивката, начертана в 2D (при профил — празно, смята се от рамената).</summary>
    [Browsable(false)] public List<List<Point>> Loops { get; set; } = new();
    [Browsable(false)] public List<SheetBendLine> Lines { get; set; } = new();

    [DisplayName("Ъгли на огъвките ° (през ;, + = нагоре)")]
    public string AnglesText
    {
        get => SheetMetal.FormatList(Angles);
        set => Angles = SheetMetal.ParseList(value);
    }

    [JsonIgnore, Browsable(false)] public bool IsProfile => Loops.Count == 0;
    [JsonIgnore, Browsable(false)] public double KValue => K > 0 ? K : SheetMetal.DinK(Radius, Thickness);

    public override string Kind() => "Ламарина (SHEET)";
    public override string Icon() => "⌐";
    public override string Summary()
    {
        try
        {
            var (loops, bends) = Flat();
            var b = Geo.BoundsOf(loops.SelectMany(l => l));
            return $"t{F(Thickness)}, R{F(Radius)}, {bends.Count} огъв., развивка {F(Math.Round(b.Width, 2))}×{F(Math.Round(b.Height, 2))}";
        }
        catch (Exception ex) { return ex.Message; }
    }

    void Check()
    {
        if (!(Thickness > 0)) throw new InvalidOperationException("Дебелината трябва да е положителна.");
        if (!(Radius > 0)) throw new InvalidOperationException("Вътрешният радиус трябва да е положителен.");
        if (K < 0 || K > 1) throw new InvalidOperationException("K трябва да е между 0 и 1 (0 = по DIN 6935).");
    }

    /// <summary>Развивката: контурите и линиите на огъване с ъглите им.</summary>
    public (List<List<Point>> Loops, List<(Point A, Point B, double Angle)> Bends) Flat()
    {
        Check();
        if (!IsProfile)
        {
            var bl = Lines.Select((l, i) => (l.A, l.B, i < Angles.Count ? Angles[i] : 90.0)).ToList();
            return (Relieve(Loops, bl), bl);
        }
        var legs = SheetMetal.ParseList(LegsText);
        if (legs.Count < 2) throw new InvalidOperationException("Дайте поне две рамена (външни размери), напр. „50; 30“.");
        if (!(Width > 0)) throw new InvalidOperationException("Ширината трябва да е положителна.");
        int n = legs.Count - 1;
        var ang = Enumerable.Range(0, n).Select(i => i < Angles.Count ? Angles[i] : 90.0).ToList();
        foreach (var a in ang)
            if (Math.Abs(a) < 1e-6 || Math.Abs(a) > 170) throw new InvalidOperationException("Ъглите на профила са между 0 и 170° (по абсолютна стойност).");
        double t = Thickness, r = Radius, k = KValue;
        var ossb = ang.Select(a => SheetMetal.Setback(r, t, a)).ToList();
        var ba = ang.Select(a => SheetMetal.Allowance(r, t, k, a)).ToList();
        double x = 0;
        var bends = new List<(Point, Point, double)>();
        for (int i = 0; i <= n; i++)
        {
            double flat = legs[i] - (i > 0 ? ossb[i - 1] : 0) - (i < n ? ossb[i] : 0);
            if (flat < -1e-9) throw new InvalidOperationException($"Рамо {i + 1} ({F(legs[i])} мм) е твърде късо за R{F(r)} и t{F(t)}.");
            x += Math.Max(0, flat);
            if (i < n)
            {
                bends.Add((new Point(x + ba[i] / 2, 0), new Point(x + ba[i] / 2, Width), ang[i]));
                x += ba[i];
            }
        }
        var rect = new List<Point> { new(0, 0), new(x, 0), new(x, Width), new(0, Width) };
        return (new List<List<Point>> { rect }, bends);
    }

    public override void Apply(FeatureContext ctx)
    {
        if (ctx.Body.Count > 0) throw new InvalidOperationException("Ламарината трябва да е първата операция на детайла.");
        ctx.Body = Build();
    }

    /// <summary>Огънатото тяло (в координатите на детайла; листът е в z 0…t).</summary>
    public List<Csg.Poly> Build()
    {
        var (loops, bends) = Flat();
        var groups = ExtrudeContours.FromOutlines(loops);
        if (groups.IsEmpty) throw new InvalidOperationException("Развивката няма затворен контур.");
        double t = Thickness;
        var body = new List<Csg.Poly>();
        foreach (var (outer, holes) in groups.Groups)
        {
            var ex = new ExtrudeSolid { Outline = Orient(outer, true), Holes = holes.Select(h => Orient(h, false)).ToList(), Height = t };
            body.AddRange(PolyUtil.FromMesh(ex.BuildMesh(), Frame3D.Identity));
        }
        foreach (var s in Steps(loops, bends))
            body = Bender.Apply(body, s.A, s.At, s.B, Radius, s.Angle, KValue, (s.Inner, t));
        return body;
    }

    /// <summary>Една огъвка в реда на прилагане: огъва се частта с a·p &gt; At (до At + Ba е огъвката) към B, на Angle° (&gt; 0).</summary>
    public readonly record struct Step(Vector3D A, double At, Vector3D B, double Angle, double Ba, double Inner);

    /// <summary>Огъвките в реда, в който се прилагат: всяка линия огъва по-късата страна, първо най-далечните фланци.</summary>
    List<Step> Steps(List<List<Point>> loops, List<(Point A, Point B, double Angle)> bends)
    {
        var pts = loops.SelectMany(l => l).ToList();
        var plan = new List<(Vector3D A, double At, double Reach, double Angle, int Index)>();
        for (int i = 0; i < bends.Count; i++)
        {
            var (pa, pb, angle) = bends[i];
            var d = pb - pa;
            if (d.Length < 1e-9) throw new InvalidOperationException($"Линия на огъване {i + 1} е с нулева дължина.");
            if (Math.Abs(angle) < 1e-6 || Math.Abs(angle) > 180) throw new InvalidOperationException($"Огъвка {i + 1}: ъгълът е между 0 и 180° (по абсолютна стойност).");
            d.Normalize();
            var nrm = new Vector(-d.Y, d.X);
            double c = nrm.X * pa.X + nrm.Y * pa.Y;
            double plus = pts.Max(p => nrm.X * p.X + nrm.Y * p.Y - c), minus = pts.Max(p => c - (nrm.X * p.X + nrm.Y * p.Y));
            if (plus <= 1e-6 || minus <= 1e-6) throw new InvalidOperationException($"Линия на огъване {i + 1} не пресича развивката.");
            bool pos = plus <= minus;
            var a = pos ? new Vector3D(nrm.X, nrm.Y, 0) : new Vector3D(-nrm.X, -nrm.Y, 0);
            double at = pos ? c : -c;
            plan.Add((a, at, Math.Min(plus, minus), angle, i));
        }
        double t = Thickness, k = KValue, r = Radius;
        var res = new List<Step>();
        foreach (var b in plan.OrderBy(p => p.Reach).ThenBy(p => p.Index))
        {
            double ba = SheetMetal.Allowance(r, t, k, b.Angle);
            bool up = b.Angle > 0;
            res.Add(new Step(b.A, b.At - ba / 2, new Vector3D(0, 0, up ? 1 : -1), Math.Abs(b.Angle), ba, up ? t : 0));
        }
        return res;
    }

    static List<Point> Orient(List<Point> l, bool ccw)
    {
        var r = new List<Point>(l);
        if (Geo.SignedArea(r) > 0 != ccw) r.Reverse();
        return r;
    }

    /// <summary>Развивката като 2D обекти: контурите (слой „Контур“), линиите на огъване и надписите (слой „Огъване“).</summary>
    public List<Entity2D> FlatEntities(Point origin) => FlatEntities(origin, null, out _);

    /// <summary>Развивката като 2D обекти; с детайла — и отворите/изрязванията след огъването (0.61), skipped — какво не е пренесено.</summary>
    public List<Entity2D> FlatEntities(Point origin, FeaturePart? part, out List<string> skipped)
    {
        var (loops, bends) = Flat();
        var b = Geo.BoundsOf(loops.SelectMany(l => l));
        var shift = origin - b.TopLeft;
        var res = new List<Entity2D>();
        foreach (var l in loops)
            res.Add(new PolylineEntity { Points = l.Select(p => p + shift).ToList(), Closed = true, Layer = "Контур" });
        skipped = new();
        if (part != null)
        {
            var (cuts, sk) = FlatCuts(part);
            skipped = sk;
            foreach (var c in cuts)
            {
                if (c.IsCircle) res.Add(new CircleEntity { Center = c.Center + shift, Radius = c.R, Layer = "Контур" });
                else res.AddRange(c.Loops.Select(l => new PolylineEntity { Points = l.Select(p => p + shift).ToList(), Closed = true, Layer = "Контур" }));
            }
        }
        foreach (var (pa, pb, angle) in bends)
        {
            res.Add(new LineEntity { P1 = pa + shift, P2 = pb + shift, Layer = SheetMetal.BendLayer });
            // надписът тръгва от началото на линията (откъдето се чете) и стои до нея, вътре в детайла
            var (s0, s1) = (pa, pb);
            double rot = Math.Atan2(s1.Y - s0.Y, s1.X - s0.X) * 180 / Math.PI;
            if (rot > 90 || rot <= -90) { (s0, s1) = (pb, pa); rot += rot > 0 ? -180 : 180; }
            var dir = s1 - s0;
            double len = dir.Length;
            dir.Normalize();
            var side = new Vector(-dir.Y, dir.X);
            double h = Math.Clamp(len / 12, 1.5, 3.5);
            res.Add(new TextEntity
            {
                Position = s0 + shift + dir * Math.Min(2, len * 0.05) + side * (h * 0.4),
                Angle = Math.Round(rot, 6), Height = Math.Round(h, 2), Layer = SheetMetal.BendLayer,
                Text = $"{(angle > 0 ? "нагоре" : "надолу")} {F(Math.Abs(angle))}° R{F(Radius)}",
            });
        }
        return res;
    }

    /// <summary>Ламарина от начертана развивка: затворените контури + линиите на слой „Огъване“.</summary>
    public static SheetFeature FromDrawing(IEnumerable<Entity2D> ents, Func<string, Layer> layer, out Point origin)
    {
        var list = ents.Leaves().ToList();
        var lines = list.OfType<LineEntity>().Where(l => l.Layer == SheetMetal.BendLayer).ToList();
        var groups = ExtrudeContours.Build(list.Where(e => e.Layer != SheetMetal.BendLayer), layer);
        if (groups.IsEmpty) throw new InvalidOperationException("Няма затворен контур за развивката — изберете контура (и отворите) заедно с линиите на огъване.");
        if (groups.Groups.Count > 1) throw new InvalidOperationException("Изборът има няколко отделни контура — ламарината е един детайл.");
        var loops = new List<List<Point>> { groups.Groups[0].Outer };
        loops.AddRange(groups.Groups[0].Holes);
        var box = Geo.BoundsOf(loops.SelectMany(l => l));
        origin = box.TopLeft;
        var o = (Vector)origin;
        var f = new SheetFeature
        {
            Loops = loops.Select(l => l.Select(p => p - o).ToList()).ToList(),
            Lines = lines.Select(l => new SheetBendLine { A = l.P1 - o, B = l.P2 - o }).ToList(),
        };
        f.Angles = f.Lines.Select(_ => 90.0).ToList();
        return f;
    }
}
