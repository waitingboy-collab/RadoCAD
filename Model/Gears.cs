using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Цилиндрично зъбно колело с еволвентни зъби — право (β = 0) или косозъбо (β ≠ 0).
/// Модул, брой зъби, ъгъл на зацепване, изместване на профила, ширина, отвор за вал и шпонков канал по DIN 6885.
/// Тялото се строи направо като мрежа (без булеви операции); косият зъб е усукване на профила по ширината.
/// </summary>
public partial class GearTemplate : TemplateFeature
{
    [DisplayName("Модул m (мм)")] public double Module { get; set; } = 2;
    [DisplayName("Брой зъби z")] public int Teeth { get; set; } = 30;
    [DisplayName("Ъгъл на зацепване α (°)")] public double PressureAngle { get; set; } = 20;
    [DisplayName("Наклон на зъба β (°, 0 = право, + дясно)")] public double HelixAngle { get; set; }
    [DisplayName("Изместване на профила x")] public double ProfileShift { get; set; }
    [DisplayName("Ширина b (мм)")] public double Width { get; set; } = 20;
    [DisplayName("Отвор за вал Ø (мм, 0 = няма)")] public double BoreD { get; set; } = 20;
    [DisplayName("Шпонков канал (DIN 6885)")] public bool Keyway { get; set; } = true;
    [DisplayName("Главина Ø (мм, 0 = няма)")] public double HubD { get; set; }
    [DisplayName("Главина — дължина извън венеца (мм)")] public double HubLength { get; set; } = 15;
    [DisplayName("Главина от двете страни")] public bool HubBoth { get; set; }
    [DisplayName("Отвори за олекотяване (брой, 0 = няма)")] public int LightHoles { get; set; }
    [DisplayName("Олекотяване — Ø на отвора (мм, 0 = най-големият)")] public double LightHoleD { get; set; }
    [DisplayName("Олекотяване — Ø на окръжността (мм, 0 = по средата)")] public double LightCircleD { get; set; }
    /// <summary>Колелото, с което това е двойка (следва модула, ъгъла, наклона и мястото му).</summary>
    [Browsable(false)] public string? MateLink { get; set; }
    /// <summary>Посоката от водещото колело към това (°, в координатите на водещото).</summary>
    [DisplayName("Посока от водещото колело (°)"), Browsable(false)] public double MateAngle { get; set; }
    /// <summary>Завъртането на колелото около оста му спрямо „незавъртяната“ рамка на веригата (рад) — за следващите колела.</summary>
    [Browsable(false)] public double MateSpin { get; set; }
    /// <summary>Завъртането на водещото колело (рад) от „⟳ Завърти предавката“; при следващо колело не се ползва.</summary>
    [Browsable(false)] public double Turn { get; set; }
    /// <summary>Сателит на планетарна предавка (еднакъв с останалите сателити на същото слънчево колело).</summary>
    [Browsable(false)] public bool Planet { get; set; }
    /// <summary>На същия вал като водещото (MateLink): върти се заедно с него, отместено по оста с ShaftOffset.</summary>
    [Browsable(false)] public bool Coaxial { get; set; }
    [DisplayName("На същия вал — отстояние по оста (мм, + към горното чело)")] public double ShaftOffset { get; set; }
    /// <summary>Завъртането, от което се мерят посоките на следващите колела (Turn за водещо колело).</summary>
    [JsonIgnore, Browsable(false)] public double Spin => MateLink != null ? MateSpin : Turn;

    public override string Kind() => "Шаблон: зъбно колело";
    public override string Title() => "Зъбно колело (право / косозъбо / конично)";
    public override string PartName() => IsBevel ? BevelName() : (IsHelical ? "Косозъбо колело" : "Зъбно колело") + $" m{F(Module)} z{Teeth}" + (IsHelical ? $" β{F(HelixAngle)}°" : "");
    public override string Summary() => IsBevel ? BevelSummary() : $"m{F(Module)}, z{Teeth}, α{F(PressureAngle)}°" + (IsHelical ? $", β{F(HelixAngle)}°" : "") + $", b{F(Width)}, Ø{F(Math.Round(PitchD, 3))}"
                                        + (BoreD > 0 ? $", отвор Ø{F(BoreD)}" + (HasKeyway ? $" шп. {F(Key()!.Value.B)}" : "") : "")
                                        + (HasHub ? $", главина Ø{F(HubD)}×{F(HubLength)}" + (HubBoth ? " ×2" : "") : "") + (HasLight ? $", олекотяване {LightHoles}×Ø{F(LightD)}" : "") + (Undercut ? ", подрязан" : "");

    internal bool IsHelical => Math.Abs(HelixAngle) > 1e-9;
    internal bool HasKeyway => Keyway && BoreD > 0 && Key() != null;
    internal bool HasHub => HubD > 0 && HubLength > 0;
    /// <summary>Най-далечната точка на отвора (с канала) от оста; 0 = без отвор.</summary>
    double BoreTop => BoreD > 0 ? BoreD / 2 + (HasKeyway ? Key()!.Value.T2 : 0) : 0;

    static double Rad(double d) => d * Math.PI / 180;
    static double Inv(double a) => Math.Tan(a) - a;

    double Beta => Rad(HelixAngle);
    /// <summary>Челен модул и челен ъгъл на зацепване (при право колело — същите).</summary>
    [JsonIgnore, Browsable(false)] public double TransverseModule => Module / Math.Cos(Beta);
    double AlphaT => Math.Atan(Math.Tan(Rad(PressureAngle)) / Math.Cos(Beta));
    /// <summary>Делителен диаметър d = mt · z.</summary>
    [JsonIgnore, Browsable(false)] public double PitchD => TransverseModule * Teeth;
    [JsonIgnore, Browsable(false)] public double BaseD => PitchD * Math.Cos(AlphaT);
    /// <summary>Диаметър на върховете da = d + 2m(1 + x).</summary>
    [JsonIgnore, Browsable(false)] public double TipD => IsBevel ? PitchD + 2 * Module * Math.Cos(BevelAngle) : PitchD + 2 * Module * (1 + ProfileShift);
    /// <summary>Диаметър на петите df = d − 2m(1,25 − x).</summary>
    [JsonIgnore, Browsable(false)] public double RootD => IsBevel ? PitchD - 2.5 * Module * Math.Cos(BevelAngle) : PitchD - 2 * Module * (1.25 - ProfileShift);
    /// <summary>Усукването на профила по цялата ширина (рад, + обратно на часовника нагоре).</summary>
    [JsonIgnore, Browsable(false)] public double Twist => Width * Math.Tan(Beta) / (PitchD / 2);

    /// <summary>Половината ъгъл на зъба при радиус R (от оста на зъба до еволвентата).</summary>
    double HalfAngle(double R)
    {
        double r = PitchD / 2, rb = BaseD / 2;
        double st = Module * (Math.PI / 2 + 2 * ProfileShift * Math.Tan(Rad(PressureAngle))) / Math.Cos(Beta);
        double psi = st / (2 * r);
        double aR = Math.Acos(Math.Clamp(rb / Math.Max(R, rb), -1, 1));
        return psi + Inv(AlphaT) - Inv(aR);
    }

    /// <summary>Шпонка по DIN 6885 за вала: ширина b и дълбочина в главината t2 (null извън таблицата).</summary>
    public (double B, double T2)? Key() => KeyFor(BoreD);

    public static (double B, double T2)? KeyFor(double d)
    {
        (double Max, double B, double T2)[] tbl =
        {
            (8, 2, 1.0), (10, 3, 1.4), (12, 4, 1.8), (17, 5, 2.3), (22, 6, 2.8), (30, 8, 3.3), (38, 10, 3.3), (44, 12, 3.3),
            (50, 14, 3.8), (58, 16, 4.3), (65, 18, 4.4), (75, 20, 4.9), (85, 22, 5.4), (95, 25, 5.4), (110, 28, 6.4),
            (130, 32, 7.4), (150, 36, 8.4), (170, 40, 9.4), (200, 45, 10.4), (230, 50, 11.4),
        };
        if (d < 6) return null;
        foreach (var e in tbl) if (d <= e.Max) return (e.B, e.T2);
        return null;
    }

    public override string? Validate()
    {
        if (Module <= 0) return "Модулът трябва да е по-голям от 0.";
        if (Teeth < 6 || Teeth > 400) return "Броят зъби трябва да е от 6 до 400.";
        if (PressureAngle < 10 || PressureAngle > 35) return "Ъгълът на зацепване трябва да е от 10° до 35° (обикновено 20°).";
        if (Math.Abs(HelixAngle) >= 45) return "Наклонът на зъба трябва да е под 45°.";
        if (ProfileShift < -1 || ProfileShift > 1.5) return "Изместването на профила трябва да е от −1 до 1,5.";
        if (Width <= 0) return "Ширината трябва да е по-голяма от 0.";
        if (RootD <= 0) return "Колелото е твърде малко за този модул — увеличете броя зъби.";
        if (BevelMate < 0) return "Насрещното колело не може да е с отрицателен брой зъби (0 = цилиндрично).";
        if (IsBevel) return LightHoles > 0 ? "Отвори за олекотяване има само при цилиндрично колело." : BevelValidate();
        if (HalfAngle(TipD / 2) <= 0.002 || Flank()[^1].A <= 0.002) return "Зъбите излизат заострени на върха — намалете изместването на профила или увеличете броя зъби.";
        if (BoreD < 0) return "Отворът не може да е отрицателен (0 = няма).";
        if (BoreD > 0)
        {
            if (Keyway && Key() == null) return "Шпонков канал по DIN 6885 има за вал от Ø6 до Ø230 — махнете отметката или сменете отвора.";
            double top = BoreTop;
            if (top >= RootD / 2 - Math.Max(1, 0.5 * Module)) return $"Отворът е твърде голям — венецът под зъбите е твърде тънък (Ø на петите {F(Math.Round(RootD, 2))}).";
        }
        if (HubD < 0 || HubLength < 0) return "Главината не може да е с отрицателни размери (Ø 0 = няма).";
        if (HasHub)
        {
            if (HubD / 2 <= BoreTop + 1) return "Главината трябва да е по-широка от отвора (с шпонковия канал) — поне с 2 мм по диаметъра.";
            if (HubD / 2 >= RootD / 2 - Math.Max(0.5, 0.3 * Module)) return $"Главината трябва да е по-тясна от петите на зъбите (Ø{F(Math.Round(RootD, 2))}).";
        }
        if (LightValidate() is { } le) return le;
        return null;
    }

    /// <summary>Радиус на закръглението на върха на рейката (ρ = 0,38·m, намален, ако не се побира).</summary>
    double CutterRho()
    {
        double at = AlphaT, p = Math.PI * TransverseModule, hf = 1.25 * Module;
        double room = (p / 4 - hf * Math.Tan(at)) / (1 / Math.Cos(at) - Math.Tan(at));
        return Math.Max(0, Math.Min(0.38 * Module, room));
    }

    [JsonIgnore] string? flankKey;
    [JsonIgnore] List<(double R, double A)>? flankCache;

    /// <summary>
    /// Половината ъгъл на зъба при радиусите от петата до върха — от обвивката на зъборезната рейка
    /// (стандартен профил: глава 1,25·m, закръгление ρ на върха): еволвента, преходна крива в петата и,
    /// при малко зъби, истинско подрязване.
    /// </summary>
    public List<(double R, double A)> Flank()
    {
        string key = string.Join("|", Module, Teeth, PressureAngle, HelixAngle, ProfileShift);
        if (flankKey == key && flankCache != null) return flankCache;
        double m = Module, mt = TransverseModule, at = AlphaT, ta = Math.Tan(at);
        double r = PitchD / 2, rd = r + ProfileShift * m, p = Math.PI * mt, hf = 1.25 * m, top = -1.6 * m;
        double rho = CutterRho(), wc = hf - rho, uc = p / 4 - wc * ta - rho / Math.Cos(at);
        // зъбът на рейката (u — по линията, w — навътре към колелото), центриран в u = p/2
        var cut = new List<(double U, double W)>();
        void Line(double u0, double w0, double u1, double w1, int n) { for (int k = 0; k < n; k++) cut.Add((u0 + (u1 - u0) * k / n, w0 + (w1 - w0) * k / n)); }
        double wt = wc + rho * Math.Sin(at);                 // допирната точка на закръглението по фланка
        Line(-(p / 4) + top * ta, top, -(p / 4) + wt * ta, wt, 24);
        for (int k = 0; k < 8; k++) { double f = Math.PI - at + (at - Math.PI / 2) * k / 8; cut.Add((-uc + rho * Math.Cos(f), wc + rho * Math.Sin(f))); }
        Line(-uc, hf, uc, hf, 4);
        for (int k = 0; k < 8; k++) { double f = Math.PI / 2 + (at - Math.PI / 2) * k / 8; cut.Add((uc + rho * Math.Cos(f), wc + rho * Math.Sin(f))); }
        Line(p / 4 - wt * ta, wt, p / 4 - top * ta, top, 24);
        cut.Add((p / 4 - top * ta, top));

        double ra = TipD / 2, rf = RootD / 2, lim = Math.PI / Teeth;
        const int NR = 30;
        var radii = Enumerable.Range(0, NR).Select(k => rf + (ra - rf) * (1 - Math.Cos(Math.PI * k / (NR - 1))) / 2).ToArray();
        radii[0] = rf + 1e-4 * m;
        var ang = Enumerable.Repeat(lim, NR).ToArray();
        double span = Math.Min(Math.PI / 2, (2 * p + 8 * m) / r);
        const int NPhi = 900;
        var pts = new (double X, double Y, double R)[cut.Count];
        for (int s = 0; s <= NPhi; s++)
        {
            double phi = -span + 2 * span * s / NPhi, cs = Math.Cos(phi), sn = Math.Sin(phi);
            for (int i = 0; i < cut.Count; i++)
            {
                double X = cut[i].U + p / 2 - r * phi, Y = rd - cut[i].W;
                double x = X * cs + Y * sn, y = -X * sn + Y * cs;
                pts[i] = (x, y, Math.Sqrt(x * x + y * y));
            }
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                var (x0, y0, r0) = pts[i]; var (x1, y1, r1) = pts[i + 1];
                double lo = Math.Min(r0, r1), hi = Math.Max(r0, r1);
                if (hi < rf || lo > ra || hi - lo < 1e-12) continue;
                for (int k = 0; k < NR; k++)
                {
                    double R = radii[k];
                    if (R < lo || R > hi) continue;
                    double t = (R - r0) / (r1 - r0);
                    double a = Math.Atan2(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t);
                    if (a > -lim && a < ang[k]) ang[k] = a;
                }
            }
        }
        flankCache = radii.Select((R, k) => (R, Math.Max(0, ang[k]))).ToList();
        flankKey = key;
        return flankCache;
    }

    /// <summary>Подрязан ли е зъбът (z под границата 2(1 − x)/sin²α).</summary>
    [JsonIgnore, Browsable(false)] public bool Undercut => Teeth < 2 * (1 - ProfileShift) * Math.Cos(Beta) / Math.Pow(Math.Sin(AlphaT), 2) - 1e-9;

    /// <summary>Контурът на колелото (обратно на часовника), завъртян на rot радиана.</summary>
    public List<Point> Outline(double rot = 0) => OutlineSectors(rot).Points;

    /// <summary>Контурът и началата на секторите на зъбите: сектор i започва в средата на впадината
    /// преди зъб i (ъгъл 2πi/z − π/z + rot) — там е и точка от контура.</summary>
    public (List<Point> Points, List<int> Starts) OutlineSectors(double rot = 0)
    {
        var fl = Flank();
        double ra = TipD / 2, rf = RootD / 2, step = 2 * Math.PI / Teeth, lim = Math.PI / Teeth;
        var l = new List<Point>();
        var starts = new List<int>();
        void P(double r, double a) => l.Add(new Point(r * Math.Cos(a + rot), r * Math.Sin(a + rot)));
        double a0 = fl[0].A;
        bool flat = a0 < lim - 1e-6;   // има дъга по петата (рейката е с плосък връх)
        // ъгълът се мери от оста на зъба (по +x при c = 0) — плюс към обратно на часовника
        for (int i = 0; i < Teeth; i++)
        {
            double c = step * i;
            starts.Add(l.Count);
            if (flat)
            {
                P(rf, c - lim);
                for (int k = 1; k < 3; k++) P(rf, c - lim + (lim - a0) * k / 3);
                P(rf, c - a0);
            }
            for (int k = 0; k < fl.Count; k++)
                if (k > 0 || !flat) P(fl[k].R, c - fl[k].A);
            double tip = fl[^1].A;
            for (int k = 1; k < 4; k++) P(ra, c - tip + 2 * tip * k / 4);
            for (int k = fl.Count - 1; k >= 0; k--)
                if (k > 0 || !flat) P(fl[k].R, c + fl[k].A);
            if (flat)
            {
                P(rf, c + a0);
                for (int k = 1; k < 3; k++) P(rf, c + a0 + (lim - a0) * k / 3);
            }
            else l.RemoveAt(l.Count - 1);   // c + lim съвпада с началото на следващия сектор
        }
        return (l, starts);
    }

    /// <summary>Отворът за вала (с шпонковия канал отгоре, по +Y), обратно на часовника; null = без отвор.</summary>
    public List<Point>? Bore()
    {
        if (BoreD <= 0) return null;
        double r = BoreD / 2;
        int seg = Math.Clamp((int)(BoreD * 1.5), 32, 96);
        if (!HasKeyway) return Geo.CirclePoints(new Point(0, 0), r, seg);
        var (b, t2) = Key()!.Value;
        double hb = b / 2, y0 = Math.Sqrt(r * r - hb * hb), top = r + t2;
        double a0 = Math.Atan2(y0, hb), a1 = Math.Atan2(y0, -hb) ;   // краищата на дъгата при канала
        var l = new List<Point> { new(hb, y0), new(hb, top), new(-hb, top), new(-hb, y0) };
        double span = 2 * Math.PI - (a1 - a0);
        int n = Math.Max(8, (int)(seg * span / (2 * Math.PI)));
        for (int k = 1; k < n; k++)
        {
            double a = a1 + span * k / n;
            l.Add(new Point(r * Math.Cos(a), r * Math.Sin(a)));
        }
        return l;
    }

    protected override List<Csg.Poly> Body()
    {
        if (IsBevel) return BevelBody();
        var kit = new MeshKit();
        int layers = IsHelical ? Math.Clamp((int)Math.Ceiling(Math.Abs(Twist) * 180 / Math.PI / 2), 2, 80) : 1;
        var rings = new List<List<Point3D>>();
        for (int k = 0; k <= layers; k++)
        {
            double z = Width * k / layers;
            rings.Add(Outline(Twist * k / layers).Select(p => new Point3D(p.X, p.Y, z)).ToList());
        }
        for (int k = 0; k < layers; k++) kit.Tube(rings[k], rings[k + 1], false);

        // Челата: всеки зъб (от средата на впадината до следващата) се триангулира до „ядро“ — окръжност под петите;
        // ядрото се свързва с отвора/главината/центъра с лента (без радиални отсечки — без изродени триъгълници).
        var bore = Bore();
        double hubR = HasHub ? HubD / 2 : 0, inner = Math.Max(BoreTop, hubR), rf = RootD / 2;
        double rk = HasLight ? rf - Module : inner > 0 ? inner + 0.55 * (rf - inner) : 0.55 * rf;   // с олекотяване — ядрото е под самите пети
        const int K = 6;
        double lim = Math.PI / Teeth, step = 2 * Math.PI / Teeth;
        double zLo = HasHub && HubBoth ? -HubLength : 0, zHi = HasHub ? Width + HubLength : Width;
        var up = new Vector3D(0, 0, 1);
        List<Point3D> At(IEnumerable<Point> pts, double z) => pts.Select(p => new Point3D(p.X, p.Y, z)).ToList();

        void Cap(double z, double rot, bool down, bool hubHere)
        {
            var (outline, starts) = OutlineSectors(rot);
            var core = new List<Point>();
            for (int i = 0; i < Teeth; i++)
                for (int k = 0; k < K; k++)
                {
                    double a = step * i - lim + step * k / K + rot;
                    core.Add(new Point(rk * Math.Cos(a), rk * Math.Sin(a)));
                }
            var map = new Dictionary<Point, Point3D>();
            foreach (var p in outline) map[p] = new Point3D(p.X, p.Y, z);
            foreach (var p in core) map[p] = new Point3D(p.X, p.Y, z);
            for (int i = 0; i < Teeth; i++)
            {
                int s0 = starts[i], s1 = i + 1 < Teeth ? starts[i + 1] : outline.Count;
                var poly = new List<Point>();
                for (int j = s0; j <= s1; j++) poly.Add(outline[j % outline.Count]);
                for (int k = K; k >= 0; k--) poly.Add(core[(i * K + k) % core.Count]);
                kit.Face(poly, null, map, q => new Point3D(q.X, q.Y, z), down);
            }
            var core3 = At(core, z);
            var c = new Point3D(0, 0, z);
            if (HasLight) LightFace(kit, core, hubHere ? Geo.CirclePoints(new Point(0, 0), hubR, HubSeg) : bore, z, down);
            else if (hubHere) kit.Strip(At(Geo.CirclePoints(new Point(0, 0), hubR, HubSeg), z), core3, c, up, down);
            else if (bore != null) kit.Strip(At(bore, z), core3, c, up, down);
            else kit.Strip(new[] { c }, core3, c, up, down);
        }

        Cap(0, 0, true, HasHub && HubBoth);
        Cap(Width, Twist, false, HasHub);
        if (HasHub)
        {
            var hub = Geo.CirclePoints(new Point(0, 0), hubR, HubSeg);
            void Hub(double z0, double z1, double endZ, bool endDown)
            {
                kit.Tube(At(hub, z0), At(hub, z1), false);
                var c = new Point3D(0, 0, endZ);
                if (bore != null) kit.Strip(At(bore, endZ), At(hub, endZ), c, up, endDown);
                else kit.Strip(new[] { c }, At(hub, endZ), c, up, endDown);
            }
            Hub(Width, zHi, zHi, false);
            if (HubBoth) Hub(zLo, 0, zLo, true);
        }
        if (HasLight) LightWalls(kit, 0, Width);
        if (bore != null) kit.Tube(At(bore, zLo), At(bore, zHi), true);
        return kit.ToPolys();
    }

    int HubSeg => Math.Clamp((int)(HubD * 1.2), 32, 120);

    /// <summary>Мерителен размер върху k зъба W (по общата нормала) и k.</summary>
    public (int K, double W) SpanWidth()
    {
        double an = Rad(PressureAngle), at = AlphaT;
        double zv = Teeth * Inv(at) / Inv(an);   // еквивалентен брой зъби при косозъбо
        int k = Math.Max(1, (int)Math.Round(zv * PressureAngle / 180 + 0.5 + 2 * ProfileShift * Math.Tan(an) / Math.PI));
        double w = Module * Math.Cos(an) * (Math.PI * (k - 0.5) + Teeth * Inv(at)) + 2 * ProfileShift * Module * Math.Sin(an);
        return (k, w);
    }

    static readonly double[] PinSizes = { 0.5, 0.6, 0.7, 0.8, 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 2.75, 3, 3.25, 3.5, 4, 4.5, 5, 5.5, 6, 6.5, 7, 7.5, 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 25, 28, 30, 32, 35, 40 };

    /// <summary>
    /// Размер през ролки (при косозъбо — през сачми) M и диаметърът им Dp ≈ 1,68·m (DIN 3960):
    /// две ролки в противоположни впадини (при нечетен z — в най-близките до противоположни).
    /// </summary>
    public (double Dp, double M) OverPins()
    {
        double an = Rad(PressureAngle), at = AlphaT, z = Teeth, rb = BaseD / 2;
        foreach (var dp in PinSizes.OrderBy(p => Math.Abs(p - 1.68 * Module)))
        {
            // inv αM = inv αt + Dp/(z·mn·cos αn) − π/(2z) + 2x·tan αn / z
            double v = Inv(at) + dp / (z * Module * Math.Cos(an)) - Math.PI / (2 * z) + 2 * ProfileShift * Math.Tan(an) / z;
            if (v <= 1e-9) continue;
            double a = InvInverse(v), dk = BaseD / Math.Cos(a);
            // допирът трябва да е по еволвентата: между основната окръжност и върха
            double rc = Math.Sqrt(Math.Pow(rb, 2) + Math.Pow(rb * Math.Tan(a) - dp / 2 / Math.Cos(Math.Atan(Math.Tan(Beta) * Math.Cos(at))), 2));
            if (rc <= rb + 1e-9 || rc >= TipD / 2) continue;
            double m = Teeth % 2 == 0 ? dk + dp : dk * Math.Cos(Math.PI / (2 * z)) + dp;
            return (dp, m);
        }
        return (0, 0);
    }

    /// <summary>Обратната на inv α = tan α − α (Нютон).</summary>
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
        if (IsBevel) return BevelDrawing();
        double ra = TipD / 2, off = Off(TipD);
        var o = new Point(0, 0);
        var l = new List<Entity2D> { Poly(Outline()) };
        l.Add(new CircleEntity { Center = o, Radius = PitchD / 2, Layer = "Оси" });
        if (Bore() is { } bore) l.Add(Poly(bore));
        l.AddRange(Cross(o, ra));
        if (HasLight)   // отворите за олекотяване и окръжността им
        {
            l.Add(new CircleEntity { Center = o, Radius = LightR, Layer = "Оси" });
            for (int i = 0; i < LightHoles; i++)
            {
                var c = Geo.Polar(o, LightR, 360.0 * i / LightHoles);
                l.Add(new CircleEntity { Center = c, Radius = LightD / 2 });
                l.AddRange(Cross(c, LightD / 2));
            }
            l.Add(DiaDim(new Point(LightR - LightD / 2, 0), new Point(LightR + LightD / 2, 0), off * 0.3));
        }
        l.Add(DiaDim(new Point(-ra, -ra), new Point(ra, -ra), -off));
        // страничен изглед (сечение по оста): ширина × Ø на върховете
        double x0 = ra + 2 * off, b = Width;
        l.Add(Rc(x0, -ra, x0 + b, ra));
        l.Add(Ln(new Point(x0, RootD / 2), new Point(x0 + b, RootD / 2), "Тънки"));
        l.Add(Ln(new Point(x0, -RootD / 2), new Point(x0 + b, -RootD / 2), "Тънки"));
        l.Add(Ln(new Point(x0 - 3, PitchD / 2), new Point(x0 + b + 3, PitchD / 2), "Оси"));
        l.Add(Ln(new Point(x0 - 3, -PitchD / 2), new Point(x0 + b + 3, -PitchD / 2), "Оси"));
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + b + 3, 0), "Оси"));
        if (HasLight)   // в страничния изглед — скрити ръбове на отворите
            foreach (var y in Enumerable.Range(0, LightHoles).SelectMany(i => { double yc = LightR * Math.Sin(2 * Math.PI * i / LightHoles); return new[] { yc - LightD / 2, yc + LightD / 2 }; }).Select(y => Math.Round(y, 6)).Distinct())
                l.Add(Ln(new Point(x0, y), new Point(x0 + b, y), "Скрити"));
        if (BoreD > 0)
        {
            l.Add(Rc(x0, -BoreD / 2, x0 + b, BoreD / 2, "Скрити"));
            if (HasKeyway) l.Add(Ln(new Point(x0, BoreD / 2 + Key()!.Value.T2), new Point(x0 + b, BoreD / 2 + Key()!.Value.T2), "Скрити"));
            l.Add(DiaDim(new Point(x0 + b, -BoreD / 2), new Point(x0 + b, BoreD / 2), off * 0.6));
        }
        if (HasHub)   // главината: отдясно (и отляво при „от двете страни“)
        {
            double hr = HubD / 2, hl = HubLength;
            l.Add(Rc(x0 + b, -hr, x0 + b + hl, hr));
            if (HubBoth) l.Add(Rc(x0 - hl, -hr, x0, hr));
            if (BoreD > 0)
            {
                l.Add(Rc(x0 + b, -BoreD / 2, x0 + b + hl, BoreD / 2, "Скрити"));
                if (HubBoth) l.Add(Rc(x0 - hl, -BoreD / 2, x0, BoreD / 2, "Скрити"));
            }
            l.Add(DiaDim(new Point(x0 + b + hl, -hr), new Point(x0 + b + hl, hr), off * 1.2));
            l.Add(Dim(new Point(x0 + b, hr), new Point(x0 + b + hl, hr), off * 0.5));
        }
        if (IsHelical)   // наклонът на зъба — щрих в изгледа
            l.Add(Ln(new Point(x0, -ra * 0.5), new Point(x0 + b, -ra * 0.5 + b * Math.Tan(Beta)), "Тънки"));
        l.Add(Dim(new Point(x0, -ra), new Point(x0 + b, -ra), -off));
        // таблица на колелото
        var (k, w) = SpanWidth();
        var rows = new List<string>
        {
            $"Модул m = {F(Module)}",
            $"Брой зъби z = {Teeth}",
            $"Ъгъл на зацепване α = {F(PressureAngle)}°",
            IsHelical ? $"Наклон β = {F(Math.Abs(HelixAngle))}° {(HelixAngle > 0 ? "дясно" : "ляво")}" : "Наклон β = 0° (право)",
            $"Изместване x = {F(ProfileShift)}" + (Undercut ? " (зъбът е подрязан в петата)" : ""),
            $"Делителен Ø d = {F(Math.Round(PitchD, 3))}",
            $"Ø върхове da = {F(Math.Round(TipD, 3))}, Ø пети df = {F(Math.Round(RootD, 3))}",
            $"Мерителен размер W{k} = {F(Math.Round(w, 3))}",
        };
        if (OverPins() is { Dp: > 0 } pins)
            rows.Add($"Размер през {(IsHelical ? "сачми" : "ролки")} Ø{F(pins.Dp)}: M = {F(Math.Round(pins.M, 3))}");
        if (HasLight) rows.Add($"Отвори за олекотяване {LightHoles}× Ø{F(LightD)} на Ø{F(Math.Round(2 * LightR, 2))}");
        if (HasKeyway) rows.Add($"Шпонков канал {F(Key()!.Value.B)} JS9, t2 = {F(Key()!.Value.T2)} (DIN 6885)");
        double ty = -ra - off - Math.Max(6, off * 0.8);
        double th = Math.Clamp(TipD * 0.045, 2.5, 7);
        for (int i = 0; i < rows.Count; i++) l.Add(Note(-ra, ty - i * th * 1.7, TipD, rows[i]));
        return l;
    }
}

/// <summary>Зъбна двойка: спрегнато колело, междуосие, ъгъл на зацепване при изместване и коефициент на препокриване.</summary>
public static class GearPair
{
    static double Inv(double a) => Math.Tan(a) - a;
    static double At(GearTemplate g) => Math.Atan(Math.Tan(g.PressureAngle * Math.PI / 180) / Math.Cos(g.HelixAngle * Math.PI / 180));

    /// <summary>Колело за зацепване с g: същият модул и ъгъл, обратен наклон, z2 зъба; отворът — около 1/3 от петите.</summary>
    public static GearTemplate Mate(GearTemplate g, int z2)
    {
        var m = new GearTemplate
        {
            Module = g.Module, PressureAngle = g.PressureAngle, HelixAngle = -g.HelixAngle, Teeth = z2,
            Width = g.Width, ProfileShift = 0, Keyway = g.Keyway, HubD = 0, HubBoth = false, HubLength = g.HubLength, MateLink = g.Link,
        };
        m.BoreD = Math.Max(0, Math.Round(m.RootD / 3 / 5) * 5);
        if (m.BoreD < 8) m.BoreD = 0;
        return m;
    }

    /// <summary>null = зацепват се; иначе — защо не.</summary>
    public static string? Check(GearTemplate a, GearTemplate b)
    {
        if (a.IsBevel || b.IsBevel) return BevelPair.Check(a, b);
        if (Math.Abs(a.Module - b.Module) > 1e-9) return "Колелата трябва да са с еднакъв модул.";
        if (Math.Abs(a.PressureAngle - b.PressureAngle) > 1e-9) return "Колелата трябва да са с еднакъв ъгъл на зацепване.";
        if (Math.Abs(a.HelixAngle + b.HelixAngle) > 1e-9) return "При външно зацепване наклоните са равни и с обратна посока (β₂ = −β₁).";
        return null;
    }

    /// <summary>Ъгъл на зацепване в работно положение (рад): inv αw = inv αt + 2·tg αn·(x1 + x2)/(z1 + z2).</summary>
    public static double WorkingAngle(GearTemplate a, GearTemplate b)
    {
        double at = At(a), an = a.PressureAngle * Math.PI / 180;
        double target = Inv(at) + 2 * Math.Tan(an) * (a.ProfileShift + b.ProfileShift) / (a.Teeth + b.Teeth);
        double w = at;
        for (int i = 0; i < 50; i++)
        {
            double f = Inv(w) - target, d = Math.Tan(w) * Math.Tan(w);
            if (d < 1e-14) { w = Math.Max(w, 0.01); continue; }
            double nw = w - f / d;
            if (Math.Abs(nw - w) < 1e-14) { w = nw; break; }
            w = Math.Clamp(nw, 0.01, 1.5);
        }
        return w;
    }

    /// <summary>Междуосие a = (d1 + d2)/2 · cos αt / cos αw.</summary>
    public static double CenterDistance(GearTemplate a, GearTemplate b)
        => (a.PitchD + b.PitchD) / 2 * Math.Cos(At(a)) / Math.Cos(WorkingAngle(a, b));

    /// <summary>Челен коефициент на препокриване εα.</summary>
    public static double ContactRatio(GearTemplate a, GearTemplate b)
    {
        double ra1 = a.TipD / 2, rb1 = a.BaseD / 2, ra2 = b.TipD / 2, rb2 = b.BaseD / 2;
        double aw = WorkingAngle(a, b), dist = CenterDistance(a, b);
        double pb = Math.PI * a.TransverseModule * Math.Cos(At(a));
        return (Math.Sqrt(ra1 * ra1 - rb1 * rb1) + Math.Sqrt(ra2 * ra2 - rb2 * rb2) - dist * Math.Sin(aw)) / pb;
    }

    /// <summary>Завъртането на второто колело (рад, около оста му), така че впадина да гледа към зъб 0 на първото.</summary>
    public static double MeshRotation(GearTemplate b) => Math.PI - Math.PI / b.Teeth;

    /// <summary>Положението на второто колело: на междуосието в посока b.MateAngle (° в координатите на първото),
    /// завъртяно за зацепване. Ако първото „се върне“ с −φ, второто се завърта с +φ·z1/z2.</summary>
    public static Frame3D Pose(Frame3D first, GearTemplate a, GearTemplate b)
    {
        if (a.IsBevel && b.IsBevel) return BevelPair.Pose(first, a, b);
        // посоката φ е в рамката на a без завъртането му (Spin) → в рамката на a: φ' = φ − Spin
        var z = new System.Windows.Media.Media3D.Vector3D(0, 0, 1);
        double phi = b.MateAngle * Math.PI / 180, local = phi - a.Spin;
        double spin = MeshRotation(b) + local * a.Teeth / b.Teeth;
        b.MateSpin = a.Spin + local + spin;
        return first.Compose(Frame3D.AxisAngle(z, local))
                    .Compose(Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(CenterDistance(a, b), 0, 0)))
                    .Compose(Frame3D.AxisAngle(z, spin));
    }
}

/// <summary>
/// Права зъбна рейка: модул, ъгъл на профила, брой зъби, височина (от гърба до върховете) и ширина.
/// Делителната линия е y = 0 (зъбите нагоре), впадина при x = 0 — така колело със зъб към нея зацепва;
/// ширината е по Z. Глава m, крак 1,25·m, стъпка π·m.
/// </summary>
public class RackTemplate : TemplateFeature
{
    [DisplayName("Модул m (мм)")] public double Module { get; set; } = 2;
    [DisplayName("Ъгъл на профила α (°)")] public double PressureAngle { get; set; } = 20;
    [DisplayName("Брой зъби")] public int Teeth { get; set; } = 20;
    [DisplayName("Височина — от гърба до върховете (мм)")] public double Height { get; set; } = 20;
    [DisplayName("Ширина (мм)")] public double Width { get; set; } = 20;
    /// <summary>Колелото, с което рейката е свързана (следва модула, ъгъла и мястото му).</summary>
    [Browsable(false)] public string? MateLink { get; set; }
    /// <summary>Посоката от водещото колело към това (°, в координатите на водещото).</summary>
    [DisplayName("Посока от водещото колело (°)"), Browsable(false)] public double MateAngle { get; set; }

    public override string Kind() => "Шаблон: зъбна рейка";
    public override string Title() => "Зъбна рейка";
    public override string PartName() => $"Рейка m{F(Module)} {F(Width)}×{F(Height)} L={F(Math.Round(Length, 2))}";
    public override string Summary() => $"m{F(Module)}, α{F(PressureAngle)}°, {Teeth} зъба, {F(Width)}×{F(Height)}, L = {F(Math.Round(Length, 3))}";

    [JsonIgnore, Browsable(false)] public double Pitch => Math.PI * Module;
    [JsonIgnore, Browsable(false)] public double Length => Teeth * Pitch;
    double Ta => Math.Tan(PressureAngle * Math.PI / 180);

    /// <summary>Центърът на k-тия зъб (впадина при x = 0).</summary>
    public double ToothX(int k) => (k - Teeth / 2 + 0.5) * Pitch;

    public override string? Validate()
    {
        if (Module <= 0) return "Модулът трябва да е по-голям от 0.";
        if (PressureAngle < 10 || PressureAngle > 35) return "Ъгълът на профила трябва да е от 10° до 35° (обикновено 20°).";
        if (Teeth < 1 || Teeth > 2000) return "Броят зъби трябва да е от 1 до 2000.";
        if (Width <= 0) return "Ширината трябва да е по-голяма от 0.";
        if (Pitch / 4 - Module * Ta <= 0.01 * Module) return "Зъбите излизат заострени — намалете ъгъла на профила.";
        if (Height <= 2.25 * Module + 0.5) return $"Височината трябва да е повече от зъба (2,25·m = {F(2.25 * Module)}) — иначе рейката няма гръб.";
        return null;
    }

    /// <summary>Профилът (обратно на часовника): гърбът при y = m − Height, зъбите отгоре.</summary>
    public List<Point> Profile()
    {
        double m = Module, p = Pitch, hf = 1.25 * m, back = m - Height;
        double tip = p / 4 - m * Ta, root = p / 4 + hf * Ta;
        double x0 = ToothX(0) - p / 2, x1 = ToothX(Teeth - 1) + p / 2;
        var l = new List<Point> { new(x0, back), new(x1, back), new(x1, -hf) };
        for (int k = Teeth - 1; k >= 0; k--)
        {
            double c = ToothX(k);
            l.Add(new Point(c + root, -hf));
            l.Add(new Point(c + tip, m));
            l.Add(new Point(c - tip, m));
            l.Add(new Point(c - root, -hf));
        }
        l.Add(new Point(x0, -hf));
        return l;
    }

    protected override List<Csg.Poly> Body() => Prism(Profile(), new(), Width, Frame3D.Identity);

    public override List<Entity2D> Drawing()
    {
        double m = Module, back = m - Height, off = Off(Math.Max(Length, Height));
        var prof = Profile();
        double x0 = prof[0].X, x1 = prof[1].X;
        var l = new List<Entity2D> { Poly(prof) };
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x1 + 3, 0), "Оси"));   // делителната линия
        l.Add(Dim(new Point(x0, back), new Point(x1, back), -off));
        l.Add(Dim(new Point(x1, back), new Point(x1, m), -off));
        if (Teeth > 1) l.Add(Dim(new Point(ToothX(0), m), new Point(ToothX(1), m), off * 0.6));
        // изглед отстрани: ширина × височина
        double sx = x1 + 2.5 * off;
        l.Add(Rc(sx, back, sx + Width, m));
        l.Add(Ln(new Point(sx - 3, 0), new Point(sx + Width + 3, 0), "Оси"));
        l.Add(Dim(new Point(sx, back), new Point(sx + Width, back), -off));
        l.Add(Note(x0, back - off - Math.Max(6, off * 0.8), Math.Max(Length, Height),
            $"{PartName()}: стъпка p = π·m = {F(Math.Round(Pitch, 4))}, α = {F(PressureAngle)}°, делителната линия на {F(Height - m)} от гърба"));
        return l;
    }
}

public static class RackPair
{
    /// <summary>Рейка за колелото g: същият модул и ъгъл, ширината на колелото, дължина ≈ обиколката.</summary>
    public static RackTemplate For(GearTemplate g) => new()
    {
        Module = g.Module, PressureAngle = g.PressureAngle, Width = g.Width, Teeth = Math.Max(4, g.Teeth),
        Height = Math.Max(Math.Ceiling((2.25 * g.Module + 8) / 5) * 5, 10), MateLink = g.Link,
    };

    public static string? Check(GearTemplate g, RackTemplate r)
    {
        if (Math.Abs(g.HelixAngle) > 1e-9) return "Рейката е права — за нея колелото трябва да е право (β = 0).";
        if (Math.Abs(g.Module - r.Module) > 1e-9) return "Рейката и колелото трябва да са с еднакъв модул.";
        if (Math.Abs(g.PressureAngle - r.PressureAngle) > 1e-9) return "Рейката и колелото трябва да са с еднакъв ъгъл.";
        return null;
    }

    /// <summary>Делителната линия на рейката е на r + x·m от оста на колелото, зъбите към колелото, дължината по Y.</summary>
    /// <summary>Делителната линия на рейката е на r + x·m от оста на колелото в посока r.MateAngle, зъбите към колелото;
    /// рейката е изместена по дължината си с −r·φ (колкото се търкаля колелото).</summary>
    public static Frame3D Pose(Frame3D gear, GearTemplate g, RackTemplate r)
    {
        var z = new System.Windows.Media.Media3D.Vector3D(0, 0, 1);
        double phi = r.MateAngle * Math.PI / 180 - g.Spin, rp = g.PitchD / 2;   // в рамката на колелото
        return gear.Compose(Frame3D.AxisAngle(z, phi))
                   .Compose(Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(rp + g.ProfileShift * g.Module, -rp * phi, 0)))
                   .Compose(Frame3D.AxisAngle(z, Math.PI / 2));
    }

    /// <summary>Ход на рейката за един оборот на колелото: π·d.</summary>
    public static double TravelPerRev(GearTemplate g) => Math.PI * g.PitchD;
}
