using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Конично колело с прави зъби (0.31): същият шаблон „Зъбно колело“ с „насрещно колело“ BevelMate > 0.
/// Оси под 90°, делителен ъгъл δ = arctg(z/z₂); модулът е на голямата (външната) страна; зъбите се стесняват към
/// върха на конуса. Профилът е еволвентен по Тредголд — на допълнителния конус, като на въображаемо цилиндрично колело
/// с zv = z/cos δ зъба. Оста е Z, делителната окръжност е в z = 0, върхът на конуса — в (0, 0, Re·cos δ).
/// </summary>
public partial class GearTemplate
{
    /// <summary>Конично: броят зъби на насрещното колело (0 = цилиндрично).</summary>
    [DisplayName("Конично — зъби на насрещното колело (0 = цилиндрично)")] public int BevelMate { get; set; }

    [JsonIgnore, Browsable(false)] public bool IsBevel => BevelMate > 0;
    /// <summary>Делителният ъгъл δ (рад).</summary>
    [JsonIgnore, Browsable(false)] public double BevelAngle => IsBevel ? Math.Atan2(Teeth, BevelMate) : 0;
    /// <summary>Външното конусно разстояние Re = d/(2·sin δ).</summary>
    [JsonIgnore, Browsable(false)] public double ConeDistance => Module / 2 * Math.Sqrt((double)Teeth * Teeth + (double)BevelMate * BevelMate);
    /// <summary>Средният делителен диаметър dm = d·(1 − 0,5·b/Re).</summary>
    [JsonIgnore, Browsable(false)] public double MeanD => IsBevel ? PitchD * (1 - 0.5 * Width / ConeDistance) : PitchD;
    [JsonIgnore, Browsable(false)] public double MeanModule => IsBevel ? Module * (1 - 0.5 * Width / ConeDistance) : Module;
    /// <summary>Въображаемият брой зъби zv = z/cos δ.</summary>
    [JsonIgnore, Browsable(false)] public double VirtualTeeth => IsBevel ? Teeth / Math.Cos(BevelAngle) : Teeth;
    /// <summary>Височината на върха на конуса над делителната окръжност.</summary>
    [JsonIgnore, Browsable(false)] public double ApexZ => ConeDistance * Math.Cos(BevelAngle);

    string BevelName() => $"Конично колело m{F(Module)} z{Teeth}/{BevelMate}";
    string BevelSummary() => $"конично m{F(Module)}, z{Teeth} (насрещно z{BevelMate}), δ = {F(Math.Round(BevelAngle * 180 / Math.PI, 3))}°, α{F(PressureAngle)}°, b{F(Width)}, " +
                             $"Re = {F(Math.Round(ConeDistance, 3))}, Ø{F(Math.Round(PitchD, 3))}" + (BoreD > 0 ? $", отвор Ø{F(BoreD)}" + (HasKeyway ? $" шп. {F(Key()!.Value.B)}" : "") : "")
                             + (HasHub ? $", главина Ø{F(HubD)}×{F(HubLength)}" : "");

    // размерите на въображаемото колело (на голямата страна)
    double Rv => Module * VirtualTeeth / 2;
    /// <summary>Радиусът по допълнителния конус на „ядрото“ под петите (там свършват челата на зъбите).</summary>
    double CoreRho => Rv - 2.25 * Module;
    double Shrink => (ConeDistance - Width) / ConeDistance;

    string? BevelValidate()
    {
        if (BevelMate < 6 || BevelMate > 400) return "Зъбите на насрещното конично колело трябва да са от 6 до 400.";
        if (Math.Abs(HelixAngle) > 1e-9) return "Коничното колело тук е само с прави зъби (β = 0).";
        if (Math.Abs(ProfileShift) > 1e-9) return "Коничното колело тук е без изместване на профила (x = 0).";
        double dg = BevelAngle * 180 / Math.PI;
        if (dg < 8 || dg > 82) return $"Делителният ъгъл δ = {F(Math.Round(dg, 1))}° трябва да е от 8° до 82° — предавателното число е твърде голямо.";
        if (VirtualTeeth < 12) return $"Твърде малко зъби (zv = {F(Math.Round(VirtualTeeth, 1))}) — зъбите се подрязват; увеличете z.";
        if (Width > ConeDistance / 3 + 1e-9) return $"Ширината на зъба трябва да е до Re/3 = {F(Math.Round(ConeDistance / 3, 2))} мм.";
        if (HubBoth) return "Коничното колело има главина само отзад — махнете „от двете страни“.";
        if (BoreD < 0 || HubD < 0 || HubLength < 0) return "Отворът и главината не могат да са отрицателни (0 = няма).";
        double cos = Math.Cos(BevelAngle), rci = CoreRho * cos * Shrink;
        if (CoreRho <= 0) return "Колелото е твърде малко за този модул.";
        if (BoreD > 0)
        {
            if (Keyway && Key() == null) return "Шпонков канал по DIN 6885 има за вал от Ø6 до Ø230 — махнете отметката или сменете отвора.";
            if (BoreTop >= rci - Math.Max(1, 0.5 * Module)) return $"Отворът е твърде голям — най-много около Ø{F(Math.Floor((rci - Math.Max(1, 0.5 * Module)) * 2))} (откъм малката страна на зъбите).";
        }
        if (HasHub)
        {
            if (HubD / 2 <= BoreTop + 1) return "Главината трябва да е по-широка от отвора (с шпонковия канал) — поне с 2 мм по диаметъра.";
            if (HubD / 2 >= CoreRho * cos - 0.5) return $"Главината трябва да е по-тясна от Ø{F(Math.Round(2 * CoreRho * cos - 1, 1))}.";
        }
        return null;
    }

    /// <summary>Половината ъгъл на зъба на въображаемото колело при радиус R (x = 0, без преходна крива).</summary>
    double BevelHalf(double R)
    {
        double a = PressureAngle * Math.PI / 180, rb = Rv * Math.Cos(a);
        double aR = Math.Acos(Math.Clamp(rb / Math.Max(R, rb), -1, 1));
        return Math.PI / (2 * VirtualTeeth) + (Math.Tan(a) - a) - (Math.Tan(aR) - aR);
    }

    /// <summary>Контурът на въображаемото колело в полярни координати (ρ, φ) и началата на секторите на зъбите
    /// (сектор i е от φ = 2πi/zv − π/zv); последната точка не повтаря първата.</summary>
    public (List<(double Rho, double Phi)> Pts, List<int> Starts) BevelOutline()
    {
        double zv = VirtualTeeth, m = Module, ra = Rv + m, rf = Rv - 1.25 * m, lim = Math.PI / zv, step = 2 * Math.PI / zv;
        const int NR = 16;
        var fl = new List<(double R, double A)>();
        for (int k = 0; k < NR; k++)
        {
            double R = rf + (ra - rf) * (1 - Math.Cos(Math.PI * k / (NR - 1))) / 2;
            fl.Add((R, Math.Clamp(BevelHalf(R), 0, lim * 0.98)));
        }
        var l = new List<(double, double)>();
        var starts = new List<int>();
        double a0 = fl[0].A, tip = fl[^1].A;
        for (int i = 0; i < Teeth; i++)
        {
            double c = step * i;
            starts.Add(l.Count);
            for (int k = 0; k < 3; k++) l.Add((rf, c - lim + (lim - a0) * k / 3));
            foreach (var (R, A) in fl) l.Add((R, c - A));
            for (int k = 1; k < 4; k++) l.Add((ra, c - tip + 2 * tip * k / 4));
            for (int k = fl.Count - 1; k >= 0; k--) l.Add((fl[k].R, c + fl[k].A));
            for (int k = 1; k < 3; k++) l.Add((rf, c + a0 + (lim - a0) * k / 3));
        }
        return (l, starts);
    }

    /// <summary>Точка от допълнителния конус (голямата страна): ρ — разстояние от върха му, φ — ъгъл в развивката.</summary>
    public Point3D BackCone(double rho, double phi)
    {
        double d = BevelAngle, th = phi / Math.Cos(d), r = rho * Math.Cos(d);
        return new Point3D(r * Math.Cos(th), r * Math.Sin(th), -PitchD / 2 * Math.Tan(d) + rho * Math.Sin(d));
    }

    /// <summary>Подобие към върха на конуса с коефициент k (малката страна на зъбите: k = (Re − b)/Re).</summary>
    Point3D ToApex(Point3D p, double k) { double h = ApexZ; return new Point3D(p.X * k, p.Y * k, h + (p.Z - h) * k); }

    List<Csg.Poly> BevelBody()
    {
        var kit = new MeshKit();
        var (pts, starts) = BevelOutline();
        double k = Shrink, zv = VirtualTeeth, lim = Math.PI / zv, step = 2 * Math.PI / zv, rc = CoreRho;
        int n = pts.Count;
        var back = pts.Select(p => BackCone(p.Rho, p.Phi)).ToList();
        var front = back.Select(p => ToApex(p, k)).ToList();
        kit.Tube(back, front, false);

        // ядрото: K точки на зъб по ρ = rc
        const int K = 6;
        var core2 = new List<(double Rho, double Phi)>();
        for (int i = 0; i < Teeth; i++)
            for (int j = 0; j < K; j++) core2.Add((rc, step * i - lim + step * j / K));
        var coreB = core2.Select(p => BackCone(p.Rho, p.Phi)).ToList();
        var coreF = coreB.Select(p => ToApex(p, k)).ToList();

        // челата на зъбите — триангулирани в развивката на допълнителния конус
        static Point P2((double Rho, double Phi) p) => new(p.Rho * Math.Cos(p.Phi), p.Rho * Math.Sin(p.Phi));
        for (int i = 0; i < Teeth; i++)
        {
            int s0 = starts[i], s1 = i + 1 < Teeth ? starts[i + 1] : n;
            var poly = new List<Point>();
            var mapB = new Dictionary<Point, Point3D>();
            var mapF = new Dictionary<Point, Point3D>();
            void Add((double Rho, double Phi) p2, Point3D b, Point3D f) { var q = P2(p2); if (mapB.ContainsKey(q)) return; poly.Add(q); mapB[q] = b; mapF[q] = f; }
            for (int j = s0; j <= s1; j++)
            {
                int jj = j % n;
                var pp = j == n ? (pts[0].Rho, pts[0].Phi + step * Teeth) : pts[jj];
                Add(pp, back[jj], front[jj]);
            }
            for (int j = K; j >= 0; j--)
            {
                int idx = i * K + j, ii = idx % core2.Count;
                var pp = idx == core2.Count ? (rc, core2[0].Phi + step * Teeth) : core2[ii];
                Add(pp, coreB[ii], coreF[ii]);
            }
            kit.Face(poly, null, mapB, q => { double r = Math.Sqrt(q.X * q.X + q.Y * q.Y); return BackCone(r, Math.Atan2(q.Y, q.X)); }, true);
            kit.Face(poly, null, mapF, q => { double r = Math.Sqrt(q.X * q.X + q.Y * q.Y); return ToApex(BackCone(r, Math.Atan2(q.Y, q.X)), k); }, false);
        }

        // гърбът (равнина през ядрото), главината, отворът и предното чело
        var up = new Vector3D(0, 0, 1);
        double zb = coreB[0].Z, zf = coreF[0].Z, zLo = HasHub ? zb - HubLength : zb;
        List<Point3D> At(IEnumerable<Point> p, double z) => p.Select(q => new Point3D(q.X, q.Y, z)).ToList();
        var bore = Bore();
        if (HasHub)
        {
            var hub = Geo.CirclePoints(new Point(0, 0), HubD / 2, HubSeg);
            kit.Strip(At(hub, zb), coreB, new Point3D(0, 0, zb), up, true);
            kit.Tube(At(hub, zLo), At(hub, zb), false);
            var c = new Point3D(0, 0, zLo);
            if (bore != null) kit.Strip(At(bore, zLo), At(hub, zLo), c, up, true);
            else kit.Strip(new[] { c }, At(hub, zLo), c, up, true);
        }
        else if (bore != null) kit.Strip(At(bore, zb), coreB, new Point3D(0, 0, zb), up, true);
        else kit.Strip(new[] { new Point3D(0, 0, zb) }, coreB, new Point3D(0, 0, zb), up, true);
        if (bore != null)
        {
            kit.Strip(At(bore, zf), coreF, new Point3D(0, 0, zf), up, false);
            kit.Tube(At(bore, zLo), At(bore, zf), true);
        }
        else kit.Strip(new[] { new Point3D(0, 0, zf) }, coreF, new Point3D(0, 0, zf), up, false);
        return kit.ToPolys();
    }

    List<Entity2D> BevelDrawing()
    {
        // сечение по оста (оста — вертикална, голямата страна долу): дясната половина в разрез, лявата — изглед
        double d = BevelAngle, cos = Math.Cos(d), sin = Math.Sin(d), m = Module, k = Shrink, h = ApexZ;
        double rv = Rv, ra = rv + m, rf = rv - 1.25 * m, rc = CoreRho;
        Point B(double rho) => new(rho * cos, -PitchD / 2 * Math.Tan(d) + rho * sin);   // по допълнителния конус
        Point S(Point p) => new(p.X * k, h + (p.Y - h) * k);                            // към върха
        var tipB = B(ra); var rootB = B(rf); var coreB = B(rc);
        var tipF = S(tipB); var coreF = S(coreB);
        double zb = coreB.Y, zf = coreF.Y, zLo = HasHub ? zb - HubLength : zb, br = BoreD / 2, hr = HasHub ? HubD / 2 : 0;
        double da = 2 * tipB.X, off = Off(da);
        var l = new List<Entity2D>();
        foreach (int s in new[] { 1, -1 })
        {
            Point M(Point p) => new(s * p.X, p.Y);
            var prof = new List<Point> { M(coreB), M(tipB), M(tipF), M(coreF) };
            if (br > 0) prof.Add(M(new Point(br, zf))); else prof.Add(new Point(0, zf));
            if (HasHub)
            {
                prof.Add(M(new Point(br, zLo))); prof.Add(M(new Point(hr, zLo))); prof.Add(M(new Point(hr, zb)));
            }
            else prof.Add(M(new Point(br, zb)));
            for (int i = 0; i + 1 < prof.Count; i++) l.Add(Ln(prof[i], prof[i + 1]));
            l.Add(Ln(prof[^1], prof[0]));
            l.Add(Ln(M(rootB), M(S(rootB)), "Тънки"));
            l.Add(Ln(M(B(rv)), new Point(0, h), "Оси"));   // делителният конус до върха
        }
        l.Add(Ln(new Point(0, zLo - 3), new Point(0, h + 3), "Оси"));
        l.Add(DiaDim(new Point(-tipB.X, tipB.Y), new Point(tipB.X, tipB.Y), -(tipB.Y - zLo) - off));
        if (br > 0) l.Add(DiaDim(new Point(-br, zLo), new Point(br, zLo), -off * 0.6));
        l.Add(Dim(new Point(tipB.X, tipB.Y), new Point(tipF.X, tipF.Y), off * 0.6));
        var rows = new List<string>
        {
            $"Конично колело с прави зъби, оси под 90°",
            $"Модул (външен) m = {F(m)}, z = {Teeth}, насрещно z = {BevelMate}, α = {F(PressureAngle)}°",
            $"Делителен ъгъл δ = {F(Math.Round(d * 180 / Math.PI, 4))}°, Re = {F(Math.Round(ConeDistance, 3))}, b = {F(Width)}",
            $"d = {F(Math.Round(PitchD, 3))}, da = {F(Math.Round(TipD, 3))}, dm = {F(Math.Round(MeanD, 3))}, zv = {F(Math.Round(VirtualTeeth, 2))}",
        };
        if (HasKeyway) rows.Add($"Шпонков канал {F(Key()!.Value.B)} JS9, t2 = {F(Key()!.Value.T2)} (DIN 6885)");
        double ty = zLo - 2 * off - Math.Max(6, off * 0.8), th = Math.Clamp(da * 0.045, 2.5, 7);
        for (int i = 0; i < rows.Count; i++) l.Add(Note(-da / 2, ty - i * th * 1.7, da, rows[i]));
        return l;
    }
}

/// <summary>Конична двойка с прави зъби, оси под 90° (0.31).</summary>
public static class BevelPair
{
    /// <summary>Превръща g в конично за насрещно колело с z2 зъба и връща насрещното (свързано с g).</summary>
    public static GearTemplate Mate(GearTemplate g, int z2)
    {
        var m = new GearTemplate
        {
            Module = g.Module, PressureAngle = g.PressureAngle, Teeth = z2, BevelMate = g.Teeth, Width = g.Width,
            Keyway = g.Keyway, HubD = 0, HubLength = g.HubLength, MateLink = g.Link,
        };
        double rci = (m.PitchD / 2 / Math.Cos(m.BevelAngle) - 2.25 * m.Module) * Math.Cos(m.BevelAngle) * (m.ConeDistance - m.Width) / m.ConeDistance;
        m.BoreD = Math.Max(0, Math.Floor(rci * 2 * 0.55 / 5) * 5);
        if (m.BoreD < 8) m.BoreD = 0;
        return m;
    }

    /// <summary>Нагажда първото колело към конично за насрещно с z2 зъба (β = 0, x = 0, ширина до Re/3).</summary>
    public static void Adapt(GearTemplate g, int z2)
    {
        g.BevelMate = z2; g.HelixAngle = 0; g.ProfileShift = 0; g.HubBoth = false;
        g.Width = Math.Min(g.Width, Math.Floor(g.ConeDistance / 3 * 10) / 10);
    }

    public static string? Check(GearTemplate a, GearTemplate b)
    {
        if (a.IsBevel != b.IsBevel) return "Коничното колело зацепва само с конично.";
        if (Math.Abs(a.Module - b.Module) > 1e-9) return "Колелата трябва да са с еднакъв модул.";
        if (Math.Abs(a.PressureAngle - b.PressureAngle) > 1e-9) return "Колелата трябва да са с еднакъв ъгъл на зацепване.";
        if (a.BevelMate != b.Teeth || b.BevelMate != a.Teeth) return "При конична двойка „насрещното“ на всяко колело е броят зъби на другото.";
        return null;
    }

    public static double Ratio(GearTemplate a, GearTemplate b) => (double)b.Teeth / a.Teeth;

    /// <summary>Препокриване εα на въображаемите цилиндрични колела (на средата на зъба).</summary>
    public static double ContactRatio(GearTemplate a, GearTemplate b)
    {
        double al = a.PressureAngle * Math.PI / 180, m = a.Module;
        double r1 = m * a.VirtualTeeth / 2, r2 = m * b.VirtualTeeth / 2;
        double rb1 = r1 * Math.Cos(al), rb2 = r2 * Math.Cos(al), ra1 = r1 + m, ra2 = r2 + m;
        return (Math.Sqrt(ra1 * ra1 - rb1 * rb1) + Math.Sqrt(ra2 * ra2 - rb2 * rb2) - (r1 + r2) * Math.Sin(al)) / (Math.PI * m * Math.Cos(al));
    }

    /// <summary>
    /// Мястото на насрещното колело: оста му е перпендикулярна на оста на a, в посока b.MateAngle (° в рамката на a без
    /// завъртането му), и минава през върха на конуса; двата делителни конуса се допират по образуваща.
    /// Завъртяно е така, че впадина да е срещу зъба на a; MateSpin — завъртането около собствената ос.
    /// </summary>
    public static Frame3D Pose(Frame3D first, GearTemplate a, GearTemplate b)
    {
        var z = new Vector3D(0, 0, 1);
        double local = b.MateAngle * Math.PI / 180 - a.Spin;
        double spin = Math.PI / b.Teeth + local * a.Teeth / b.Teeth;
        b.MateSpin = spin;
        // рамка на b в рамката на a (завъртяна на local): Z₂ = −X, X₂ = −Z, начало (re₁, 0, re₂)
        var basis = PolyUtil.Basis(new Vector3D(0, 0, -1), new Vector3D(0, -1, 0), new Vector3D(-1, 0, 0), new Point3D(a.PitchD / 2, 0, b.PitchD / 2));
        return first.Compose(Frame3D.AxisAngle(z, local)).Compose(basis).Compose(Frame3D.AxisAngle(z, spin));
    }
}
