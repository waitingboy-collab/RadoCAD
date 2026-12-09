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
public class GearTemplate : TemplateFeature
{
    [DisplayName("Модул m (мм)")] public double Module { get; set; } = 2;
    [DisplayName("Брой зъби z")] public int Teeth { get; set; } = 30;
    [DisplayName("Ъгъл на зацепване α (°)")] public double PressureAngle { get; set; } = 20;
    [DisplayName("Наклон на зъба β (°, 0 = право, + дясно)")] public double HelixAngle { get; set; }
    [DisplayName("Изместване на профила x")] public double ProfileShift { get; set; }
    [DisplayName("Ширина b (мм)")] public double Width { get; set; } = 20;
    [DisplayName("Отвор за вал Ø (мм, 0 = няма)")] public double BoreD { get; set; } = 20;
    [DisplayName("Шпонков канал (DIN 6885)")] public bool Keyway { get; set; } = true;

    public override string Kind() => "Шаблон: зъбно колело";
    public override string Title() => "Зъбно колело (право / косозъбо)";
    public override string PartName() => (IsHelical ? "Косозъбо колело" : "Зъбно колело") + $" m{F(Module)} z{Teeth}" + (IsHelical ? $" β{F(HelixAngle)}°" : "");
    public override string Summary() => $"m{F(Module)}, z{Teeth}, α{F(PressureAngle)}°" + (IsHelical ? $", β{F(HelixAngle)}°" : "") + $", b{F(Width)}, Ø{F(Math.Round(PitchD, 3))}"
                                        + (BoreD > 0 ? $", отвор Ø{F(BoreD)}" + (HasKeyway ? $" шп. {F(Key()!.Value.B)}" : "") : "");

    bool IsHelical => Math.Abs(HelixAngle) > 1e-9;
    bool HasKeyway => Keyway && BoreD > 0 && Key() != null;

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
    [JsonIgnore, Browsable(false)] public double TipD => PitchD + 2 * Module * (1 + ProfileShift);
    /// <summary>Диаметър на петите df = d − 2m(1,25 − x).</summary>
    [JsonIgnore, Browsable(false)] public double RootD => PitchD - 2 * Module * (1.25 - ProfileShift);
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
        if (HalfAngle(TipD / 2) <= 0.002) return "Зъбите излизат заострени на върха — намалете изместването на профила или увеличете броя зъби.";
        if (HalfAngle(Math.Max(BaseD, RootD) / 2) >= Math.PI / Teeth - 1e-4) return "Зъбите се застъпват в петата — намалете изместването на профила.";
        if (BoreD < 0) return "Отворът не може да е отрицателен (0 = няма).";
        if (BoreD > 0)
        {
            if (Keyway && Key() == null) return "Шпонков канал по DIN 6885 има за вал от Ø6 до Ø230 — махнете отметката или сменете отвора.";
            double top = BoreD / 2 + (HasKeyway ? Key()!.Value.T2 : 0);
            if (top >= RootD / 2 - Math.Max(1, 0.5 * Module)) return $"Отворът е твърде голям — венецът под зъбите е твърде тънък (Ø на петите {F(Math.Round(RootD, 2))}).";
        }
        return null;
    }

    /// <summary>Контурът на колелото (обратно на часовника), завъртян на rot радиана.</summary>
    public List<Point> Outline(double rot = 0)
    {
        const int F = 8, T = 4, Rk = 4;
        double ra = TipD / 2, rf = RootD / 2, rb = BaseD / 2, rs = Math.Max(rb, rf);
        double step = 2 * Math.PI / Teeth;
        var l = new List<Point>();
        void P(double r, double a) => l.Add(new Point(r * Math.Cos(a + rot), r * Math.Sin(a + rot)));
        double R(int k) => rs + (ra - rs) * (1 - Math.Cos(Math.PI / 2 * k / F));   // по-гъсто при основата
        for (int i = 0; i < Teeth; i++)
        {
            double c = step * i;
            if (rf < rb - 1e-9) P(rf, c - HalfAngle(rb));
            for (int k = 0; k <= F; k++) P(R(k), c - HalfAngle(R(k)));
            double ta = HalfAngle(ra);
            for (int k = 1; k < T; k++) P(ra, c - ta + 2 * ta * k / T);
            for (int k = F; k >= 0; k--) P(R(k), c + HalfAngle(R(k)));
            if (rf < rb - 1e-9) P(rf, c + HalfAngle(rb));
            double a0 = c + HalfAngle(rs), a1 = c + step - HalfAngle(rs);
            for (int k = 1; k < Rk; k++) P(rf, a0 + (a1 - a0) * k / Rk);
        }
        return l;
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
        var kit = new MeshKit();
        int layers = IsHelical ? Math.Clamp((int)Math.Ceiling(Math.Abs(Twist) * 180 / Math.PI / 2), 2, 80) : 1;
        var rings = new List<List<Point3D>>();
        for (int k = 0; k <= layers; k++)
        {
            double z = Width * k / layers;
            rings.Add(Outline(Twist * k / layers).Select(p => new Point3D(p.X, p.Y, z)).ToList());
        }
        for (int k = 0; k < layers; k++) kit.Tube(rings[k], rings[k + 1], false);
        var bore = Bore();
        var c0 = new Point3D(0, 0, 0); var c1 = new Point3D(0, 0, Width);
        var z0 = new Vector3D(0, 0, 1);
        if (bore != null)
        {
            var b0 = bore.Select(p => new Point3D(p.X, p.Y, 0)).ToList();
            var b1 = bore.Select(p => new Point3D(p.X, p.Y, Width)).ToList();
            kit.Tube(b0, b1, true);
            kit.Strip(b0, rings[0], c0, z0, true);
            kit.Strip(b1, rings[^1], c1, z0, false);
        }
        else
        {
            // без отвор: истинска триангулация (ветрило от центъра е изродено при радиалните отсечки в петата)
            foreach (var (ring, flip) in new[] { (rings[0], true), (rings[^1], false) })
            {
                var map = new Dictionary<Point, Point3D>();
                var p2 = ring.Select(p => { var q = new Point(p.X, p.Y); map[q] = p; return q; }).ToList();
                double z = ring[0].Z;
                kit.Face(p2, null, map, q => new Point3D(q.X, q.Y, z), flip);
            }
        }
        return kit.ToPolys();
    }

    /// <summary>Мерителен размер върху k зъба W (по общата нормала) и k.</summary>
    public (int K, double W) SpanWidth()
    {
        double an = Rad(PressureAngle), at = AlphaT;
        double zv = Teeth * Inv(at) / Inv(an);   // еквивалентен брой зъби при косозъбо
        int k = Math.Max(1, (int)Math.Round(zv * PressureAngle / 180 + 0.5 + 2 * ProfileShift * Math.Tan(an) / Math.PI));
        double w = Module * Math.Cos(an) * (Math.PI * (k - 0.5) + Teeth * Inv(at)) + 2 * ProfileShift * Module * Math.Sin(an);
        return (k, w);
    }

    public override List<Entity2D> Drawing()
    {
        double ra = TipD / 2, off = Off(TipD);
        var o = new Point(0, 0);
        var l = new List<Entity2D> { Poly(Outline()) };
        l.Add(new CircleEntity { Center = o, Radius = PitchD / 2, Layer = "Оси" });
        if (Bore() is { } bore) l.Add(Poly(bore));
        l.AddRange(Cross(o, ra));
        l.Add(DiaDim(new Point(-ra, -ra), new Point(ra, -ra), -off));
        // страничен изглед (сечение по оста): ширина × Ø на върховете
        double x0 = ra + 2 * off, b = Width;
        l.Add(Rc(x0, -ra, x0 + b, ra));
        l.Add(Ln(new Point(x0, RootD / 2), new Point(x0 + b, RootD / 2), "Тънки"));
        l.Add(Ln(new Point(x0, -RootD / 2), new Point(x0 + b, -RootD / 2), "Тънки"));
        l.Add(Ln(new Point(x0 - 3, PitchD / 2), new Point(x0 + b + 3, PitchD / 2), "Оси"));
        l.Add(Ln(new Point(x0 - 3, -PitchD / 2), new Point(x0 + b + 3, -PitchD / 2), "Оси"));
        l.Add(Ln(new Point(x0 - 3, 0), new Point(x0 + b + 3, 0), "Оси"));
        if (BoreD > 0)
        {
            l.Add(Rc(x0, -BoreD / 2, x0 + b, BoreD / 2, "Скрити"));
            if (HasKeyway) l.Add(Ln(new Point(x0, BoreD / 2 + Key()!.Value.T2), new Point(x0 + b, BoreD / 2 + Key()!.Value.T2), "Скрити"));
            l.Add(DiaDim(new Point(x0 + b, -BoreD / 2), new Point(x0 + b, BoreD / 2), off * 0.6));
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
            $"Изместване x = {F(ProfileShift)}",
            $"Делителен Ø d = {F(Math.Round(PitchD, 3))}",
            $"Ø върхове da = {F(Math.Round(TipD, 3))}, Ø пети df = {F(Math.Round(RootD, 3))}",
            $"Мерителен размер W{k} = {F(Math.Round(w, 3))}",
        };
        if (HasKeyway) rows.Add($"Шпонков канал {F(Key()!.Value.B)} JS9, t2 = {F(Key()!.Value.T2)} (DIN 6885)");
        double ty = -ra - off - Math.Max(6, off * 0.8);
        double th = Math.Clamp(TipD * 0.045, 2.5, 7);
        for (int i = 0; i < rows.Count; i++) l.Add(Note(-ra, ty - i * th * 1.7, TipD, rows[i]));
        return l;
    }
}
