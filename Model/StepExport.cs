using System.IO;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Формата не може да се опише точно с равнини и цилиндри — STEP не се поддържа за нея.</summary>
public sealed class StepUnsupportedException : Exception
{
    public StepUnsupportedException(string message) : base(message) { }
}

// ─────────────────────────── Точен B-rep ───────────────────────────

public enum BSurfKind { Plane, Cylinder, Cone, Sphere, Torus }

/// <summary>Повърхнина: равнина (O, Z = нормала), цилиндър (ос през O по Z, радиус R), конус
/// (ос през O по Z, радиус R при O, расте по +Z под ъгъл Semi), сфера (център O, радиус R)
/// или тор (ос през O по Z, голям радиус R, малък R2).</summary>
public sealed record BSurf(BSurfKind Kind, Point3D O, Vector3D Z, double R = 0, double Semi = 0, double R2 = 0)
{
    /// <summary>Естествената нормала на повърхнината в точка p (навън от оста при цилиндър/конус, от центъра при сфера/тор).</summary>
    public Vector3D Natural(Point3D p)
    {
        if (Kind == BSurfKind.Plane) return Z;
        var d = p - O;
        if (Kind == BSurfKind.Sphere) { if (d.Length > 1e-12) d.Normalize(); return d; }
        var z = Z; z.Normalize();
        var rad = d - z * Vector3D.DotProduct(d, z);
        if (rad.Length < 1e-12) return z;
        rad.Normalize();
        if (Kind == BSurfKind.Torus)
        {
            var t = p - (O + rad * R);
            if (t.Length > 1e-12) t.Normalize();
            return t;
        }
        return Kind == BSurfKind.Cylinder ? rad : rad * Math.Cos(Semi) - z * Math.Sin(Semi);
    }
}

/// <summary>Половин ръб: отсечка от A до B или дъга от A до B обратно на часовника около Ax (център C, радиус R);
/// с R2 &gt; 0 — дъга от елипса (0.65): полуос R по Major, полуос R2 по Ax × Major.</summary>
public sealed record BHalfEdge(Point3D A, Point3D B, bool Arc = false, Point3D C = default, Vector3D Ax = default, double R = 0, Vector3D Major = default, double R2 = 0)
{
    public bool IsEllipse => Arc && R2 > 0;

    public BHalfEdge Reversed() => Arc ? new BHalfEdge(B, A, true, C, -Ax, R, Major, R2) : new BHalfEdge(B, A);

    internal (Vector3D X, Vector3D Y) EBasis()
    {
        var z = Ax; z.Normalize();
        var x = Major - z * Vector3D.DotProduct(Major, z); x.Normalize();
        return (x, Vector3D.CrossProduct(z, x));
    }

    /// <summary>Параметърът (ъгълът) на точка от елипсата.</summary>
    internal double Param(Point3D p)
    {
        var (x, y) = EBasis();
        var d = p - C;
        return Math.Atan2(Vector3D.DotProduct(d, y) / R2, Vector3D.DotProduct(d, x) / R);
    }

    /// <summary>Ъгълът на дъгата от A до B около Ax (0…2π; при елипса — по параметъра).</summary>
    public double Sweep()
    {
        if (IsEllipse)
        {
            double s = Param(B) - Param(A);
            while (s <= 1e-12) s += 2 * Math.PI;
            while (s > 2 * Math.PI + 1e-12) s -= 2 * Math.PI;
            return s;
        }
        var (x, y) = Basis();
        var b = B - C;
        double a = Math.Atan2(Vector3D.DotProduct(b, y), Vector3D.DotProduct(b, x));
        if (a <= 1e-12) a += 2 * Math.PI;
        return a;
    }

    (Vector3D X, Vector3D Y) Basis()
    {
        var x = A - C; x.Normalize();
        var z = Ax; z.Normalize();
        return (x, Vector3D.CrossProduct(z, x));
    }

    /// <summary>Точка по ръба при t ∈ [0, 1].</summary>
    public Point3D At(double t)
    {
        if (!Arc) return A + (B - A) * t;
        if (IsEllipse)
        {
            var (ex, ey) = EBasis();
            double f = Param(A) + Sweep() * t;
            return C + ex * (R * Math.Cos(f)) + ey * (R2 * Math.Sin(f));
        }
        var (x, y) = Basis();
        double a = Sweep() * t;
        return C + x * (R * Math.Cos(a)) + y * (R * Math.Sin(a));
    }
}

/// <summary>Лице: повърхнина, нормала навън от материала (средна — за посоката на контурите) и контури (първият е външният).</summary>
public sealed class BFace
{
    public required BSurf S;
    public required Vector3D MeanN;
    public List<List<BHalfEdge>> Loops = new();
    /// <summary>Точка от лицето, в която нормалата навън е точно MeanN (за посоката спрямо повърхнината); null — средата на ръб от контура.</summary>
    public Point3D? Probe;
}

/// <summary>Затворено тяло от лица (точни равнини, цилиндри и конуси).</summary>
public sealed class BrepSolid
{
    public string Name = "";
    public List<BFace> Faces = new();

    /// <summary>Подрежда контурите: външният — обратно на часовника около нормалата, вътрешните — по часовника.</summary>
    public void Orient()
    {
        foreach (var f in Faces)
            for (int i = 0; i < f.Loops.Count; i++)
            {
                double s = Vector3D.DotProduct(AreaVector(f.Loops[i]), f.MeanN);
                if (i == 0 ? s < 0 : s > 0)
                {
                    var l = f.Loops[i];
                    l.Reverse();
                    for (int k = 0; k < l.Count; k++) l[k] = l[k].Reversed();
                }
            }
    }

    /// <summary>Векторът на площта на контура (по Нюел; дъгите — на 24 части).</summary>
    public static Vector3D AreaVector(List<BHalfEdge> loop)
    {
        var pts = new List<Point3D>();
        foreach (var e in loop)
        {
            int n = e.Arc ? 24 : 1;
            for (int i = 0; i < n; i++) pts.Add(e.At((double)i / n));
        }
        var a = new Vector3D();
        for (int i = 0; i < pts.Count; i++)
            a += Vector3D.CrossProduct((Vector3D)pts[i], (Vector3D)pts[(i + 1) % pts.Count]);
        return a / 2;
    }

    public void Transform(Frame3D f)
    {
        BHalfEdge T(BHalfEdge e) => e.Arc ? new BHalfEdge(f.Transform(e.A), f.Transform(e.B), true, f.Transform(e.C), f.Rotate(e.Ax), e.R, e.IsEllipse ? f.Rotate(e.Major) : default, e.R2) : new BHalfEdge(f.Transform(e.A), f.Transform(e.B));
        foreach (var face in Faces)
        {
            face.S = face.S with { O = f.Transform(face.S.O), Z = f.Rotate(face.S.Z) };
            face.MeanN = f.Rotate(face.MeanN);
            if (face.Probe is { } pr) face.Probe = f.Transform(pr);
            face.Loops = face.Loops.Select(l => l.Select(T).ToList()).ToList();
        }
    }

    /// <summary>Проверка: всеки ръб е в точно две лица, веднъж във всяка посока (затворено и ориентирано тяло).</summary>
    public string? CheckClosed(double tol = 1e-6)
    {
        var use = new Dictionary<string, (int Fwd, int Back)>();
        string K(Point3D p) => $"{Math.Round(p.X / tol) + 0.0},{Math.Round(p.Y / tol) + 0.0},{Math.Round(p.Z / tol) + 0.0}";
        foreach (var f in Faces)
            foreach (var l in f.Loops)
                foreach (var e in l)
                {
                    string a = K(e.A), b = K(e.B), m = K(e.At(0.5));
                    bool fwd = string.CompareOrdinal(a, b) < 0;
                    string key = (fwd ? a + "|" + b : b + "|" + a) + "|" + m;
                    use.TryGetValue(key, out var u);
                    use[key] = fwd ? (u.Fwd + 1, u.Back) : (u.Fwd, u.Back + 1);
                }
        foreach (var (k, u) in use)
            if (u.Fwd != 1 || u.Back != 1) return $"ръб {k}: {u.Fwd}/{u.Back}";
        return null;
    }
}

// ─────────────────────────── Призма с отвори ───────────────────────────

/// <summary>Част от 2D контур: отсечка A→B или дъга A→B около C (Ccw = обратно на часовника).</summary>
public readonly record struct LoopSeg(Point A, Point B, bool Arc = false, Point C = default, bool Ccw = true);

public static partial class StepModel
{
    /// <summary>Разделя затворен многоъгълник на отсечки и дъги: поредици от ≥ 3 еднакви хорди с еднакъв малък
    /// завой (≤ 20°) са дъга на окръжност (така се връщат окръжностите и дъгите от 2D чертежа); пълната окръжност — две половини.</summary>
    public static List<LoopSeg> Segments(List<Point> pts)
    {
        var p = new List<Point>();
        foreach (var q in pts) if (p.Count == 0 || Geo.Dist(p[^1], q) > 1e-9) p.Add(q);
        if (p.Count > 1 && Geo.Dist(p[0], p[^1]) < 1e-9) p.RemoveAt(p.Count - 1);
        int n = p.Count;
        if (n < 3) throw new StepUnsupportedException("Контурът има по-малко от 3 точки.");
        double size = Geo.BoundsOf(p) is var bb ? Math.Max(bb.Width, bb.Height) : 1;
        double tolL = size * 1e-7 + 1e-9, tolA = 1e-6;
        double Len(int i) => Geo.Dist(p[i], p[(i + 1) % n]);
        // завой при върха i+1 (между отсечки i и i+1), със знак (+ = наляво)
        double Turn(int i)
        {
            var a = p[(i + 1) % n] - p[i]; var b = p[(i + 2) % n] - p[(i + 1) % n];
            return Math.Atan2(Geo.Cross(a, b), a.X * b.X + a.Y * b.Y);
        }
        const double maxTurn = 20 * Math.PI / 180;
        bool Same(int i, int j) => Math.Abs(Len(i) - Len(j)) < tolL && Math.Abs(Turn(i) - Turn(j)) < tolA;
        bool ArcLike(int i) => Math.Abs(Turn(i)) > 1e-9 && Math.Abs(Turn(i)) <= maxTurn;

        // пълна окръжност: всички хорди и завои еднакви
        if (n >= 18 && Enumerable.Range(0, n).All(i => ArcLike(i) && Same(i, 0)))
        {
            var c = Circum(p[0], p[n / 3], p[2 * n / 3]);
            bool ccw = Turn(0) > 0;
            var o = new Point(2 * c.X - p[0].X, 2 * c.Y - p[0].Y);
            return new() { new LoopSeg(p[0], o, true, c, ccw), new LoopSeg(o, p[0], true, c, ccw) };
        }
        // начало: отсечка, след която завоят се сменя (за да не почва по средата на дъга)
        int start = 0;
        for (int i = 0; i < n; i++)
            if (!(ArcLike((i - 1 + n) % n) && ArcLike(i) && Same((i - 1 + n) % n, i))) { start = i; break; }
        var res = new List<LoopSeg>();
        int k = 0;
        while (k < n)
        {
            int i = (start + k) % n;
            // дъга: отсечки i..j с еднакъв завой между тях (завоите Turn(i)…Turn(j−1) еднакви)
            int m = 0;
            while (k + m + 1 < n && ArcLike((i + m) % n) && Same(i, (i + m) % n) && Math.Abs(Len((i + m + 1) % n) - Len(i)) < tolL) m++;
            int segs = m + 1;   // отсечки i … i+m
            if (segs >= 3)
            {
                var a = p[i]; var b = p[(i + segs) % n];
                var mid = p[(i + segs / 2) % n];
                var c = Circum(a, mid, b);
                if (segs % 2 == 1) c = Circum(a, p[(i + 1) % n], b);
                bool ccw = Turn(i) > 0;
                double sweep = Math.Abs(Turn(i)) * segs;
                if (sweep > Math.PI * 1.98)
                {
                    var o = new Point(2 * c.X - a.X, 2 * c.Y - a.Y);
                    res.Add(new LoopSeg(a, o, true, c, ccw));
                    res.Add(new LoopSeg(o, b, true, c, ccw));
                }
                else res.Add(new LoopSeg(a, b, true, c, ccw));
                k += segs;
            }
            else { res.Add(new LoopSeg(p[i], p[(i + 1) % n])); k++; }
        }
        return res;
    }

    static Point Circum(Point a, Point b, Point c)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-18) throw new StepUnsupportedException("Дъгата в контура е изродена.");
        double a2 = a.X * a.X + a.Y * a.Y, b2 = b.X * b.X + b.Y * b.Y, c2 = c.X * c.X + c.Y * c.Y;
        return new Point((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d, (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
    }

    /// <summary>Призма: контурите (първият — външният) в равнината XY на frame, височина h по Z; плюс отворите (в координатите на frame-а на детайла).</summary>
    public static BrepSolid Prism(List<Point> outer, List<List<Point>> holes, double h, Frame3D frame, string name = "")
    {
        if (h <= 1e-9) throw new StepUnsupportedException("Височината е нула.");
        var o = new List<Point>(outer); if (Geo.SignedArea(o) < 0) o.Reverse();
        var hs = holes.Select(x => { var l = new List<Point>(x); if (Geo.SignedArea(l) > 0) l.Reverse(); return l; }).ToList();
        var loops = new List<List<LoopSeg>> { Segments(o) };
        loops.AddRange(hs.Select(Segments));
        var zw = frame.Rotate(new Vector3D(0, 0, 1));
        Point3D P3(Point q, double z) => frame.Transform(new Point3D(q.X, q.Y, z));
        Vector3D V3(Vector v) => frame.Rotate(new Vector3D(v.X, v.Y, 0));
        BHalfEdge E(LoopSeg s, double z) => s.Arc
            ? new BHalfEdge(P3(s.A, z), P3(s.B, z), true, P3(s.C, z), s.Ccw ? zw : -zw, Geo.Dist(s.A, s.C))
            : new BHalfEdge(P3(s.A, z), P3(s.B, z));
        var solid = new BrepSolid { Name = name };
        // дъно и горна стена
        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(new Point(), 0), -zw), MeanN = -zw, Loops = loops.Select(l => l.Select(s => E(s, 0)).ToList()).ToList() });
        solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(new Point(), h), zw), MeanN = zw, Loops = loops.Select(l => l.Select(s => E(s, h)).ToList()).ToList() });
        // стени: навън от материала е вдясно от посоката на контура (външният е обратно на часовника, отворите — по часовника)
        foreach (var l in loops)
            foreach (var s in l)
            {
                var loop = new List<BHalfEdge> { E(s, 0), new(P3(s.B, 0), P3(s.B, h)), E(s, h).Reversed(), new(P3(s.A, h), P3(s.A, 0)) };
                if (!s.Arc)
                {
                    var d = s.B - s.A;
                    var n = V3(new Vector(d.Y, -d.X)); n.Normalize();
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Plane, P3(s.A, 0), n), MeanN = n, Loops = { loop } });
                }
                else
                {
                    // средата на дъгата и допирателната там
                    var half = E(s, 0).At(0.5);
                    var c3 = P3(s.C, 0);
                    var rad = half - c3; rad.Normalize();
                    var tan = Vector3D.CrossProduct(s.Ccw ? zw : -zw, rad);
                    var right = Vector3D.CrossProduct(tan, zw);   // вдясно от посоката, в равнината
                    solid.Faces.Add(new BFace { S = new BSurf(BSurfKind.Cylinder, c3, zw, Geo.Dist(s.A, s.C)), MeanN = right, Loops = { loop } });
                }
            }
        solid.Orient();
        return solid;
    }

    static double DistToLoop(Point p, List<Point> l)
    {
        double best = double.MaxValue;
        for (int i = 0; i < l.Count; i++) best = Math.Min(best, Geo.DistToSegment(p, l[i], l[(i + 1) % l.Count]));
        return best;
    }

}

// ─────────────────────────── Запис (ISO 10303-21, AP214) ───────────────────────────

public static class StepWriter
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string R(double v)
    {
        if (Math.Abs(v) < 1e-12) v = 0;
        var s = v.ToString("0.0###########", Inv);
        return s;
    }

    /// <summary>Текст за STEP: апострофите се удвояват, не-ASCII — като \X2\hhhh\X0\.</summary>
    public static string Str(string s)
    {
        var sb = new StringBuilder("'");
        foreach (var ch in s)
        {
            if (ch == '\'') sb.Append("''");
            else if (ch == '\\') sb.Append("\\\\");
            else if (ch >= 32 && ch < 127) sb.Append(ch);
            else sb.Append($"\\X2\\{(int)ch:X4}\\X0\\");
        }
        return sb.Append('\'').ToString();
    }

    public static string Write(IList<BrepSolid> solids, string productName, string fileName, string app)
    {
        var data = new StringBuilder();
        int id = 0;
        int Add(string s) { id++; data.Append('#').Append(id).Append('=').Append(s).Append(";\n"); return id; }
        string Ref(int i) => "#" + i;
        string List(IEnumerable<int> l) => "(" + string.Join(",", l.Select(Ref)) + ")";

        int ctxApp = Add("APPLICATION_CONTEXT('core data for automotive mechanical design processes')");
        Add($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,{Ref(ctxApp)})");
        int pctx = Add($"PRODUCT_CONTEXT('',{Ref(ctxApp)},'mechanical')");
        int prod = Add($"PRODUCT({Str(productName)},{Str(productName)},'',({Ref(pctx)}))");
        Add($"PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,({Ref(prod)}))");
        int pdf = Add($"PRODUCT_DEFINITION_FORMATION('','',{Ref(prod)})");
        int pdctx = Add($"PRODUCT_DEFINITION_CONTEXT('part definition',{Ref(ctxApp)},'design')");
        int pd = Add($"PRODUCT_DEFINITION('design','',{Ref(pdf)},{Ref(pdctx)})");
        int pds = Add($"PRODUCT_DEFINITION_SHAPE('','',{Ref(pd)})");
        int lu = Add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))");
        int au = Add("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))");
        int su = Add("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())");
        int unc = Add($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-07),{Ref(lu)},'distance_accuracy_value','confusion accuracy')");
        int gctx = Add($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT(({Ref(unc)}))GLOBAL_UNIT_ASSIGNED_CONTEXT(({Ref(lu)},{Ref(au)},{Ref(su)}))REPRESENTATION_CONTEXT('Context #1','3D Context with UNIT and UNCERTAINTY'))");

        var pts = new Dictionary<string, int>();
        int Pt(Point3D p)
        {
            string k = $"{R(p.X)},{R(p.Y)},{R(p.Z)}";
            if (!pts.TryGetValue(k, out var i)) pts[k] = i = Add($"CARTESIAN_POINT('',({k}))");
            return i;
        }
        int Dir(Vector3D v) { v.Normalize(); return Add($"DIRECTION('',({R(v.X)},{R(v.Y)},{R(v.Z)}))"); }
        int Ax(Point3D o, Vector3D z, Vector3D? x = null)
        {
            z.Normalize();
            var xx = x ?? Frame3D.AnyPerpendicular(z);
            xx -= z * Vector3D.DotProduct(xx, z);
            if (xx.LengthSquared < 1e-18) xx = Frame3D.AnyPerpendicular(z);
            return Add($"AXIS2_PLACEMENT_3D('',{Ref(Pt(o))},{Ref(Dir(z))},{Ref(Dir(xx))})");
        }

        int origin = Ax(new Point3D(), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0));
        var breps = new List<int>();
        foreach (var s in solids)
        {
            var verts = new Dictionary<string, int>();
            string VK(Point3D p) => $"{Math.Round(p.X, 6) + 0.0},{Math.Round(p.Y, 6) + 0.0},{Math.Round(p.Z, 6) + 0.0}";
            int Vert(Point3D p)
            {
                var k = VK(p);
                if (!verts.TryGetValue(k, out var i)) verts[k] = i = Add($"VERTEX_POINT('',{Ref(Pt(p))})");
                return i;
            }
            string Key(BHalfEdge e)
            {
                string a = VK(e.A), b = VK(e.B), m = VK(e.At(0.5));
                return (string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a) + "|" + m;
            }
            // повърхнините — преди ръбовете, за да могат елипсите да имат 2D криви върху цилиндрите
            var surfs = new List<(int Id, Point3D O, Vector3D Z, Vector3D X)>();
            var onCyl = new Dictionary<string, List<int>>();
            for (int fi = 0; fi < s.Faces.Count; fi++)
            {
                var f = s.Faces[fi];
                var sz = f.S.Z; sz.Normalize();
                var sx = Frame3D.AnyPerpendicular(sz);
                if (f.S.Kind is BSurfKind.Cylinder or BSurfKind.Cone or BSurfKind.Torus)
                {
                    // шевът (u = 0) — откъм обратната страна на лицето, за да е лицето в едно парче от (0, 2π)
                    var smp = f.Loops[0].SelectMany(e => Enumerable.Range(0, 8).Select(i => e.At(i / 8.0))).ToList();
                    var cen = new Point3D(smp.Average(p => p.X), smp.Average(p => p.Y), smp.Average(p => p.Z));
                    var d = cen - f.S.O; d -= sz * Vector3D.DotProduct(d, sz);
                    if (d.Length > 1e-9) sx = -d;
                }
                sx -= sz * Vector3D.DotProduct(sx, sz); sx.Normalize();
                int ax = Ax(f.S.O, sz, sx);
                int sid = f.S.Kind switch
                {
                    BSurfKind.Plane => Add($"PLANE('',{Ref(ax)})"),
                    BSurfKind.Cylinder => Add($"CYLINDRICAL_SURFACE('',{Ref(ax)},{R(f.S.R)})"),
                    BSurfKind.Sphere => Add($"SPHERICAL_SURFACE('',{Ref(ax)},{R(f.S.R)})"),
                    BSurfKind.Torus => Add($"TOROIDAL_SURFACE('',{Ref(ax)},{R(f.S.R)},{R(f.S.R2)})"),
                    _ => Add($"CONICAL_SURFACE('',{Ref(ax)},{R(f.S.R)},{R(f.S.Semi)})"),
                };
                surfs.Add((sid, f.S.O, sz, sx));
                if (f.S.Kind == BSurfKind.Cylinder)
                    foreach (var e in f.Loops.SelectMany(l => l).Where(e => e.IsEllipse))
                    {
                        var k = Key(e);
                        if (!onCyl.TryGetValue(k, out var l)) onCyl[k] = l = new();
                        if (!l.Contains(fi)) l.Add(fi);
                    }
            }
            int ctx2 = 0;
            // 2D кривата (u, v) на дъга от елипса върху цилиндър: кубичен сплайн по параметъра на елипсата (OCCT иначе я приближава грубо)
            int Pcurve(BHalfEdge e, int fi)
            {
                if (ctx2 == 0) ctx2 = Add("(GEOMETRIC_REPRESENTATION_CONTEXT(2)PARAMETRIC_REPRESENTATION_CONTEXT()REPRESENTATION_CONTEXT('2D SPACE',''))");
                var (sid, o, z, x) = surfs[fi];
                var y = Vector3D.CrossProduct(z, x);
                var (ex, ey) = e.EBasis();
                double t0 = e.Param(e.A), sw = e.Sweep();
                if (t0 < 0) t0 += 2 * Math.PI;
                int n = Math.Max(8, (int)Math.Ceiling(sw / 0.02));
                double h = sw / n;
                var uv = new List<(double U, double V, double Du, double Dv)>();
                double prev = double.NaN;
                for (int i = 0; i <= n; i++)
                {
                    double t = t0 + h * i;
                    var p = e.C + ex * (e.R * Math.Cos(t)) + ey * (e.R2 * Math.Sin(t)) - o;
                    var dp = ex * (-e.R * Math.Sin(t)) + ey * (e.R2 * Math.Cos(t));
                    double qx = Vector3D.DotProduct(p, x), qy = Vector3D.DotProduct(p, y);
                    double u = Math.Atan2(qy, qx);
                    if (double.IsNaN(prev)) { if (u < 0) u += 2 * Math.PI; }
                    else u += 2 * Math.PI * Math.Round((prev - u) / (2 * Math.PI));
                    prev = u;
                    double dx = Vector3D.DotProduct(dp, x), dy = Vector3D.DotProduct(dp, y);
                    uv.Add((u, Vector3D.DotProduct(p, z), (qx * dy - qy * dx) / (qx * qx + qy * qy), Vector3D.DotProduct(dp, z)));
                }
                var cps = new List<int>();
                int P2(double u, double v) => Add($"CARTESIAN_POINT('',({R(u)},{R(v)}))");
                for (int i = 0; i < n; i++)
                {
                    var (u0, v0, du0, dv0) = uv[i];
                    var (u1, v1, du1, dv1) = uv[i + 1];
                    if (i == 0) cps.Add(P2(u0, v0));
                    cps.Add(P2(u0 + du0 * h / 3, v0 + dv0 * h / 3));
                    cps.Add(P2(u1 - du1 * h / 3, v1 - dv1 * h / 3));
                    cps.Add(P2(u1, v1));
                }
                var mults = Enumerable.Range(0, n + 1).Select(i => i == 0 || i == n ? "4" : "3");
                var knots = Enumerable.Range(0, n + 1).Select(i => R(t0 + h * i));
                int bs = Add($"B_SPLINE_CURVE_WITH_KNOTS('',3,{List(cps)},.UNSPECIFIED.,.F.,.F.,({string.Join(",", mults)}),({string.Join(",", knots)}),.UNSPECIFIED.)");
                int rep = Add($"DEFINITIONAL_REPRESENTATION('',({Ref(bs)}),{Ref(ctx2)})");
                return Add($"PCURVE('',{Ref(sid)},{Ref(rep)})");
            }
            // ръб: (връх1, връх2, средата) → EDGE_CURVE в посоката на първото използване
            var edges = new Dictionary<string, (int Id, string From)>();
            int Oriented(BHalfEdge e)
            {
                string a = VK(e.A);
                string key = Key(e);
                if (!edges.TryGetValue(key, out var ed))
                {
                    int curve;
                    if (e.IsEllipse)
                    {
                        curve = Add($"ELLIPSE('',{Ref(Ax(e.C, e.Ax, e.Major))},{R(e.R)},{R(e.R2)})");
                        if (onCyl.TryGetValue(key, out var fis))
                        {
                            var pcs = fis.Select(fi => Pcurve(e, fi)).ToList();
                            curve = Add($"SURFACE_CURVE('',{Ref(curve)},{List(pcs)},.CURVE_3D.)");
                        }
                    }
                    else if (e.Arc)
                    {
                        var x = e.A - e.C;
                        curve = Add($"CIRCLE('',{Ref(Ax(e.C, e.Ax, x))},{R(e.R)})");
                    }
                    else
                    {
                        var d = e.B - e.A;
                        int vec = Add($"VECTOR('',{Ref(Dir(d))},{R(d.Length)})");
                        curve = Add($"LINE('',{Ref(Pt(e.A))},{Ref(vec)})");
                    }
                    int ec = Add($"EDGE_CURVE('',{Ref(Vert(e.A))},{Ref(Vert(e.B))},{Ref(curve)},.T.)");
                    ed = (ec, a);
                    edges[key] = ed;
                }
                bool same = ed.From == a;
                return Add($"ORIENTED_EDGE('',*,*,{Ref(ed.Id)},{(same ? ".T." : ".F.")})");
            }
            var faces = new List<int>();
            for (int fi = 0; fi < s.Faces.Count; fi++)
            {
                var f = s.Faces[fi];
                var bounds = new List<int>();
                for (int li = 0; li < f.Loops.Count; li++)
                {
                    var oe = f.Loops[li].Select(Oriented).ToList();
                    int loop = Add($"EDGE_LOOP('',{List(oe)})");
                    bounds.Add(Add($"{(li == 0 ? "FACE_OUTER_BOUND" : "FACE_BOUND")}('',{Ref(loop)},.T.)"));
                }
                int surf = surfs[fi].Id;
                // посоката на лицето спрямо естествената нормала на повърхнината — в точка от лицето (или от външния контур)
                var probe = f.Probe ?? (f.Loops[0].FirstOrDefault(e => e.Arc) ?? f.Loops[0][0]).At(0.5);
                bool sense = Vector3D.DotProduct(f.S.Natural(probe), f.MeanN) > 0;
                faces.Add(Add($"ADVANCED_FACE('',{List(bounds)},{Ref(surf)},{(sense ? ".T." : ".F.")})"));
            }
            int shell = Add($"CLOSED_SHELL('',{List(faces)})");
            breps.Add(Add($"MANIFOLD_SOLID_BREP({Str(s.Name)},{Ref(shell)})"));
        }
        int rep = Add($"ADVANCED_BREP_SHAPE_REPRESENTATION('',{List(breps.Prepend(origin))},{Ref(gctx)})");
        Add($"SHAPE_DEFINITION_REPRESENTATION({Ref(pds)},{Ref(rep)})");

        var sb = new StringBuilder();
        sb.Append("ISO-10303-21;\nHEADER;\n");
        sb.Append("FILE_DESCRIPTION(('RadoCAD model'),'2;1');\n");
        sb.Append($"FILE_NAME({Str(fileName)},'{DateTime.Now:yyyy-MM-ddTHH:mm:ss}',(''),(''),{Str(app)},{Str(app)},'');\n");
        sb.Append("FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;\n");
        sb.Append(data);
        sb.Append("ENDSEC;\nEND-ISO-10303-21;\n");
        return sb.ToString();
    }
}

/// <summary>Износ на 3D телата като STEP AP214 с точни равнини, цилиндри и конуси (0.55).</summary>
public static class StepExport
{
    /// <summary>Точните тела и списък с телата, за които STEP не се поддържа (име и причина).</summary>
    public static (List<BrepSolid> Ok, List<(string Name, string Why)> Bad) Build(IEnumerable<Solid3D> solids)
    {
        var ok = new List<BrepSolid>();
        var bad = new List<(string, string)>();
        foreach (var s in solids)
        {
            try { ok.Add(StepModel.FromSolid(s)); }
            catch (StepUnsupportedException ex) { bad.Add((string.IsNullOrWhiteSpace(s.Name) ? s.Kind() : s.Name, ex.Message)); }
        }
        return (ok, bad);
    }

    /// <summary>Записва STEP; хвърля StepUnsupportedException, ако някое тяло не може да се опише точно.</summary>
    public static void Export(IEnumerable<Solid3D> solids, string path, string app = "RadoCAD")
    {
        var (ok, bad) = Build(solids);
        if (bad.Count > 0) throw new StepUnsupportedException(string.Join("\n", bad.Select(b => $"„{b.Name}“: {b.Why}")));
        if (ok.Count == 0) throw new StepUnsupportedException("Няма 3D тела.");
        string name = Path.GetFileNameWithoutExtension(path);
        File.WriteAllText(path, StepWriter.Write(ok, name, Path.GetFileName(path), app), new UTF8Encoding(false));
    }
}
