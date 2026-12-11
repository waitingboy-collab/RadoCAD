using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.54: матрица от DXF шарка — разпознаване, редове, 3D, G-код за C ос и проверката му.</summary>
[Collection("FeatureCache")]
public class DiePatternTests
{
    readonly string Dir = T.TempDir();

    static CadDocument Through(CadDocument d, string dir, string name)
    {
        var path = Path.Combine(dir, name);
        DxfExporter.Export(d, path, new DxfExportOptions());
        return DxfImporter.Import(path).Doc;
    }

    static DiePatternResult Analyze(CadDocument d) => DiePattern.Analyze(d.Entities, d.Layers);

    /// <summary>Шарка с известни центрове: Ø300, център Ø60, ред R70 × 36 (равен), R85 × 40 (шахматно),
    /// R100 × 10 с произволни ъгли; отвор Ø6 с вход Ø9; 4 отвора Ø12 за закрепване на R130;
    /// осова окръжност и сечение встрани (не са отвори); един отвор — затворена кръгла полилиния.</summary>
    static (CadDocument Doc, List<Point> Holes) Known()
    {
        var d = new CadDocument();
        var c0 = new Point(500, 200);   // центърът не е в 0
        d.Entities.Add(new CircleEntity { Center = c0, Radius = 150 });
        d.Entities.Add(new CircleEntity { Center = c0, Radius = 30 });
        var holes = new List<Point>();
        for (int i = 0; i < 36; i++) holes.Add(Geo.Polar(new Point(0, 0), 70, i * 10));
        for (int i = 0; i < 40; i++) holes.Add(Geo.Polar(new Point(0, 0), 85, 4.5 + i * 9));
        foreach (var a in new[] { 3.0, 20, 41.5, 77, 130, 181, 200.25, 260, 300, 333.3 }) holes.Add(Geo.Polar(new Point(0, 0), 100, a));
        for (int i = 0; i < holes.Count; i++)
        {
            var c = new Point(c0.X + holes[i].X, c0.Y + holes[i].Y);
            if (i == 5) d.Entities.Add(new PolylineEntity { Points = Geo.CirclePoints(c, 3, 32), Closed = true });
            else d.Entities.Add(new CircleEntity { Center = c, Radius = 3 });
            d.Entities.Add(new CircleEntity { Center = c, Radius = 4.5 });
        }
        for (int i = 0; i < 4; i++) d.Entities.Add(new CircleEntity { Center = Geo.Polar(c0, 130, 45 + 90 * i), Radius = 6 });
        d.Entities.Add(new CircleEntity { Center = c0, Radius = 85, Layer = "Оси" });
        d.Entities.Add(new RectEntity { P1 = new(700, 50), P2 = new(740, 350) });
        d.Entities.Add(new CircleEntity { Center = new(720, 200), Radius = 3 });   // извън външния контур
        return (d, holes);
    }

    [Fact]
    public void Known_pattern_gives_right_holes_rows_and_diameters()
    {
        var (doc, holes) = Known();
        var p = Analyze(Through(doc, Dir, "known.dxf"));
        Assert.Null(p.Error);
        T.AssertNear(new Point(500, 200), p.Center, 1e-3);
        T.AssertEq(300, p.OuterD, 1e-3);
        T.AssertEq(60, p.CenterD, 1e-3);
        Assert.Equal(86, p.Holes.Count);
        T.AssertEq(6, p.HoleD, 1e-3);
        T.AssertEq(9, p.InletD, 1e-3);
        Assert.Equal(4, p.Other.Count);
        Assert.Equal((6.0, 86), p.Diameters[0]);
        Assert.Equal((12.0, 4), p.Diameters[1]);
        Assert.Equal(1, p.RoundPolylines);
        Assert.Contains(p.Notes, n => n.Contains("извън външния контур"));

        var t = ImportedDieTemplate.From(p, "known.dxf");
        var rows = t.Rows();
        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { 36, 40, 10 }, rows.Select(r => r.Count));
        T.AssertEq(70, rows[0].Pos, 1e-3); T.AssertEq(85, rows[1].Pos, 1e-3); T.AssertEq(100, rows[2].Pos, 1e-3);
        Assert.False(rows[0].Irregular);
        Assert.False(rows[1].Irregular);
        T.AssertEq(4.5, rows[1].StartDeg, 1e-3);
        Assert.True(rows[2].Irregular);
        T.AssertEq(200.25, rows[2].Angle(6), 1e-3);
        Assert.True(t.MaxDeviation < 1e-3);
        // всеки внесен център съвпада с даден
        foreach (var c in t.Centers) Assert.Contains(holes, h => Geo.Dist(h, c) < 1e-3);
    }

    [Fact]
    public void Row_tolerance_decides_what_is_one_row()
    {
        var pts = new List<Point> { Geo.Polar(new(0, 0), 70, 0), Geo.Polar(new(0, 0), 70.03, 90), Geo.Polar(new(0, 0), 70, 180), Geo.Polar(new(0, 0), 70.03, 270) };
        var one = DiePattern.Rows(pts, 0.05, out var dev);
        Assert.Single(one);
        T.AssertEq(70.015, one[0].Pos, 1e-9);
        T.AssertEq(0.015, dev, 1e-9);
        Assert.False(one[0].Irregular);   // 0/90/180/270 — равна стъпка
        var two = DiePattern.Rows(pts, 0.01, out _);
        Assert.Equal(2, two.Count);
        Assert.All(two, r => Assert.Equal(2, r.Count));
    }

    [Fact]
    public void Gcode_from_imported_centres_passes_the_check()
    {
        var (doc, _) = Known();
        if (Environment.GetEnvironmentVariable("RADOCAD_DIE_DXF") is { Length: > 0 } sample) DxfExporter.Export(doc, sample, new DxfExportOptions());   // пример за ръчна проверка
        var t = ImportedDieTemplate.From(Analyze(Through(doc, Dir, "g.dxf")), "g.dxf");
        t.Thickness = 30; t.HoleSegments = 8;
        Assert.Null(t.Validate());
        foreach (var sub in new[] { false, true })
        {
            var o = CAxisOptions.For(t);
            o.Subprograms = sub;
            string code = CAxisGcode.Generate(t, o);
            Assert.Contains("NERAVNOMERNA STAPKA", code);
            Assert.Contains("G0 C200.25", code);
            var rep = GcodeCheck.Check(t, o, code);
            Assert.True(rep.Ok, rep.Text());
            Assert.Equal(86 * CAxisGcode.Ops(t, o).Count, rep.Expected);
        }
        // програма с липсващ отвор от неравномерния ред → проверката го хваща
        var o2 = CAxisOptions.For(t);
        string full = CAxisGcode.Generate(t, o2);
        var lines = full.Split('\n').ToList();
        int k = lines.FindIndex(l => l.StartsWith("G0 C200.25"));
        lines.RemoveRange(k, 2);
        var bad = GcodeCheck.Check(t, o2, string.Join("\n", lines));
        Assert.False(bad.Ok);
        Assert.Equal(1, bad.Missing);
    }

    [Fact]
    public void Drawing_of_a_flat_die_imports_to_the_same_holes_and_its_gcode_checks()
    {
        var f = new FlatDieTemplate { OuterD = 200, CenterD = 40, Thickness = 30, FirstRowD = 80, RowCount = 4, RowPitch = 11, HolePitch = 11, HoleSegments = 8 };
        Assert.Null(f.Validate());
        var d = new CadDocument();
        d.Entities.AddRange(f.Drawing());
        var p = Analyze(Through(d, Dir, "flat.dxf"));
        Assert.Null(p.Error);
        Assert.Equal(PelletDie.HoleCount(f), p.Holes.Count);
        T.AssertEq(f.InletD, p.InletD, 1e-3);
        var t = ImportedDieTemplate.From(p, "flat.dxf");
        t.Thickness = f.Thickness; t.InletD = f.InletD; t.ReliefD = f.ReliefD; t.ReliefDepth = f.ReliefDepth; t.HoleSegments = 8;
        var fr = f.Rows(); var tr = t.Rows();
        Assert.Equal(fr.Select(r => r.Count), tr.Select(r => r.Count));
        for (int k = 0; k < fr.Count; k++) T.AssertEq(fr[k].Pos, tr[k].Pos, 1e-3);
        // G-кодът на параметричния шаблон минава проверката срещу внесените центрове
        var o = CAxisOptions.For(f);
        var rep = GcodeCheck.Check(t, o, CAxisGcode.Generate(f, o));
        Assert.True(rep.Ok, rep.Text());
        // 3D: затворено тяло с почти същия обем
        Assert.Null(t.Validate());
        var body = Templates.Part(t).Evaluate().Body;
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));
        double v1 = PolyUtil.Volume(Templates.Part(f).Evaluate().Body), v2 = PolyUtil.Volume(body);
        T.AssertEq(v1, v2, v1 * 0.002);
    }

    [Fact]
    public void Body_is_closed_and_has_the_holes()
    {
        var (doc, holes) = Known();
        var t = ImportedDieTemplate.From(Analyze(doc), "k");
        t.Thickness = 30; t.HoleSegments = 8;
        Assert.Null(t.Validate());
        var body = Templates.Part(t).Evaluate().Body;
        Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));
        Assert.False(PolyUtil.Inside(body, new System.Windows.Media.Media3D.Point3D(holes[80].X, holes[80].Y, 15)));   // отвор от неравномерния ред
        Assert.False(PolyUtil.Inside(body, new System.Windows.Media.Media3D.Point3D(0, 0, 15)));
        Assert.True(PolyUtil.Inside(body, new System.Windows.Media.Media3D.Point3D(0, 140, 15)));
        Assert.NotEmpty(t.Drawing());
    }

    [Fact]
    public void Clear_errors_for_bad_patterns()
    {
        var none = new CadDocument();
        none.Entities.Add(new RectEntity { P1 = new(0, 0), P2 = new(10, 10) });
        Assert.Contains("няма достатъчно окръжности", Analyze(none).Error);

        var square = new CadDocument();
        square.Entities.Add(new RectEntity { P1 = new(-160, -160), P2 = new(160, 160) });
        square.Entities.Add(new CircleEntity { Center = new(0, 0), Radius = 150 });
        square.Entities.Add(new CircleEntity { Center = new(0, 0), Radius = 30 });
        square.Entities.Add(new CircleEntity { Center = new(70, 0), Radius = 3 });
        Assert.Contains("не е окръжност", Analyze(square).Error);
        // рамка на лист (много по-голяма) не пречи
        square.Entities[0] = new RectEntity { P1 = new(-600, -400), P2 = new(600, 400) };
        Assert.Null(Analyze(square).Error);

        var noCenter = new CadDocument();
        noCenter.Entities.Add(new CircleEntity { Center = new(0, 0), Radius = 150 });
        noCenter.Entities.Add(new CircleEntity { Center = new(70, 0), Radius = 3 });
        noCenter.Entities.Add(new CircleEntity { Center = new(-70, 0), Radius = 3 });
        Assert.Contains("централен отвор", Analyze(noCenter).Error);

        // застъпени отвори → грешка при проверката на матрицата
        var t = new ImportedDieTemplate { OuterD = 300, CenterD = 60, Centers = new() { new(70, 0), new(74, 0) } };
        Assert.Contains("застъпват", t.Validate());
        var t2 = new ImportedDieTemplate { OuterD = 300, CenterD = 60, Centers = new() { new(146, 0) } };
        Assert.Contains("извън диска", t2.Validate());
    }

    [Fact]
    public void Round_polyline_is_recognised_but_an_arc_or_polygon_is_not()
    {
        Assert.NotNull(DiePattern.RoundOutline(Geo.CirclePoints(new(5, 5), 3, 16)));
        Assert.Null(DiePattern.RoundOutline(Geo.CirclePoints(new(5, 5), 3, 6)));                   // шестоъгълник
        Assert.Null(DiePattern.RoundOutline(new List<Point> { new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 9), new(0, 8), new(0, 7), new(0, 6) }));
    }

    [Fact]
    public void Saved_and_reopened_with_report_and_compression()
    {
        var (doc, _) = Known();
        var t = ImportedDieTemplate.From(Analyze(doc), "known.dxf");
        t.HoleSegments = 8;
        var d = new CadDocument();
        var part = Templates.Part(t);
        d.Solids.Add(part);
        var back = CadDocument.FromJson(d.ToJson());
        var t2 = (ImportedDieTemplate)((FeaturePart)back.Solids[0]).Features[0];
        Assert.Equal(86, t2.Centers.Count);
        Assert.Equal("known.dxf", t2.SourceName);
        Assert.Equal(3, t2.Rows().Count);
        Assert.Null(DieReport.SetCompression(t2, 4));
        T.AssertEq(24, PelletDie.WorkLength(t2), 1e-3);
        part.Evaluate();
        var text = DieReport.Text(t, part, CAxisOptions.For(t));
        Assert.Contains("от DXF шарка", text);
        Assert.Contains("неравномерна стъпка", text);
        var (inRow, between) = DieReport.Bridges(t);
        T.AssertEq(2 * 70 * Math.Sin(5 * Math.PI / 180) - 9, inRow, 1e-3);   // ред R70, стъпка 10°, вход Ø9
        Assert.True(between > 0 && between < 20);
    }
}
