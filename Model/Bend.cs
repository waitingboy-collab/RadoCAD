using System.ComponentModel;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Коя част от тялото се огъва спрямо линията на огъване.</summary>
public enum BendSide
{
    [Description("След линията (+)")] After,
    [Description("Преди линията (−)")] Before,
}

/// <summary>
/// 0.57: огъване на тяло около ос. Тялото се нарязва на тънки филийки в зоната на огъването и всяка
/// се навива около ос, успоредна на линията на огъване; частта след зоната се завърта цяла.
/// Неутралният слой (на K·дебелина от вътрешната страна) запазва дължината си — като при огъване на ламарина.
/// </summary>
public static class Bender
{
    /// <summary>Най-много градуси на една филийка в зоната на огъване.</summary>
    public const double StepDeg = 3;

    public static Vector3D Unit(Axis3 a) => a switch { Axis3.X => new(1, 0, 0), Axis3.Y => new(0, 1, 0), _ => new(0, 0, 1) };
    static double Coord(Point3D p, Axis3 a) => a switch { Axis3.X => p.X, Axis3.Y => p.Y, _ => p.Z };

    /// <summary>Дебелината на тялото по оста <paramref name="toward"/> (габаритът).</summary>
    public static (double Lo, double Hi) Span(IEnumerable<Csg.Poly> body, Axis3 a)
    {
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var p in body) foreach (var v in p.V) { double c = Coord(v.P, a); lo = Math.Min(lo, c); hi = Math.Max(hi, c); }
        return (lo, hi);
    }

    /// <summary>Дължината на неутралния слой в огъвката: (R + K·t)·ъгъл.</summary>
    public static double ArcLength(double radius, double k, double thickness, double angleDeg)
        => (radius + k * thickness) * Math.Abs(angleDeg) * Math.PI / 180;

    /// <summary>Огъва тялото. <paramref name="along"/> — посоката на дължината, която се огъва;
    /// <paramref name="toward"/> — към коя ос се огъва (дебелината); положителен ъгъл = към +<paramref name="toward"/>.
    /// <paramref name="at"/> — мястото на линията на огъване по <paramref name="along"/>.</summary>
    public static List<Csg.Poly> Apply(List<Csg.Poly> body, Axis3 along, Axis3 toward, double at,
        double radius, double angleDeg, double k, BendSide side)
    {
        if (along == toward) throw new InvalidOperationException("Посоката на огъване и дебелината трябва да са по различни оси.");
        if (!(radius > 0)) throw new InvalidOperationException("Вътрешният радиус трябва да е положителен.");
        if (Math.Abs(angleDeg) < 1e-6) throw new InvalidOperationException("Ъгълът е 0 — няма какво да се огъне.");
        if (Math.Abs(angleDeg) > 360) throw new InvalidOperationException("Ъгълът е най-много 360°.");
        if (k < 0 || k > 1) throw new InvalidOperationException("K трябва да е между 0 и 1.");
        if (body.Count == 0) throw new InvalidOperationException("Няма тяло за огъване.");

        double rho = side == BendSide.After ? 1 : -1;
        double sigma = Math.Sign(angleDeg);
        // вътрешната страна е тази към огъването: най-голямата координата по b
        return Apply(body, Unit(along) * rho, rho * at, Unit(toward) * sigma, radius, Math.Abs(angleDeg), k, null);
    }

    /// <summary>Къде отива точка p при огъването: axisH — оста (по b), len — дължината на огъвката, rn — радиусът на неутралния слой.
    /// Th — ъгълът, на който е завъртяна точката (0 — не е мръднала).</summary>
    static (Point3D P, double Th) MapPoint(Point3D p, Vector3D a, double at, Vector3D b, double axisH, double len, double rn)
    {
        double u = Vector3D.DotProduct((Vector3D)p, a) - at;
        if (u <= 0) return (p, 0);
        double h = Vector3D.DotProduct((Vector3D)p, b);
        double d = axisH - h;
        double th = Math.Min(u, len) / rn, e = Math.Max(0, u - len);
        double u2 = d * Math.Sin(th) + e * Math.Cos(th);
        double h2 = axisH - d * Math.Cos(th) + e * Math.Sin(th);
        return (p + a * (u2 - u) + b * (h2 - h), th);
    }

    /// <summary>Къде отива точка p от листа (вътрешна стена inner по b, дебелина thickness) при огъването с тези данни — като в Apply.</summary>
    public static Point3D MapPoint(Point3D p, Vector3D a, double at, Vector3D b, double radius, double angleDeg, double k, double inner, double thickness)
    {
        double rn = radius + k * thickness;
        return MapPoint(p, a, at, b, inner + radius, rn * angleDeg * Math.PI / 180, rn).P;
    }

    /// <summary>Огъване с произволна посока: <paramref name="a"/> — единичен вектор навътре в огъваната част
    /// (линията е при a·p = <paramref name="at"/>, огъвката започва там); <paramref name="b"/> — единичен вектор,
    /// натам накъдето се огъва (перпендикулярен на a); <paramref name="angleDeg"/> &gt; 0.
    /// <paramref name="sheet"/> — вътрешната стена (по b) и дебелината на листа; null = от габарита на тялото
    /// (при ламарина се дават явно, защото вече огънатите фланци излизат извън листа).</summary>
    public static List<Csg.Poly> Apply(List<Csg.Poly> body, Vector3D a, double at, Vector3D b,
        double radius, double angleDeg, double k, (double Inner, double Thickness)? sheet)
    {
        if (!(radius > 0)) throw new InvalidOperationException("Вътрешният радиус трябва да е положителен.");
        if (!(angleDeg > 1e-6)) throw new InvalidOperationException("Ъгълът е 0 — няма какво да се огъне.");
        if (body.Count == 0) throw new InvalidOperationException("Няма тяло за огъване.");
        double umax = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
        foreach (var p in body)
            foreach (var v in p.V)
            {
                double h = Vector3D.DotProduct((Vector3D)v.P, b);
                b0 = Math.Min(b0, h); b1 = Math.Max(b1, h);
                umax = Math.Max(umax, Vector3D.DotProduct((Vector3D)v.P, a) - at);
            }
        if (umax <= 1e-6) throw new InvalidOperationException("Линията на огъване е извън тялото — няма какво да се огъне от тази страна.");
        if (sheet is { } sh) { b1 = sh.Inner; b0 = sh.Inner - sh.Thickness; }

        double t = b1 - b0;
        double angle = angleDeg * Math.PI / 180;
        double rn = radius + k * t;
        double len = rn * angle;
        double axisH = b1 + radius;

        // филийки: равнини u = len·i/n (u — разстоянието от линията навътре в огъваната част)
        int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(angleDeg) / StepDeg));
        var polys = body;
        for (int i = 0; i <= n; i++)
        {
            double u = len * i / n;
            if (u >= umax) break;
            var plane = new Csg.Plane(a, at + u);
            var next = new List<Csg.Poly>(polys.Count + 16);
            foreach (var p in polys) plane.Split(p, next, next, next, next);
            polys = next;
        }

        (Point3D P, double Th) Map(Point3D p) => MapPoint(p, a, at, b, axisH, len, rn);

        Vector3D Turn(Vector3D nrm, double th)
        {
            if (th == 0 || nrm.LengthSquared < 1e-18) return nrm;
            double na = Vector3D.DotProduct(nrm, a), nb = Vector3D.DotProduct(nrm, b);
            var rest = nrm - a * na - b * nb;
            double c = Math.Cos(th), s = Math.Sin(th);
            return rest + a * (na * c - nb * s) + b * (na * s + nb * c);
        }

        var result = new List<Csg.Poly>(polys.Count * 2);
        foreach (var p in polys)
        {
            if (p.V.Count < 3) continue;
            var mv = new Csg.Vtx[p.V.Count];
            bool moved = false;
            for (int i = 0; i < mv.Length; i++)
            {
                var (q, th) = Map(p.V[i].P);
                if (th != 0 || q != p.V[i].P) moved = true;
                mv[i] = new Csg.Vtx(q, Turn(p.V[i].N, th));
            }
            if (!moved) { result.Add(p); continue; }
            // след навиването многоъгълникът вече не е равнинен — на триъгълници
            for (int i = 1; i + 1 < mv.Length; i++)
            {
                if (Csg.Plane.From(mv[0].P, mv[i].P, mv[i + 1].P) is not Csg.Plane pl) continue;
                result.Add(new Csg.Poly(new List<Csg.Vtx> { mv[0], mv[i], mv[i + 1] }, pl));
            }
        }
        return result;
    }
}

/// <summary>0.57: огъване на тялото на детайла около линия (BEND).</summary>
public class BendFeature : Feature
{
    [DisplayName("Огъва се дължината по оста")] public Axis3 Along { get; set; } = Axis3.X;
    [DisplayName("Дебелината е по оста")] public Axis3 Toward { get; set; } = Axis3.Z;
    [DisplayName("Линия на огъване при (мм)")] public double At { get; set; }
    [DisplayName("Ъгъл ° (− = на другата страна)")] public double Angle { get; set; } = 90;
    [DisplayName("Вътрешен радиус R (мм)")] public double Radius { get; set; } = 2;
    [DisplayName("Неутрален слой K (0…1)")] public double K { get; set; } = 0.5;
    [DisplayName("Огъва се частта")] public BendSide Side { get; set; } = BendSide.After;

    public override string Kind() => "Огъване (BEND)";
    public override string Icon() => "⤴";
    public override string Summary() => $"{F(Angle)}°, R{F(Radius)}, линия {Along}={F(At)}";

    public override void Apply(FeatureContext ctx)
        => ctx.Body = Bender.Apply(ctx.Body, Along, Toward, At, Radius, Angle, K, Side);

    /// <summary>Разумни начални стойности от габарита: дължината — най-дългата ос, дебелината — най-късата,
    /// линията — по средата, R = дебелината.</summary>
    public static BendFeature Suggest(IReadOnlyList<Csg.Poly> body)
    {
        var f = new BendFeature();
        if (body.Count == 0) return f;
        var b = PolyUtil.Bounds(body);
        var size = new[] { (Axis3.X, b.SizeX, b.X), (Axis3.Y, b.SizeY, b.Y), (Axis3.Z, b.SizeZ, b.Z) };
        var longest = size.OrderByDescending(s => s.Item2).First();
        var thinnest = size.Where(s => s.Item1 != longest.Item1).OrderBy(s => s.Item2).First();
        f.Along = longest.Item1;
        f.Toward = thinnest.Item1;
        f.At = Math.Round(longest.Item3 + longest.Item2 / 2, 3);
        f.Radius = Math.Max(0.5, Math.Round(thinnest.Item2, 2));
        return f;
    }
}
