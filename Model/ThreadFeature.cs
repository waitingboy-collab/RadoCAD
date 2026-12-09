using System.ComponentModel;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

// Етап 0.45 — резба с един бутон: върху съществуващ отвор или цилиндър. Отвор от операция „Отвор“ става
// „с резба“ (същата операция); иначе се добавя козметична резба ISO (вътрешна или външна) като операция.

public enum ThreadKind
{
    [Description("Вътрешна (в отвор)")] Internal,
    [Description("Външна (на вал)")] External,
}

/// <summary>Козметична метрична резба ISO върху цилиндрична стена (не променя тялото).</summary>
public class ThreadFeature : Feature
{
    [DisplayName("Размер (M3 … M24)")] public MetricSize Size { get; set; } = MetricSize.M8;
    [DisplayName("Вид")] public ThreadKind Type { get; set; }
    [DisplayName("Дължина (мм, 0 = цялата)")] public double Length { get; set; }
    /// <summary>Началото на оста (откритият край) и посоката навътре по оста.</summary>
    [Browsable(false)] public Point3D P { get; set; }
    [Browsable(false)] public Vector3D N { get; set; } = new(0, 0, -1);
    /// <summary>Диаметърът на цилиндъра при поставянето (отвор: свредлото; вал: външният).</summary>
    [Browsable(false)] public double Diameter { get; set; }
    /// <summary>Дължината на цилиндъра при поставянето.</summary>
    [Browsable(false)] public double FullLength { get; set; }

    public override string Kind() => "Резба";
    public override string Icon() => "≋";
    public override string Summary() => $"{Size} {(Type == ThreadKind.Internal ? "вътрешна" : "външна")}, {F(Math.Round(Len(), 2))} мм";

    public double Len() => Length > 0 ? Math.Min(Length, FullLength > 0 ? FullLength : Length) : FullLength;

    /// <summary>Малкият диаметър на външна резба (ISO 68-1: d − 1.22687·P).</summary>
    public static double ExternalMinor(MetricSize s) { var r = HoleTable.Get(s); return Math.Round(r.D - 1.22687 * r.Pitch, 3); }

    /// <summary>Проверка дали размерът пасва на цилиндъра (null = наред).</summary>
    public string? Check()
    {
        var row = HoleTable.Get(Size);
        if (Len() <= 0) return "Дължината на резбата трябва да е по-голяма от 0.";
        if (Diameter <= 0) return null;
        if (Type == ThreadKind.Internal)
        {
            if (Diameter >= row.D - 1e-6) return $"Отворът Ø{F(Math.Round(Diameter, 2))} е твърде голям за {Size} — за резба {Size} отворът е Ø{F(HoleTable.TapDrill(Size))}.";
            if (Diameter < row.D - 2 * row.Pitch) return $"Отворът Ø{F(Math.Round(Diameter, 2))} е твърде малък за {Size} — за резба {Size} отворът е Ø{F(HoleTable.TapDrill(Size))}.";
        }
        else if (Math.Abs(Diameter - row.D) > Math.Max(0.3, 0.05 * row.D))
            return $"Валът Ø{F(Math.Round(Diameter, 2))} не пасва на {Size} — за външна резба {Size} валът е Ø{F(row.D)}.";
        return null;
    }

    public override void Apply(FeatureContext ctx)
    {
        if (Check() is string err) throw new InvalidOperationException(err);
        var row = HoleTable.Get(Size);
        var n = N; n.Normalize();
        bool ext = Type == ThreadKind.External;
        double minor = ext ? ExternalMinor(Size) : (Diameter > 0 ? Diameter : HoleTable.TapDrill(Size));
        ctx.Threads.Add(new CosmeticThread(P, n, row.D, minor, Len(), ext));
    }
}

public static class ThreadTool
{
    static double LineDist(Point3D q, Point3D c, Vector3D a) { var d = q - c; return (d - a * Vector3D.DotProduct(d, a)).Length; }

    /// <summary>Цилиндърът (отвор или вал) най-близо до точката p (в координатите на детайла), до tol мм от стената.</summary>
    public static CylinderInfo? Pick(Solid3D s, Point3D p, double tol)
    {
        CylinderInfo? best = null; double bestD = double.MaxValue;
        foreach (var c in ShopDims.Cylinders(s))
        {
            var a = c.Axis; a.Normalize();
            double t = Vector3D.DotProduct(p - c.Center, a);
            double lo = Math.Min(c.T0, c.T1), hi = Math.Max(c.T0, c.T1);
            double axial = t < lo ? lo - t : t > hi ? t - hi : 0;
            double d = Math.Abs(LineDist(p, c.Center, a) - c.R) + axial;
            if (d < bestD) { bestD = d; best = c; }
        }
        return bestD <= tol ? best : null;
    }

    /// <summary>Размерът за цилиндъра: отвор — по свредлото за резба; вал — по външния диаметър.</summary>
    public static MetricSize Suggest(double diameter, bool hole)
        => Enum.GetValues<MetricSize>().OrderBy(s => Math.Abs((hole ? HoleTable.TapDrill(s) : HoleTable.Get(s).D) - diameter)).First();

    /// <summary>Операцията „Отвор“, чийто отвор е този цилиндър (същата ос), или null.</summary>
    public static HoleFeature? HoleOf(FeaturePart p, CylinderInfo c)
    {
        var a = c.Axis; a.Normalize();
        foreach (var h in p.Features.OfType<HoleFeature>())
        {
            if (h.Suppressed) continue;
            foreach (var s in h.Spots)
            {
                var n = s.N; n.Normalize();
                if (Math.Abs(Math.Abs(Vector3D.DotProduct(n, a)) - 1) < 1e-4 && LineDist(s.P, c.Center, a) < 0.05 + 0.01 * c.R) return h;
            }
        }
        return null;
    }

    /// <summary>Нова резба върху цилиндъра: начало на открития край, по цялата дължина, предложен размер.</summary>
    public static ThreadFeature Make(List<Csg.Poly> body, CylinderInfo c)
    {
        var a = c.Axis; a.Normalize();
        double lo = Math.Min(c.T0, c.T1), hi = Math.Max(c.T0, c.T1);
        var e0 = c.Center + a * lo; var e1 = c.Center + a * hi;
        // откритият край: по оста малко извън него няма материал (при вал — свободният край; при отвор — входът)
        double eps = Math.Max(0.3, 0.02 * (hi - lo));
        bool open1 = !PolyUtil.Inside(body, e1 + a * eps), open0 = !PolyUtil.Inside(body, e0 - a * eps);
        bool fromTop = open1 || !open0;
        var start = fromTop ? e1 : e0;
        var dir = fromTop ? -a : a;
        double d = 2 * c.R;
        return new ThreadFeature
        {
            Type = c.IsHole ? ThreadKind.Internal : ThreadKind.External,
            Size = Suggest(d, c.IsHole),
            P = new Point3D(Math.Round(start.X, 4), Math.Round(start.Y, 4), Math.Round(start.Z, 4)),
            N = dir, Diameter = Math.Round(d, 3), FullLength = Math.Round(hi - lo, 3),
        };
    }
}
