using System.ComponentModel;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

// Етап 0.45 — ребро (косинка) като операция на детайла: щраквате вътрешен ъгъл (ръб между две стени),
// в него се слага триъгълно ребро (или няколко, равномерно по ръба).

/// <summary>Триъгълно ребро във вътрешен ъгъл между две равнинни стени.</summary>
public class RibFeature : ToolFeature
{
    [DisplayName("Рамо по първата стена (мм)")] public double Leg1 { get; set; } = 30;
    [DisplayName("Рамо по втората стена (мм)")] public double Leg2 { get; set; } = 30;
    [DisplayName("Дебелина (мм)")] public double Thickness { get; set; } = 4;
    [DisplayName("Брой (равномерно по ръба)")] public int Count { get; set; } = 1;
    /// <summary>Краищата на ръба (ъгъла) в координатите на детайла.</summary>
    [Browsable(false)] public Point3D A { get; set; }
    [Browsable(false)] public Point3D B { get; set; }
    /// <summary>Посоките по двете стени, далеч от ръба.</summary>
    [Browsable(false)] public Vector3D U1 { get; set; }
    [Browsable(false)] public Vector3D U2 { get; set; }

    public override bool IsCut => false;
    public override string Kind() => "Ребро";
    public override string Icon() => "◺";
    public override string Summary() => $"{F(Leg1)}×{F(Leg2)}, дебелина {F(Thickness)}" + (Count > 1 ? $" ×{Count}" : "");

    /// <summary>Центровете на ребрата по ръба.</summary>
    public List<Point3D> Centers()
    {
        int n = Math.Max(1, Count);
        return Enumerable.Range(0, n).Select(i => A + (B - A) * ((i + 0.5) / n)).ToList();
    }

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        if (!(Leg1 > 0) || !(Leg2 > 0)) throw new InvalidOperationException("Рамената на реброто трябва да са по-големи от 0.");
        if (!(Thickness > 0)) throw new InvalidOperationException("Дебелината трябва да е по-голяма от 0.");
        if (Count < 1) throw new InvalidOperationException("Броят трябва да е поне 1.");
        var e = B - A;
        double len = e.Length;
        if (len < 1e-6) throw new InvalidOperationException("Ръбът е с нулева дължина.");
        if (Count * Thickness > len + 1e-9) throw new InvalidOperationException($"{Count} ребра по {F(Thickness)} мм не се побират на ръб {F(Math.Round(len, 2))} мм.");
        e /= len;
        var u1 = U1; u1.Normalize();
        var u2 = U2; u2.Normalize();
        var tb = new ToolBody();
        const double into = 0.02;   // малко навътре в стените — да се слее с тялото
        foreach (var c in Centers())
        {
            var o = c - (u1 + u2) * into;
            var tri = new List<Point3D> { o, c + u1 * Leg1 - u2 * into, c + u2 * Leg2 - u1 * into };
            tb.Polys.AddRange(Prism(tri, e, Thickness));
        }
        return tb;
    }

    /// <summary>Призма от триъгълник/многоъгълник в равнина ⊥ на e, с дебелина t (симетрично).</summary>
    internal static List<Csg.Poly> Prism(List<Point3D> baseLoop, Vector3D e, double t)
    {
        var lo = baseLoop.Select(p => p - e * (t / 2)).ToList();
        var hi = baseLoop.Select(p => p + e * (t / 2)).ToList();
        var center = new Point3D(baseLoop.Average(p => p.X), baseLoop.Average(p => p.Y), baseLoop.Average(p => p.Z));
        var res = new List<Csg.Poly>();
        void Face(List<Point3D> f)
        {
            var n = Vector3D.CrossProduct(f[1] - f[0], f[2] - f[0]);
            var mid = new Point3D(f.Average(p => p.X), f.Average(p => p.Y), f.Average(p => p.Z));
            if (Vector3D.DotProduct(n, mid - center) < 0) { f.Reverse(); n = -n; }
            n.Normalize();
            res.Add(new Csg.Poly(f.Select(p => new Csg.Vtx(p, n)).ToList(), new Csg.Plane(n, Vector3D.DotProduct(n, (Vector3D)f[0]))));
        }
        Face(new List<Point3D>(lo));
        Face(new List<Point3D>(hi));
        for (int i = 0; i < baseLoop.Count; i++)
        {
            int j = (i + 1) % baseLoop.Count;
            Face(new List<Point3D> { lo[i], lo[j], hi[j], hi[i] });
        }
        return res;
    }

    /// <summary>
    /// Ребро в ъгъла по ръба e: намира двете равнинни стени на ръба и проверява, че ъгълът е вътрешен
    /// (между стените има въздух). Рамената по подразбиране — 30% от по-късата стена, до 40 мм.
    /// </summary>
    public static RibFeature? FromEdge(List<Csg.Poly> body, EdgeRef edge, out string? error)
    {
        error = null;
        if (edge.Circle) { error = "Ребро се слага по прав ръб — щракнете вътрешния ъгъл между две стени."; return null; }
        var a = edge.A; var b = edge.B;
        var e = b - a;
        double len = e.Length;
        if (len < 1e-6) { error = "Ръбът е с нулева дължина."; return null; }
        e /= len;
        var normals = new List<Vector3D>();
        var mid = a + (b - a) * 0.5;
        foreach (var p in body)
        {
            var n = p.Plane.Normal;
            if (Math.Abs(Vector3D.DotProduct(n, e)) > 1e-4) continue;
            if (Math.Abs(Vector3D.DotProduct(n, (Vector3D)mid) - p.Plane.W) > 1e-4) continue;
            if (normals.Any(x => Vector3D.DotProduct(x, n) > 0.9999)) continue;
            normals.Add(n);
        }
        if (normals.Count != 2) { error = "Ръбът не е между две равнинни стени — щракнете вътрешния ъгъл (напр. дъно и стена)."; return null; }
        var n1 = normals[0]; var n2 = normals[1];
        n1.Normalize(); n2.Normalize();
        double scale = Math.Max(1, len) * 1e-3 + 0.05;
        // вътрешен ъгъл: от ръба, навън по едната стена и навътре по другата, е материал
        if (!PolyUtil.Inside(body, mid + (n1 - n2) * scale) || !PolyUtil.Inside(body, mid + (n2 - n1) * scale)
            || PolyUtil.Inside(body, mid + (n1 + n2) * scale))
        {
            error = "Това е външен ръб — реброто се слага във вътрешен ъгъл (където две стени се срещат с въздух между тях).";
            return null;
        }
        var u1 = n2 - n1 * Vector3D.DotProduct(n2, n1) - e * Vector3D.DotProduct(n2, e);
        var u2 = n1 - n2 * Vector3D.DotProduct(n1, n2) - e * Vector3D.DotProduct(n1, e);
        if (u1.LengthSquared < 1e-12 || u2.LengthSquared < 1e-12) { error = "Стените са успоредни — няма ъгъл за ребро."; return null; }
        u1.Normalize(); u2.Normalize();
        // „първа стена“ — по-хоризонталната (дъното), ако има такава
        if (Math.Abs(u2.Z) < Math.Abs(u1.Z)) (u1, u2) = (u2, u1);
        double leg = Math.Clamp(Math.Round(Math.Min(len, 60) * 0.5 / 5) * 5, 5, 40);
        return new RibFeature
        {
            A = a, B = b, U1 = u1, U2 = u2, Leg1 = leg, Leg2 = leg,
            Thickness = Math.Min(4, Math.Round(len / 2, 1)),
        };
    }
}
