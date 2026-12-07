using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.IO;

/// <summary>Експорт на 2D чертежа в DXF (R12, ASCII) — отваря се в AutoCAD, LibreCAD, FreeCAD и др.</summary>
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

    public static void Export(CadDocument doc, string path)
    {
        var sb = new StringBuilder();
        void G(int code, object v) => sb.Append(code).Append('\n').Append(v is double d ? Geo.F(d) : v.ToString()).Append('\n');

        G(0, "SECTION"); G(2, "HEADER");
        G(9, "$ACADVER"); G(1, "AC1009");
        G(9, "$INSUNITS"); G(70, 4);
        G(0, "ENDSEC");

        G(0, "SECTION"); G(2, "TABLES");
        G(0, "TABLE"); G(2, "LTYPE"); G(70, 3);
        G(0, "LTYPE"); G(2, "CONTINUOUS"); G(70, 0); G(3, "Solid line"); G(72, 65); G(73, 0); G(40, 0.0);
        G(0, "LTYPE"); G(2, "HIDDEN"); G(70, 0); G(3, "Hidden __ __ __"); G(72, 65); G(73, 2); G(40, 9.0); G(49, 6.0); G(49, -3.0);
        G(0, "LTYPE"); G(2, "CENTER"); G(70, 0); G(3, "Center ____ _ ____"); G(72, 65); G(73, 4); G(40, 30.0); G(49, 20.0); G(49, -4.0); G(49, 2.0); G(49, -4.0);
        G(0, "ENDTAB");
        G(0, "TABLE"); G(2, "LAYER"); G(70, doc.Layers.Count);
        foreach (var l in doc.Layers)
        {
            var (n, aci, lt) = Info(l);
            G(0, "LAYER"); G(2, n); G(70, l.Locked ? 4 : 0); G(62, l.Visible ? aci : -aci); G(6, lt);
        }
        G(0, "ENDTAB");
        G(0, "ENDSEC");

        G(0, "SECTION"); G(2, "ENTITIES");
        foreach (var e in doc.Entities.Leaves())
        {
            string ln = Info(doc.GetLayer(e.Layer)).Name;
            void Line(Point a, Point b)
            {
                G(0, "LINE"); G(8, ln); G(10, a.X); G(20, a.Y); G(30, 0.0); G(11, b.X); G(21, b.Y); G(31, 0.0);
            }
            void Poly(IList<Point> pts, bool closed)
            {
                if (pts.Count < 2) return;
                G(0, "POLYLINE"); G(8, ln); G(66, 1); G(10, 0.0); G(20, 0.0); G(30, 0.0); G(70, closed ? 1 : 0);
                foreach (var q in pts) { G(0, "VERTEX"); G(8, ln); G(10, q.X); G(20, q.Y); G(30, 0.0); }
                G(0, "SEQEND"); G(8, ln);
            }
            void Text(Point p, double h, double ang, string txt, bool centered)
            {
                G(0, "TEXT"); G(8, ln); G(10, p.X); G(20, p.Y); G(30, 0.0); G(40, h); G(1, Enc(txt)); G(50, ang);
                if (centered) { G(72, 1); G(11, p.X); G(21, p.Y); G(31, 0.0); }
            }

            switch (e)
            {
                case LineEntity l: Line(l.P1, l.P2); break;
                case CircleEntity c:
                    G(0, "CIRCLE"); G(8, ln); G(10, c.Center.X); G(20, c.Center.Y); G(30, 0.0); G(40, c.Radius);
                    break;
                case ArcEntity a:
                    G(0, "ARC"); G(8, ln); G(10, a.Center.X); G(20, a.Center.Y); G(30, 0.0); G(40, a.Radius);
                    G(50, Geo.NormDeg(a.StartAngle)); G(51, Geo.NormDeg(a.EndAngle));
                    break;
                case RectEntity r: Poly(r.Corners(), true); break;
                case PolylineEntity p: Poly(p.Points, p.Closed); break;
                case PrimEntity pe:
                    foreach (var pr in pe.Prims())
                    {
                        switch (pr)
                        {
                            case PLine pl: Line(pl.A, pl.B); break;
                            case PArc pa when pa.Sweep >= 359.999:
                                G(0, "CIRCLE"); G(8, ln); G(10, pa.C.X); G(20, pa.C.Y); G(30, 0.0); G(40, pa.R);
                                break;
                            case PArc pa:
                                G(0, "ARC"); G(8, ln); G(10, pa.C.X); G(20, pa.C.Y); G(30, 0.0); G(40, pa.R);
                                G(50, Geo.NormDeg(pa.Start)); G(51, Geo.NormDeg(pa.Start + pa.Sweep));
                                break;
                            case PTri pt:
                                G(0, "SOLID"); G(8, ln);
                                G(10, pt.A.X); G(20, pt.A.Y); G(30, 0.0);
                                G(11, pt.B.X); G(21, pt.B.Y); G(31, 0.0);
                                G(12, pt.C.X); G(22, pt.C.Y); G(32, 0.0);
                                G(13, pt.C.X); G(23, pt.C.Y); G(33, 0.0);
                                break;
                            case PText ptx: Text(ptx.P, ptx.H, ptx.Angle, ptx.S, false); break;
                            case PDisk pd:
                                G(0, "CIRCLE"); G(8, ln); G(10, pd.C.X); G(20, pd.C.Y); G(30, 0.0); G(40, pd.R);
                                break;
                        }
                    }
                    break;
                case TextEntity t: Text(t.Position, t.Height, t.Angle, t.Text, false); break;
            }
        }
        G(0, "ENDSEC");
        G(0, "EOF");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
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
