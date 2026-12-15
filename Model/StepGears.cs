using System.Windows;

namespace RadoCAD.Model;

/// <summary>
/// 0.73: зъбните колела в STEP. Правото цилиндрично колело и вътрешният венец са слоеве по Z с точни области:
/// върховете и петите са дъги от окръжности около оста, а всеки фланк (еволвента и преходна крива) е верига от
/// дъги, гладко свързани една в друга (бидъги, допирателните в краищата съвпадат), които минават през точките на
/// профила на мрежата с отклонение до 0,001·m. Рейката е призма от отсечки, водилото — диск и щифтове.
/// Косозъбите, коничните колела и червякът остават извън STEP (зъбите им са усукани).
/// </summary>
public static partial class StepModel
{
    static BrepSolid GearBrep(TemplateFeature t, string name)
    {
        switch (t)
        {
            case GearTemplate g:
            {
                if (g.IsBevel) throw new StepUnsupportedException("Коничното зъбно колело още не се изнася в STEP (зъбите са по конус) — изнесете STL.");
                if (g.IsHelical) throw new StepUnsupportedException("Косозъбото колело още не се изнася в STEP (зъбите са усукани) — сложете β = 0 или изнесете STL.");
                var o = new Point(0, 0);
                var hole = BoreRegion(g);
                var web = GearRegion(g);
                if (hole != null) web = ExactRegion.Minus(web, hole);
                if (g.HasLight)
                    web = ExactRegion.Minus(web, ExactRegion.Circles(Enumerable.Range(0, g.LightHoles).Select(i => Geo.Polar(o, g.LightR, 360.0 * i / g.LightHoles)), g.LightD / 2));
                var z = new List<double>();
                var regs = new List<List<List<LoopSeg>>>();
                List<List<LoopSeg>>? hub = null;
                if (g.HasHub)
                {
                    hub = ExactRegion.Circle(o, g.HubD / 2);
                    if (hole != null) hub = ExactRegion.Minus(hub, hole);
                    if (g.HubBoth) { z.Add(-g.HubLength); regs.Add(hub); }
                }
                z.Add(0); regs.Add(web); z.Add(g.Width);
                if (hub != null) { regs.Add(hub); z.Add(g.Width + g.HubLength); }
                return Layered(z, regs, name);
            }
            case InternalGearTemplate ig:
            {
                if (ig.IsHelical) throw new StepUnsupportedException("Косозъбият вътрешен венец още не се изнася в STEP (зъбите са усукани) — сложете β = 0 или изнесете STL.");
                var reg = ExactRegion.Minus(ExactRegion.Circle(new Point(0, 0), ig.RimD / 2), InternalGearRegion(ig));
                if (ig.Holes > 0)
                    reg = ExactRegion.Minus(reg, ExactRegion.Circles(Enumerable.Range(0, ig.Holes).Select(k =>
                    {
                        double a = 2 * Math.PI * (k + 0.5) / ig.Holes;
                        return new Point(ig.HoleCircle / 2 * Math.Cos(a), ig.HoleCircle / 2 * Math.Sin(a));
                    }), ig.HoleD / 2));
                return Layered(new[] { 0.0, ig.Width }, new[] { reg }, name);
            }
            case RackTemplate r:
                return Layered(new[] { 0.0, r.Width }, new[] { ExactRegion.Polygon(r.Profile()) }, name);
            case CarrierTemplate c:
            {
                var o = new Point(0, 0);
                double z0 = -c.Gap - c.Thickness, z1 = -c.Gap, z2 = z1 + c.PinLength;
                var disc = ExactRegion.Circle(o, c.Disc / 2);
                if (c.BoreD > 0) disc = ExactRegion.Minus(disc, ExactRegion.Circle(o, c.BoreD / 2));
                return Layered(new[] { z0, z1, z2 }, new[] { disc, ExactRegion.Circles(c.PinCenters(), c.PinD / 2) }, name);
            }
            case WormTemplate:
                throw new StepUnsupportedException("Червякът още не се изнася в STEP (витлова навивка) — изнесете STL.");
            default:
                throw new StepUnsupportedException($"Шаблонът „{t.Title()}“ още не се изнася в STEP.");
        }
    }

    static Point Pol(double r, double a) => new(r * Math.Cos(a), r * Math.Sin(a));

    /// <summary>Отворът за вала (с шпонковия канал по +Y) като точна област; null = без отвор.</summary>
    static List<List<LoopSeg>>? BoreRegion(GearTemplate g)
    {
        if (g.BoreD <= 0) return null;
        double r = g.BoreD / 2;
        var o = new Point(0, 0);
        if (!g.HasKeyway) return ExactRegion.Circle(o, r);
        var (b, t2) = g.Key()!.Value;
        double hb = b / 2, y0 = Math.Sqrt(r * r - hb * hb), top = r + t2;
        Point p0 = new(hb, y0), p1 = new(hb, top), p2 = new(-hb, top), p3 = new(-hb, y0);
        return new() { new() { new(p0, p1), new(p1, p2), new(p2, p3), new(p3, p0, true, o, true) } };
    }

    /// <summary>Контурът на зъбите на правото колело (обратно на часовника) като точна област: върхове и пети —
    /// дъги около оста, фланковете — бидъги през точките на <see cref="GearTemplate.Flank"/>.</summary>
    public static List<List<LoopSeg>> GearRegion(GearTemplate g)
    {
        var fl = g.Flank();
        double ra = g.TipD / 2, rf = g.RootD / 2, step = 2 * Math.PI / g.Teeth, lim = Math.PI / g.Teeth;
        double a0 = fl[0].A;
        bool flat = a0 < lim - 1e-6;   // има дъга по петата
        if (!flat) a0 = lim;           // фланковете на съседните зъби се срещат в средата на впадината
        // левият фланк на зъб 0 (оста му е по +X), от петата навън
        var pts = new List<Point> { flat ? Pol(rf, -a0) : Pol(fl[0].R, -a0) };
        for (int k = 1; k < fl.Count; k++) pts.Add(Pol(fl[k].R, -fl[k].A));
        var left = Biarcs(pts, 1e-3 * g.Module);
        var o = new Point(0, 0);
        static Point M(Point p) => new(p.X, -p.Y);
        var tooth = new List<LoopSeg>(left);
        tooth.Add(new LoopSeg(left[^1].B, M(left[^1].B), true, o, true));   // върхът
        for (int k = left.Count - 1; k >= 0; k--)
        {
            var s = left[k];
            tooth.Add(s with { A = M(s.B), B = M(s.A), C = M(s.C) });      // десният фланк — огледален и обърнат
        }
        if (flat) tooth.Add(new LoopSeg(M(left[0].A), Pol(rf, step - a0), true, o, true));   // петата до следващия зъб
        return new() { Ring(tooth, step, g.Teeth) };
    }

    /// <summary>Кухината на вътрешния венец (обратно на часовника): впадините с петите навън, върховете на зъбите навътре.</summary>
    public static List<List<LoopSeg>> InternalGearRegion(InternalGearTemplate g)
    {
        double ri = g.TipD / 2, ro = g.RootD / 2, step = 2 * Math.PI / g.Teeth;
        const int N = 40;
        // впадина 0 с оста по +X: фланкът от върховете (ri) навън към петата (ro)
        var pts = Enumerable.Range(0, N).Select(k =>
        {
            double R = ri + (ro - ri) * (1 - Math.Cos(Math.PI * k / (N - 1))) / 2;
            return Pol(R, -g.SpaceHalf(R));
        }).ToList();
        var outw = Biarcs(pts, 1e-3 * g.Module);
        var o = new Point(0, 0);
        static Point M(Point p) => new(p.X, -p.Y);
        var space = new List<LoopSeg>(outw);
        space.Add(new LoopSeg(outw[^1].B, M(outw[^1].B), true, o, true));   // петата
        for (int k = outw.Count - 1; k >= 0; k--)
        {
            var s = outw[k];
            space.Add(s with { A = M(s.B), B = M(s.A), C = M(s.C) });
        }
        space.Add(new LoopSeg(M(outw[0].A), Pol(ri, step + Math.Atan2(outw[0].A.Y, outw[0].A.X)), true, o, true));   // върхът на зъба
        return new() { Ring(space, step, g.Teeth, Math.PI / g.Teeth) };
    }

    /// <summary>Повтаря частите на един зъб z пъти през стъпката (завъртени на rot0 + i·step) и ги свързва точно.</summary>
    static List<LoopSeg> Ring(List<LoopSeg> unit, double step, int z, double rot0 = 0)
    {
        var loop = new List<LoopSeg>();
        for (int i = 0; i < z; i++)
        {
            double a = rot0 + step * i, c = Math.Cos(a), s = Math.Sin(a);
            Point R(Point p) => new(p.X * c - p.Y * s, p.X * s + p.Y * c);
            foreach (var u in unit) loop.Add(u with { A = R(u.A), B = R(u.B), C = u.Arc ? R(u.C) : u.C });
        }
        for (int j = 0; j < loop.Count; j++)
        {
            var prev = loop[(j + loop.Count - 1) % loop.Count];
            if (Geo.Dist(prev.B, loop[j].A) > 1e-6) throw new StepUnsupportedException("Контурът на зъбите не се затваря.");
            loop[j] = loop[j] with { A = prev.B };
        }
        return loop;
    }

    /// <summary>
    /// Верига от бидъги през точките p: във всяка точка допирателната е от квадратната крива през съседите;
    /// между две точки — две дъги с обща допирателна в средата. Алчно: една бидъга покрива колкото може повече
    /// точки, докато всички междинни са по-близо от tol. Където не става (остър ъгъл) — отсечка.
    /// </summary>
    public static List<LoopSeg> Biarcs(IReadOnlyList<Point> p, double tol)
    {
        int n = p.Count;
        if (n < 2) throw new ArgumentException("p");
        var T = new Vector[n];
        if (n == 2) T[0] = T[1] = p[1] - p[0];
        else
            for (int i = 0; i < n; i++)
            {
                int m = Math.Clamp(i, 1, n - 2);
                Point q0 = p[m - 1], q1 = p[m], q2 = p[m + 1];
                double d1 = Geo.Dist(q0, q1), d2 = Geo.Dist(q1, q2);
                Vector f01 = (q1 - q0) / d1, f12 = (q2 - q1) / d2, f012 = (f12 - f01) / (d1 + d2);
                T[i] = i < m ? f01 - d1 * f012 : i > m ? f01 + (d1 + 2 * d2) * f012 : f01 + d1 * f012;
            }
        for (int i = 0; i < n; i++) T[i].Normalize();

        var res = new List<LoopSeg>();
        int a = 0;
        while (a < n - 1)
        {
            int best = a + 1;
            var segs = Biarc(p[a], T[a], p[a + 1], T[a + 1]);
            if (segs == null || segs.Any(s => Dev(s, p[a], p[a + 1]) > 0.25 * Geo.Dist(p[a], p[a + 1]))) segs = new() { new LoopSeg(p[a], p[a + 1]) };
            for (int b = a + 2; b < n; b++)
            {
                var c = Biarc(p[a], T[a], p[b], T[b]);
                if (c == null) break;
                bool ok = true;
                for (int k = a + 1; k < b && ok; k++) ok = c.Min(s => Dist(s, p[k])) <= tol;
                if (!ok) break;
                best = b; segs = c;
            }
            res.AddRange(segs);
            a = best;
        }
        return res;
    }

    /// <summary>Две дъги от p0 (допирателна t0) до p1 (допирателна t1) с равни рамене; null — ако не става.</summary>
    static List<LoopSeg>? Biarc(Point p0, Vector t0, Point p1, Vector t1)
    {
        var v = p1 - p0;
        double vv = v * v, vt = v * (t0 + t1), aa = 2 * (1 - t0 * t1);
        double d = aa < 1e-12 ? (vt > 1e-15 ? vv / (2 * vt) : double.NaN) : (-vt + Math.Sqrt(vt * vt + aa * vv)) / aa;
        if (!(d > 0) || double.IsInfinity(d)) return null;
        var j = p0 + (v + d * (t0 - t1)) / 2;
        var s1 = ArcFrom(p0, t0, j);
        var s2 = ArcFrom(p1, -t1, j);
        if (s1 == null || s2 == null) return null;
        var r2 = s2.Value;
        return new() { s1.Value, r2 with { A = r2.B, B = r2.A, Ccw = !r2.Ccw } };
    }

    /// <summary>Дъга от p с допирателна t до q (до 90° от хордата, иначе null); почти права — отсечка.</summary>
    static LoopSeg? ArcFrom(Point p, Vector t, Point q)
    {
        var w = q - p;
        if (w * w < 1e-20) return null;
        if (t * w <= Math.Cos(Math.PI / 4) * w.Length) return null;   // дъгата би минала над 90°
        var nrm = new Vector(-t.Y, t.X);
        double h = w * nrm;
        if (Math.Abs(h) < 1e-9) return new LoopSeg(p, q);
        double s = (w * w) / (2 * h);
        return new LoopSeg(p, q, true, p + nrm * s, s > 0);
    }

    /// <summary>Най-голямото отклонение на частта от хордата a–b (по 8 точки).</summary>
    static double Dev(LoopSeg s, Point a, Point b)
    {
        var d = b - a; double len = d.Length;
        return Enumerable.Range(1, 7).Max(i => Math.Abs(Vector.CrossProduct(d, ExactRegion.At(s, i / 8.0) - a)) / len);
    }

    /// <summary>Разстоянието от точката до частта.</summary>
    static double Dist(LoopSeg s, Point q)
    {
        if (!s.Arc)
        {
            var d = s.B - s.A;
            double t = Math.Clamp((q - s.A) * d / (d * d), 0, 1);
            return Geo.Dist(q, s.A + d * t);
        }
        double u = ExactRegion.Param(s, q);
        return u >= 0 && u <= 1 ? Math.Abs(Geo.Dist(q, s.C) - ExactRegion.Radius(s)) : Math.Min(Geo.Dist(q, s.A), Geo.Dist(q, s.B));
    }
}
