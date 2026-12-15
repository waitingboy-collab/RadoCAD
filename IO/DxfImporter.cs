using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.IO;

/// <summary>Цветове AutoCAD (ACI 1–255) ↔ #RRGGBB.</summary>
public static class Aci
{
    readonly record struct Rgb(byte R, byte G, byte B);

    static readonly Rgb[] Table = Build();

    static Rgb[] Build()
    {
        var t = new Rgb[256];
        t[0] = new(0, 0, 0);
        Rgb[] basic = { new(255, 0, 0), new(255, 255, 0), new(0, 255, 0), new(0, 255, 255), new(0, 0, 255), new(255, 0, 255), new(0x11, 0x18, 0x27), new(128, 128, 128), new(192, 192, 192) };
        for (int i = 1; i <= 9; i++) t[i] = basic[i - 1];
        double[] val = { 1.0, 0.8, 0.6, 0.5, 0.3 };
        for (int i = 10; i <= 249; i++)
        {
            double hue = (i / 10 - 1) * 15.0;
            int k = i % 10;
            double v = val[k / 2], sat = k % 2 == 0 ? 1.0 : 0.5;
            t[i] = Hsv(hue, sat, v);
        }
        byte[] grays = { 51, 91, 132, 173, 214, 255 };
        for (int i = 250; i <= 255; i++) t[i] = new(grays[i - 250], grays[i - 250], grays[i - 250]);
        return t;
    }

    static Rgb Hsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return new((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>„#RRGGBB“ или „#AARRGGBB“ (с или без #).</summary>
    static bool TryParseHex(string hex, out Rgb c)
    {
        c = default;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 8) h = h[2..];
        if (h.Length != 6 || !int.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        c = new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static string ToHex(int aci)
    {
        var c = Table[Math.Clamp(Math.Abs(aci), 1, 255)];
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    /// <summary>Най-близкият цвят ACI (тъмните цветове → 7 = черно/бяло).</summary>
    public static int Nearest(string hex)
    {
        if (!TryParseHex(hex, out var c)) return 7;
        if (0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 60) return 7;
        int best = 7; double bd = double.MaxValue;
        for (int i = 1; i <= 255; i++)
        {
            if (i == 7) continue;
            var t = Table[i];
            double d = Math.Pow(t.R - c.R, 2) * 0.3 + Math.Pow(t.G - c.G, 2) * 0.59 + Math.Pow(t.B - c.B, 2) * 0.11;
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }
}

public sealed class DxfImportResult
{
    public CadDocument Doc { get; } = new();
    public int Imported { get; set; }
    public Dictionary<string, int> Skipped { get; } = new();
    public int SkippedTotal => Skipped.Values.Sum();

    public string Summary()
    {
        var s = $"Внесени обекти: {Imported}, слоеве: {Doc.Layers.Count}.";
        if (SkippedTotal > 0)
            s += $"\nПропуснати (непознати) обекти: {SkippedTotal} — " + string.Join(", ", Skipped.OrderByDescending(k => k.Value).Select(k => $"{k.Key} ×{k.Value}"));
        return s;
    }
}

/// <summary>
/// Внос на DXF (ASCII, R12 … R2018): LINE, LWPOLYLINE, POLYLINE, CIRCLE, ARC, ELLIPSE, SOLID,
/// TEXT, MTEXT (само текста), HATCH (граници с отсечки, дъги, елипси, сплайни и издутини; стъпка по шарката),
/// SPLINE (NURBS или кубичен сплайн през точките — CurveSample), INSERT на блокове (разбити),
/// DIMENSION (разбит на линии и текст) и слоевете с цвета, типа и дебелината на линията.
/// </summary>
public static class DxfImporter
{
    sealed class Raw
    {
        public string Type = "";
        public readonly List<(int Code, string Val)> C = new();
        public string? S(int code) { foreach (var (c, v) in C) if (c == code) return v; return null; }
        public double D(int code, double def = 0) => S(code) is { } v && double.TryParse(v.Trim(), System.Globalization.NumberStyles.Float, Geo.Inv, out var d) ? d : def;
        public int I(int code, int def = 0) => S(code) is { } v && int.TryParse(v.Trim(), out var d) ? d : def;
        public string Layer => S(8)?.Trim() is { Length: > 0 } l ? l : "0";
    }

    sealed class Block { public Point Base; public List<Raw> Ents = new(); }

    /// <summary>Нашите имена на слоеве при експорт → обратно на кирилица.</summary>
    static readonly Dictionary<string, string> Back = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KONTUR"] = "Контур", ["TANKI"] = "Тънки", ["OSI"] = "Оси", ["SKRITI"] = "Скрити", ["RAZMERI"] = "Размери",
    };

    public static DxfImportResult Import(string path) => ImportText(Decode(File.ReadAllBytes(path)));

    /// <summary>UTF-8 (R2007+) или кодовата таблица от $DWGCODEPAGE (по-стари версии).</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length > 22 && Encoding.ASCII.GetString(bytes, 0, 18) == "AutoCAD Binary DXF")
            throw new InvalidDataException("Двоичен (binary) DXF не се поддържа — запишете файла като ASCII DXF.");
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var latin = Encoding.Latin1.GetString(bytes);
        int cp = 1252;
        var m = Regex.Match(latin, @"\$DWGCODEPAGE\s*\r?\n\s*3\s*\r?\n\s*ANSI_(\d+)");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var c)) cp = c;
        try { return Encoding.GetEncoding(cp).GetString(bytes); } catch { return latin; }
    }

    public static DxfImportResult ImportText(string text)
    {
        var res = new DxfImportResult();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var pairs = new List<(int, string)>(lines.Length / 2);
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (!int.TryParse(lines[i].Trim(), out int code)) throw new InvalidDataException($"Невалиден DXF (ред {i + 1}).");
            pairs.Add((code, lines[i + 1].TrimEnd()));
        }

        var layers = new List<Layer>();
        var blocks = new Dictionary<string, Block>(StringComparer.OrdinalIgnoreCase);
        var entities = new List<Raw>();

        int p = 0;
        while (p < pairs.Count)
        {
            if (pairs[p] is (0, "SECTION") && p + 1 < pairs.Count && pairs[p + 1].Item1 == 2)
            {
                string name = pairs[p + 1].Item2.Trim();
                p += 2;
                int end = p;
                while (end < pairs.Count && pairs[end] is not (0, "ENDSEC")) end++;
                var raws = Group(pairs, p, end);
                switch (name)
                {
                    case "TABLES": ReadLayers(raws, layers); break;
                    case "BLOCKS": ReadBlocks(raws, blocks); break;
                    case "ENTITIES": entities = raws; break;
                }
                p = end + 1;
            }
            else p++;
        }

        var doc = res.Doc;
        var defaults = Layer.Defaults();
        doc.Layers = layers.Count > 0 ? layers : defaults;
        Convert(entities, Matrix.Identity, null, blocks, res, 0, doc.Entities);

        // слоеве, които се ползват, но не са описани
        foreach (var e in doc.Entities.Leaves())
            if (doc.Layers.All(l => l.Name != e.Layer))
                doc.Layers.Add(new Layer { Name = e.Layer, Color = "#111827", Thickness = 1 });
        if (doc.Layers.Count == 0) doc.Layers = defaults;
        return res;
    }

    /// <summary>Раздробява двойките на обекти (от код 0 до следващия код 0).</summary>
    static List<Raw> Group(List<(int Code, string Val)> pairs, int from, int to)
    {
        var l = new List<Raw>();
        Raw? cur = null;
        for (int i = from; i < to; i++)
        {
            var (c, v) = pairs[i];
            if (c == 0) { cur = new Raw { Type = v.Trim() }; l.Add(cur); }
            else cur?.C.Add((c, v));
        }
        return l;
    }

    static void ReadLayers(List<Raw> raws, List<Layer> layers)
    {
        var defaults = Layer.Defaults();
        foreach (var r in raws.Where(x => x.Type == "LAYER"))
        {
            string name = r.S(2)?.Trim() ?? "";
            if (name.Length == 0) continue;
            name = DecodeText(name);
            if (Back.TryGetValue(name, out var bg)) name = bg;
            int aci = r.I(62, 7);
            string lt = (r.S(6) ?? "CONTINUOUS").Trim().ToUpperInvariant();
            int lw = r.I(370, -3);
            var def = defaults.FirstOrDefault(d => d.Name == name);
            var layer = new Layer
            {
                Name = name,
                Color = def != null && (DxfExporter.StdAci(name) == Math.Abs(aci) || Aci.Nearest(def.Color) == Math.Abs(aci)) ? def.Color : Aci.ToHex(aci),
                LineType = lt.Contains("CENTER") || lt.Contains("DASHDOT") || lt.Contains("CHAIN") ? "center"
                         : lt.Contains("HIDDEN") || lt.Contains("DASH") || lt.Contains("DOT") ? "dashed" : "solid",
                Thickness = lw > 0 ? Math.Clamp(lw / 25.0, 0.5, 6) : def?.Thickness ?? 1,
                Visible = aci >= 0 && (r.I(70) & 1) == 0,
                Locked = (r.I(70) & 4) != 0,
            };
            if (layers.All(l => l.Name != layer.Name)) layers.Add(layer);
        }
    }

    static void ReadBlocks(List<Raw> raws, Dictionary<string, Block> blocks)
    {
        Block? cur = null;
        foreach (var r in raws)
        {
            if (r.Type == "BLOCK")
            {
                cur = new Block { Base = new Point(r.D(10), r.D(20)) };
                var n = r.S(2)?.Trim();
                if (!string.IsNullOrEmpty(n)) blocks[n] = cur;
            }
            else if (r.Type == "ENDBLK") cur = null;
            else cur?.Ents.Add(r);
        }
    }

    // ───────────────────────── обекти ─────────────────────────

    static void Convert(List<Raw> raws, Matrix m, string? parentLayer, Dictionary<string, Block> blocks, DxfImportResult res, int depth, List<Entity2D> output)
    {
        for (int i = 0; i < raws.Count; i++)
        {
            var r = raws[i];
            if (r.I(67) == 1 && depth == 0) { Skip(res, "в листа (paper space)"); SkipSeq(raws, ref i); continue; }
            string layer = r.Layer == "0" && parentLayer != null ? parentLayer : r.Layer;
            if (Back.TryGetValue(layer, out var bl)) layer = bl;
            else layer = DecodeText(layer);
            var made = new List<Entity2D>();
            bool mirrored = r.D(230, 1) < 0;
            Point Pt(int cx, int cy) { var q = new Point(r.D(cx), r.D(cy)); return mirrored ? new Point(-q.X, q.Y) : q; }

            switch (r.Type)
            {
                case "LINE":
                    made.Add(new LineEntity { P1 = Pt(10, 20), P2 = Pt(11, 21) });
                    break;
                case "CIRCLE":
                    made.Add(new CircleEntity { Center = Pt(10, 20), Radius = r.D(40) });
                    break;
                case "ARC":
                {
                    double a0 = r.D(50), a1 = r.D(51);
                    if (mirrored) (a0, a1) = (180 - a1, 180 - a0);
                    made.Add(new ArcEntity { Center = Pt(10, 20), Radius = r.D(40), StartAngle = Geo.NormDeg(a0), EndAngle = Geo.NormDeg(a1) });
                    break;
                }
                case "LWPOLYLINE":
                {
                    var verts = new List<(Point P, double Bulge)>();
                    foreach (var (c, v) in r.C)
                    {
                        double d = double.TryParse(v.Trim(), System.Globalization.NumberStyles.Float, Geo.Inv, out var dd) ? dd : 0;
                        if (c == 10) verts.Add((new Point(mirrored ? -d : d, 0), 0));
                        else if (c == 20 && verts.Count > 0) verts[^1] = (new Point(verts[^1].P.X, d), verts[^1].Bulge);
                        else if (c == 42 && verts.Count > 0) verts[^1] = (verts[^1].P, mirrored ? -d : d);
                    }
                    AddPoly(made, verts, (r.I(70) & 1) != 0);
                    break;
                }
                case "POLYLINE":
                {
                    int flags = r.I(70);
                    var verts = new List<(Point P, double Bulge)>();
                    while (i + 1 < raws.Count && raws[i + 1].Type == "VERTEX")
                    {
                        i++;
                        var v = raws[i];
                        if ((v.I(70) & 16) != 0) continue; // контролна точка на сплайн
                        var q = new Point(v.D(10), v.D(20));
                        verts.Add((mirrored ? new Point(-q.X, q.Y) : q, mirrored ? -v.D(42) : v.D(42)));
                    }
                    if (i + 1 < raws.Count && raws[i + 1].Type == "SEQEND") i++;
                    if ((flags & (16 | 64)) != 0) { Skip(res, "POLYLINE (3D мрежа)"); break; }
                    AddPoly(made, verts, (flags & 1) != 0);
                    break;
                }
                case "ELLIPSE":
                {
                    var c = Pt(10, 20);
                    var maj = new Vector(r.D(11), r.D(21));
                    if (mirrored) maj.X = -maj.X;
                    double ratio = r.D(40, 1), t0 = r.D(41, 0), t1 = r.D(42, 2 * Math.PI);
                    if (mirrored) (t0, t1) = (-t1, -t0);
                    var minor = new Vector(-maj.Y, maj.X) * ratio;
                    if (t1 <= t0) t1 += 2 * Math.PI;
                    bool full = Math.Abs(t1 - t0 - 2 * Math.PI) < 1e-6;
                    int n = Math.Max(8, (int)Math.Ceiling((t1 - t0) / (2 * Math.PI) * 72));
                    var pts = new List<Point>();
                    for (int k = 0; k <= (full ? n - 1 : n); k++)
                    {
                        double t = t0 + (t1 - t0) * k / n;
                        pts.Add(c + maj * Math.Cos(t) + minor * Math.Sin(t));
                    }
                    made.Add(new PolylineEntity { Points = pts, Closed = full });
                    break;
                }
                case "SOLID":
                case "TRACE":
                {
                    var a = Pt(10, 20); var b = Pt(11, 21); var c3 = Pt(12, 22); var d4 = Pt(13, 23);
                    var pts = new List<Point> { a, b, d4, c3 };
                    if (Geo.Dist(c3, d4) < 1e-9) pts.RemoveAt(3);
                    made.Add(new PolylineEntity { Points = pts, Closed = true });
                    break;
                }
                case "SPLINE":
                {
                    // 0.77: истинската крива (NURBS по възлите и теглата), не начупената линия през контролните точки
                    var pts = SplinePoints(r);
                    if (pts.Count >= 2)
                    {
                        if (mirrored) pts = pts.Select(q => new Point(-q.X, q.Y)).ToList();
                        bool closed = (r.I(70) & 1) != 0 || pts.Count > 3 && Geo.Dist(pts[0], pts[^1]) < 1e-6;
                        if (closed && pts.Count > 2 && Geo.Dist(pts[0], pts[^1]) < 1e-6) pts.RemoveAt(pts.Count - 1);
                        made.Add(new PolylineEntity { Points = pts, Closed = closed && pts.Count >= 3 });
                    }
                    else Skip(res, "SPLINE (без точки)");
                    break;
                }
                case "HATCH":
                {
                    // 0.77: границите с дъги, елипси, сплайни и издутини; стъпката и ъгълът — от шарката
                    var h = ReadHatch(r);
                    if (h.Boundaries.Count > 0)
                    {
                        if (mirrored)
                            foreach (var b in h.Boundaries)
                                for (int k = 0; k < b.Count; k++) b[k] = new Point(-b[k].X, b[k].Y);
                        made.Add(new HatchEntity
                        {
                            Boundaries = h.Boundaries,
                            Angle = Geo.NormDeg(mirrored ? 180 - h.Angle : h.Angle),
                            Step = h.Step,
                        });
                    }
                    else Skip(res, "HATCH (без поддържана граница)");
                    break;
                }
                case "TEXT":
                {
                    string s = DecodeText(r.S(1) ?? "");
                    if (s.Length == 0) break;
                    double h = r.D(40, 2.5), ang = r.D(50);
                    int ha = r.I(72), va = r.I(73);
                    var pos = (ha != 0 || va != 0) && r.S(11) != null ? Pt(11, 21) : Pt(10, 20);
                    double w = TextMetrics.Width(s, h);
                    double dx = ha switch { 1 or 4 => -w / 2, 2 => -w, _ => 0 }, dy = va switch { 2 => -h / 2, 3 => -h, _ => 0 };
                    if (ha == 3 || ha == 5) dx = 0; // подравнен/вместен — приблизително от началото
                    var rot = Matrix.Identity; rot.Rotate(ang);
                    pos += rot.Transform(new Vector(dx, dy));
                    made.Add(new TextEntity { Position = pos, Text = s, Height = h, Angle = ang });
                    break;
                }
                case "MTEXT":
                    made.AddRange(MText(r, Pt(10, 20)));
                    break;
                case "INSERT":
                case "DIMENSION":
                {
                    string bname = r.S(2)?.Trim() ?? "";
                    bool isDim = r.Type == "DIMENSION";
                    if (!blocks.TryGetValue(bname, out var blk) || depth > 16)
                    {
                        Skip(res, isDim ? "DIMENSION (без блок)" : "INSERT (няма блок)");
                        SkipSeq(raws, ref i);
                        break;
                    }
                    Matrix bm;
                    int cols = 1, rows = 1; double cs = 0, rs = 0;
                    if (isDim) bm = m; // блокът на размера е в световни координати
                    else
                    {
                        bm = Matrix.Identity;
                        bm.Translate(-blk.Base.X, -blk.Base.Y);
                        bm.Scale(r.D(41, 1), r.D(42, 1));
                        bm.Rotate(r.D(50));
                        bm.Translate(r.D(10), r.D(20));          // в координатите на обекта (OCS)
                        if (mirrored) bm = bm * Mirror();         // OCS с ос −Z → огледало по X
                        bm = bm * m;
                        cols = Math.Max(1, r.I(70, 1)); rows = Math.Max(1, r.I(71, 1)); cs = r.D(44); rs = r.D(45);
                    }
                    for (int ri = 0; ri < rows; ri++)
                        for (int ci = 0; ci < cols; ci++)
                        {
                            var cm = bm;
                            if (ri > 0 || ci > 0)
                            {
                                var rot = Matrix.Identity; rot.Rotate(r.D(50));
                                var off = rot.Transform(new Vector(ci * cs, ri * rs));
                                if (mirrored) off.X = -off.X;
                                off = m.Transform(off);
                                cm.Translate(off.X, off.Y);
                            }
                            var sub = new List<Entity2D>();
                            Convert(blk.Ents, cm, layer, blocks, res, depth + 1, sub);
                            foreach (var e in sub) output.Add(e);
                        }
                    SkipSeq(raws, ref i);
                    break;
                }
                case "ATTRIB":
                case "SEQEND":
                case "VERTEX":
                case "ATTDEF":
                    break;
                default:
                    Skip(res, r.Type);
                    break;
            }

            foreach (var e in made)
            {
                e.Layer = layer;
                var t = m.IsIdentity ? e : Edit2D.Transformed(e, m);
                t.Layer = layer;
                output.Add(ToRectIfPossible(t));
                if (depth == 0) res.Imported++;
            }
            if (depth > 0) res.Imported += made.Count;
        }
    }

    static Matrix Mirror() { var m = Matrix.Identity; m.Scale(-1, 1); return m; }

    /// <summary>След INSERT с атрибути идват ATTRIB … SEQEND — прескачаме ги.</summary>
    static void SkipSeq(List<Raw> raws, ref int i)
    {
        if (i + 1 < raws.Count && raws[i + 1].Type == "ATTRIB")
        {
            while (i + 1 < raws.Count && raws[i + 1].Type == "ATTRIB") i++;
            if (i + 1 < raws.Count && raws[i + 1].Type == "SEQEND") i++;
        }
    }

    static void Skip(DxfImportResult res, string type) => res.Skipped[type] = res.Skipped.TryGetValue(type, out var n) ? n + 1 : 1;

    /// <summary>Затворена полилиния с 4 върха, успоредни на осите → правоъгълник.</summary>
    static Entity2D ToRectIfPossible(Entity2D e)
    {
        if (e is PolylineEntity { Closed: true, Points.Count: 4 } p)
        {
            var q = p.Points;
            bool a = Same(q[0].Y, q[1].Y) && Same(q[1].X, q[2].X) && Same(q[2].Y, q[3].Y) && Same(q[3].X, q[0].X);
            bool b = Same(q[0].X, q[1].X) && Same(q[1].Y, q[2].Y) && Same(q[2].X, q[3].X) && Same(q[3].Y, q[0].Y);
            if ((a || b) && Geo.Dist(q[0], q[2]) > 1e-9 && Math.Abs(q[0].X - q[2].X) > 1e-9 && Math.Abs(q[0].Y - q[2].Y) > 1e-9)
                return new RectEntity { P1 = q[0], P2 = q[2], Layer = p.Layer };
        }
        return e;
    }

    static bool Same(double a, double b) => Math.Abs(a - b) < 1e-7;

    // ───────────────────────── SPLINE ─────────────────────────

    static double Num(string v) => double.TryParse(v.Trim(), System.Globalization.NumberStyles.Float, Geo.Inv, out var d) ? d : 0;

    /// <summary>
    /// SPLINE (в координатите на обекта): контролни точки 10/20 с възли 40, тегла 41 и степен 71 → NURBS;
    /// само точки през кривата 11/21 (с допирателни 12/22 и 13/23) → кубичен сплайн през тях.
    /// </summary>
    static List<Point> SplinePoints(Raw r)
    {
        var ctrl = new List<Point>(); var fit = new List<Point>(); var knots = new List<double>(); var weights = new List<double>();
        Vector? t0 = null, t1 = null;
        foreach (var (c, v) in r.C)
            switch (c)
            {
                case 10: ctrl.Add(new Point(Num(v), 0)); break;
                case 20 when ctrl.Count > 0: ctrl[^1] = new Point(ctrl[^1].X, Num(v)); break;
                case 11: fit.Add(new Point(Num(v), 0)); break;
                case 21 when fit.Count > 0: fit[^1] = new Point(fit[^1].X, Num(v)); break;
                case 12: t0 = new Vector(Num(v), 0); break;
                case 22 when t0 != null: t0 = new Vector(t0.Value.X, Num(v)); break;
                case 13: t1 = new Vector(Num(v), 0); break;
                case 23 when t1 != null: t1 = new Vector(t1.Value.X, Num(v)); break;
                case 40: knots.Add(Num(v)); break;
                case 41: weights.Add(Num(v)); break;
            }
        bool closed = (r.I(70) & 1) != 0;
        if (ctrl.Count >= 2) return CurveSample.Nurbs(r.I(71, 3), knots, ctrl, weights.Count > 0 ? weights : null);
        if (fit.Count >= 2) return CurveSample.Interpolate(fit, t0, t1, closed);
        return new();
    }

    // ───────────────────────── HATCH ─────────────────────────

    /// <summary>Ръб на граница: точките му и възможните посоки (при дъга по часовника — няколко тълкувания).</summary>
    sealed class Edge { public List<List<Point>> Options = new(); public List<Point> Pts => Options[0]; }

    /// <summary>
    /// HATCH: пътищата на границата (полилиния с издутини или ръбове: отсечка, дъга, елиптична дъга, сплайн),
    /// ъгълът и разстоянието между линиите от първата линия на шарката (53, 45/46); плътно запълване → гъсти линии.
    /// </summary>
    static (List<List<Point>> Boundaries, double Angle, double Step) ReadHatch(Raw r)
    {
        var C = r.C;
        int i = 0;
        bool Is(int code) => i < C.Count && C[i].Code == code;
        double D(int code, double def = 0) { if (Is(code)) return Num(C[i++].Val); return def; }
        int I(int code, int def = 0) { if (Is(code)) return (int)Math.Round(Num(C[i++].Val)); return def; }
        Point P(int cx, int cy) { double x = D(cx); double y = D(cy); return new Point(x, y); }

        var boundaries = new List<List<Point>>();
        while (i < C.Count && C[i].Code != 91) i++;
        int paths;
        if (i < C.Count) paths = I(91);
        else
        {
            // без броя на пътищата (91) — от първия 92 нататък
            i = C.FindIndex(c => c.Code == 92);
            if (i < 0) return (boundaries, 45, 3);
            paths = C.Count(c => c.Code == 92);
        }
        for (int pi = 0; pi < paths; pi++)
        {
            while (i < C.Count && C[i].Code != 92 && C[i].Code is not (75 or 76 or 52 or 53 or 98)) i++;
            if (!Is(92)) break;
            int flags = I(92);
            List<Point> loop;
            if ((flags & 2) != 0)
            {
                bool bulges = I(72) != 0;
                I(73);
                int n = I(93);
                var v = new List<(Point P, double B)>();
                for (int k = 0; k < n && i < C.Count; k++)
                {
                    var q = P(10, 20);
                    double b = bulges ? D(42) : 0;
                    v.Add((q, b));
                }
                if (v.Count > 1 && Geo.Dist(v[0].P, v[^1].P) < 1e-9) v.RemoveAt(v.Count - 1);
                loop = new List<Point>();
                for (int k = 0; k < v.Count; k++)
                {
                    if (k == 0) loop.Add(v[0].P);
                    loop.AddRange(CurveSample.Bulge(v[k].P, v[(k + 1) % v.Count].P, v[k].B));
                }
            }
            else
            {
                int n = I(93);
                var edges = new List<Edge>();
                for (int k = 0; k < n && Is(72); k++)
                {
                    int type = I(72);
                    var e = new Edge();
                    switch (type)
                    {
                        case 1:
                        {
                            var a = P(10, 20); var b = P(11, 21);
                            e.Options.Add(new() { a, b });
                            break;
                        }
                        case 2:
                        {
                            var c = P(10, 20); double rad = D(40), s = D(50), en = D(51); bool ccw = I(73, 1) != 0;
                            ArcOptions(e, s, en, ccw, (a0, sw) => CurveSample.Arc(c, rad, a0, sw));
                            break;
                        }
                        case 3:
                        {
                            var c = P(10, 20); var maj = (Vector)P(11, 21); double ratio = D(40, 1), s = D(50), en = D(51); bool ccw = I(73, 1) != 0;
                            // 50/51 са ъгли (не параметри): параметър t = atan2(sin a / k, cos a), както в ezdxf
                            double Par(double a) => Math.Atan2(Math.Sin(a) / ratio, Math.Cos(a));
                            ArcOptions(e, s, en, ccw, (a0, sw) =>
                            {
                                double p0 = Par(a0), d;
                                if (Math.Abs(sw) >= 2 * Math.PI - 1e-9) d = Math.Sign(sw) * 2 * Math.PI;
                                else
                                {
                                    d = Par(a0 + sw) - p0;
                                    while (sw > 0 && d <= 0) d += 2 * Math.PI;
                                    while (sw < 0 && d >= 0) d -= 2 * Math.PI;
                                }
                                return CurveSample.Ellipse(c, maj, ratio, p0, d);
                            });
                            break;
                        }
                        case 4:
                        {
                            int deg = I(94, 3); bool rational = I(73) != 0; I(74);
                            int nk = I(95), nc = I(96);
                            var knots = new List<double>();
                            for (int j = 0; j < nk && Is(40); j++) knots.Add(D(40));
                            var ctrl = new List<Point>(); var w = new List<double>();
                            for (int j = 0; j < nc && Is(10); j++) { ctrl.Add(P(10, 20)); if (Is(42)) w.Add(D(42)); }
                            var fit = new List<Point>();
                            Vector? t0 = null, t1 = null;
                            // точки през кривата (от R2010): 97 и после 11/21 — иначе 97 е броят на свързаните обекти на пътя
                            if (Is(97) && i + 1 < C.Count && C[i + 1].Code is 11 or 12 or 97)
                            {
                                int nf = I(97);
                                for (int j = 0; j < nf && Is(11); j++) fit.Add(P(11, 21));
                                if (Is(12)) t0 = (Vector)P(12, 22);
                                if (Is(13)) t1 = (Vector)P(13, 23);
                            }
                            var pts = ctrl.Count >= 2 ? CurveSample.Nurbs(deg, knots, ctrl, rational && w.Count == ctrl.Count ? w : null)
                                    : CurveSample.Interpolate(fit, t0, t1);
                            if (pts.Count >= 2) e.Options.Add(pts);
                            break;
                        }
                        default:
                            i++;
                            break;
                    }
                    if (e.Options.Count > 0) edges.Add(e);
                }
                loop = Chain(edges);
            }
            var clean = CleanBoundary(loop);
            if (clean.Count >= 3) boundaries.Add(clean);
        }

        // шарката
        bool solid = r.I(70) == 1 || string.Equals(r.S(2)?.Trim(), "SOLID", StringComparison.OrdinalIgnoreCase);
        double angle = 45, step = 3;
        while (i < C.Count && C[i].Code != 53 && C[i].Code != 98) i++;
        if (!solid && Is(53))
        {
            angle = D(53);
            D(43); D(44);
            double ox = D(45), oy = D(46);
            double ar = angle * Math.PI / 180;
            double sp = Math.Abs(-Math.Sin(ar) * ox + Math.Cos(ar) * oy);
            if (sp < 1e-6) sp = Math.Sqrt(ox * ox + oy * oy);
            if (sp > 1e-6) step = sp;
        }
        else if (solid)
        {
            // плътно запълване: гъсти линии (1/40 от по-малкия размер, поне 0.5 мм)
            var all = boundaries.SelectMany(b => b).ToList();
            if (all.Count > 0)
            {
                double w = all.Max(q => q.X) - all.Min(q => q.X), h = all.Max(q => q.Y) - all.Min(q => q.Y);
                step = Math.Max(0.5, Math.Min(w, h) / 40);
            }
        }
        return (boundaries, angle, step);
    }

    /// <summary>
    /// Дъга по/обратно на часовника. Обратно — точно по ъглите. По часовника AutoCAD пази ъглите като 360 − ъгъл;
    /// някои програми — направо. Пазим и двете тълкувания (и допълващата дъга), а Chain избира свързаното.
    /// </summary>
    static void ArcOptions(Edge e, double s, double en, bool ccw, Func<double, double, List<Point>> make)
    {
        static double Sweep(double a, double b) { double d = Geo.NormDeg(b - a); return d < 1e-9 ? 360 : d; }
        double R(double deg) => deg * Math.PI / 180;
        if (ccw) { e.Options.Add(make(R(s), R(Sweep(s, en)))); return; }
        double s2 = 360 - s, e2 = 360 - en;
        e.Options.Add(make(R(s2), -R(Sweep(e2, s2))));   // AutoCAD: по часовника от 360 − s до 360 − e
        e.Options.Add(make(R(s), -R(Sweep(en, s))));     // ъглите направо, по часовника от s до e
        e.Options.Add(make(R(s), R(Sweep(s, en))));      // ъглите направо, обратно на часовника
    }

    /// <summary>Свързва ръбовете в затворен контур: за всеки ръб — тълкуването и посоката, чийто край е най-близо.</summary>
    static List<Point> Chain(List<Edge> edges)
    {
        if (edges.Count == 0) return new();
        // нееднозначните ръбове: тълкуването, чиито краища са най-близо до краищата на съседите
        IEnumerable<Point> Ends(Edge e) => e.Options.Count == 1 ? new[] { e.Pts[0], e.Pts[^1] } : e.Options.SelectMany(o => new[] { o[0], o[^1] });
        for (int k = 0; k < edges.Count; k++)
        {
            var e = edges[k];
            if (e.Options.Count < 2) continue;
            var prev = Ends(edges[(k - 1 + edges.Count) % edges.Count]).ToList();
            var next = Ends(edges[(k + 1) % edges.Count]).ToList();
            double Score(List<Point> o)
            {
                double a = prev.Min(q => Math.Min(Geo.Dist(q, o[0]), Geo.Dist(q, o[^1])));
                double b = next.Min(q => Math.Min(Geo.Dist(q, o[0]), Geo.Dist(q, o[^1])));
                return a + b;
            }
            var scores = e.Options.Select(Score).ToList();
            double min = scores.Min();
            var best = e.Options[scores.FindIndex(s => s <= min + 1e-6)];   // при равенство — първото (тълкуването на AutoCAD)
            e.Options = new() { best };
        }
        var res = new List<Point>(edges[0].Pts);
        if (edges.Count > 1)
        {
            var n = edges[1].Pts;
            double dHead = Math.Min(Geo.Dist(res[0], n[0]), Geo.Dist(res[0], n[^1]));
            double dTail = Math.Min(Geo.Dist(res[^1], n[0]), Geo.Dist(res[^1], n[^1]));
            if (dHead < dTail) res.Reverse();
        }
        for (int k = 1; k < edges.Count; k++)
        {
            var pts = edges[k].Pts;
            if (Geo.Dist(res[^1], pts[^1]) < Geo.Dist(res[^1], pts[0])) pts = Enumerable.Reverse(pts).ToList();
            res.AddRange(Geo.Dist(res[^1], pts[0]) < 1e-6 ? pts.Skip(1) : pts);
        }
        return res;
    }

    static List<Point> CleanBoundary(List<Point> pts)
    {
        var res = new List<Point>();
        foreach (var p in pts)
            if (res.Count == 0 || Geo.Dist(res[^1], p) > 1e-7)
                res.Add(p);
        if (res.Count >= 2 && Geo.Dist(res[0], res[^1]) < 1e-7)
            res.RemoveAt(res.Count - 1);
        return res;
    }

    /// <summary>Полилиния с „издутини“ (bulge): дъгите се записват като поредица от точки.</summary>
    static void AddPoly(List<Entity2D> made, List<(Point P, double Bulge)> v, bool closed)
    {
        if (v.Count < 2) return;
        // без флаг „затворена“, но последният връх съвпада с първия: на практика е затворен контур
        if (!closed && v.Count >= 4 && Geo.Dist(v[0].P, v[^1].P) < 1e-6)
        {
            v = v.Take(v.Count - 1).ToList();
            closed = true;
        }
        var pts = new List<Point>();
        int segs = closed ? v.Count : v.Count - 1;
        for (int i = 0; i < segs; i++)
        {
            var (a, bulge) = v[i];
            var b = v[(i + 1) % v.Count].P;
            pts.Add(a);
            if (Math.Abs(bulge) < 1e-9 || Geo.Dist(a, b) < 1e-12) continue;
            double th = 4 * Math.Atan(bulge), d = Geo.Dist(a, b);
            var u = (b - a) / d;
            var n = new Vector(-u.Y, u.X);
            var c = Geo.Mid(a, b) + n * (d * (1 - bulge * bulge) / (4 * bulge));
            double r = Geo.Dist(c, a), a0 = Math.Atan2(a.Y - c.Y, a.X - c.X);
            int k = Math.Max(2, (int)Math.Ceiling(Math.Abs(th) / (Math.PI / 36)));
            for (int j = 1; j < k; j++)
            {
                double t = a0 + th * j / k;
                pts.Add(new Point(c.X + r * Math.Cos(t), c.Y + r * Math.Sin(t)));
            }
        }
        if (!closed) pts.Add(v[^1].P);
        made.Add(new PolylineEntity { Points = pts, Closed = closed && pts.Count >= 3 });
    }

    static IEnumerable<Entity2D> MText(Raw r, Point ins)
    {
        var sb = new StringBuilder();
        foreach (var (c, v) in r.C) if (c == 3) sb.Append(v);
        sb.Append(r.S(1) ?? "");
        var lines = CleanMText(sb.ToString()).Split('\n').Select(s => s.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) yield break;
        double h = r.D(40, 2.5);
        double ang = r.S(50) != null ? r.D(50) * 180 / Math.PI : 0;
        if (r.S(11) != null) ang = Math.Atan2(r.D(21), r.D(11)) * 180 / Math.PI;
        int att = r.I(71, 1);
        double lead = h * 1.667, total = h + lead * (lines.Count - 1);
        double firstBase = att switch { <= 3 => -h, <= 6 => total / 2 - h, _ => total - h };
        var rot = Matrix.Identity; rot.Rotate(ang);
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Length == 0) continue;
            double w = TextMetrics.Width(lines[i], h);
            double dx = ((att - 1) % 3) switch { 1 => -w / 2, 2 => -w, _ => 0 };
            var pos = ins + rot.Transform(new Vector(dx, firstBase - i * lead));
            yield return new TextEntity { Position = pos, Text = lines[i], Height = h, Angle = ang };
        }
    }

    /// <summary>Махa форматирането на MTEXT (\P = нов ред, {\fArial;...}, \H, \C и др.).</summary>
    public static string CleanMText(string s)
    {
        s = s.Replace("\\P", "\n").Replace("\\p", "\n");
        s = Regex.Replace(s, @"\\S([^;]*)\^([^;]*);", "$1/$2");
        s = Regex.Replace(s, @"\\S([^;]*)[#/]([^;]*);", "$1/$2");
        s = Regex.Replace(s, @"\\[ACcFfHhQqTtWwp][^;]*;", "");
        s = Regex.Replace(s, @"\\[LlOoKkN]", "");
        s = s.Replace("\\~", " ").Replace("{", "").Replace("}", "").Replace("\\\\", "\\");
        return DecodeText(s);
    }

    /// <summary>\U+XXXX и кодовете %%c (Ø), %%d (°), %%p (±).</summary>
    public static string DecodeText(string s)
    {
        s = Regex.Replace(s, @"\\U\+([0-9A-Fa-f]{4})", m => ((char)System.Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        s = Regex.Replace(s, "%%[cC]", "Ø");
        s = Regex.Replace(s, "%%[dD]", "°");
        s = Regex.Replace(s, "%%[pP]", "±");
        s = Regex.Replace(s, "%%[uUoOkK]", "");
        s = s.Replace("%%%", "%");
        return s;
    }
}
