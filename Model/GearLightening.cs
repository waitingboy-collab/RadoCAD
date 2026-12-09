using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Отвори за олекотяване на цилиндричното колело (0.32): n кръгли отвора на равни ъгли (първият по +X) в стената
/// между отвора/главината и венеца. Венецът под петите остава поне max(2,5·m; 3 мм), а около главината — max(m; 2 мм).
/// </summary>
public partial class GearTemplate
{
    public override bool Shows(string property) => property != nameof(ShaftOffset) || Coaxial;

    [JsonIgnore, Browsable(false)] public bool HasLight => LightHoles > 0 && !IsBevel;

    /// <summary>Зоната за отворите (радиуси): от отвора/главината до венеца.</summary>
    public (double Lo, double Hi) LightZone()
    {
        double inner = Math.Max(BoreTop, HasHub ? HubD / 2 : 0);
        return (inner + Math.Max(2, Module), RootD / 2 - Math.Max(2.5 * Module, 3));
    }

    /// <summary>Радиусът на окръжността на отворите.</summary>
    [JsonIgnore, Browsable(false)] public double LightR
    {
        get { var (lo, hi) = LightZone(); return LightCircleD > 0 ? LightCircleD / 2 : (lo + hi) / 2; }
    }

    /// <summary>Мостът между съседни отвори — поне max(3 мм; m).</summary>
    double LightWeb => Math.Max(3, Module);

    /// <summary>Диаметърът на отворите (зададен или най-големият, който се побира, закръглен надолу до 0,5 мм).</summary>
    [JsonIgnore, Browsable(false)] public double LightD
    {
        get
        {
            if (LightHoleD > 0) return LightHoleD;
            if (LightHoles <= 0) return 0;
            var (lo, hi) = LightZone();
            double r = LightR, room = Math.Min(2 * Math.Min(r - lo, hi - r), LightHoles > 1 ? 2 * r * Math.Sin(Math.PI / LightHoles) - LightWeb : double.MaxValue);
            return Math.Max(0, Math.Floor(room * 0.95 * 2) / 2);
        }
    }

    int LightSeg => Math.Clamp((int)(LightD * 1.5), 20, 64);

    /// <summary>Контурите на отворите (обратно на часовника).</summary>
    public List<List<Point>> LightPoints()
    {
        var l = new List<List<Point>>();
        if (!HasLight) return l;
        double r = LightR, d = LightD;
        for (int i = 0; i < LightHoles; i++)
            l.Add(Geo.CirclePoints(Geo.Polar(new Point(0, 0), r, 360.0 * i / LightHoles), d / 2, LightSeg));
        return l;
    }

    string? LightValidate()
    {
        if (LightHoles < 0 || LightHoles > 24) return "Отворите за олекотяване трябва да са от 0 до 24.";
        if (LightHoleD < 0 || LightCircleD < 0) return "Ø на отворите за олекотяване и на окръжността им не могат да са отрицателни (0 = автоматично).";
        if (LightHoles == 0) return null;
        if (IsBevel) return "Отвори за олекотяване има само при цилиндрично колело.";
        if (LightHoles < 3) return "Отворите за олекотяване трябва да са поне 3 (за равновесие).";
        var (lo, hi) = LightZone();
        double r = LightR, d = LightD;
        if (hi - lo < 3) return $"Няма място за отвори за олекотяване: между отвора/главината и венеца остават {F(Math.Round(Math.Max(0, hi - lo), 1))} мм — нужни са поне 3 мм.";
        if (d < 3) return "Отворите за олекотяване не се побират — намалете броя им (най-малко Ø3).";
        if (r - d / 2 < lo - 1e-9) return $"Отворите за олекотяване стигат до отвора/главината — вътрешният им край трябва да е на Ø{F(Math.Round(2 * lo, 1))} или повече.";
        if (r + d / 2 > hi + 1e-9) return $"Отворите за олекотяване изтъняват венеца — външният им край трябва да е до Ø{F(Math.Round(2 * hi, 1))} (венец поне max(2,5·m; 3 мм) под петите).";
        if (2 * r * Math.Sin(Math.PI / LightHoles) - d < LightWeb - 1e-9) return $"Отворите за олекотяване са твърде близо един до друг — мостът трябва да е поне {F(LightWeb)} мм; намалете броя или Ø.";
        return null;
    }

    /// <summary>Чело на стената с отворите: между ядрото (под зъбите) и отвора/главината inner, равнинно при z.</summary>
    void LightFace(MeshKit kit, List<Point> core, List<Point>? inner, double z, bool down)
    {
        var holes = new List<List<Point>>();
        if (inner != null) holes.Add(inner);
        holes.AddRange(LightPoints());
        foreach (var t in Triangulator.Triangulate(core, holes))
            kit.Tri(new Point3D(t[0].X, t[0].Y, z), new Point3D(t[1].X, t[1].Y, z), new Point3D(t[2].X, t[2].Y, z), down);
    }

    /// <summary>Стените на отворите (от z0 до z1).</summary>
    void LightWalls(MeshKit kit, double z0, double z1)
    {
        foreach (var h in LightPoints())
            kit.Tube(h.Select(p => new Point3D(p.X, p.Y, z0)).ToList(), h.Select(p => new Point3D(p.X, p.Y, z1)).ToList(), true);
    }
}
