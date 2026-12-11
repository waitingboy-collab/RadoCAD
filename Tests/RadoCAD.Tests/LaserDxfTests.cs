using System.Text;
using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>DXF за лазер (0.53): затворени контури, слоеве рязане/гравиране, текст като линии;
/// разпознаване на чужд файл при „Отвори“.</summary>
public class LaserDxfTests
{
    readonly string Dir = T.TempDir();

    /// <summary>Обектите в секция ENTITIES: вид, слой, флаг 70 (за POLYLINE), брой върхове и bulge-ове.</summary>
    sealed record Ent(string Type, string Layer, int Flag70, int Vertices, int Bulges);

    static List<Ent> Entities(string path)
    {
        var lines = File.ReadAllLines(path);
        var pairs = new List<(int, string)>();
        for (int i = 0; i + 1 < lines.Length; i += 2) pairs.Add((int.Parse(lines[i].Trim()), lines[i + 1].Trim()));
        int s = pairs.FindIndex(p => p == (2, "ENTITIES"));
        var res = new List<Ent>();
        string? type = null, layer = ""; int flag = 0, verts = 0, bulges = 0;
        void Flush() { if (type != null) res.Add(new Ent(type, layer!, flag, verts, bulges)); type = null; }
        for (int i = s + 1; i < pairs.Count; i++)
        {
            var (c, v) = pairs[i];
            if (c == 0)
            {
                if (v == "VERTEX") { verts++; continue; }
                if (v == "SEQEND") { continue; }
                Flush();
                if (v == "ENDSEC") break;
                type = v; layer = ""; flag = 0; verts = 0; bulges = 0;
            }
            else if (type != null)
            {
                if (c == 8 && layer == "") layer = v;
                else if (c == 70 && type == "POLYLINE") flag = int.Parse(v);
                else if (c == 42) bulges++;
            }
        }
        return res;
    }

    static string Layers(string path)
    {
        var txt = File.ReadAllText(path);
        int a = txt.IndexOf("\nLAYER\n", StringComparison.Ordinal), b = txt.IndexOf("ENDTAB", a, StringComparison.Ordinal);
        return txt[a..b];
    }

    static List<Entity2D> Square(double x, double y, double s, string layer = "Контур") => new()
    {
        // нарочно разбъркани и с обърнати посоки
        new LineEntity { P1 = new(x + s, y), P2 = new(x + s, y + s), Layer = layer },
        new LineEntity { P1 = new(x, y), P2 = new(x + s, y), Layer = layer },
        new LineEntity { P1 = new(x, y), P2 = new(x, y + s), Layer = layer },
        new LineEntity { P1 = new(x, y + s), P2 = new(x + s, y + s), Layer = layer },
    };

    [Fact]
    public void Loose_lines_are_joined_into_one_closed_polyline()
    {
        var d = new CadDocument();
        d.Entities.AddRange(Square(0, 0, 50));
        var path = Path.Combine(Dir, "sq.dxf");
        var rep = DxfExporter.Export(d, path, new DxfExportOptions());
        var ents = Entities(path);
        Assert.Single(ents);
        Assert.Equal("POLYLINE", ents[0].Type);
        Assert.Equal(1, ents[0].Flag70);
        Assert.Equal(4, ents[0].Vertices);
        Assert.Equal(1, rep.ClosedPolylines);
        var back = DxfImporter.Import(path).Doc.Entities;
        Assert.Single(back);
        Assert.True(back[0].Outline() != null, "внесеният контур е затворен");
        Assert.Contains("$INSUNITS\n70\n4", File.ReadAllText(path));
    }

    [Fact]
    public void Without_join_lines_stay_lines_like_before()
    {
        var d = new CadDocument();
        d.Entities.AddRange(Square(0, 0, 50));
        var path = Path.Combine(Dir, "sq0.dxf");
        DxfExporter.Export(d, path);
        Assert.Equal(4, Entities(path).Count(e => e.Type == "LINE"));
    }

    [Fact]
    public void Rect_closed_polyline_and_circle_keep_their_form()
    {
        var d = new CadDocument();
        d.Entities.Add(new RectEntity { P1 = new(0, 0), P2 = new(100, 60) });
        d.Entities.Add(new PolylineEntity { Points = new() { new(0, 0), new(10, 5), new(20, 0) }, Closed = true });
        d.Entities.Add(new CircleEntity { Center = new(50, 30), Radius = 8 });
        var path = Path.Combine(Dir, "forms.dxf");
        DxfExporter.Export(d, path, new DxfExportOptions());
        var ents = Entities(path);
        Assert.Equal(2, ents.Count(e => e.Type == "POLYLINE" && e.Flag70 == 1));
        Assert.Single(ents, e => e.Type == "CIRCLE");
        Assert.DoesNotContain(ents, e => e.Type == "LINE");
    }

    [Fact]
    public void Slot_from_lines_and_arcs_becomes_closed_polyline_with_bulges()
    {
        // жлеб 40×10: две отсечки и две полуокръжности R5
        var d = new CadDocument();
        d.Entities.Add(new LineEntity { P1 = new(0, 0), P2 = new(40, 0) });
        d.Entities.Add(new ArcEntity { Center = new(40, 5), Radius = 5, StartAngle = 270, EndAngle = 90 });
        d.Entities.Add(new LineEntity { P1 = new(0, 10), P2 = new(40, 10) });   // обратна посока
        d.Entities.Add(new ArcEntity { Center = new(0, 5), Radius = 5, StartAngle = 90, EndAngle = 270 });
        var path = Path.Combine(Dir, "slot.dxf");
        DxfExporter.Export(d, path, new DxfExportOptions());
        var ents = Entities(path);
        Assert.Single(ents);
        Assert.Equal(1, ents[0].Flag70);
        Assert.Equal(4, ents[0].Vertices);
        Assert.Equal(2, ents[0].Bulges);
        // внесено обратно: затворен контур с площ ≈ 40·10 + π·5²
        var back = DxfImporter.Import(path).Doc.Entities.Single();
        var o = back.Outline()!;
        Assert.InRange(Math.Abs(Geo.SignedArea(o)), 400 + Math.PI * 25 - 1.5, 400 + Math.PI * 25 + 0.1);
        Assert.True(o.All(p => p.X >= -5.01 && p.X <= 45.01 && p.Y >= -0.01 && p.Y <= 10.01), "дъгите са навън, не навътре");
    }

    [Fact]
    public void Single_arc_stays_arc_and_open_chain_stays_open()
    {
        var d = new CadDocument();
        d.Entities.Add(new ArcEntity { Center = new(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 });
        d.Entities.Add(new LineEntity { P1 = new(100, 0), P2 = new(110, 0) });
        d.Entities.Add(new LineEntity { P1 = new(110, 0), P2 = new(110, 10) });
        var path = Path.Combine(Dir, "open.dxf");
        DxfExporter.Export(d, path, new DxfExportOptions());
        var ents = Entities(path);
        Assert.Single(ents, e => e.Type == "ARC");
        Assert.Single(ents, e => e.Type == "POLYLINE" && e.Flag70 == 0 && e.Vertices == 3);
    }

    [Fact]
    public void Chain_handles_reversed_segments()
    {
        var segs = new List<(Point, Point, double)>
        {
            (new(0, 0), new(10, 0), 0), (new(10, 10), new(10, 0), 0), (new(10, 10), new(0, 10), 0), (new(0, 0), new(0, 10), 0),
        };
        var ch = DxfExporter.Chain(segs);
        Assert.Single(ch);
        Assert.True(ch[0].Closed);
        Assert.Equal(4, ch[0].Pts.Count);
    }

    [Fact]
    public void Bulge_arc_round_trip()
    {
        var (c, r, st, sw) = DxfExporter.BulgeArc(new(10, 0), new(0, 10), Math.Tan(Math.PI / 8));
        Assert.True(T.Near(c, new(0, 0), 1e-9));
        Assert.True(T.Eq(r, 10, 1e-9));
        Assert.True(T.Eq(st, 0, 1e-9) && T.Eq(sw, 90, 1e-9));
    }

    [Fact]
    public void Split_puts_contours_on_cut_and_text_axes_hatch_on_engrave()
    {
        var d = new CadDocument();
        d.Entities.Add(new RectEntity { P1 = new(0, 0), P2 = new(100, 60) });
        d.Entities.Add(new CircleEntity { Center = new(20, 20), Radius = 5 });
        d.Entities.Add(new LineEntity { P1 = new(-5, 20), P2 = new(45, 20), Layer = "Оси" });
        d.Entities.Add(new TextEntity { Position = new(50, 30), Text = "ПЛАНКА 1", Height = 5 });
        d.Entities.Add(new HatchEntity { Boundaries = new() { new() { new(60, 5), new(90, 5), new(90, 25), new(60, 25) } }, Step = 4 });
        d.Entities.Add(new CenterMarkEntity { Center = new(20, 20), Radius = 5 });
        d.Entities.Add(new DimensionEntity { P1 = new(0, 0), P2 = new(100, 0), Offset = -10 });
        var path = Path.Combine(Dir, "laser.dxf");
        var rep = DxfExporter.Export(d, path, new DxfExportOptions { SplitCutEngrave = true });
        var ents = Entities(path);
        Assert.Contains(DxfExportOptions.CutLayer, Layers(path));
        Assert.Contains(DxfExportOptions.EngraveLayer, Layers(path));
        Assert.Contains(ents, e => e.Type == "POLYLINE" && e.Flag70 == 1 && e.Layer == DxfExportOptions.CutLayer);
        Assert.Contains(ents, e => e.Type == "CIRCLE" && e.Layer == DxfExportOptions.CutLayer);
        Assert.Contains(ents, e => e.Type == "TEXT" && e.Layer == DxfExportOptions.EngraveLayer);
        Assert.Contains(ents, e => e.Type == "LINE" && e.Layer == DxfExportOptions.EngraveLayer);
        Assert.DoesNotContain(ents, e => e.Layer == "OSI" || e.Layer == "TANKI");
        // размерът остава на своя слой — не се реже и не се гравира
        Assert.Contains(ents, e => e.Layer == "RAZMERI");
        Assert.Equal(2, rep.CutItems);
        Assert.Equal(4, rep.EngraveItems);
        // вносът разпознава слоевете
        var back = DxfImporter.Import(path).Doc;
        Assert.Contains(back.Layers, l => l.Name == DxfExportOptions.CutLayer);
        Assert.Contains(back.Layers, l => l.Name == DxfExportOptions.EngraveLayer);
    }

    [Fact]
    public void Without_split_layers_are_unchanged()
    {
        var d = new CadDocument();
        d.Entities.Add(new RectEntity { P1 = new(0, 0), P2 = new(100, 60) });
        d.Entities.Add(new TextEntity { Position = new(50, 30), Text = "A", Height = 5 });
        var path = Path.Combine(Dir, "nosplit.dxf");
        DxfExporter.Export(d, path, new DxfExportOptions());
        Assert.DoesNotContain(DxfExportOptions.CutLayer, File.ReadAllText(path));
        Assert.Contains(Entities(path), e => e.Type == "POLYLINE" && e.Layer == "KONTUR");
    }

    // Тестовете с TextMetrics.Outliner са в един клас — xUnit не пуска паралелно тестове от един клас.
    [Fact]
    public void Text_as_lines_writes_glyph_outlines_as_closed_polylines()
    {
        var saved = TextMetrics.Outliner;
        try
        {
            // „шрифт“: всяка буква е квадрат 0.5×0.7 em с квадратна дупка
            TextMetrics.Outliner = s =>
            {
                var res = new List<List<Point>>();
                for (int i = 0; i < s.Length; i++)
                {
                    if (s[i] == ' ') continue;
                    double x = i * 0.6;
                    res.Add(new() { new(x, 0), new(x + 0.5, 0), new(x + 0.5, 0.7), new(x, 0.7), new(x, 0) });
                    res.Add(new() { new(x + 0.1, 0.1), new(x + 0.1, 0.6), new(x + 0.4, 0.6), new(x + 0.4, 0.1) });
                }
                return res;
            };
            var d = new CadDocument();
            d.Entities.Add(new TextEntity { Position = new(10, 20), Text = "AB C", Height = 10 });
            d.Entities.Add(new DimensionEntity { P1 = new(0, 0), P2 = new(100, 0), Offset = -10 });
            var path = Path.Combine(Dir, "txt.dxf");
            var rep = DxfExporter.Export(d, path, new DxfExportOptions { TextAsLines = true, SplitCutEngrave = true });
            var ents = Entities(path);
            Assert.DoesNotContain(ents, e => e.Type == "TEXT");
            Assert.True(rep.TextOutlines > 6, $"{rep.TextOutlines}");   // 3 букви от текста + цифрите на размера
            Assert.True(ents.Count(e => e.Type == "POLYLINE" && e.Flag70 == 1 && e.Layer == DxfExportOptions.EngraveLayer) == 6);
            Assert.Equal(0, rep.TextFallback);

            // мащаб и завъртане: h = 10 → em = 13; ъгъл 90°
            var o = DxfExporter.TextOutlines(new(0, 0), 10, 90, "A")!;
            Assert.Equal(2, o.Count);
            Assert.Equal(4, o[0].Count);   // повтореният край е махнат
            Assert.True(T.Near(o[0][1], new(0, 0.5 * 13), 1e-9), $"{o[0][1]}");
            Assert.True(T.Near(o[0][2], new(-0.7 * 13, 0.5 * 13), 1e-9), $"{o[0][2]}");

            // без шрифт → остава TEXT и се отчита
            TextMetrics.Outliner = null;
            var p2 = Path.Combine(Dir, "txt2.dxf");
            var rep2 = DxfExporter.Export(d, p2, new DxfExportOptions { TextAsLines = true });
            Assert.Contains(Entities(p2), e => e.Type == "TEXT");
            Assert.True(rep2.TextFallback > 0);
        }
        finally { TextMetrics.Outliner = saved; }
    }

#if WPF
    [Fact]
    public void Wpf_glyph_outlines_are_real_letters()
    {
        Assert.NotNull(TextMetrics.Outliner);
        var o = DxfExporter.TextOutlines(new(0, 0), 10, 0, "O1")!;
        Assert.NotNull(o);
        Assert.True(o.Count >= 3, $"O = 2 контура, 1 = 1 контур; получени {o.Count}");
        var all = o.SelectMany(c => c).ToList();
        var b = Geo.BoundsOf(all);
        Assert.InRange(b.Height, 9, 11.5);   // височината на главна буква/цифра ≈ h
        Assert.InRange(b.Y, -0.5, 0.5);   // долният край (minY) е върху базовата линия
    }
    [Fact]
    public void Wpf_plate_with_text_for_laser()
    {
        var s = new PlateSpec { Width = 200, Height = 120, HoleDiameter = 12, HolesX = 3, HolesY = 2, CenterHoleDiameter = 30 };
        Assert.Null(Plate.Validate(s, out var holes));
        var d = new CadDocument();
        d.Entities.AddRange(Plate.To2D(s, holes, true));
        d.Entities.Add(new TextEntity { Position = new(60, 10), Text = "RadoCAD Планка №1", Height = 6 });
        var path = Environment.GetEnvironmentVariable("RADOCAD_LASER_DXF") ?? Path.Combine(Dir, "plate-laser.dxf");
        var rep = DxfExporter.Export(d, path, new DxfExportOptions { TextAsLines = true, SplitCutEngrave = true });
        var ents = Entities(path);
        Assert.DoesNotContain(ents, e => e.Type == "TEXT" && e.Layer == DxfExportOptions.EngraveLayer);
        Assert.Contains(ents, e => e.Type == "POLYLINE" && e.Flag70 == 1 && e.Layer == DxfExportOptions.EngraveLayer);
        Assert.DoesNotContain(ents, e => e.Layer == DxfExportOptions.CutLayer && e.Type is "LINE" or "ARC");
        Assert.Equal(0, rep.TextFallback);
        // вносът дава затворени контури за всичко на слоя за рязане
        var back = DxfImporter.Import(path).Doc.Entities.Where(e => e.Layer == DxfExportOptions.CutLayer).ToList();
        Assert.All(back, e => Assert.NotNull(e.Outline()));
    }
#endif

    // ─────────── „Отвори“: чужд файл ───────────

    [Fact]
    public void Sniffer_recognises_dxf_dwg_solidworks_step_and_rcad()
    {
        var dxf = Encoding.ASCII.GetBytes("  0\r\nSECTION\r\n  2\r\nHEADER\r\n");
        Assert.Equal(FileKind.Dxf, FileSniffer.Detect(dxf, "x.rcad"));
        Assert.Equal(FileKind.Dwg, FileSniffer.Detect(Encoding.ASCII.GetBytes("AC1032\0\0\0\0"), "a.rcad"));
        Assert.Equal(FileKind.SolidWorks, FileSniffer.Detect(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }, "a.sldprt"));
        Assert.Equal(FileKind.SolidWorks, FileSniffer.Detect(new byte[] { 1, 2, 3, 4, 5 }, "a.SLDPRT"));
        Assert.Equal(FileKind.Step, FileSniffer.Detect(Encoding.ASCII.GetBytes("ISO-10303-21;\nHEADER;"), "a.step"));
        Assert.Equal(FileKind.Rcad, FileSniffer.Detect(Encoding.UTF8.GetBytes("﻿{ \"Version\": 1 }"), "a.rcad"));
        Assert.Equal(FileKind.Dxf, FileSniffer.Detect(new byte[] { 1, 2, 3 }, "чертеж.DXF"));
        Assert.Equal(FileKind.Empty, FileSniffer.Detect(Array.Empty<byte>(), "a.rcad"));
    }

    [Fact]
    public void TryOpen_gives_bulgarian_message_instead_of_json_error()
    {
        var d = new CadDocument();
        d.Entities.Add(new CircleEntity { Center = new(1, 2), Radius = 3 });
        var ok = FileSniffer.TryOpen(Encoding.UTF8.GetBytes(d.ToJson()), "a.rcad");
        Assert.True(ok.Ok);
        Assert.Single(ok.Doc!.Entities);

        var dxfPath = Path.Combine(Dir, "plate.dxf");
        DxfExporter.Export(d, dxfPath);
        var r = FileSniffer.TryOpen(File.ReadAllBytes(dxfPath), dxfPath);
        Assert.False(r.Ok);
        Assert.True(r.OfferDxfImport);
        Assert.StartsWith(FileSniffer.NotRcad, r.Message);

        var dwg = FileSniffer.TryOpen(Encoding.ASCII.GetBytes("AC1018 binary"), "a.dwg");
        Assert.False(dwg.Ok); Assert.False(dwg.OfferDxfImport);
        Assert.Contains("DWG", dwg.Message);

        var other = FileSniffer.TryOpen(Encoding.UTF8.GetBytes("{\"name\": \"package\", \"deps\": []}"), "package.json");
        Assert.False(other.Ok);
        Assert.StartsWith(FileSniffer.NotRcad, other.Message);

        var broken = d.ToJson();
        var cut = FileSniffer.TryOpen(Encoding.UTF8.GetBytes(broken[..(broken.Length / 2)]), "a.rcad");
        Assert.False(cut.Ok);
        Assert.Contains("повреден", cut.Message);
        Assert.DoesNotContain("JsonReaderException", cut.Message);

        var junk = FileSniffer.TryOpen(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 }, "photo.png");
        Assert.False(junk.Ok);
        Assert.Equal(FileSniffer.NotRcad, junk.Message);
    }

    [Fact]
    public void Old_example_files_still_open()
    {
        foreach (var f in Directory.GetFiles(T.RepoRoot(), "*.rcad"))
        {
            var r = FileSniffer.TryOpen(File.ReadAllBytes(f), f);
            Assert.True(r.Ok, $"{Path.GetFileName(f)}: {r.Message}");
        }
    }
}
