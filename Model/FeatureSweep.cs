using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Профил, изтеглен по път (линия, дъга, полилиния): тръби, огънати пръти.</summary>
public class SweepFeature : ToolFeature
{
    [Browsable(false)] public string PathSketchId { get; set; } = "";
    /// <summary>Скица на профила (празно = кръг с Diameter / тръба с InnerDiameter).</summary>
    [Browsable(false)] public string ProfileSketchId { get; set; } = "";
    [DisplayName("Изрязване")] public bool Cut { get; set; }
    [DisplayName("Диаметър (без скица на профил)")] public double Diameter { get; set; } = 10;
    [DisplayName("Вътрешен диаметър (0 = плътен прът)")] public double InnerDiameter { get; set; }
    [DisplayName("Сегменти на кръга")] public int Segments { get; set; } = 32;

    public override bool IsCut => Cut;
    public override string Kind() => Cut ? "Изрязване по път" : "Изтегляне по път";
    public override string Icon() => "〰";
    public override string Summary() => ProfileSketchId != "" ? "профил от скица"
        : InnerDiameter > 0 ? $"тръба Ø{F(Diameter)}×Ø{F(InnerDiameter)}" : $"прът Ø{F(Diameter)}";

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        var ps = ctx.Find<SketchFeature>(PathSketchId, "Скицата на пътя");
        var paths = ps.Paths();
        if (paths.Count == 0) throw new InvalidOperationException("Скицата на пътя няма отворена линия, дъга или полилиния.");
        var pf = ps.Frame();
        var path = Dedupe(paths.OrderByDescending(Len).First().Select(p => pf.Transform(new Point3D(p.X, p.Y, 0))).ToList());
        if (path.Count < 2) throw new InvalidOperationException("Пътят е твърде къс.");

        var t0 = path[1] - path[0]; t0.Normalize();
        var u0 = Frame3D.AnyPerpendicular(t0);
        var v0 = Vector3D.CrossProduct(t0, u0);

        List<Point> outer; List<List<Point>> holes;
        if (ProfileSketchId != "")
        {
            var sk = ctx.Find<SketchFeature>(ProfileSketchId, "Скицата на профила");
            var reg = sk.Regions();
            if (reg.Count == 0) throw new InvalidOperationException("Скицата на профила няма затворен контур.");
            var f = sk.Frame();
            Point To2(Point p)
            {
                var q = f.Transform(new Point3D(p.X, p.Y, 0)) - path[0];
                return new Point(Vector3D.DotProduct(q, u0), Vector3D.DotProduct(q, v0));
            }
            outer = reg[0].Outer.Select(To2).ToList();
            holes = reg[0].Holes.Select(h => h.Select(To2).ToList()).ToList();
            if (Math.Abs(Geo.SignedArea(outer)) < 1e-6)
                throw new InvalidOperationException("Профилът трябва да е в равнина, перпендикулярна на началото на пътя.");
        }
        else
        {
            if (Diameter <= 0) throw new InvalidOperationException("Диаметърът трябва да е положителен.");
            if (InnerDiameter >= Diameter) throw new InvalidOperationException("Вътрешният диаметър трябва да е по-малък от външния.");
            int seg = Math.Clamp(Segments, 8, 128);
            outer = Geo.CirclePoints(new Point(0, 0), Diameter / 2, seg);
            holes = InnerDiameter > 0 ? new() { Geo.CirclePoints(new Point(0, 0), InnerDiameter / 2, seg) } : new();
        }
        return new ToolBody { Polys = Sweep(path, u0, outer, holes) };
    }

    static double Len(List<Point> l) { double s = 0; for (int i = 1; i < l.Count; i++) s += Geo.Dist(l[i - 1], l[i]); return s; }

    static List<Point3D> Dedupe(List<Point3D> l)
    {
        var r = new List<Point3D>();
        foreach (var p in l) if (r.Count == 0 || (p - r[^1]).Length > 1e-6) r.Add(p);
        return r;
    }

    /// <summary>Изтегля профила (outer + holes в равнината u0, v0 = T0 × u0) по пътя с пренос на рамката и фуги под ъгъл.</summary>
    public static List<Csg.Poly> Sweep(List<Point3D> path, Vector3D u0, List<Point> outer, List<List<Point>> holes)
    {
        int n = path.Count;
        var seg = new Vector3D[n - 1];
        for (int i = 0; i < n - 1; i++) { seg[i] = path[i + 1] - path[i]; seg[i].Normalize(); }
        // рамка на всеки сегмент (паралелен пренос)
        var us = new Vector3D[n - 1];
        us[0] = u0 - seg[0] * Vector3D.DotProduct(u0, seg[0]); us[0].Normalize();
        for (int i = 1; i < n - 1; i++)
        {
            if (Vector3D.DotProduct(seg[i - 1], seg[i]) < -0.999) throw new InvalidOperationException("Пътят се връща обратно (обръщане на 180°).");
            us[i] = Frame3D.RotationBetween(seg[i - 1], seg[i]).Rotate(us[i - 1]);
            us[i] -= seg[i] * Vector3D.DotProduct(us[i], seg[i]); us[i].Normalize();
        }

        if (Geo.SignedArea(outer) < 0) outer = Enumerable.Reverse(outer).ToList();
        holes = holes.Select(h => Geo.SignedArea(h) > 0 ? Enumerable.Reverse(h).ToList() : h).ToList();
        var loops = holes.Prepend(outer).ToList();

        // пръстен във всеки връх на пътя
        Point3D Ring(int i, Point q)
        {
            int sp = i == 0 ? 0 : i - 1; // сегментът, от който идваме
            var u = us[sp]; var v = Vector3D.CrossProduct(seg[sp], u);
            var p = path[i] + u * q.X + v * q.Y;
            if (i == 0 || i == n - 1) return p;
            var m = seg[i - 1] + seg[i]; m.Normalize(); // равнина на фугата
            double k = Vector3D.DotProduct(seg[i - 1], m);
            return p - seg[i - 1] * (Vector3D.DotProduct(p - path[i], m) / k);
        }
        Vector3D Nrm(int i, Vector q)
        {
            int sp = i == 0 ? 0 : i - 1;
            var u = us[sp]; var v = Vector3D.CrossProduct(seg[sp], u);
            var r = u * q.X + v * q.Y; r.Normalize();
            return r;
        }

        var tris = new List<(Point3D, Point3D, Point3D)>();
        var nrm = new List<(Vector3D, Vector3D, Vector3D)>();
        foreach (var loop in loops)
        {
            int m = loop.Count;
            var vn = new Vector[m];
            var en = new Vector[m];
            for (int k = 0; k < m; k++)
            {
                var d = Geo.Unit(loop[(k + 1) % m] - loop[k]);
                en[k] = new Vector(d.Y, -d.X);
            }
            for (int k = 0; k < m; k++)
            {
                var a = en[(k - 1 + m) % m]; var b = en[k];
                vn[k] = a * b > 0.85 ? Geo.Unit(a + b) : b;
            }
            for (int i = 0; i < n - 1; i++)
                for (int k = 0; k < m; k++)
                {
                    int k1 = (k + 1) % m;
                    var a0 = Ring(i, loop[k]); var b0 = Ring(i, loop[k1]);
                    var a1 = Ring(i + 1, loop[k]); var b1 = Ring(i + 1, loop[k1]);
                    bool sk0 = en[(k - 1 + m) % m] * en[k] > 0.85, sk1 = en[k] * en[k1] > 0.85;
                    var na = sk0 ? vn[k] : en[k]; var nb = sk1 ? vn[k1] : en[k];
                    tris.Add((a0, b0, b1)); nrm.Add((Nrm(i, na), Nrm(i, nb), Nrm(i + 1, nb)));
                    tris.Add((a0, b1, a1)); nrm.Add((Nrm(i, na), Nrm(i + 1, nb), Nrm(i + 1, na)));
                }
        }
        // капаци
        foreach (var t in Triangulator.Triangulate(outer, holes))
        {
            var s0 = (Ring(0, t[0]), Ring(0, t[2]), Ring(0, t[1]));
            var s1 = (Ring(n - 1, t[0]), Ring(n - 1, t[1]), Ring(n - 1, t[2]));
            tris.Add(s0); nrm.Add((-seg[0], -seg[0], -seg[0]));
            tris.Add(s1); nrm.Add((seg[^1], seg[^1], seg[^1]));
        }
        return PolyUtil.FromTriangles(tris, nrm);
    }
}

/// <summary>Преход между два профила (скици) в различни равнини.</summary>
public class LoftFeature : ToolFeature
{
    [Browsable(false)] public string SketchId1 { get; set; } = "";
    [Browsable(false)] public string SketchId2 { get; set; } = "";
    [DisplayName("Изрязване")] public bool Cut { get; set; }

    public override bool IsCut => Cut;
    public override string Kind() => Cut ? "Изрязване с преход" : "Преход (LOFT)";
    public override string Icon() => "⧖";

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        var s1 = ctx.Find<SketchFeature>(SketchId1, "Първата скица");
        var s2 = ctx.Find<SketchFeature>(SketchId2, "Втората скица");
        var r1 = s1.Regions(); var r2 = s2.Regions();
        if (r1.Count == 0 || r2.Count == 0) throw new InvalidOperationException("Всяка от двете скици трябва да има затворен контур.");
        return new ToolBody { Polys = Loft(r1[0].Outer, s1.Frame(), r2[0].Outer, s2.Frame()) };
    }

    static List<Point> Resample(List<Point> l, int n)
    {
        var cum = new List<double> { 0 };
        for (int i = 1; i <= l.Count; i++) cum.Add(cum[^1] + Geo.Dist(l[i - 1], l[i % l.Count]));
        double total = cum[^1];
        var res = new List<Point>();
        int j = 0;
        for (int k = 0; k < n; k++)
        {
            double s = total * k / n;
            while (j < l.Count - 1 && cum[j + 1] < s) j++;
            double seg = cum[j + 1] - cum[j];
            double t = seg < 1e-12 ? 0 : (s - cum[j]) / seg;
            var a = l[j]; var b = l[(j + 1) % l.Count];
            res.Add(a + (b - a) * t);
        }
        return res;
    }

    public static List<Csg.Poly> Loft(List<Point> a2, Frame3D fa, List<Point> b2, Frame3D fb)
    {
        if (Geo.SignedArea(a2) < 0) a2 = Enumerable.Reverse(a2).ToList();
        if (Geo.SignedArea(b2) < 0) b2 = Enumerable.Reverse(b2).ToList();
        if (a2.Count != b2.Count)
        {
            int n = Math.Max(64, Math.Max(a2.Count, b2.Count));
            a2 = Resample(a2, n); b2 = Resample(b2, n);
        }
        int m = a2.Count;
        var A = a2.Select(p => fa.Transform(new Point3D(p.X, p.Y, 0))).ToList();
        var B = b2.Select(p => fb.Transform(new Point3D(p.X, p.Y, 0))).ToList();
        var na = fa.Rotate(new Vector3D(0, 0, 1)); var nb = fb.Rotate(new Vector3D(0, 0, 1));
        // еднаква посока на обхождане спрямо оста A→B
        var ca = Centroid(A); var cb = Centroid(B);
        var axis = cb - ca;
        if (axis.LengthSquared < 1e-12) throw new InvalidOperationException("Двата профила са в една и съща равнина.");
        if (Vector3D.DotProduct(na, axis) < 0) { A.Reverse(); a2.Reverse(); }
        if (Vector3D.DotProduct(nb, axis) < 0) { B.Reverse(); b2.Reverse(); }
        // подравняване на началото
        int best = 0; double bd = double.MaxValue;
        for (int s = 0; s < m; s++)
        {
            double d = 0;
            for (int i = 0; i < m; i++) d += ((A[i] - ca) - (B[(i + s) % m] - cb)).LengthSquared;
            if (d < bd) { bd = d; best = s; }
        }
        B = Enumerable.Range(0, m).Select(i => B[(i + best) % m]).ToList();

        var tris = new List<(Point3D, Point3D, Point3D)>();
        for (int i = 0; i < m; i++)
        {
            int j = (i + 1) % m;
            tris.Add((A[i], A[j], B[j]));
            tris.Add((A[i], B[j], B[i]));
        }
        void Cap(List<Point3D> loop, List<Point> flat, Vector3D outward)
        {
            var map = new Dictionary<(double, double), Point3D>();
            for (int i = 0; i < flat.Count; i++) map[(flat[i].X, flat[i].Y)] = loop[i];
            foreach (var t in Triangulator.Triangulate(flat, null))
            {
                Point3D P(Point q) => map.TryGetValue((q.X, q.Y), out var r) ? r : loop[0];
                var x = P(t[0]); var y = P(t[1]); var z = P(t[2]);
                if (Vector3D.DotProduct(Vector3D.CrossProduct(y - x, z - x), outward) < 0) (y, z) = (z, y);
                tris.Add((x, y, z));
            }
        }
        // капаците: в равнините на скиците (2D точките съответстват на 3D)
        var a2b = Enumerable.Range(0, m).Select(i => a2[i]).ToList();
        Cap(A, a2b, -axis);
        var b2r = Enumerable.Range(0, m).Select(i => b2[(i + best) % m]).ToList();
        Cap(B, b2r, axis);
        return PolyUtil.FromTriangles(tris);
    }

    static Point3D Centroid(List<Point3D> l)
    {
        var s = new Vector3D();
        foreach (var p in l) s += (Vector3D)p;
        return (Point3D)(s / l.Count);
    }
}

public enum ShellOpen
{
    [Description("Затворена (куха)")] None,
    [Description("Отворена отгоре")] Top,
    [Description("Отворена отдолу")] Bottom,
    [Description("Отворена от двете страни")] Both,
}

/// <summary>Кухо тяло с дебелина на стената — за основа екструзия, кутия или цилиндър.</summary>
public class ShellFeature : Feature
{
    [DisplayName("Дебелина на стената (мм)")] public double Thickness { get; set; } = 2;
    [DisplayName("Отворена страна")] public ShellOpen Open { get; set; } = ShellOpen.Top;
    /// <summary>Операцията-основа (празно = първата добавяща екструзия или основа).</summary>
    [Browsable(false)] public string BaseId { get; set; } = "";

    public override string Kind() => "Черупка (SHELL)";
    public override string Icon() => "▢";
    public override string Summary() => $"{F(Thickness)} мм, " + Open switch
    {
        ShellOpen.Top => "отгоре", ShellOpen.Bottom => "отдолу", ShellOpen.Both => "двете", _ => "затворена",
    };

    public override void Apply(FeatureContext ctx)
    {
        if (Thickness <= 0) throw new InvalidOperationException("Дебелината трябва да е положителна.");
        Feature? b = BaseId != "" ? ctx.Find<Feature>(BaseId, "Основата")
            : ctx.Part.Features.Take(ctx.Index).FirstOrDefault(f => !f.Suppressed && (f is BaseFeature || f is ExtrudeFeature { Cut: false }));
        if (b == null) throw new InvalidOperationException("Няма основа за черупката (екструзия, кутия или цилиндър).");
        bool top = Open is ShellOpen.Top or ShellOpen.Both, bottom = Open is ShellOpen.Bottom or ShellOpen.Both;
        double t = Thickness;
        List<Csg.Poly> cavity;
        switch (b)
        {
            case ExtrudeFeature ex:
            {
                var sk = ctx.Find<SketchFeature>(ex.SketchId, "Скицата на основата");
                var bctx = new FeatureContext(ctx.Part, ctx.Part.Features.IndexOf(ex)) { Body = ctx.Body };
                var (z0, z1) = ex.Span(bctx, sk);
                // „горе“ е краят по посоката на екструдирането
                bool forward = ex.Side != ExtrudeSide.Reverse;
                double lo = z0 + ((forward ? bottom : top) ? -1 : t);
                double hi = z1 + ((forward ? top : bottom) ? 1 : -t);
                if (hi - lo < 1e-3) throw new InvalidOperationException("Дебелината е твърде голяма за височината.");
                cavity = sk.Prism(lo, hi, t);
                break;
            }
            case BaseFeature { Solid: BoxSolid box }:
            {
                double w = box.Width - 2 * t, d = box.Depth - 2 * t;
                double z0 = bottom ? -1 : t, z1 = box.Height + (top ? 1 : -t);
                if (w <= 0 || d <= 0 || z1 - z0 <= 0) throw new InvalidOperationException("Дебелината е твърде голяма за кутията.");
                var c = new BoxSolid { Width = w, Depth = d, Height = z1 - z0, X = t, Y = t, Z = z0 };
                cavity = PolyUtil.FromSolid(c, Frame3D.From(box.GetTransform()));
                break;
            }
            case BaseFeature { Solid: CylinderSolid cy }:
            {
                double r = cy.Radius - t;
                double z0 = bottom ? -1 : t, z1 = cy.Height + (top ? 1 : -t);
                if (r <= 0 || z1 - z0 <= 0) throw new InvalidOperationException("Дебелината е твърде голяма за цилиндъра.");
                var c = new CylinderSolid { Radius = r, Height = z1 - z0, Segments = cy.Segments };
                cavity = PolyUtil.FromSolid(c, Frame3D.From(cy.GetTransform()).Compose(Frame3D.Translation(new Vector3D(0, 0, z0))));
                break;
            }
            case BaseFeature { Solid: SphereSolid sp }:
            {
                if (sp.Radius - t <= 0) throw new InvalidOperationException("Дебелината е твърде голяма за сферата.");
                var c = new SphereSolid { Radius = sp.Radius - t };
                cavity = PolyUtil.FromSolid(c, Frame3D.From(sp.GetTransform()));
                break;
            }
            case BaseFeature { Solid: ExtrudeSolid es }:
            {
                var o = PolyUtil.Inset(Geo.SignedArea(es.Outline) > 0 ? es.Outline : Enumerable.Reverse(es.Outline).ToList(), t)
                    ?? throw new InvalidOperationException("Дебелината е твърде голяма за контура.");
                var hs = es.Holes.Select(h => PolyUtil.Inset(Geo.SignedArea(h) < 0 ? h : Enumerable.Reverse(h).ToList(), t)
                    ?? throw new InvalidOperationException("Дебелината е твърде голяма за отвора.")).ToList();
                double z0 = bottom ? -1 : t, z1 = es.Height + (top ? 1 : -t);
                if (z1 - z0 <= 0) throw new InvalidOperationException("Дебелината е твърде голяма за височината.");
                var c = new ExtrudeSolid { Outline = o, Holes = hs, Height = z1 - z0 };
                cavity = PolyUtil.FromSolid(c, Frame3D.From(es.GetTransform()).Compose(Frame3D.Translation(new Vector3D(0, 0, z0))));
                break;
            }
            default:
                throw new InvalidOperationException("Черупка се прави само върху екструзия, кутия, цилиндър или сфера.");
        }
        ctx.Apply(new ToolBody { Polys = cavity }, true);
    }
}
