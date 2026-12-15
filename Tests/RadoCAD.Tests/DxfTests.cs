using System.Text;
using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>DXF експорт и внос: запис → прочитане → същите обекти; ръчно написани R12 и R2018.</summary>
public class DxfTests
{
    static bool Near(Point a, Point b, double t = 1e-6) => T.Near(a, b, t);
    static bool Eq(double a, double b, double t = 1e-6) => T.Eq(a, b, t);
    static void Check(bool ok, string name, string extra = "") => Assert.True(ok, $"{name} {extra}");
    readonly string Dir = T.TempDir();

    [Fact]
    public void Export_then_import_gives_the_same_entities()
    {
    {
        var d = new CadDocument();
        d.Entities.Add(new LineEntity { P1 = new(0, 0), P2 = new(100, 0) });
        d.Entities.Add(new CircleEntity { Center = new(50, 50), Radius = 20 });
        d.Entities.Add(new ArcEntity { Center = new(0, 0), Radius = 30, StartAngle = 10, EndAngle = 120, Layer = "Тънки" });
        d.Entities.Add(new RectEntity { P1 = new(10, 10), P2 = new(60, 40) });
        d.Entities.Add(new PolylineEntity { Points = new() { new(0, 0), new(10, 5), new(20, 0), new(30, 7) }, Layer = "Оси" });
        d.Entities.Add(new PolylineEntity { Points = new() { new(0, 0), new(10, 5), new(20, 0) }, Closed = true, Layer = "Скрити" });
        d.Entities.Add(new TextEntity { Position = new(5, 70), Text = "Вал Ø20 ±0.1", Height = 5, Layer = "Размери" });
        d.Entities.Add(StdParts.Bolt(StdParts.Sizes.First(s => s.Name == "M10"), 40, false, StdParts.View.Side));
        d.Layers.Add(new Layer { Name = "Мой слой", Color = "#7C3AED", LineType = "dashed", Locked = true });
        d.Entities.Add(new LineEntity { P1 = new(0, 100), P2 = new(10, 100), Layer = "Мой слой" });
        var path = Path.Combine(Dir, "rt.dxf");
        DxfExporter.Export(d, path);
        var txt = File.ReadAllText(path);
        Check(txt.Contains("POLYLINE") && txt.Contains("VERTEX") && txt.Contains("SEQEND"), "DXF експорт: полилинии като POLYLINE/VERTEX/SEQEND");
        Check(!txt.Contains("\n0\nGROUP\n"), "DXF експорт: групата е разгъната");
        var r = DxfImporter.Import(path);
        var ents = r.Doc.Entities;
        int boltLeaves = new Entity2D[] { d.Entities[7] }.Leaves().Count();
        Check(r.SkippedTotal == 0, "DXF внос (собствен файл): няма пропуснати", r.Summary());
        Check(ents.Count == 8 + boltLeaves, "DXF внос: брой обекти", $"{ents.Count} (очаквани {8 + boltLeaves})");
        Check(ents.OfType<CircleEntity>().Any(c => Near(c.Center, new(50, 50)) && Eq(c.Radius, 20)), "DXF внос: окръжност");
        Check(ents.OfType<ArcEntity>().Any(a => Eq(a.Radius, 30) && Eq(a.StartAngle, 10) && Eq(a.EndAngle, 120) && a.Layer == "Тънки"), "DXF внос: дъга + слой Тънки");
        Check(ents.OfType<RectEntity>().Any(x => Near(x.P1, new(10, 10)) && Near(x.P2, new(60, 40))), "DXF внос: правоъгълник → RectEntity");
        Check(ents.OfType<PolylineEntity>().Any(p => !p.Closed && p.Points.Count == 4 && p.Layer == "Оси"), "DXF внос: отворена полилиния (Оси)");
        Check(ents.OfType<PolylineEntity>().Any(p => p.Closed && p.Points.Count == 3 && p.Layer == "Скрити"), "DXF внос: затворена полилиния (Скрити)");
        Check(ents.OfType<TextEntity>().Any(t => t.Text == "Вал Ø20 ±0.1" && Near(t.Position, new(5, 70)) && Eq(t.Height, 5)), "DXF внос: текст с кирилица и Ø ±");
        var kon = r.Doc.Layers.FirstOrDefault(l => l.Name == "Контур");
        Check(kon != null && kon.Color == "#111827", "DXF внос: слой KONTUR → „Контур“ със същия цвят", kon?.Color ?? "");
        var osi = r.Doc.Layers.FirstOrDefault(l => l.Name == "Оси");
        Check(osi != null && osi.LineType == "center" && osi.Color == "#DC2626", "DXF внос: слой Оси осова, червен", osi?.Color ?? "");
        var my = r.Doc.Layers.FirstOrDefault(l => l.Name == "MOY_SLOY");
        Check(my != null && my.LineType == "dashed" && my.Locked && my.Color != "#111827", "DXF внос: свой слой (транслитериран), прекъснат, заключен", my == null ? string.Join(",", r.Doc.Layers.Select(l => l.Name)) : my.Color);
        // втори кръг: внесеното → експорт → внос дава същото
        var p2 = Path.Combine(Dir, "rt2.dxf");
        DxfExporter.Export(r.Doc, p2);
        var r2 = DxfImporter.Import(p2);
        Check(r2.Doc.Entities.Count == ents.Count && r2.Doc.Layers.Count == r.Doc.Layers.Count, "DXF: запис → внос → запис → внос дава същите обекти");
    }
    }

    [Fact]
    public void Import_R12_cp1251_blocks_and_polylines()
    {
    {
        var sb = new StringBuilder();
        void G(int c, string v) => sb.Append(c).Append("\r\n").Append(v).Append("\r\n");
        G(0, "SECTION"); G(2, "HEADER"); G(9, "$ACADVER"); G(1, "AC1009"); G(9, "$DWGCODEPAGE"); G(3, "ANSI_1251"); G(0, "ENDSEC");
        G(0, "SECTION"); G(2, "TABLES"); G(0, "TABLE"); G(2, "LAYER"); G(70, "3");
        G(0, "LAYER"); G(2, "WALLS"); G(70, "0"); G(62, "1"); G(6, "CONTINUOUS");
        G(0, "LAYER"); G(2, "AXIS"); G(70, "0"); G(62, "5"); G(6, "CENTER");
        G(0, "LAYER"); G(2, "OFF"); G(70, "0"); G(62, "-3"); G(6, "HIDDEN");
        G(0, "ENDTAB"); G(0, "ENDSEC");
        G(0, "SECTION"); G(2, "BLOCKS");
        G(0, "BLOCK"); G(8, "0"); G(2, "B1"); G(70, "0"); G(10, "0"); G(20, "0"); G(30, "0");
        G(0, "LINE"); G(8, "0"); G(10, "0"); G(20, "0"); G(30, "0"); G(11, "10"); G(21, "0"); G(31, "0");
        G(0, "CIRCLE"); G(8, "AXIS"); G(10, "5"); G(20, "0"); G(30, "0"); G(40, "2");
        G(0, "ENDBLK"); G(8, "0");
        G(0, "ENDSEC");
        G(0, "SECTION"); G(2, "ENTITIES");
        G(0, "POLYLINE"); G(8, "WALLS"); G(66, "1"); G(70, "1");
        foreach (var (x, y) in new[] { (0, 0), (40, 0), (40, 20), (0, 20) }) { G(0, "VERTEX"); G(8, "WALLS"); G(10, x.ToString()); G(20, y.ToString()); }
        G(0, "SEQEND");
        G(0, "POLYLINE"); G(8, "WALLS"); G(66, "1"); G(70, "0");
        G(0, "VERTEX"); G(8, "WALLS"); G(10, "100"); G(20, "0"); G(42, "1");
        G(0, "VERTEX"); G(8, "WALLS"); G(10, "120"); G(20, "0");
        G(0, "SEQEND");
        G(0, "INSERT"); G(8, "WALLS"); G(2, "B1"); G(10, "100"); G(20, "50"); G(30, "0"); G(41, "2"); G(42, "2"); G(50, "90");
        G(0, "TEXT"); G(8, "AXIS"); G(10, "0"); G(20, "-10"); G(40, "3.5"); G(1, "%%c25 Болт");
        G(0, "3DFACE"); G(8, "0"); G(10, "0"); G(20, "0"); G(30, "0");
        G(0, "SPLINE"); G(8, "0");
        G(0, "LINE"); G(8, "OFF"); G(10, "0"); G(20, "0"); G(11, "1"); G(21, "1");
        G(0, "ENDSEC"); G(0, "EOF");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(1251).GetBytes(sb.ToString());
        var path = Path.Combine(Dir, "r12.dxf");
        File.WriteAllBytes(path, bytes);
        var r = DxfImporter.Import(path);
        var e = r.Doc.Entities;
        Check(r.SkippedTotal == 2 && r.Skipped.ContainsKey("3DFACE") && r.Skipped.ContainsKey("SPLINE (без точки)"), "R12: непознатите (3DFACE, SPLINE) са преброени", r.Summary());
        Check(e.OfType<RectEntity>().Any(x => x.Layer == "WALLS" && Eq(Math.Abs(x.P2.X - x.P1.X), 40)), "R12: POLYLINE/VERTEX → правоъгълник");
        var arcPoly = e.OfType<PolylineEntity>().FirstOrDefault(p => !p.Closed && p.Layer == "WALLS");
        bool semi = arcPoly != null && arcPoly.Points.All(q => Eq(Geo.Dist(q, new(110, 0)), 10, 1e-6)) && arcPoly.Points.Any(q => Eq(q.Y, -10, 1e-6));
        Check(semi, "R12: POLYLINE с bulge=1 → полуокръжност (по часовника = отдолу)", arcPoly == null ? "" : string.Join(" ", arcPoly.Points.Take(4).Select(q => $"({q.X:0.##},{q.Y:0.##})")));
        var bl = e.OfType<LineEntity>().FirstOrDefault(l => Near(l.P1, new(100, 50)));
        Check(bl != null && Near(bl.P2, new(100, 70), 1e-6) && bl.Layer == "WALLS", "R12: INSERT (мащаб 2, 90°) разбит; слой 0 → слоя на INSERT", bl == null ? "" : $"{bl.P2}");
        var bc = e.OfType<CircleEntity>().FirstOrDefault();
        Check(bc != null && Near(bc.Center, new(100, 60), 1e-6) && Eq(bc.Radius, 4) && bc.Layer == "AXIS", "R12: окръжност от блока (слой AXIS, R×2)");
        Check(e.OfType<TextEntity>().Any(t => t.Text == "Ø25 Болт"), "R12: текст cp1251 + %%c → Ø25 Болт", string.Join("|", e.OfType<TextEntity>().Select(t => t.Text)));
        var walls = r.Doc.Layers.First(l => l.Name == "WALLS");
        var axis = r.Doc.Layers.First(l => l.Name == "AXIS");
        var off = r.Doc.Layers.First(l => l.Name == "OFF");
        Check(walls.Color == "#FF0000" && axis.Color == "#0000FF" && axis.LineType == "center" && !off.Visible && off.LineType == "dashed", "R12: цветове ACI, тип линия, изключен слой", $"{walls.Color} {axis.Color}");
    }
    }

    [Fact]
    public void Import_R2018_lwpolyline_mtext_minsert()
    {
    {
        var sb = new StringBuilder();
        void G(int c, string v) => sb.Append(' ', c < 10 ? 2 : c < 100 ? 1 : 0).Append(c).Append('\n').Append(v).Append('\n');
        G(0, "SECTION"); G(2, "HEADER"); G(9, "$ACADVER"); G(1, "AC1032"); G(9, "$INSUNITS"); G(70, "4"); G(0, "ENDSEC");
        G(0, "SECTION"); G(2, "TABLES"); G(0, "TABLE"); G(2, "LAYER"); G(5, "2"); G(100, "AcDbSymbolTable"); G(70, "2");
        G(0, "LAYER"); G(5, "10"); G(100, "AcDbSymbolTableRecord"); G(100, "AcDbLayerTableRecord"); G(2, "Детайли"); G(70, "4"); G(62, "3"); G(6, "Continuous"); G(370, "50");
        G(0, "LAYER"); G(5, "11"); G(100, "AcDbSymbolTableRecord"); G(100, "AcDbLayerTableRecord"); G(2, "Оси_2"); G(70, "0"); G(62, "1"); G(6, "DASHDOT"); G(370, "-3");
        G(0, "ENDTAB"); G(0, "ENDSEC");
        G(0, "SECTION"); G(2, "BLOCKS");
        G(0, "BLOCK"); G(5, "20"); G(100, "AcDbEntity"); G(8, "0"); G(100, "AcDbBlockBegin"); G(2, "*Model_Space"); G(70, "0"); G(10, "0"); G(20, "0"); G(30, "0");
        G(0, "ENDBLK"); G(5, "21"); G(100, "AcDbEntity"); G(8, "0"); G(100, "AcDbBlockEnd");
        G(0, "BLOCK"); G(5, "22"); G(100, "AcDbEntity"); G(8, "0"); G(100, "AcDbBlockBegin"); G(2, "HOLE"); G(70, "0"); G(10, "5"); G(20, "5"); G(30, "0");
        G(0, "CIRCLE"); G(5, "23"); G(100, "AcDbEntity"); G(8, "0"); G(100, "AcDbCircle"); G(10, "5"); G(20, "5"); G(30, "0"); G(40, "3");
        G(0, "ENDBLK"); G(5, "24"); G(100, "AcDbEntity"); G(8, "0"); G(100, "AcDbBlockEnd");
        G(0, "ENDSEC");
        G(0, "SECTION"); G(2, "ENTITIES");
        G(0, "LWPOLYLINE"); G(5, "30"); G(100, "AcDbEntity"); G(8, "Детайли"); G(100, "AcDbPolyline"); G(90, "4"); G(70, "1"); G(43, "0");
        G(10, "0"); G(20, "0"); G(10, "50"); G(20, "0"); G(42, "0.4142135623730951"); G(10, "60"); G(20, "10"); G(10, "0"); G(20, "10");
        G(0, "MTEXT"); G(5, "31"); G(100, "AcDbEntity"); G(8, "Детайли"); G(100, "AcDbMText"); G(10, "0"); G(20, "40"); G(30, "0"); G(40, "2.5"); G(71, "1"); G(72, "5");
        G(1, "{\\fArial|b1|i0|c204;Технически\\Pизисквания:} H7/g6");
        G(0, "ARC"); G(5, "32"); G(100, "AcDbEntity"); G(8, "Оси_2"); G(100, "AcDbCircle"); G(10, "0"); G(20, "0"); G(30, "0"); G(40, "10"); G(100, "AcDbArc"); G(50, "0"); G(51, "90");
        G(0, "ARC"); G(5, "33"); G(100, "AcDbEntity"); G(8, "Оси_2"); G(100, "AcDbCircle"); G(10, "10"); G(20, "0"); G(30, "0"); G(40, "5"); G(210, "0"); G(220, "0"); G(230, "-1"); G(100, "AcDbArc"); G(50, "0"); G(51, "90");
        G(0, "ELLIPSE"); G(5, "34"); G(100, "AcDbEntity"); G(8, "Детайли"); G(100, "AcDbEllipse"); G(10, "100"); G(20, "0"); G(30, "0"); G(11, "20"); G(21, "0"); G(31, "0"); G(40, "0.5"); G(41, "0"); G(42, "6.283185307179586");
        G(0, "INSERT"); G(5, "35"); G(100, "AcDbEntity"); G(8, "Детайли"); G(100, "AcDbMinsertBlock"); G(2, "HOLE"); G(10, "200"); G(20, "0"); G(30, "0"); G(70, "2"); G(71, "3"); G(44, "20"); G(45, "15");
        G(0, "HATCH"); G(5, "36"); G(100, "AcDbEntity"); G(8, "0"); G(100, "AcDbHatch"); G(10, "0"); G(20, "0"); G(30, "0"); G(2, "ANSI31"); G(70, "0"); G(71, "0"); G(91, "1");
        G(92, "1"); G(93, "4");
        G(72, "1"); G(10, "0"); G(20, "0"); G(11, "20"); G(21, "0");
        G(72, "1"); G(10, "20"); G(20, "0"); G(11, "20"); G(21, "20");
        G(72, "1"); G(10, "20"); G(20, "20"); G(11, "0"); G(21, "20");
        G(72, "1"); G(10, "0"); G(20, "20"); G(11, "0"); G(21, "0");
        G(97, "0"); G(75, "0"); G(76, "1"); G(52, "0"); G(41, "1"); G(77, "0"); G(78, "1");
        G(53, "45"); G(43, "0"); G(44, "0"); G(45, "-2.245064030267288"); G(46, "2.245064030267288"); G(79, "0"); G(98, "1"); G(10, "5"); G(20, "5");
        G(0, "SPLINE"); G(5, "38"); G(100, "AcDbEntity"); G(8, "Детайли"); G(100, "AcDbSpline"); G(70, "0");
        G(10, "30"); G(20, "30"); G(10, "40"); G(20, "35"); G(10, "50"); G(20, "30");
        G(0, "LINE"); G(5, "37"); G(100, "AcDbEntity"); G(67, "1"); G(8, "0"); G(100, "AcDbLine"); G(10, "0"); G(20, "0"); G(11, "5"); G(21, "5");
        G(0, "ENDSEC"); G(0, "EOF");
        var path = Path.Combine(Dir, "r2018.dxf");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        var r = DxfImporter.Import(path);
        var e = r.Doc.Entities;
        var lw = e.OfType<PolylineEntity>().FirstOrDefault(p => p.Closed && p.Layer == "Детайли" && p.Points.Count > 4);
        bool arcOk = lw != null && lw.Points.Where(q => q.X > 50.001 && q.Y < 9.999).All(q => Eq(Geo.Dist(q, new(50, 10)), 10, 1e-6));
        Check(arcOk, "R2018: LWPOLYLINE с bulge (четвърт окръжност R10)", lw == null ? "няма" : lw.Points.Count.ToString());
        var mt = e.OfType<TextEntity>().ToList();
        Check(mt.Count == 2 && mt.Any(t => t.Text == "Технически") && mt.Any(t => t.Text == "изисквания: H7/g6"), "R2018: MTEXT → 2 реда, без форматиране, UTF-8 кирилица", string.Join("|", mt.Select(t => t.Text)));
        var top = mt.FirstOrDefault(t => t.Text == "Технически");
        Check(top != null && Eq(top.Position.Y, 40 - 2.5, 1e-6), "R2018: MTEXT горе-ляво (71=1) → базова линия на първия ред", top?.Position.ToString() ?? "");
        var arcs = e.OfType<ArcEntity>().ToList();
        Check(arcs.Any(a => Eq(a.Radius, 10) && Eq(a.StartAngle, 0) && Eq(a.EndAngle, 90)), "R2018: ARC");
        var mir = arcs.FirstOrDefault(a => Eq(a.Radius, 5));
        Check(mir != null && Near(mir.Center, new(-10, 0)) && Eq(mir.StartAngle, 90) && Eq(mir.EndAngle, 180), "R2018: ARC с ос −Z (огледана)", mir == null ? "" : $"{mir.Center} {mir.StartAngle}-{mir.EndAngle}");
        var el = e.OfType<PolylineEntity>().FirstOrDefault(p => p.Points.Any(q => q.X > 110));
        Check(el != null && el.Closed && Eq(el.Points.Max(q => q.X), 120, 1e-6) && Eq(el.Points.Max(q => q.Y), 10, 0.05), "R2018: ELLIPSE → затворена полилиния 40×20");
        var holes = e.OfType<CircleEntity>().Where(c => Eq(c.Radius, 3)).ToList();
        Check(holes.Count == 6 && holes.Any(c => Near(c.Center, new(220, 30))) && holes.All(c => c.Layer == "Детайли"), "R2018: MINSERT 3×2 (слой 0 → слоя на INSERT)", string.Join(" ", holes.Select(c => c.Center)));
        var hatch = e.OfType<HatchEntity>().ToList();
        Check(hatch.Count == 1 && hatch[0].Boundaries.Count == 1 && hatch[0].Boundaries[0].Count == 4 && Eq(hatch[0].Step, 3.175, 1e-6) && Eq(hatch[0].Angle, 45),
            "R2018: HATCH с линия-гранични ръбове се внася (ANSI31 — стъпка 3.175, без точката за запълване)", string.Join(" ", hatch.Select(h => h.Boundaries.Count)));
        var spline = e.OfType<PolylineEntity>().FirstOrDefault(p => p.Layer == "Детайли" && p.Points.Count > 3 && Near(p.Points[0], new(30, 30)));
        Check(spline != null && !spline.Closed && Near(spline.Points[^1], new(50, 30)) && Eq(spline.Points.Max(q => q.Y), 32.5, 0.01),
            "R2018: SPLINE без възли — крива по контролните точки (не начупена линия през тях)", spline?.Points.Count.ToString() ?? "няма");
        Check(r.Skipped.ContainsKey("в листа (paper space)") && r.SkippedTotal == 1, "R2018: обект от листа се пропуска", r.Summary());
        var det = r.Doc.Layers.First(l => l.Name == "Детайли");
        var o2 = r.Doc.Layers.First(l => l.Name == "Оси_2");
        Check(det.Locked && Eq(det.Thickness, 2) && det.Color == "#00FF00" && o2.LineType == "center", "R2018: слоеве — заключен, дебелина 0.50 мм, цвят, DASHDOT → осова", $"{det.Color} {det.Thickness}");
    }
    }

    [Fact]
    public void Text_decoding_and_aci_colors()
    {
    Check(DxfImporter.CleanMText("\\A1;{\\H1.5x;Ø}20\\~mm\\Pред 2 \\S+0.1^-0.2;") == "Ø20 mm\nред 2 +0.1/-0.2", "MTEXT: \\H, \\A, \\~, \\S, \\P", DxfImporter.CleanMText("\\A1;{\\H1.5x;Ø}20\\~mm\\Pред 2 \\S+0.1^-0.2;"));
    Check(DxfImporter.DecodeText("\\U+0412\\U+0430\\U+043B %%d %%p0.1") == "Вал ° ±0.1", "\\U+XXXX, %%d, %%p");
    Check(Aci.ToHex(1) == "#FF0000" && Aci.ToHex(5) == "#0000FF" && Aci.Nearest("#FF0000") == 1 && Aci.ToHex(Aci.Nearest("#DC2626")).StartsWith("#") && Aci.Nearest("#111827") == 7, "ACI ↔ цвят");
    }

    [Fact]
    public void Annotations_are_exported()
    {
        var doc = new CadDocument();
        var dd = new DiameterDimEntity { Center = new(0, 0), Radius = 10, Leader = new(20, 20) };
        doc.Entities.AddRange(new Entity2D[] {
            new DimensionEntity { P1 = new(0, 0), P2 = new(100, 30), Orientation = DimOrient.Horizontal },
            dd, new RadiusDimEntity { Center = new(0, 0), Radius = 7.5, Leader = new(3, 3) },
            new AngularDimEntity { Center = new(0, 0), Radius = 20, StartAngle = 0, EndAngle = 45 },
            new RoughnessEntity { Position = new(0, 0) }, new CenterMarkEntity { Center = new(0, 0), Radius = 10 } });
        var dxfPath = Path.Combine(Dir, "ann.dxf");
        DxfExporter.Export(doc, dxfPath);
        var dxf = File.ReadAllText(dxfPath);
        Check(dxf.Contains("\nSOLID\n") && dxf.Contains("\nARC\n") && dxf.Contains(@"\U+00D8") && dxf.Contains("Ra 3.2") && dxf.TrimEnd().EndsWith("EOF"), "DXF експорт на анотациите");
    }
}
