using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;
using static RadoCAD.Model.Geo;

namespace RadoCAD.Model;

/// <summary>
/// Вътрешно зъбно колело (венец): зъбите са навътре, профилът — еволвента (както от дълбаещ нож). От 0.75 — с изместване на профила x
/// (+ отдалечава профила от оста: Ø върхове и пети растат, впадините се разширяват с 2x·m·tg α).
/// Нула — оста; ширината е по Z; венецът има външен Ø и (по желание) отвори за закрепване по окръжност.
/// Зъб 0 е по оста +X, впадините са между зъбите (при ъгъл π/z).
/// </summary>
public class InternalGearTemplate : TemplateFeature
{
    [DisplayName("Модул m (мм)")] public double Module { get; set; } = 2;
    [DisplayName("Брой зъби z")] public int Teeth { get; set; } = 60;
    [DisplayName("Ъгъл на зацепване α (°)")] public double PressureAngle { get; set; } = 20;
    [DisplayName("Наклон на зъба β (°, 0 = право, + дясно)")] public double HelixAngle { get; set; }
    [DisplayName("Изместване на профила x (+ навън, от оста)")] public double ProfileShift { get; set; }
    [DisplayName("Ширина b (мм)")] public double Width { get; set; } = 20;
    [DisplayName("Външен Ø на венеца (мм, 0 = автоматично)")] public double OuterD { get; set; }
    [DisplayName("Отвори за закрепване (брой, 0 = без)")] public int Holes { get; set; }
    [DisplayName("Отвори — Ø (мм)")] public double HoleD { get; set; } = 9;
    [DisplayName("Отвори — окръжност Ø (мм, 0 = по средата на венеца)")] public double HoleCircleD { get; set; }

    /// <summary>Водещото (малкото) колело, с което венецът зацепва; null = свободен.</summary>
    [Browsable(false)] public string? MateLink { get; set; }
    [DisplayName("Посока от водещото колело (°)"), Browsable(false)] public double MateAngle { get; set; }
    /// <summary>Венец на планетарна предавка: броят зъби следва zs + 2·zp.</summary>
    [Browsable(false)] public bool PlanetRing { get; set; }

    public override string Kind() => "Шаблон: вътрешно зъбно колело";
    public override string Title() => "Вътрешно зъбно колело (венец)";
    public override string PartName() => $"Венец m{F(Module)} z{Teeth}" + (IsHelical ? $" β{F(HelixAngle)}°" : "");
    public override string Summary() => $"m{F(Module)}, z{Teeth} (вътрешно), α{F(PressureAngle)}°" + (IsHelical ? $", β{F(HelixAngle)}°" : "")
                                        + (Math.Abs(ProfileShift) > 1e-9 ? $", x{F(ProfileShift)}" : "") + $", b{F(Width)}, Ø{F(Math.Round(RimD, 2))}" + (Holes > 0 ? $", {Holes} отв. Ø{F(HoleD)}" : "") + (TipCut ? ", върхът — на основната окр." : "");

    internal bool IsHelical => Math.Abs(HelixAngle) > 1e-9;
    static double Rad(double d) => d * Math.PI / 180;
    static double Inv(double a) => Math.Tan(a) - a;
    double Beta => Rad(HelixAngle);
    double AlphaT => Math.Atan(Math.Tan(Rad(PressureAngle)) / Math.Cos(Beta));

    [JsonIgnore, Browsable(false)] public double TransverseModule => Module / Math.Cos(Beta);
    [JsonIgnore, Browsable(false)] public double PitchD => TransverseModule * Teeth;
    [JsonIgnore, Browsable(false)] public double BaseD => PitchD * Math.Cos(AlphaT);
    /// <summary>Вътрешният Ø (върховете на зъбите) d − 2m(1 − x), но не под основната окръжност (там няма еволвента).</summary>
    [JsonIgnore, Browsable(false)] public double TipD => Math.Max(NominalTipD, BaseD * 1.0005);
    [JsonIgnore, Browsable(false)] public bool TipCut => NominalTipD < BaseD * 1.0005;
    double NominalTipD => PitchD - 2 * Module * (1 - ProfileShift);
    /// <summary>Ø на петите d + 2m(1,25 + x) (или по-малко, ако впадината се заостря преди това).</summary>
    [JsonIgnore, Browsable(false)] public double RootD => 2 * RootR();
    [JsonIgnore, Browsable(false)] public double RimD => OuterD > 0 ? OuterD
        : Math.Ceiling((PitchD + 2.5 * Module + 2 * Math.Max(3 * Module, 6) + (Holes > 0 ? 3 * HoleD : 0)) / 5) * 5;
    [JsonIgnore, Browsable(false)] public double HoleCircle => HoleCircleD > 0 ? HoleCircleD : (RootD + RimD) / 2;
    [JsonIgnore, Browsable(false)] public double Twist => Width * Math.Tan(Beta) / (PitchD / 2);

    /// <summary>Половината ъгъл на впадината при радиус R: (π/2 + 2x·tg αn)/z + inv αt − inv α(R).</summary>
    public double SpaceHalf(double R)
    {
        double rb = BaseD / 2;
        return (Math.PI / 2 + 2 * ProfileShift * Math.Tan(Rad(PressureAngle))) / Teeth + Inv(AlphaT) - Inv(Math.Acos(Math.Clamp(rb / Math.Max(R, rb), -1, 1)));
    }

    /// <summary>Петата: d/2 + (1,25 + x)m или радиусът, при който впадината се стеснява до 8 % от стъпката.</summary>
    double RootR()
    {
        double ro = PitchD / 2 + (1.25 + ProfileShift) * Module, min = 0.08 * Math.PI / Teeth;
        if (SpaceHalf(ro) >= min) return ro;
        double lo = TipD / 2, hi = ro;
        for (int i = 0; i < 60; i++) { double mid = (lo + hi) / 2; if (SpaceHalf(mid) >= min) lo = mid; else hi = mid; }
        return lo;
    }

    public override string? Validate()
    {
        if (Module <= 0) return "Модулът трябва да е по-голям от 0.";
        if (Teeth < 20 || Teeth > 2000) return "Вътрешното колело трябва да е с 20 до 2000 зъба.";
        if (PressureAngle < 10 || PressureAngle > 35) return "Ъгълът на зацепване трябва да е от 10° до 35° (обикновено 20°).";
        if (Math.Abs(HelixAngle) >= 45) return "Наклонът трябва да е под 45°.";
        if (ProfileShift < -1 || ProfileShift > 1) return "Изместването на профила трябва да е от −1 до 1.";
        if (PlanetRing && Math.Abs(ProfileShift) > 1e-9) return "Венецът на планетарната предавка е без изместване (x = 0) — иначе междуосието със сателитите не съвпада с водилото.";
        if ((Math.PI / Teeth - SpaceHalf(TipD / 2)) * TipD < 0.2 * Module)
            return "Зъбите на венеца са заострени при върха — намалете изместването x.";
        if (Width <= 0) return "Ширината трябва да е по-голяма от 0.";
        double ro = RootD / 2, R = RimD / 2;
        if (R < ro + Math.Max(Module, 2)) return $"Външният Ø е твърде малък: трябва да е поне {F(Math.Ceiling(2 * (ro + Math.Max(Module, 2))))} мм.";
        if (Holes < 0 || Holes > 72) return "Отворите са от 0 до 72.";
        if (Holes > 0)
        {
            if (HoleD <= 0) return "Ø на отворите трябва да е по-голям от 0.";
            double hc = HoleCircle / 2;
            if (hc - HoleD / 2 < ro + 0.5 * Module || hc + HoleD / 2 > R - 0.5 * Module)
                return $"Отворите не се побират между петите (Ø{F(Math.Round(RootD, 1))}) и външния Ø{F(RimD)} — увеличете външния Ø или намалете отворите.";
            if (Holes > 1 && 2 * hc * Math.Sin(Math.PI / Holes) < HoleD + 1) return "Отворите са твърде близо един до друг.";
        }
        return null;
    }

    /// <summary>Контурът на зъбите (обратно на часовника), завъртян на rot радиана: зъб i е при 2πi/z.</summary>
    public List<Point> Outline(double rot = 0)
    {
        double ri = TipD / 2, ro = RootD / 2, step = 2 * Math.PI / Teeth, lim = Math.PI / Teeth;
        const int NR = 16;
        var radii = Enumerable.Range(0, NR).Select(k => ri + (ro - ri) * (1 - Math.Cos(Math.PI * k / (NR - 1))) / 2).ToArray();
        var half = radii.Select(SpaceHalf).ToArray();
        var l = new List<Point>();
        void P(double r, double a) => l.Add(new Point(r * Math.Cos(a + rot), r * Math.Sin(a + rot)));
        for (int i = 0; i < Teeth; i++)
        {
            double c = step * i, sp = c + lim;   // зъб i при c, впадината след него при c + π/z
            double tip = lim - half[0];          // половината ъгъл на върха на зъба
            for (int k = 0; k < 3; k++) P(ri, c - tip + 2 * tip * k / 3);
            for (int k = 0; k < NR; k++) P(radii[k], sp - half[k]);   // фланк навън
            for (int k = 1; k < 3; k++) P(ro, sp - half[^1] + 2 * half[^1] * k / 3);
            for (int k = NR - 1; k >= 0; k--) P(radii[k], sp + half[k]);   // фланк навътре
            l.RemoveAt(l.Count - 1);   // = началото на върха на следващия зъб
        }
        return l;
    }

    List<List<Point>> BoltHoles()
    {
        var l = new List<List<Point>>();
        if (Holes <= 0) return l;
        int seg = Math.Clamp((int)(HoleD * 2), 16, 48);
        for (int k = 0; k < Holes; k++)
        {
            double a = 2 * Math.PI * (k + 0.5) / Holes;
            l.Add(CirclePoints(new Point(HoleCircle / 2 * Math.Cos(a), HoleCircle / 2 * Math.Sin(a)), HoleD / 2, seg));
        }
        return l;
    }

    protected override List<Csg.Poly> Body()
    {
        var kit = new MeshKit();
        int layers = IsHelical ? Math.Clamp((int)Math.Ceiling(Math.Abs(Twist) * 180 / Math.PI / 2), 2, 80) : 1;
        static List<Point3D> At(IEnumerable<Point> pts, double z) => pts.Select(p => new Point3D(p.X, p.Y, z)).ToList();
        var rings = Enumerable.Range(0, layers + 1).Select(k => At(Outline(Twist * k / layers), Width * k / layers)).ToList();
        for (int k = 0; k < layers; k++) kit.Tube(rings[k], rings[k + 1], true);
        var rim = CirclePoints(new Point(0, 0), RimD / 2, Math.Clamp((int)(RimD * 0.8), 64, 360));
        kit.Tube(At(rim, 0), At(rim, Width), false);
        var bolts = BoltHoles();
        foreach (var b in bolts) kit.Tube(At(b, 0), At(b, Width), true);
        void Cap(double z, double rot, bool down)
        {
            var holes = new List<List<Point>> { Outline(rot) };
            holes.AddRange(bolts);
            foreach (var t in Triangulator.Triangulate(rim, holes))
                kit.Tri(new Point3D(t[0].X, t[0].Y, z), new Point3D(t[1].X, t[1].Y, z), new Point3D(t[2].X, t[2].Y, z), down);
        }
        Cap(0, 0, true);
        Cap(Width, Twist, false);
        return kit.ToPolys();
    }

    static readonly double[] PinSizes = { 0.5, 0.6, 0.7, 0.8, 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 2.75, 3, 3.25, 3.5, 4, 4.5, 5, 5.5, 6, 6.5, 7, 7.5, 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 25, 28, 30, 32, 35, 40 };

    /// <summary>
    /// Размер между ролки Mi (при косозъбо — между сачми) и Ø на ролките ≈ 1,44·m: две ролки в противоположни впадини.
    /// inv αM = π/(2z) + inv αt − Dp/(z·mn·cos αn) + 2x·tg αn/z; центровете на ролките са на db/cos αM; Mi = dK − Dp
    /// (при нечетен z — dK·cos(90°/z) − Dp).
    /// </summary>
    public (double Dp, double M) BetweenPins()
    {
        double an = Rad(PressureAngle), at = AlphaT, z = Teeth, rb = BaseD / 2;
        double cosBb = Math.Cos(Math.Atan(Math.Tan(Beta) * Math.Cos(at)));
        foreach (var dp in PinSizes.OrderBy(p => Math.Abs(p - 1.44 * Module)))
        {
            double v = Math.PI / (2 * z) + Inv(at) - dp / (z * Module * Math.Cos(an)) + 2 * ProfileShift * Math.Tan(an) / z;
            if (v <= 1e-9) continue;
            double a = InvInverse(v), dk = BaseD / Math.Cos(a);
            double rc = Math.Sqrt(rb * rb + Math.Pow(rb * Math.Tan(a) + dp / 2 / cosBb, 2));   // допирът е навън от центъра
            if (rc <= TipD / 2 || rc >= RootD / 2) continue;
            double m = Teeth % 2 == 0 ? dk - dp : dk * Math.Cos(Math.PI / (2 * z)) - dp;
            if (m <= 0) continue;
            return (dp, m);
        }
        return (0, 0);
    }

    static double InvInverse(double v)
    {
        double a = Math.Cbrt(3 * v);
        for (int i = 0; i < 40; i++)
        {
            double t = Math.Tan(a), f = t - a - v;
            a -= f / (t * t);
            if (Math.Abs(f) < 1e-15) break;
        }
        return a;
    }

    public override List<Entity2D> Drawing()
    {
        double R = RimD / 2, off = Off(RimD);
        var o = new Point(0, 0);
        var l = new List<Entity2D> { Poly(Outline()), new CircleEntity { Center = o, Radius = R } };
        l.Add(new CircleEntity { Center = o, Radius = PitchD / 2, Layer = "Оси" });
        foreach (var h in BoltHoles())
        {
            var c = new Point(h.Average(p => p.X), h.Average(p => p.Y));
            l.Add(new CircleEntity { Center = c, Radius = HoleD / 2 });
        }
        if (Holes > 0) l.Add(new CircleEntity { Center = o, Radius = HoleCircle / 2, Layer = "Оси" });
        l.AddRange(Cross(o, R));
        l.Add(DiaDim(new Point(-R, -R), new Point(R, -R), -off));
        // сечение по оста: венецът с ширина b, вътрешните върхове и петите — тънки
        double x0 = R + 2 * off, b = Width, ri = TipD / 2, ro = RootD / 2;
        l.Add(Rc(x0, ri, x0 + b, R));
        l.Add(Rc(x0, -R, x0 + b, -ri));
        l.Add(Ln(new Point(x0, ro), new Point(x0 + b, ro), "Тънки"));
        l.Add(Ln(new Point(x0, -ro), new Point(x0 + b, -ro), "Тънки"));
        l.Add(Ln(new Point(x0 - 3, PitchD / 2), new Point(x0 + b + 3, PitchD / 2), "Оси"));
        l.Add(Ln(new Point(x0 - 3, -PitchD / 2), new Point(x0 + b + 3, -PitchD / 2), "Оси"));
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + b + 3, 0), "Оси"));
        l.Add(DiaDim(new Point(x0 + b, -ri), new Point(x0 + b, ri), off * 0.6));
        l.Add(Dim(new Point(x0, -R), new Point(x0 + b, -R), -off));
        var rows = new List<string>
        {
            $"Модул m = {F(Module)}",
            $"Брой зъби z = {Teeth} (вътрешно)",
            $"Ъгъл на зацепване α = {F(PressureAngle)}°",
            IsHelical ? $"Наклон β = {F(Math.Abs(HelixAngle))}° {(HelixAngle > 0 ? "дясно" : "ляво")}" : "Наклон β = 0° (право)",
            $"Изместване x = {F(ProfileShift)}",
            $"Делителен Ø d = {F(Math.Round(PitchD, 3))}",
            $"Ø върхове da = {F(Math.Round(TipD, 3))}" + (TipCut ? " (на основната окръжност)" : "") + $", Ø пети df = {F(Math.Round(RootD, 3))}",
        };
        if (BetweenPins() is { Dp: > 0 } pins)
            rows.Add($"Размер между {(IsHelical ? "сачми" : "ролки")} Ø{F(pins.Dp)}: Mi = {F(Math.Round(pins.M, 3))}");
        if (Holes > 0) rows.Add($"{Holes} отвора Ø{F(HoleD)} на Ø{F(Math.Round(HoleCircle, 2))}");
        double ty = -R - off - Math.Max(6, off * 0.8), th = Math.Clamp(RimD * 0.04, 2.5, 7);
        for (int i = 0; i < rows.Count; i++) l.Add(Note(-R, ty - i * th * 1.7, RimD, rows[i]));
        return l;
    }
}

/// <summary>Вътрешно зацепване: малко (външно) колело в венец. Наклоните са еднакви по посока.</summary>
public static class InternalPair
{
    static double Inv(double a) => Math.Tan(a) - a;
    static double At(GearTemplate g) => Math.Atan(Math.Tan(g.PressureAngle * Math.PI / 180) / Math.Cos(g.HelixAngle * Math.PI / 180));

    /// <summary>Най-малката разлика z₂ − z₁ без засичане на върховете (≈ 10 при α = 20°, по-малко при по-голям α).</summary>
    public static int MinDiff(double alphaDeg)
        => Math.Max(4, (int)Math.Ceiling(10 * Math.Pow(Math.Sin(20 * Math.PI / 180) / Math.Sin(alphaDeg * Math.PI / 180), 2) - 1e-9));

    public static InternalGearTemplate For(GearTemplate g, int z2) => new()
    {
        Module = g.Module, PressureAngle = g.PressureAngle, HelixAngle = g.HelixAngle, Teeth = z2, Width = g.Width, MateLink = g.Link,
    };

    public static string? Check(GearTemplate g, InternalGearTemplate r)
    {
        if (Math.Abs(g.Module - r.Module) > 1e-9) return "Колелото и венецът трябва да са с еднакъв модул.";
        if (Math.Abs(g.PressureAngle - r.PressureAngle) > 1e-9) return "Колелото и венецът трябва да са с еднакъв ъгъл на зацепване.";
        if (Math.Abs(g.HelixAngle - r.HelixAngle) > 1e-9) return "При вътрешно зацепване наклоните са еднакви и в една посока (β₂ = β₁).";
        int d = MinDiff(g.PressureAngle);
        if (r.Teeth - g.Teeth < d) return $"Венецът трябва да има поне {d} зъба повече от колелото (сега {r.Teeth - g.Teeth}) — иначе върховете се засичат.";
        return null;
    }

    /// <summary>Ъгъл на зацепване (рад): inv αw = inv αt + 2·tg αn·(x₂ − x₁)/(z₂ − z₁) (от 0.75 — и с изместване на венеца x₂).</summary>
    public static double WorkingAngle(GearTemplate g, InternalGearTemplate r)
    {
        double at = At(g), an = g.PressureAngle * Math.PI / 180;
        double target = Inv(at) + 2 * Math.Tan(an) * (r.ProfileShift - g.ProfileShift) / (r.Teeth - g.Teeth);
        if (target <= 1e-9) return 0.01;
        double w = at;
        for (int i = 0; i < 50; i++)
        {
            double f = Inv(w) - target, d = Math.Tan(w) * Math.Tan(w);
            double nw = Math.Clamp(w - f / d, 0.01, 1.5);
            if (Math.Abs(nw - w) < 1e-14) { w = nw; break; }
            w = nw;
        }
        return w;
    }

    /// <summary>Междуосие a = (d₂ − d₁)/2 · cos αt / cos αw.</summary>
    public static double CenterDistance(GearTemplate g, InternalGearTemplate r)
        => (r.PitchD - g.PitchD) / 2 * Math.Cos(At(g)) / Math.Cos(WorkingAngle(g, r));

    /// <summary>εα = (√(ra₁² − rb₁²) − √(ri₂² − rb₂²) + a·sin αw) / pb.</summary>
    public static double ContactRatio(GearTemplate g, InternalGearTemplate r)
    {
        double ra1 = g.TipD / 2, rb1 = g.BaseD / 2, ri2 = r.TipD / 2, rb2 = r.BaseD / 2;
        double aw = WorkingAngle(g, r), a = CenterDistance(g, r), pb = Math.PI * g.TransverseModule * Math.Cos(At(g));
        return (Math.Sqrt(ra1 * ra1 - rb1 * rb1) - Math.Sqrt(Math.Max(0, ri2 * ri2 - rb2 * rb2)) + a * Math.Sin(aw)) / pb;
    }

    /// <summary>
    /// Мястото на венеца: центърът му е на междуосието в посока r.MateAngle (° в рамката на колелото без завъртането му),
    /// завъртян така, че впадина да е срещу зъба на колелото в точката на зацепване (от другата страна на колелото).
    /// Колелото и венецът се въртят в една посока: φ на колелото → φ·z₁/z₂ на венеца.
    /// </summary>
    public static Frame3D Pose(Frame3D gear, GearTemplate g, InternalGearTemplate r)
    {
        var z = new Vector3D(0, 0, 1);
        double local = r.MateAngle * Math.PI / 180 - g.Spin;
        // точката на зацепване е при ъгъл local + π в рамката на колелото и при π в рамката на венеца
        double spin = Math.PI - (local + Math.PI) * g.Teeth / r.Teeth - Math.PI / r.Teeth;
        return gear.Compose(Frame3D.AxisAngle(z, local))
                   .Compose(Frame3D.Translation(new Vector3D(CenterDistance(g, r), 0, 0)))
                   .Compose(Frame3D.AxisAngle(z, spin));
    }
}

/// <summary>Планетарна предавка: слънчево колело zs, n сателита zp, венец zr = zs + 2·zp; венецът неподвижен,
/// водилото (носачът на сателитите) — изход: i = 1 + zr/zs.</summary>
public static class Planetary
{
    public static int RingTeeth(int zs, int zp) => zs + 2 * zp;

    public static double Ratio(int zs, int zp) => 1 + (double)RingTeeth(zs, zp) / zs;

    /// <summary>null = може да се сглоби; иначе — защо не.</summary>
    public static string? Check(GearTemplate sun, int zp, int n)
    {
        if (n < 2 || n > 12) return "Сателитите трябва да са от 2 до 12.";
        if (zp < 8) return "Сателитите трябва да имат поне 8 зъба.";
        if (Math.Abs(sun.ProfileShift) > 1e-9) return "За планетарна предавка слънчевото колело трябва да е без изместване (x = 0).";
        int zr = RingTeeth(sun.Teeth, zp);
        if ((sun.Teeth + zr) % n != 0)
        {
            // най-близкият zp, при който (zs + zr) = 2(zs + zp) се дели на n
            var ok = Enumerable.Range(Math.Max(8, zp - 12), 25).Where(p => 2 * (sun.Teeth + p) % n == 0).OrderBy(p => Math.Abs(p - zp)).Select(p => p.ToString()).Take(3);
            return $"Не може да се сглоби на равни ъгли: (zs + zr) = {sun.Teeth + zr} трябва да се дели на {n}. Опитайте zp = {string.Join(" / ", ok)}.";
        }
        double a = (sun.Teeth + zp) * sun.TransverseModule / 2;
        double tipP = (zp + 2) * sun.TransverseModule;   // Ø върхове на сателита (без изместване)
        if (2 * a * Math.Sin(Math.PI / n) <= tipP + 0.5 * sun.Module)
            return $"Сателитите се допират: {n} бр. не се побират около слънчевото колело — намалете броя им или zp.";
        if (zr - zp < InternalPair.MinDiff(sun.PressureAngle))
            return "Венецът и сателитът са твърде близки по брой зъби.";
        return null;
    }
}

/// <summary>
/// Водило (носач на сателитите) на планетарна предавка: диск с централен отвор и щифтове (осите на сателитите)
/// на радиуса a = (zs + zp)·mt/2. Нула — оста на слънчевото колело; дискът е под колелата (под Z0 с хлабина),
/// щифтовете стърчат нагоре през сателитите. Първият щифт е по +X.
/// </summary>
public class CarrierTemplate : TemplateFeature
{
    [DisplayName("Модул m (мм)")] public double Module { get; set; } = 2;
    [DisplayName("Наклон β (°)")] public double HelixAngle { get; set; }
    [DisplayName("Слънчево колело — зъби zs")] public int SunTeeth { get; set; } = 20;
    [DisplayName("Сателит — зъби zp")] public int PlanetTeeth { get; set; } = 20;
    [DisplayName("Брой сателити")] public int Planets { get; set; } = 4;
    [DisplayName("Щифт Ø (мм)")] public double PinD { get; set; } = 10;
    [DisplayName("Щифт — дължина над диска (мм)")] public double PinLength { get; set; } = 22;
    [DisplayName("Диск Ø (мм, 0 = автоматично)")] public double PlateD { get; set; }
    [DisplayName("Диск — дебелина (мм)")] public double Thickness { get; set; } = 10;
    [DisplayName("Хлабина до колелата (мм)")] public double Gap { get; set; } = 1;
    [DisplayName("Централен отвор Ø (мм, 0 = без)")] public double BoreD { get; set; } = 20;

    /// <summary>Слънчевото колело, което водилото следва (центъра и модула).</summary>
    [Browsable(false)] public string? MateLink { get; set; }
    /// <summary>Посоката на първия сателит (° в рамката на слънчевото колело без завъртането му).</summary>
    [Browsable(false)] public double FirstAngle { get; set; }

    public override string Kind() => "Шаблон: водило";
    public override string Title() => "Водило на планетарна предавка";
    public override string PartName() => $"Водило {Planets}×Ø{F(PinD)} a{F(Math.Round(Radius, 2))}";
    public override string Summary() => $"{Planets} щифта Ø{F(PinD)} на радиус a = {F(Math.Round(Radius, 3))} (zs{SunTeeth} + zp{PlanetTeeth}, m{F(Module)}), диск Ø{F(Math.Round(Disc, 1))}×{F(Thickness)}";

    /// <summary>Радиусът на щифтовете (= междуосието слънце–сателит, без изместване).</summary>
    [JsonIgnore, Browsable(false)] public double Radius => (SunTeeth + PlanetTeeth) * Module / Math.Cos(HelixAngle * Math.PI / 180) / 2;
    [JsonIgnore, Browsable(false)] public double Disc => PlateD > 0 ? PlateD : Math.Ceiling((2 * Radius + 2 * PinD + 12) / 5) * 5;

    public override string? Validate()
    {
        if (Module <= 0) return "Модулът трябва да е по-голям от 0.";
        if (SunTeeth < 5 || PlanetTeeth < 5) return "Зъбите на слънчевото и на сателита трябва да са поне 5.";
        if (Planets < 2 || Planets > 12) return "Сателитите трябва да са от 2 до 12.";
        if (PinD <= 0 || PinLength <= 0 || Thickness <= 0 || Gap < 0) return "Щифтът, дебелината и дължината трябва да са по-големи от 0 (хлабината — не отрицателна).";
        if (2 * Radius * Math.Sin(Math.PI / Planets) <= PinD + 1) return "Щифтовете се допират — твърде много сателити или твърде дебели щифтове.";
        if (Disc / 2 < Radius + PinD / 2 + 2) return $"Дискът е малък: Ø трябва да е поне {F(Math.Ceiling(2 * (Radius + PinD / 2 + 2)))} мм.";
        if (BoreD < 0 || BoreD > 0 && BoreD / 2 > Radius - PinD / 2 - 2) return "Централният отвор стига до щифтовете.";
        return null;
    }

    public List<Point> PinCenters() => Enumerable.Range(0, Planets)
        .Select(k => { double a = 2 * Math.PI * k / Planets; return new Point(Radius * Math.Cos(a), Radius * Math.Sin(a)); }).ToList();

    protected override List<Csg.Poly> Body()
    {
        // направо като затворена мрежа: горната стена на диска има „отвори“ там, където излизат щифтовете
        var kit = new MeshKit();
        int seg = Math.Clamp((int)(Disc * 0.8), 48, 240);
        double z0 = -Gap - Thickness, z1 = -Gap, z2 = z1 + PinLength;
        var disc = CirclePoints(new Point(0, 0), Disc / 2, seg);
        var bore = BoreD > 0 ? CirclePoints(new Point(0, 0), BoreD / 2, Math.Clamp((int)(BoreD * 1.5), 24, 96)) : null;
        var pins = PinCenters().Select(c => CirclePoints(c, PinD / 2, 32)).ToList();
        static List<Point3D> At(IEnumerable<Point> pts, double z) => pts.Select(p => new Point3D(p.X, p.Y, z)).ToList();
        void Cap(List<Point> outer, List<List<Point>> holes, double z, bool down)
        {
            foreach (var t in Triangulator.Triangulate(outer, holes))
                kit.Tri(new Point3D(t[0].X, t[0].Y, z), new Point3D(t[1].X, t[1].Y, z), new Point3D(t[2].X, t[2].Y, z), down);
        }
        kit.Tube(At(disc, z0), At(disc, z1), false);
        var bottom = new List<List<Point>>();
        if (bore != null) { bottom.Add(bore); kit.Tube(At(bore, z0), At(bore, z1), true); }
        Cap(disc, bottom, z0, true);
        Cap(disc, bottom.Concat(pins).ToList(), z1, false);
        foreach (var p in pins)
        {
            kit.Tube(At(p, z1), At(p, z2), false);
            Cap(p, new List<List<Point>>(), z2, false);
        }
        return kit.ToPolys();
    }

    public override List<Entity2D> Drawing()
    {
        double R = Disc / 2, off = Off(Disc);
        var o = new Point(0, 0);
        var l = new List<Entity2D> { new CircleEntity { Center = o, Radius = R }, new CircleEntity { Center = o, Radius = Radius, Layer = "Оси" } };
        if (BoreD > 0) l.Add(new CircleEntity { Center = o, Radius = BoreD / 2 });
        foreach (var c in PinCenters()) { l.Add(new CircleEntity { Center = c, Radius = PinD / 2 }); l.AddRange(Cross(c, PinD / 2 + 2)); }
        l.AddRange(Cross(o, R));
        l.Add(DiaDim(new Point(-R, -R), new Point(R, -R), -off));
        // изглед отстрани: дискът и щифтовете нагоре
        double x0 = R + 2 * off;
        l.Add(Rc(x0, -R, x0 + Thickness, R));
        foreach (double y in new[] { Radius, -Radius })
            l.Add(Rc(x0 + Thickness, y - PinD / 2, x0 + Thickness + PinLength, y + PinD / 2));
        if (BoreD > 0) l.Add(Rc(x0, -BoreD / 2, x0 + Thickness, BoreD / 2, "Скрити"));
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + Thickness + PinLength + 3, 0), "Оси"));
        l.Add(Dim(new Point(x0, -R), new Point(x0 + Thickness, -R), -off));
        l.Add(Dim(new Point(x0 + Thickness, Radius + PinD / 2), new Point(x0 + Thickness + PinLength, Radius + PinD / 2), off * 0.6));
        l.Add(Note(-R, -R - off - Math.Max(6, off * 0.8), Disc,
            $"{Planets} щифта Ø{F(PinD)} на Ø{F(Math.Round(2 * Radius, 3))} (междуосие слънце–сателит a = {F(Math.Round(Radius, 3))}), през {F(Math.Round(360.0 / Planets, 3))}°"));
        return l;
    }
}
