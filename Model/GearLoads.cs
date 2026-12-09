using System.ComponentModel;
using System.Text;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Режим на планетарна предавка: кое стои неподвижно (и кое е вход).</summary>
public enum PlanetMode
{
    [Description("Водилото стои — вход слънчевото, изход венецът")] CarrierFixed,
    [Description("Венецът стои — вход слънчевото, изход водилото (редуктор)")] RingFixed,
    [Description("Слънчевото стои — вход венецът, изход водилото")] SunFixed,
}

/// <summary>Натоварването на един детайл: предавателно отношение спрямо входа, обороти, мощност и момент.</summary>
public sealed record PartLoad(FeaturePart Part, double Ratio, double Rpm, double Power, double Torque, string Role);

/// <summary>Едно зацепване: сили върху зъба (N), скорост по делителната окръжност (m/s), огъване по Луис (MPa) за двете колела.</summary>
public sealed record MeshLoad(FeaturePart A, FeaturePart B, int Count, double Ft, double Fr, double Fa, double Speed, double SigmaA, double SigmaB);

public sealed class LoadReport
{
    public List<PartLoad> Parts = new();
    public List<MeshLoad> Meshes = new();
    public List<string> Notes = new();
    public double Allow;
    public bool Ok => Meshes.All(m => m.SigmaA <= Allow && m.SigmaB <= Allow);

    public string Text()
    {
        static string N(FeaturePart p) => p.Name.Length > 28 ? p.Name[..28] + "…" : p.Name;
        static string F(double v, int d = 1) => Geo.F(Math.Round(v, d));
        var sb = new StringBuilder();
        sb.AppendLine("ДЕТАЙЛИ");
        sb.AppendLine($"{"детайл",-30}{"i",9}{"n об/мин",12}{"P kW",9}{"T N·m",11}  роля");
        foreach (var p in Parts)
            sb.AppendLine($"{N(p.Part),-30}{(Math.Abs(p.Ratio) < 1e-9 || p.Part.Features[0] is RackTemplate ? "—" : F(1 / p.Ratio, 3)),9}{F(p.Rpm),12}{F(p.Power / 1000, 3),9}{F(p.Torque, 2),11}  {p.Role}");
        sb.AppendLine();
        sb.AppendLine("ЗАЦЕПВАНИЯ (сила върху един зъб; огъване в петата по Луис)");
        foreach (var m in Meshes)
        {
            sb.AppendLine($"{N(m.A)} ↔ {N(m.B)}" + (m.Count > 1 ? $"  (×{m.Count} сателита, товарът — поравно)" : ""));
            sb.AppendLine($"    Ft = {F(m.Ft)} N   Fr = {F(m.Fr)} N" + (m.Fa > 1e-9 ? $"   Fa = {F(m.Fa)} N" : "") + $"   v = {F(m.Speed, 2)} m/s");
            string S(double s) => s <= Allow ? $"{F(s)} MPa ✔" : $"{F(s)} MPa ✖ над {F(Allow)}";
            sb.AppendLine($"    σF: {S(m.SigmaA)} / {S(m.SigmaB)}");
        }
        sb.AppendLine();
        sb.AppendLine(Ok ? $"✔ Огъването е под допустимото {F(Allow)} MPa." : $"✖ Има зъби над допустимото {F(Allow)} MPa — увеличете модула или ширината.");
        foreach (var n in Notes) sb.AppendLine("• " + n);
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Сили и моменти в свързана зъбна предавка (приблизително): мощността минава по веригата от входа с к.п.д. η на
/// всяко зацепване; Ft = P/v по делителната окръжност, Fr = Ft·tg αw, Fa = Ft·tg β; огъване в петата по Луис
/// σ = Ft/(b·mn·Y(zv)) — без динамичен коефициент и без концентрация (за ориентир, не за проверка по ISO 6336).
/// </summary>
public static class GearLoads
{
    static readonly (double Z, double Y)[] Lewis =
    {
        (12, 0.245), (13, 0.261), (14, 0.277), (15, 0.290), (16, 0.296), (17, 0.303), (18, 0.309), (19, 0.314), (20, 0.322),
        (21, 0.328), (22, 0.331), (24, 0.337), (26, 0.346), (28, 0.353), (30, 0.359), (34, 0.371), (38, 0.384), (43, 0.397),
        (50, 0.409), (60, 0.422), (75, 0.435), (100, 0.447), (150, 0.460), (300, 0.472), (400, 0.480),
    };

    /// <summary>Коефициентът на формата по Луис (α 20°, пълна височина) за z зъба; рейка и вътрешно — 0,485.</summary>
    public static double LewisY(double z)
    {
        if (z <= Lewis[0].Z) return Lewis[0].Y;
        if (z >= Lewis[^1].Z) return z >= 1e6 ? 0.485 : Lewis[^1].Y + (0.485 - Lewis[^1].Y) * Math.Min(1, (z - 400) / 1600);
        for (int i = 1; i < Lewis.Length; i++)
            if (z <= Lewis[i].Z)
            {
                var (z0, y0) = Lewis[i - 1]; var (z1, y1) = Lewis[i];
                return y0 + (y1 - y0) * (z - z0) / (z1 - z0);
            }
        return 0.485;
    }

    /// <summary>Завъртане на входа (слънчевото/водещото d, водилото c) на радиан от плъзгача за режима.</summary>
    public static (double D, double C) Drive(PlanetMode mode, (int Zs, int Zr)? planet) => planet is { } ps
        ? mode switch
        {
            PlanetMode.RingFixed => (1, (double)ps.Zs / (ps.Zs + ps.Zr)),
            PlanetMode.SunFixed => (0, (double)ps.Zr / (ps.Zs + ps.Zr)),
            _ => (1, 0),
        }
        : (1, 0);

    /// <summary>
    /// Предавателните отношения спрямо входа: пробно завъртане с малък ъгъл и обратно. Колела/венци/водила —
    /// рад на рад (+ = посоката на входа), рейки — мм на рад (+ = по оста X на рейката).
    /// </summary>
    public static Dictionary<FeaturePart, double> Ratios(CadDocument doc, FeaturePart root, double d, double c)
    {
        var linked = Templates.Turn(doc, root, 0).Where(p => p.Features[0] is not ShaftTemplate).ToList();   // валът е с оста по X — не е предавка
        var start = linked.ToDictionary(p => p, p => Frame3D.From(p.GetTransform()));
        Dictionary<FeaturePart, double> Probe(double probe)
        {
            Templates.Turn(doc, root, probe * d, probe * c);
            var r = new Dictionary<FeaturePart, double>();
            foreach (var p in linked)
            {
                var f0 = start[p]; var f1 = Frame3D.From(p.GetTransform());
                if (p.Features[0] is RackTemplate)
                {
                    var dv = f1.T - f0.T; var x = f0.Rotate(new Vector3D(1, 0, 0));
                    r[p] = Vector3D.DotProduct(dv, x) / probe;
                }
                else
                {
                    var x = f0.Inverse().Compose(f1).Rotate(new Vector3D(1, 0, 0));
                    r[p] = Math.Atan2(x.Y, x.X) / probe;
                }
            }
            Templates.Turn(doc, root, -probe * d, -probe * c);
            return r;
        }
        // достатъчно голямо завъртане за точност (позите минават през ъгли на Ойлер), но никой детайл да не мине
        // повече от 1 рад (иначе ъгълът се свива) — при голямо предавателно число (червяк) пробата се намалява
        // оценка с малка проба (без свиване до ~1000:1), после точната
        double fastest = Probe(1e-3).Where(kv => kv.Key.Features[0] is not RackTemplate).Select(kv => Math.Abs(kv.Value)).DefaultIfEmpty(0).Max();
        var res = Probe(Math.Min(0.05, 0.5 / Math.Max(1e-9, fastest)));
        foreach (var k in res.Keys.ToList()) if (Math.Abs(res[k]) < 1e-9) res[k] = 0;
        return res;
    }

    static string? LinkOf(FeaturePart p) => p.Features.Count > 0 && p.Features[0] is TemplateFeature t ? t.Link : null;

    static double Sigma(TemplateFeature t, double ft, double b)
    {
        switch (t)
        {
            case GearTemplate g:
                if (g.IsBevel) return ft / (b * g.MeanModule * LewisY(g.VirtualTeeth));   // на средата на зъба
                double zv = g.Teeth / Math.Pow(Math.Cos(g.HelixAngle * Math.PI / 180), 3);
                return ft / (b * g.Module * LewisY(zv));
            case InternalGearTemplate r: return ft / (b * r.Module * 0.485);
            case RackTemplate k: return ft / (b * k.Module * 0.485);
            case WormTemplate w: return ft / (b * w.Module * 0.485);
        }
        return 0;
    }

    static double WidthOf(TemplateFeature t) => t switch { GearTemplate g => g.Width, InternalGearTemplate r => r.Width, RackTemplate k => k.Width, _ => 0 };

    /// <summary>Пресмята натоварването. kW и rpm са на входа (водещото колело; при „слънчевото стои“ — венецът).</summary>
    public static LoadReport Compute(CadDocument doc, FeaturePart root, PlanetMode mode, double kW, double rpm, double eta, double allow, double mu = 0.05)
    {
        var rep = new LoadReport { Allow = allow };
        var planet = Templates.PlanetSet(doc, root);
        var (dd, cc) = Drive(mode, planet);
        var ratios = Ratios(doc, root, dd, cc);
        double P = kW * 1000, wIn = rpm * 2 * Math.PI / 60;
        var parts = ratios.Keys.ToList();
        var byLink = parts.Where(p => LinkOf(p) != null).ToDictionary(p => LinkOf(p)!, p => p);
        FeaturePart? Driver(FeaturePart p) => Templates.MateLinkOf((TemplateFeature)p.Features[0]) is { } l && byLink.TryGetValue(l, out var d) ? d : null;
        static bool Coax(FeaturePart p) => p.Features[0] is GearTemplate { Coaxial: true };
        // брой зацепвания до входа (колело на същия вал не е зацепване)
        int Depth(FeaturePart p) { int k = 0, guard = 0; for (var c = p; Driver(c) is { } d && guard++ < 64; c = d) if (!Coax(c)) k++; return k; }
        int Order(FeaturePart p) { int k = 0; for (var d = Driver(p); d != null && k < 64; d = Driver(d)) k++; return k; }
        double W(FeaturePart p) => ratios[p] * wIn;   // рад/с (рейка — мм/с)
        var power = new Dictionary<FeaturePart, double>();
        var roles = new Dictionary<FeaturePart, string>();
        var torque = new Dictionary<FeaturePart, double>();

        var sun = (GearTemplate)root.Features[0];
        // червяк като вход: оборотите и мощността са на червяка, колелото (root) получава P·ηw
        var worm = planet == null ? parts.FirstOrDefault(p => p.Features[0] is WormTemplate w0 && w0.MateLink == sun.Link) : null;
        double rIn = 1;
        if (worm != null)
        {
            var wt = (WormTemplate)worm.Features[0];
            rIn = ratios[worm];
            double etaW = WormPair.Efficiency(wt, mu), w1 = rpm * 2 * Math.PI / 60;
            wIn /= Math.Abs(rIn);
            double tw = P / w1;
            bool locks = WormPair.SelfLocking(wt, mu);
            power[worm] = P; torque[worm] = tw; roles[worm] = "червяк — вход" + (locks ? " (самоспиращ)" : "");
            P *= etaW;
            double t2 = P / Math.Abs(W(root));
            double ft2 = 2 * t2 / (sun.PitchD / 1000), ft1 = 2 * tw / (wt.PitchD / 1000);
            rep.Meshes.Add(new MeshLoad(worm, root, 1, ft2, ft2 * Math.Tan(wt.PressureAngle * Math.PI / 180), ft1, w1 * wt.PitchD / 2000, Sigma(wt, ft2, sun.Width), Sigma(sun, ft2, sun.Width)));
            rep.Notes.Add($"Червячна предавка i = z₂/z₁ = {Geo.F(Math.Round(WormPair.Ratio(sun, wt), 3))}, γ = {Geo.F(Math.Round(wt.LeadAngle * 180 / Math.PI, 2))}°, μ = {Geo.F(mu)}: η = {Geo.F(Math.Round(etaW, 3))}" +
                          (locks ? " — самоспираща (колелото не може да върти червяка)." : " — не е самоспираща.") + " За червяка Fa е силата по оста на колелото (= Ft на червяка).");
        }
        var planets = planet != null ? parts.Where(p => p.Features[0] is GearTemplate g && g.Planet && g.MateLink == sun.Link).ToList() : new();
        var ring = planet != null ? parts.FirstOrDefault(p => p.Features[0] is InternalGearTemplate r && r.PlanetRing) : null;
        var carrier = planet != null ? parts.FirstOrDefault(p => p.Features[0] is CarrierTemplate c && c.MateLink == sun.Link) : null;

        if (planet is { } ps && ring != null && planets.Count > 0)
        {
            // планетарна: моментите от равновесието, η² за двете зацепвания към изхода
            double zs = ps.Zs, zr = ps.Zr, n = planets.Count, e2 = eta * eta;
            double ts, tr, tc;
            switch (mode)
            {
                case PlanetMode.RingFixed: ts = P / Math.Abs(W(root)); tr = ts * zr / zs; tc = ts * (1 + zr / zs) * e2; break;
                case PlanetMode.SunFixed: tr = P / Math.Abs(W(ring)); ts = tr * zs / zr; tc = tr * (1 + zs / zr) * e2; break;
                default: ts = P / Math.Abs(W(root)); tr = ts * zr / zs * e2; tc = ts * (1 + zr / zs); break;
            }
            void Set(FeaturePart? p, double t, string role) { if (p == null) return; torque[p] = t; power[p] = t * Math.Abs(W(p)); roles[p] = role; }
            Set(root, ts, mode == PlanetMode.SunFixed ? "слънчево — опора (реакция)" : "слънчево — вход");
            Set(ring, tr, mode switch { PlanetMode.RingFixed => "венец — опора (реакция)", PlanetMode.SunFixed => "венец — вход", _ => "венец — изход" });
            Set(carrier, tc, mode == PlanetMode.CarrierFixed ? "водило — опора (реакция)" : "водило — изход");
            foreach (var p in planets) { torque[p] = 0; power[p] = 0; roles[p] = "сателит (свободно на щифта)"; }
            // сила на един сателит: 2·Ts/(ds·n); същата във венеца
            var p0 = planets[0];
            var pg = (GearTemplate)p0.Features[0];
            var rg = (InternalGearTemplate)ring.Features[0];
            double ft = 2 * ts / (sun.PitchD / 1000) / n;
            double vRel = Math.Abs(dd - cc) * wIn * sun.PitchD / 2000;   // спрямо водилото
            double tanB = Math.Tan(Math.Abs(sun.HelixAngle) * Math.PI / 180);
            double b1 = Math.Min(sun.Width, pg.Width), b2 = Math.Min(pg.Width, rg.Width);
            rep.Meshes.Add(new MeshLoad(root, p0, (int)n, ft, ft * Math.Tan(GearPair.WorkingAngle(sun, pg)), ft * tanB, vRel, Sigma(sun, ft, b1), Sigma(pg, ft, b1)));
            rep.Meshes.Add(new MeshLoad(p0, ring, (int)n, ft, ft * Math.Tan(InternalPair.WorkingAngle(pg, rg)), ft * tanB, vRel, Sigma(pg, ft, b2), Sigma(rg, ft, b2)));
            rep.Notes.Add($"Планетарна предавка zs{ps.Zs}/zr{ps.Zr}, {planets.Count} сателита; скоростта v е спрямо водилото.");
        }

        // всичко останало — по веригата от входа: мощността P·η^k след k зацепвания
        var branched = new HashSet<FeaturePart>();
        bool bevel = false;
        foreach (var p in parts.OrderBy(Order))
        {
            if (torque.ContainsKey(p) && p != root) continue;
            int k = Depth(p);
            if (!power.ContainsKey(p))
            {
                power[p] = P * Math.Pow(eta, k);
                torque[p] = p.Features[0] is RackTemplate ? 0 : power[p] / Math.Max(1e-12, Math.Abs(W(p)));
                roles[p] = p == root ? (worm != null ? "червячно колело" : "вход") : Coax(p) ? "на същия вал (върти се с водещото)" : p.Features[0] is RackTemplate ? $"рейка: сила на изхода {Geo.F(Math.Round(power[p] / Math.Max(1e-12, Math.Abs(W(p)) / 1000), 1))} N" : "";
            }
            var d = Driver(p);
            if (d == null || d.Features[0] is not GearTemplate dg) continue;
            if (planets.Contains(p) || p == ring || p == carrier) continue;   // планетарните — по-горе
            if (Coax(p)) continue;                                            // на същия вал — без зацепване
            if (parts.Count(q => Driver(q) == d && !planets.Contains(q) && q != carrier && !Coax(q)) > 1) branched.Add(d);
            var f = (TemplateFeature)p.Features[0];
            double pm = P * Math.Pow(eta, Depth(d));                          // мощността в зацепването
            double v = Math.Abs(W(d)) * dg.MeanD / 2000;                      // m/s (конично — на средния Ø)
            double ft = pm / Math.Max(1e-12, v);
            double aw = f switch
            {
                GearTemplate fg => GearPair.WorkingAngle(dg, fg),
                InternalGearTemplate fr => InternalPair.WorkingAngle(dg, fr),
                _ => dg.PressureAngle * Math.PI / 180,
            };
            double b = Math.Min(dg.Width, WidthOf(f));
            double fRad = ft * Math.Tan(aw), fAx = ft * Math.Tan(Math.Abs(dg.HelixAngle) * Math.PI / 180);
            if (dg.IsBevel) { fAx = fRad * Math.Sin(dg.BevelAngle); fRad *= Math.Cos(dg.BevelAngle); bevel = true; }   // на водещото колело
            rep.Meshes.Add(new MeshLoad(d, p, 1, ft, fRad, fAx, v, Sigma(dg, ft, b), Sigma(f, ft, b)));
        }
        foreach (var p in parts.OrderBy(p => p == worm ? -1 : Order(p)))
            rep.Parts.Add(new PartLoad(p, ratios[p] / rIn, p.Features[0] is RackTemplate ? ratios[p] / rIn * rpm * 2 * Math.PI : ratios[p] / rIn * rpm, power.GetValueOrDefault(p), torque.GetValueOrDefault(p), roles.GetValueOrDefault(p, "")));
        if (bevel) rep.Notes.Add("Конична двойка: Ft е на средния делителен Ø dm = d·(1 − 0,5·b/Re), Fr = Ft·tg α·cos δ₁ и Fa = Ft·tg α·sin δ₁ — на водещото колело (на следващото са разменени); σF — с модула на средата и zv = z/cos δ.");
        foreach (var b in branched)
            rep.Notes.Add($"„{b.Name}“ задвижва няколко детайла — за всеки клон е приета цялата мощност (горна граница).");
        rep.Notes.Add($"К.п.д. на зацепване η = {Geo.F(eta)}; Ft = P/v, Fr = Ft·tg αw, Fa = Ft·tg β; σF по Луис σ = Ft/(b·mn·Y) — ориентировъчно, без динамичен коефициент.");
        if (parts.Any(p => p.Features[0] is RackTemplate))
            rep.Notes.Add("При рейка колоната „n“ е скоростта ѝ в мм/мин, а силата е в колоната „роля“.");
        return rep;
    }
}
