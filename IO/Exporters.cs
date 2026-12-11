using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.IO;

/// <summary>Настройки на DXF износа (диалогът при „Експорт DXF“).</summary>
public sealed class DxfExportOptions
{
    /// <summary>Текстът като контури на буквите (затворени полилинии) — за лазер, който не чете TEXT.</summary>
    [System.ComponentModel.DisplayName("Текст като линии (за лазер)")] public bool TextAsLines { get; set; }
    /// <summary>Контурите на слой за рязане; текст, оси, щриховки и осови маркери — на слой за гравиране.</summary>
    [System.ComponentModel.DisplayName("Раздели рязане/гравиране по слоеве")] public bool SplitCutEngrave { get; set; }
    /// <summary>Допиращи се отсечки и дъги (линии, дъги, отворени полилинии) се свързват в една полилиния.</summary>
    [System.ComponentModel.DisplayName("Свържи допиращи се линии и дъги в контури")] public bool JoinContours { get; set; } = true;
    public const string CutLayer = "REZANE";
    public const string EngraveLayer = "GRAVIRANE";
}

/// <summary>Какво е записано — за съобщението след износа.</summary>
public sealed class DxfExportReport
{
    public int ClosedPolylines, OpenPolylines, Circles, Lines, Arcs, Texts, TextOutlines, CutItems, EngraveItems;
    /// <summary>Текстове, останали TEXT, защото няма шрифт за контурите (напр. без WPF).</summary>
    public int TextFallback;

    public string Summary()
    {
        var p = new List<string>();
        if (ClosedPolylines > 0) p.Add($"затворени контури: {ClosedPolylines}");
        if (Circles > 0) p.Add($"окръжности: {Circles}");
        if (OpenPolylines > 0) p.Add($"отворени полилинии: {OpenPolylines}");
        if (Lines > 0) p.Add($"отсечки: {Lines}");
        if (Arcs > 0) p.Add($"дъги: {Arcs}");
        if (TextOutlines > 0) p.Add($"букви като линии: {TextOutlines} контура");
        if (Texts > 0) p.Add($"текстове: {Texts}");
        if (CutItems + EngraveItems > 0) p.Add($"рязане: {CutItems}, гравиране: {EngraveItems}");
        return string.Join(" · ", p);
    }
}

/// <summary>Експорт на 2D чертежа в DXF (R12, ASCII) — отваря се в AutoCAD, LibreCAD, FreeCAD, CypNest и др.
/// Мярка мм ($INSUNITS = 4).</summary>
public static class DxfExporter
{
    static readonly Dictionary<string, (string Name, int Aci, string Ltype)> LayerMap = new()
    {
        ["Контур"] = ("KONTUR", 7, "CONTINUOUS"),
        ["Тънки"] = ("TANKI", 5, "CONTINUOUS"),
        ["Оси"] = ("OSI", 1, "CENTER"),
        ["Скрити"] = ("SKRITI", 8, "HIDDEN"),
        ["Размери"] = ("RAZMERI", 3, "CONTINUOUS"),
    };

    static string Translit(string s)
    {
        const string cyr = "абвгдежзийклмнопрстуфхцчшщъьюя";
        string[] lat = { "a", "b", "v", "g", "d", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p", "r", "s", "t", "u", "f", "h", "ts", "ch", "sh", "sht", "a", "y", "yu", "ya" };
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant())
        {
            int i = cyr.IndexOf(ch);
            if (i >= 0) sb.Append(lat[i]);
            else if (char.IsLetterOrDigit(ch) && ch < 128) sb.Append(ch);
            else sb.Append('_');
        }
        return sb.ToString().ToUpperInvariant();
    }

    static readonly List<Layer> Defaults = Layer.Defaults();

    /// <summary>Цветът (ACI), с който се записва стандартен слой с цвета си по подразбиране.</summary>
    public static int? StdAci(string layerName) => LayerMap.TryGetValue(layerName, out var v) ? v.Aci : null;

    /// <summary>Име, цвят (ACI) и тип линия за DXF. Цветът по подразбиране на стандартните слоеве
    /// дава познатия ACI; променен цвят → най-близкият ACI.</summary>
    static (string Name, int Aci, string Ltype) Info(Layer l)
    {
        string lt = l.LineType == "center" ? "CENTER" : l.LineType == "dashed" ? "HIDDEN" : "CONTINUOUS";
        if (LayerMap.TryGetValue(l.Name, out var v))
        {
            var def = Defaults.FirstOrDefault(d => d.Name == l.Name);
            int aci = def != null && string.Equals(def.Color, l.Color, StringComparison.OrdinalIgnoreCase) ? v.Aci : Aci.Nearest(l.Color);
            return (v.Name, aci, lt);
        }
        return (Translit(l.Name), Aci.Nearest(l.Color), lt);
    }

    /// <summary>Не-ASCII символи като \U+XXXX (разбира се от AutoCAD).</summary>
    static string Enc(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s) sb.Append(ch < 128 ? ch.ToString() : $"\\U+{(int)ch:X4}");
        return sb.ToString();
    }

    /// <summary>Слой за рязане/гравиране или null = собственият слой на обекта.</summary>
    public static string? LaserLayer(Entity2D e) => e switch
    {
        _ when e.Layer == SheetMetal.BendLayer => null,   // линиите на огъване и надписите им: нито рязане, нито гравиране
        TextEntity or HatchEntity or CenterMarkEntity => DxfExportOptions.EngraveLayer,
        _ when e.Layer == "Оси" => DxfExportOptions.EngraveLayer,
        LineEntity or CircleEntity or ArcEntity or RectEntity or PolylineEntity when e.Layer == "Контур" => DxfExportOptions.CutLayer,
        _ => null,
    };

    /// <summary>Връх на полилиния: точка и „издутина“ (bulge) на отсечката към следващия връх.</summary>
    public readonly record struct PV(Point P, double Bulge);

    /// <summary>Отсечка (Bulge = 0) или дъга от A до B (bulge = tg(ъгъл/4), + = обратно на часовника).</summary>
    readonly record struct Seg(Point A, Point B, double Bulge)
    {
        public Seg Rev() => new(B, A, -Bulge);
    }

    static double BulgeOf(double sweepDeg) => Math.Tan(sweepDeg * Math.PI / 180 / 4);

    /// <summary>Свързва отсечки/дъги, чиито краища съвпадат (толеранс tol), във вериги.
    /// Затворена верига: последната точка съвпада с първата (тя не се повтаря).</summary>
    public static List<(List<PV> Pts, bool Closed)> Chain(IEnumerable<(Point A, Point B, double Bulge)> input, double tol = 1e-4)
    {
        var segs = input.Select(s => new Seg(s.A, s.B, s.Bulge)).Where(s => Geo.Dist(s.A, s.B) > 1e-9).ToList();
        var used = new bool[segs.Count];
        var grid = new Dictionary<(long, long), List<int>>();
        (long, long) Key(Point p) => ((long)Math.Floor(p.X / tol), (long)Math.Floor(p.Y / tol));
        void Put(Point p, int i)
        {
            var k = Key(p);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(i);
        }
        for (int i = 0; i < segs.Count; i++) { Put(segs[i].A, i); Put(segs[i].B, i); }
        int Find(Point p)
        {
            var (kx, ky) = Key(p);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (grid.TryGetValue((kx + dx, ky + dy), out var l))
                        foreach (var i in l)
                            if (!used[i] && (Geo.Dist(segs[i].A, p) <= tol || Geo.Dist(segs[i].B, p) <= tol)) return i;
            return -1;
        }

        var res = new List<(List<PV>, bool)>();
        for (int s = 0; s < segs.Count; s++)
        {
            if (used[s]) continue;
            used[s] = true;
            var chain = new LinkedList<Seg>();
            chain.AddLast(segs[s]);
            // напред
            while (Geo.Dist(chain.Last!.Value.B, chain.First!.Value.A) > tol)
            {
                int j = Find(chain.Last.Value.B);
                if (j < 0) break;
                used[j] = true;
                chain.AddLast(Geo.Dist(segs[j].A, chain.Last.Value.B) <= tol ? segs[j] : segs[j].Rev());
            }
            bool closed = chain.Count > 1 && Geo.Dist(chain.Last.Value.B, chain.First.Value.A) <= tol;
            // назад
            while (!closed)
            {
                int j = Find(chain.First!.Value.A);
                if (j < 0) break;
                used[j] = true;
                chain.AddFirst(Geo.Dist(segs[j].B, chain.First.Value.A) <= tol ? segs[j] : segs[j].Rev());
                closed = Geo.Dist(chain.Last!.Value.B, chain.First.Value.A) <= tol;
            }
            var pts = chain.Select(c => new PV(c.A, c.Bulge)).ToList();
            if (!closed) pts.Add(new PV(chain.Last!.Value.B, 0));
            res.Add((pts, closed));
        }
        return res;
    }

    /// <summary>Контурите на буквите в мм: p е долу вляво на базовата линия, h = височина на главните букви.
    /// Null, ако няма шрифт (TextMetrics.Outliner не е зададен).</summary>
    public static List<List<Point>>? TextOutlines(Point p, double h, double angleDeg, string s)
    {
        var f = TextMetrics.Outliner;
        if (f == null || string.IsNullOrWhiteSpace(s)) return null;
        List<List<Point>> em;
        try { em = f(s); } catch { return null; }
        double k = h * TextMetrics.EmPerHeight, a = angleDeg * Math.PI / 180, ca = Math.Cos(a), sa = Math.Sin(a);
        var res = new List<List<Point>>();
        foreach (var c in em)
        {
            var l = new List<Point>(c.Count);
            foreach (var q in c)
            {
                double x = q.X * k, y = q.Y * k;
                l.Add(new Point(p.X + x * ca - y * sa, p.Y + x * sa + y * ca));
            }
            if (l.Count > 1 && Geo.Dist(l[0], l[^1]) < 1e-9) l.RemoveAt(l.Count - 1);
            if (l.Count >= 3) res.Add(l);
        }
        return res;
    }

    public static DxfExportReport Export(CadDocument doc, string path, DxfExportOptions? opt = null)
    {
        opt ??= new DxfExportOptions { JoinContours = false };
        var rep = new DxfExportReport();
        var sb = new StringBuilder();
        void G(int code, object v) => sb.Append(code).Append('\n').Append(v is double d ? Geo.F(d) : v.ToString()).Append('\n');
        void GB(double bulge) => sb.Append("42\n").Append(bulge.ToString("0.##########", Geo.Inv)).Append('\n');

        G(0, "SECTION"); G(2, "HEADER");
        G(9, "$ACADVER"); G(1, "AC1009");
        G(9, "$INSUNITS"); G(70, 4);
        G(9, "$MEASUREMENT"); G(70, 1);
        G(0, "ENDSEC");

        G(0, "SECTION"); G(2, "TABLES");
        G(0, "TABLE"); G(2, "LTYPE"); G(70, 3);
        G(0, "LTYPE"); G(2, "CONTINUOUS"); G(70, 0); G(3, "Solid line"); G(72, 65); G(73, 0); G(40, 0.0);
        G(0, "LTYPE"); G(2, "HIDDEN"); G(70, 0); G(3, "Hidden __ __ __"); G(72, 65); G(73, 2); G(40, 9.0); G(49, 6.0); G(49, -3.0);
        G(0, "LTYPE"); G(2, "CENTER"); G(70, 0); G(3, "Center ____ _ ____"); G(72, 65); G(73, 4); G(40, 30.0); G(49, 20.0); G(49, -4.0); G(49, 2.0); G(49, -4.0);
        G(0, "ENDTAB");
        G(0, "TABLE"); G(2, "LAYER"); G(70, doc.Layers.Count + (opt.SplitCutEngrave ? 2 : 0));
        foreach (var l in doc.Layers)
        {
            var (n, aci, lt) = Info(l);
            G(0, "LAYER"); G(2, n); G(70, l.Locked ? 4 : 0); G(62, l.Visible ? aci : -aci); G(6, lt);
        }
        if (opt.SplitCutEngrave)
        {
            G(0, "LAYER"); G(2, DxfExportOptions.CutLayer); G(70, 0); G(62, 7); G(6, "CONTINUOUS");
            G(0, "LAYER"); G(2, DxfExportOptions.EngraveLayer); G(70, 0); G(62, 5); G(6, "CONTINUOUS");
        }
        G(0, "ENDTAB");
        G(0, "ENDSEC");

        G(0, "SECTION"); G(2, "ENTITIES");
        // отсечки и дъги за свързване — по слой, в реда на първата поява
        var toJoin = new Dictionary<string, List<(Point, Point, double)>>();
        var joinOrder = new List<string>();

        void Line(string ln, Point a, Point b)
        {
            G(0, "LINE"); G(8, ln); G(10, a.X); G(20, a.Y); G(30, 0.0); G(11, b.X); G(21, b.Y); G(31, 0.0);
            rep.Lines++;
        }
        void Circle(string ln, Point c, double r)
        {
            G(0, "CIRCLE"); G(8, ln); G(10, c.X); G(20, c.Y); G(30, 0.0); G(40, r);
            rep.Circles++;
        }
        void Arc(string ln, Point c, double r, double start, double sweep)
        {
            if (sweep >= 359.999) { Circle(ln, c, r); return; }
            G(0, "ARC"); G(8, ln); G(10, c.X); G(20, c.Y); G(30, 0.0); G(40, r);
            G(50, Geo.NormDeg(start)); G(51, Geo.NormDeg(start + sweep));
            rep.Arcs++;
        }
        void PolyB(string ln, IList<PV> pts, bool closed)
        {
            if (pts.Count < 2) return;
            G(0, "POLYLINE"); G(8, ln); G(66, 1); G(10, 0.0); G(20, 0.0); G(30, 0.0); G(70, closed ? 1 : 0);
            foreach (var q in pts)
            {
                G(0, "VERTEX"); G(8, ln); G(10, q.P.X); G(20, q.P.Y); G(30, 0.0);
                if (Math.Abs(q.Bulge) > 1e-12) GB(q.Bulge);
            }
            G(0, "SEQEND"); G(8, ln);
            if (closed) rep.ClosedPolylines++; else rep.OpenPolylines++;
        }
        void Poly(string ln, IList<Point> pts, bool closed) => PolyB(ln, pts.Select(p => new PV(p, 0)).ToList(), closed);
        void Join(string ln, Point a, Point b, double bulge)
        {
            if (!toJoin.TryGetValue(ln, out var l)) { toJoin[ln] = l = new(); joinOrder.Add(ln); }
            l.Add((a, b, bulge));
        }
        void Text(string ln, Point p, double h, double ang, string txt)
        {
            if (opt.TextAsLines)
            {
                var outl = TextOutlines(p, h, ang, txt);
                if (outl != null)
                {
                    foreach (var c in outl) { Poly(ln, c, true); rep.ClosedPolylines--; rep.TextOutlines++; }
                    return;
                }
                if (!string.IsNullOrWhiteSpace(txt)) rep.TextFallback++;
            }
            G(0, "TEXT"); G(8, ln); G(10, p.X); G(20, p.Y); G(30, 0.0); G(40, h); G(1, Enc(txt)); G(50, ang);
            rep.Texts++;
        }

        foreach (var e in doc.Entities.Leaves())
        {
            string ln = Info(doc.GetLayer(e.Layer)).Name;
            if (opt.SplitCutEngrave)
            {
                var lz = LaserLayer(e);
                if (lz != null)
                {
                    ln = lz;
                    if (lz == DxfExportOptions.CutLayer) rep.CutItems++; else rep.EngraveItems++;
                }
            }
            bool join = opt.JoinContours;

            switch (e)
            {
                case LineEntity l:
                    if (join) Join(ln, l.P1, l.P2, 0); else Line(ln, l.P1, l.P2);
                    break;
                case CircleEntity c: Circle(ln, c.Center, c.Radius); break;
                case ArcEntity a:
                    if (join && a.Sweep() < 359.999)
                        Join(ln, Geo.Polar(a.Center, a.Radius, a.StartAngle), Geo.Polar(a.Center, a.Radius, a.StartAngle + a.Sweep()), BulgeOf(a.Sweep()));
                    else Arc(ln, a.Center, a.Radius, a.StartAngle, a.Sweep());
                    break;
                case RectEntity r: Poly(ln, r.Corners(), true); break;
                case PolylineEntity p when p.Closed || !join: Poly(ln, p.Points, p.Closed); break;
                case PolylineEntity p:
                    for (int i = 0; i + 1 < p.Points.Count; i++) Join(ln, p.Points[i], p.Points[i + 1], 0);
                    break;
                case PrimEntity pe:
                    foreach (var pr in pe.Prims())
                    {
                        switch (pr)
                        {
                            case PLine pl: Line(ln, pl.A, pl.B); break;
                            case PArc pa: Arc(ln, pa.C, pa.R, pa.Start, pa.Sweep); break;
                            case PTri pt:
                                G(0, "SOLID"); G(8, ln);
                                G(10, pt.A.X); G(20, pt.A.Y); G(30, 0.0);
                                G(11, pt.B.X); G(21, pt.B.Y); G(31, 0.0);
                                G(12, pt.C.X); G(22, pt.C.Y); G(32, 0.0);
                                G(13, pt.C.X); G(23, pt.C.Y); G(33, 0.0);
                                break;
                            case PText ptx: Text(ln, ptx.P, ptx.H, ptx.Angle, ptx.S); break;
                            case PDisk pd: Circle(ln, pd.C, pd.R); break;
                        }
                    }
                    break;
                case TextEntity t: Text(ln, t.Position, t.Height, t.Angle, t.Text); break;
            }
        }

        foreach (var ln in joinOrder)
            foreach (var (pts, closed) in Chain(toJoin[ln]))
            {
                if (pts.Count == 2 && !closed)
                {
                    // единична отсечка/дъга остава LINE/ARC
                    var (a, b) = (pts[0].P, pts[1].P);
                    if (Math.Abs(pts[0].Bulge) < 1e-12) Line(ln, a, b);
                    else
                    {
                        var (c, r, st, sw) = BulgeArc(a, b, pts[0].Bulge);
                        Arc(ln, c, r, st, sw);
                    }
                }
                else PolyB(ln, pts, closed);
            }

        G(0, "ENDSEC");
        G(0, "EOF");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return rep;
    }

    /// <summary>Дъгата на „издутина“: център, радиус, начален ъгъл и обхват (обратно на часовника, °).</summary>
    public static (Point C, double R, double Start, double Sweep) BulgeArc(Point a, Point b, double bulge)
    {
        if (bulge < 0) { var (c2, r2, s2, w2) = BulgeArc(b, a, -bulge); return (c2, r2, s2, w2); }
        double th = 4 * Math.Atan(bulge), d = Geo.Dist(a, b);
        var u = Geo.Unit(b - a);
        var n = new Vector(-u.Y, u.X);
        var c = Geo.Mid(a, b) + n * (d * (1 - bulge * bulge) / (4 * bulge));
        double r = d * (1 + bulge * bulge) / (4 * bulge);
        return (c, r, Geo.AngleDeg(c, a), th * 180 / Math.PI);
    }
}

/// <summary>Експорт на 3D телата в STL (ASCII) — за 3D печат или други CAD програми.</summary>
public static class StlExporter
{
    public static void Export(IEnumerable<Solid3D> solids, string path)
    {
        var sb = new StringBuilder("solid RadoCAD\n");
        string F(double v) => v.ToString("0.######", Geo.Inv);
        foreach (var s in solids)
        {
            var mesh = s.BuildMesh();
            var tr = s.GetTransform();
            var idx = mesh.TriangleIndices;
            for (int i = 0; i + 2 < idx.Count; i += 3)
            {
                var a = tr.Transform(mesh.Positions[idx[i]]);
                var b = tr.Transform(mesh.Positions[idx[i + 1]]);
                var c = tr.Transform(mesh.Positions[idx[i + 2]]);
                var n = Vector3D.CrossProduct(b - a, c - a);
                if (n.Length < 1e-15) continue;
                n.Normalize();
                sb.Append($"  facet normal {F(n.X)} {F(n.Y)} {F(n.Z)}\n    outer loop\n");
                foreach (var p in new[] { a, b, c }) sb.Append($"      vertex {F(p.X)} {F(p.Y)} {F(p.Z)}\n");
                sb.Append("    endloop\n  endfacet\n");
            }
        }
        sb.Append("endsolid RadoCAD\n");
        File.WriteAllText(path, sb.ToString());
    }
}
