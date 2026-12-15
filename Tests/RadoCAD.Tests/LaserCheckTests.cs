using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.76: „Проверка за лазер“ — двойни, застъпени, процепи, отворени контури, микро обекти и поправката.</summary>
public class LaserCheckTests
{
    readonly string Dir = T.TempDir();

    static LineEntity L(double x1, double y1, double x2, double y2, string layer = "Контур") => new() { P1 = new(x1, y1), P2 = new(x2, y2), Layer = layer };

    /// <summary>Правоъгълник 100×50 от 4 линии (по часовника отдолу).</summary>
    static List<Entity2D> Rect4() => new() { L(0, 0, 100, 0), L(100, 0, 100, 50), L(100, 50, 0, 50), L(0, 50, 0, 0) };

    [Fact]
    public void Clean_rectangle_of_four_lines()
    {
        var rep = LaserCheck.Check(Rect4());
        Assert.True(rep.Clean, rep.Summary());
        Assert.Equal(1, rep.ClosedContours);
        Assert.Empty(rep.Marks);
        Assert.Equal("няма проблеми · затворени контури: 1", rep.Summary());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Duplicate_line_is_found_and_removed(bool reversed)
    {
        var ents = Rect4();
        var dup = reversed ? L(100, 0.0005, 0, 0) : L(0, 0, 100, 0.0005);
        ents.Add(dup);
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Duplicate));
        Assert.Equal(0, rep.Count(LaserIssueKind.Overlap));
        Assert.Same(dup, rep.Issues.Single().Entity);
        Assert.Contains("двойни обекти: 1", rep.Summary());

        var fix = LaserCheck.Fix(ents);
        Assert.Equal(new Entity2D[] { dup }, fix.Removed);
        Assert.Equal(4, ents.Count);
        Assert.True(fix.After.Clean, fix.After.Summary());
    }

    [Fact]
    public void Overlapping_collinear_lines_are_merged()
    {
        // долната страна от две застъпени парчета: 0–60 и 40–100
        var ents = new List<Entity2D> { L(0, 0, 60, 0), L(40, 0, 100, 0), L(100, 0, 100, 50), L(100, 50, 0, 50), L(0, 50, 0, 0) };
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Overlap));
        Assert.Contains("20", rep.Issues.First(i => i.Kind == LaserIssueKind.Overlap).Text);
        Assert.Equal(0, rep.Count(LaserIssueKind.OpenContour));   // краищата върху застъпването не са „висящи“

        var fix = LaserCheck.Fix(ents);
        Assert.Single(fix.Removed);
        Assert.Equal(4, ents.Count);
        var bottom = ents.OfType<LineEntity>().Single(l => Math.Abs(l.P1.Y) < 1e-9 && Math.Abs(l.P2.Y) < 1e-9);
        Assert.Equal(100, Geo.Dist(bottom.P1, bottom.P2), 9);
        Assert.True(fix.After.Clean, fix.After.Summary());
        Assert.Equal(1, fix.After.ClosedContours);
    }

    [Fact]
    public void Small_gap_is_closed_and_join_makes_a_closed_contour()
    {
        var ents = Rect4();
        ((LineEntity)ents[3]).P2 = new Point(0, 0.05);   // лявата страна не стига до ъгъла
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Gap));
        Assert.Equal(0, rep.Count(LaserIssueKind.OpenContour));
        Assert.Contains("0.05", rep.Issues.Single().Text);
        Assert.Equal(0, rep.ClosedContours);

        var fix = LaserCheck.Fix(ents);
        Assert.True(fix.After.Clean, fix.After.Summary());
        Assert.Empty(fix.Added);
        Assert.Contains(fix.Done, d => d.Contains("процеп"));
        var j = Join2D.Join(ents);
        Assert.Single(j.Created);
        Assert.True(j.Created[0].Closed);
    }

    [Fact]
    public void Large_gap_is_an_open_contour_left_alone()
    {
        var ents = Rect4();
        ((LineEntity)ents[3]).P2 = new Point(0, 0.5);
        var rep = LaserCheck.Check(ents);
        Assert.Equal(0, rep.Count(LaserIssueKind.Gap));
        Assert.Equal(1, rep.Count(LaserIssueKind.OpenContour));
        Assert.Equal(2, rep.Marks.Count);   // и двата края
        Assert.Equal(0, rep.ClosedContours);
        Assert.Contains("отворени контури: 1", rep.Summary());

        var fix = LaserCheck.Fix(ents);
        Assert.Empty(fix.Removed);
        Assert.Empty(fix.Added);
        Assert.Equal(new Point(0, 0.5), ((LineEntity)ents[3]).P2);
        Assert.Equal(1, fix.After.Count(LaserIssueKind.OpenContour));
    }

    [Fact]
    public void Duplicate_circle_is_removed()
    {
        var c1 = new CircleEntity { Center = new(10, 10), Radius = 5, Layer = "Контур" };
        var c2 = new CircleEntity { Center = new(10.0004, 10), Radius = 5.0003, Layer = "Контур" };
        var ents = new List<Entity2D> { c1, c2 };
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Duplicate));
        Assert.Equal(0, rep.Count(LaserIssueKind.Overlap));
        var fix = LaserCheck.Fix(ents);
        Assert.Same(c2, fix.Removed.Single());
        Assert.Same(c1, ents.Single());
        Assert.Equal(1, fix.After.ClosedContours);
    }

    [Fact]
    public void Closed_polyline_duplicate_from_another_vertex_and_reversed()
    {
        var a = new PolylineEntity { Points = { new(0, 0), new(10, 0), new(10, 10), new(0, 10) }, Closed = true };
        var b = new PolylineEntity { Points = { new(10, 10), new(10, 0), new(0, 0), new(0, 10) }, Closed = true };
        var rep = LaserCheck.Check(new List<Entity2D> { a, b });
        Assert.Equal(1, rep.Count(LaserIssueKind.Duplicate));
        Assert.Same(b, rep.Issues.Single(i => i.Kind == LaserIssueKind.Duplicate).Entity);
    }

    [Fact]
    public void Open_polyline_with_close_ends_becomes_closed()
    {
        var p = new PolylineEntity { Points = { new(0, 0), new(50, 0), new(50, 30), new(0, 30), new(0.03, 0.04) } };
        var ents = new List<Entity2D> { p };
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Gap));

        var fix = LaserCheck.Fix(ents);
        Assert.True(p.Closed);
        Assert.Equal(5, p.Points.Count);   // 0.05 > 0.01 — последната точка остава
        Assert.True(fix.After.Clean, fix.After.Summary());
        Assert.Equal(1, fix.After.ClosedContours);

        // краят върху първия връх — отпада
        var q = new PolylineEntity { Points = { new(0, 0), new(50, 0), new(50, 30), new(0, 30), new(0, 0.005) } };
        var f2 = LaserCheck.Fix(new List<Entity2D> { q });
        Assert.True(q.Closed);
        Assert.Equal(4, q.Points.Count);
        Assert.True(f2.After.Clean, f2.After.Summary());
    }

    [Fact]
    public void Micro_line_is_removed()
    {
        var ents = Rect4();
        var micro = L(30, 30, 30.004, 30);
        ents.Add(micro);
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Micro));
        Assert.Single(rep.Issues);   // късата линия не е и отворен контур
        var fix = LaserCheck.Fix(ents);
        Assert.Same(micro, fix.Removed.Single());
        Assert.True(fix.After.Clean, fix.After.Summary());
    }

    [Fact]
    public void Gap_between_two_arcs_gets_a_short_line()
    {
        // два полукръга R10: при 0° се допират, при 180° — процеп 0.3° ≈ 0.052 мм
        var a1 = new ArcEntity { Center = new(0, 0), Radius = 10, StartAngle = 0, EndAngle = 180, Layer = "Контур" };
        var a2 = new ArcEntity { Center = new(0, 0), Radius = 10, StartAngle = 180.3, EndAngle = 0, Layer = "Контур" };
        var ents = new List<Entity2D> { a1, a2 };
        var rep = LaserCheck.Check(ents);
        Assert.Equal(1, rep.Count(LaserIssueKind.Gap));
        var fix = LaserCheck.Fix(ents);
        Assert.Single(fix.Added);
        Assert.All(fix.Added, e => Assert.Equal("Контур", e.Layer));
        Assert.True(fix.After.Clean, fix.After.Summary());
    }

    [Fact]
    public void Object_in_group_is_reported_but_not_touched()
    {
        var dup = L(0, 0, 100, 0);
        var g = new GroupEntity { Children = { dup } };
        var ents = Rect4();
        ents.Add(g);
        var rep = LaserCheck.Check(ents);
        var issue = Assert.Single(rep.Issues);
        Assert.Equal(LaserIssueKind.Duplicate, issue.Kind);
        Assert.Contains("в група — разбийте я", issue.Text);

        var fix = LaserCheck.Fix(ents);
        Assert.Empty(fix.Removed);
        Assert.Contains(g, ents);
        Assert.Single(g.Children);
        Assert.Equal(1, fix.After.Count(LaserIssueKind.Duplicate));
    }

    [Fact]
    public void Bend_and_dimension_layers_are_not_checked()
    {
        var ents = Rect4();
        ents.Add(L(50, -10, 50, 60, SheetMetal.BendLayer));   // огъване през контура
        ents.Add(L(50, -10, 50, 60, SheetMetal.BendLayer));   // двойно — не е за рязане
        ents.Add(L(0, -5, 100, -5, "Размери"));
        ents.Add(new DimensionEntity { P1 = new(0, 0), P2 = new(100, 0), Layer = "Размери" });
        var rep = LaserCheck.Check(ents);
        Assert.True(rep.Clean, rep.Summary());
        Assert.False(LaserCheck.IsCut(ents[4]));
    }

    [Fact]
    public void Dxf_after_fix_has_no_open_polylines()
    {
        var doc = new CadDocument();
        doc.Entities.AddRange(Rect4());
        ((LineEntity)doc.Entities[1]).P1 = new Point(100.06, 0.02);   // процеп в долния десен ъгъл
        doc.Entities.Add(L(0, 50, 100, 50));                            // двойна горна страна
        var before = DxfExporter.Export(doc, Path.Combine(Dir, "before.dxf"), new DxfExportOptions { SplitCutEngrave = true });
        Assert.True(before.OpenPolylines > 0 || before.Lines > 0);

        var fix = LaserCheck.Fix(doc.Entities);
        Assert.True(fix.After.Clean, fix.After.Summary());
        var rep = DxfExporter.Export(doc, Path.Combine(Dir, "after.dxf"), new DxfExportOptions { SplitCutEngrave = true });
        Assert.Equal(0, rep.OpenPolylines);
        Assert.Equal(0, rep.Lines);
        Assert.Equal(1, rep.ClosedPolylines);
    }
}
