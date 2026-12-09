using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;
using static RadoCAD.Model.Geo;

namespace RadoCAD.Model;

/// <summary>
/// Червяк (ZA — прав профил в осовото сечение, дясна или лява резба): осов модул m, брой заходи z₁, коефициент на диаметъра q
/// (d₁ = q·m), ъгъл на профила α (осов), дължина на нарязаната част; по желание — вал от двете страни.
/// Оста е Z (от 0 до L, валовете — извън), нулата — оста; резбата е винтова повърхнина с ход pz = z₁·π·m.
/// </summary>
public class WormTemplate : TemplateFeature
{
    [DisplayName("Осов модул m (мм)")] public double Module { get; set; } = 2;
    [DisplayName("Брой заходи z₁")] public int Starts { get; set; } = 1;
    [DisplayName("Коефициент на диаметъра q (d₁ = q·m)")] public double Q { get; set; } = 10;
    [DisplayName("Ъгъл на профила α (°, осов)")] public double PressureAngle { get; set; } = 20;
    [DisplayName("Дължина на резбата L (мм)")] public double Length { get; set; } = 40;
    [DisplayName("Вал Ø (мм, 0 = без вал)")] public double ShaftD { get; set; } = 12;
    [DisplayName("Вал — дължина от всяка страна (мм)")] public double ShaftLength { get; set; } = 20;
    [DisplayName("Лява резба")] public bool LeftHand { get; set; }

    /// <summary>Червячното колело, с което червякът зацепва.</summary>
    [Browsable(false)] public string? MateLink { get; set; }
    [Browsable(false)] public double MateAngle { get; set; }

    public override string Kind() => "Шаблон: червяк";
    public override string Title() => "Червяк (червячна предавка)";
    public override string PartName() => $"Червяк m{F(Module)} z₁={Starts} q{F(Q)}" + (LeftHand ? " ляв" : "");
    public override string Summary() => $"m{F(Module)}, z₁ = {Starts}, q = {F(Q)}, d₁ = {F(Math.Round(PitchD, 3))}, γ = {F(Math.Round(LeadAngle * 180 / Math.PI, 3))}°, L = {F(Length)}" + (ShaftD > 0 ? $", вал Ø{F(ShaftD)}" : "") + (LeftHand ? ", лява резба" : ", дясна резба");

    static double Rad(double d) => d * Math.PI / 180;
    [JsonIgnore, Browsable(false)] public double PitchD => Q * Module;
    [JsonIgnore, Browsable(false)] public double TipD => PitchD + 2 * Module;
    [JsonIgnore, Browsable(false)] public double RootD => PitchD - 2.5 * Module;
    /// <summary>Осова стъпка px = π·m.</summary>
    [JsonIgnore, Browsable(false)] public double AxialPitch => Math.PI * Module;
    /// <summary>Ход pz = z₁·px.</summary>
    [JsonIgnore, Browsable(false)] public double Lead => Starts * AxialPitch;
    /// <summary>Ъгъл на подема γ = arctg(z₁/q).</summary>
    [JsonIgnore, Browsable(false)] public double LeadAngle => Math.Atan(Starts / Q);

    public override string? Validate()
    {
        if (Module <= 0) return "Модулът трябва да е по-голям от 0.";
        if (Starts < 1 || Starts > 8) return "Заходите трябва да са от 1 до 8.";
        if (Q < 5 || Q > 25) return "Коефициентът на диаметъра q трябва да е от 5 до 25 (обикновено 8–12,5).";
        if (PressureAngle < 10 || PressureAngle > 30) return "Ъгълът на профила трябва да е от 10° до 30°.";
        if (Length < AxialPitch) return $"Дължината трябва да е поне една стъпка ({F(Math.Round(AxialPitch, 2))} мм).";
        if (ShaftD < 0 || ShaftD > 0 && ShaftD >= RootD) return $"Валът трябва да е по-тънък от петата на червяка (Ø{F(Math.Round(RootD, 2))}).";
        if (ShaftD > 0 && ShaftLength <= 0) return "Дължината на вала трябва да е по-голяма от 0.";
        if (RootD <= 0) return "Червякът е твърде тънък — увеличете q.";
        return null;
    }

    /// <summary>Радиусът на осовия профил при осово отместване u (периодичен с px; резбата е при u = 0).</summary>
    public double ProfileR(double u)
    {
        double px = AxialPitch, m = Module, ta = Math.Tan(Rad(PressureAngle));
        u -= Math.Floor(u / px + 0.5) * px;   // в [−px/2, px/2)
        double a = Math.Abs(u), tTip = px / 4 - m * ta, tRoot = px / 4 + 1.25 * m * ta;
        if (a <= tTip) return TipD / 2;
        if (a >= tRoot) return RootD / 2;
        return PitchD / 2 + (px / 4 - a) / ta;
    }

    const int K = 40;   // точки на една стъпка в напречното сечение

    /// <summary>Напречното сечение при z = 0 (обратно на часовника): R(φ) = профил(−pz·φ/2π); при лява резба усукването
    /// по z е в обратна посока (rot → −rot).</summary>
    public List<Point> Section(double rot = 0)
    {
        // сечението е огледално симетрично (профилът е симетричен) — ръката е само в посоката на усукване по z
        return SectionRight(LeftHand ? -rot : rot);
    }

    List<Point> SectionRight(double rot)
    {
        int n = K * Starts;
        var l = new List<Point>(n);
        for (int i = 0; i < n; i++)
        {
            double phi = 2 * Math.PI * i / n, r = ProfileR(-Lead * phi / (2 * Math.PI));
            l.Add(new Point(r * Math.Cos(phi + rot), r * Math.Sin(phi + rot)));
        }
        return l;
    }

    int ShaftSeg => Math.Clamp((int)(ShaftD * 2), 24, 72);

    protected override List<Csg.Poly> Body()
    {
        var kit = new MeshKit();
        // слоеве по z: всеки е сечението, завъртяно на 2π·z/pz (дясна резба)
        int layers = Math.Max(2, (int)Math.Ceiling(Length / (AxialPitch / K)));
        static List<Point3D> At(IEnumerable<Point> pts, double z) => pts.Select(p => new Point3D(p.X, p.Y, z)).ToList();
        List<Point3D>? prev = null, first = null;
        for (int k = 0; k <= layers; k++)
        {
            double z = Length * k / layers;
            var ring = At(Section(2 * Math.PI * z / Lead), z);
            if (prev != null) kit.Tube(prev, ring, false);
            else first = ring;
            prev = ring;
        }
        var up = new Vector3D(0, 0, 1);
        var c0 = new Point3D(0, 0, 0); var c1 = new Point3D(0, 0, Length);
        if (ShaftD > 0)
        {
            var sh = CirclePoints(new Point(0, 0), ShaftD / 2, ShaftSeg);
            kit.Strip(At(sh, 0), first!, c0, up, true);
            kit.Strip(At(sh, Length), prev!, c1, up, false);
            double s0 = -ShaftLength, s1 = Length + ShaftLength;
            kit.Tube(At(sh, s0), At(sh, 0), false);
            kit.Tube(At(sh, Length), At(sh, s1), false);
            kit.Strip(new[] { new Point3D(0, 0, s0) }, At(sh, s0), new Point3D(0, 0, s0), up, true);
            kit.Strip(new[] { new Point3D(0, 0, s1) }, At(sh, s1), new Point3D(0, 0, s1), up, false);
        }
        else
        {
            kit.Strip(new[] { c0 }, first!, c0, up, true);
            kit.Strip(new[] { c1 }, prev!, c1, up, false);
        }
        return kit.ToPolys();
    }

    public override List<Entity2D> Drawing()
    {
        // изглед отстрани: оста по X, резбата — върхове/пети и наклонени линии на нишките
        double L = Length, ra = TipD / 2, rf = RootD / 2, off = Off(Math.Max(L, TipD));
        double s0 = ShaftD > 0 ? -ShaftLength : 0, s1 = ShaftD > 0 ? L + ShaftLength : L;
        var l = new List<Entity2D> { Rc(0, -ra, L, ra) };
        l.Add(Ln(new Point(0, rf), new Point(L, rf), "Тънки"));
        l.Add(Ln(new Point(0, -rf), new Point(L, -rf), "Тънки"));
        l.Add(Ln(new Point(s0 - 3, 0), new Point(s1 + 3, 0), "Оси"));
        l.Add(Ln(new Point(0, PitchD / 2), new Point(L, PitchD / 2), "Оси"));
        double tg = Math.Tan(LeadAngle);   // наклонът на нишката спрямо напречното сечение
        for (double x = AxialPitch / 2; x < L; x += AxialPitch)
        {
            double dx = 2 * ra * tg;
            if (x + dx <= L) l.Add(LeftHand ? Ln(new Point(x, ra), new Point(x + dx, -ra), "Тънки") : Ln(new Point(x, -ra), new Point(x + dx, ra), "Тънки"));
        }
        if (ShaftD > 0)
        {
            l.Add(Rc(s0, -ShaftD / 2, 0, ShaftD / 2));
            l.Add(Rc(L, -ShaftD / 2, s1, ShaftD / 2));
            l.Add(DiaDim(new Point(s1, -ShaftD / 2), new Point(s1, ShaftD / 2), off * 0.6));
        }
        l.Add(DiaDim(new Point(0, -ra), new Point(0, ra), -off * 0.8));
        l.Add(Dim(new Point(0, -ra), new Point(L, -ra), -off));
        var rows = new[]
        {
            $"Осов модул m = {F(Module)}, заходи z₁ = {Starts}, q = {F(Q)}, α = {F(PressureAngle)}° (ZA), резба {(LeftHand ? "лява" : "дясна")}",
            $"d₁ = {F(Math.Round(PitchD, 3))}, da₁ = {F(Math.Round(TipD, 3))}, df₁ = {F(Math.Round(RootD, 3))}",
            $"Стъпка px = {F(Math.Round(AxialPitch, 4))}, ход pz = {F(Math.Round(Lead, 4))}, γ = {F(Math.Round(LeadAngle * 180 / Math.PI, 4))}°",
        };
        double ty = -ra - off - Math.Max(6, off * 0.8), th = Math.Clamp(TipD * 0.06, 2.5, 6);
        for (int i = 0; i < rows.Length; i++) l.Add(Note(s0, ty - i * th * 1.7, Math.Max(L, TipD), rows[i]));
        return l;
    }
}

/// <summary>Червячна предавка: червяк + червячно колело (цилиндрично косозъбо с β = γ, кръстосани оси под 90°).</summary>
public static class WormPair
{
    /// <summary>Нормалният ъгъл на профила на колелото за осов ъгъл α на червяка: tg αn = tg α·cos γ.</summary>
    public static double NormalAngle(WormTemplate w) => Math.Atan(Math.Tan(w.PressureAngle * Math.PI / 180) * Math.Cos(w.LeadAngle)) * 180 / Math.PI;

    /// <summary>Нагажда колелото към червяка: челен модул = осовия m, β = γ (дясно), нормален ъгъл αn.</summary>
    public static void AdaptWheel(WormTemplate w, GearTemplate g)
    {
        g.HelixAngle = (w.LeftHand ? -1 : 1) * Math.Round(w.LeadAngle * 180 / Math.PI, 9);
        g.Module = w.Module * Math.Cos(w.LeadAngle);
        g.PressureAngle = NormalAngle(w);
        g.ProfileShift = 0;
    }

    /// <summary>Червяк за колелото g (осовият модул = челния на колелото); дължина ≈ (11 + 0,06·z₂)·m + 2m.</summary>
    public static WormTemplate For(GearTemplate g, int starts = 1, double q = 10)
    {
        var w = new WormTemplate { Module = Math.Round(g.TransverseModule, 6), Starts = starts, Q = q, MateLink = g.Link };
        w.Length = Math.Ceiling(((11 + 0.06 * g.Teeth) * w.Module + 2 * w.Module) / 5) * 5;
        w.ShaftD = Math.Max(0, Math.Floor(w.RootD * 0.8 / 2) * 2);
        if (w.ShaftD < 4) w.ShaftD = 0;
        w.ShaftLength = Math.Max(10, Math.Round(w.Length / 2 / 5) * 5);
        return w;
    }

    public static string? Check(GearTemplate g, WormTemplate w)
    {
        if (Math.Abs(g.TransverseModule - w.Module) > 1e-6) return "Челният модул на колелото трябва да е равен на осовия модул на червяка.";
        if (Math.Abs(g.HelixAngle - (w.LeftHand ? -1 : 1) * w.LeadAngle * 180 / Math.PI) > 1e-6) return $"Наклонът на колелото трябва да е равен на ъгъла на подема на червяка γ = {F(Math.Round(w.LeadAngle * 180 / Math.PI, 4))}° ({(w.LeftHand ? "ляво" : "дясно")}).";
        if (Math.Abs(g.ProfileShift) > 1e-9) return "Колелото на червячна предавка тук е без изместване (x = 0).";
        if (g.Teeth < 20) return "Червячното колело трябва да има поне 20 зъба.";
        return null;
    }

    public static double CenterDistance(GearTemplate g, WormTemplate w) => (g.PitchD + w.PitchD) / 2;

    /// <summary>Предавателно число i = z₂/z₁.</summary>
    public static double Ratio(GearTemplate g, WormTemplate w) => (double)g.Teeth / w.Starts;

    /// <summary>К.п.д. при червяк — вход: η = tg γ / tg(γ + ρ′), ρ′ = arctg(μ / cos αn).</summary>
    public static double Efficiency(WormTemplate w, double mu)
    {
        double g = w.LeadAngle, rho = Math.Atan(mu / Math.Cos(NormalAngle(w) * Math.PI / 180));
        return Math.Tan(g) / Math.Tan(g + rho);
    }

    /// <summary>Самоспиращ ли е (колелото не може да върти червяка): γ ≤ ρ′.</summary>
    public static bool SelfLocking(WormTemplate w, double mu)
        => w.LeadAngle <= Math.Atan(mu / Math.Cos(NormalAngle(w) * Math.PI / 180));

    /// <summary>
    /// Мястото на червяка: оста му е по допирателната към колелото в посока w.MateAngle (° в рамката на колелото без
    /// завъртането му), на междуосието a, по средата на ширината на колелото; оста X на червяка гледа към колелото.
    /// Завъртян е така, че впадината на резбата да е срещу зъба на колелото в точката на допир.
    /// </summary>
    public static Frame3D Pose(Frame3D wheel, GearTemplate g, WormTemplate w)
    {
        var z = new Vector3D(0, 0, 1);
        double local = w.MateAngle * Math.PI / 180 - g.Spin, a = CenterDistance(g, w), r2 = g.PitchD / 2;
        // зъбът на колелото в средната равнина е завъртян с Twist/2; δ — от оста на зъба до точката на допир
        // без свиване по стъпката — фазата е непрекъсната при въртене
        double d = local - g.Twist / 2;
        double psi = 2 * Math.PI / w.Lead * (w.AxialPitch / 2 - w.Length / 2 + d * r2);
        if (w.LeftHand) psi = -psi;   // лявата резба е огледална: впадината е на същото място при обратно завъртане
        // рамка на червяка: начало на a по посоката, на половин ширина; X → към колелото, Z → по допирателната
        var u = new Vector3D(Math.Cos(local), Math.Sin(local), 0);
        var t = new Vector3D(-Math.Sin(local), Math.Cos(local), 0);
        var o = new Point3D(0, 0, 0) + u * a + z * (g.Width / 2) - t * (w.Length / 2);
        var basis = PolyUtil.Basis(-u, z, t, o);
        return wheel.Compose(basis).Compose(Frame3D.AxisAngle(z, psi));
    }
}
