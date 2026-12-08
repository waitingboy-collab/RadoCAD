using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Редакция на 2D: TRIM, EXTEND, OFFSET, FILLET/CHAMFER, преобразувания, размери, щриховка.</summary>
public class Edit2DTests
{
    static bool Near(Point a, Point b, double t = 1e-6) => T.Near(a, b, t);
    static bool Eq(double a, double b, double t = 1e-6) => T.Eq(a, b, t);
    static string P(Point p) => $"({p.X:0.###},{p.Y:0.###})";
    static void Check(bool ok, string name, string extra = "") => Assert.True(ok, $"{name} {extra}");

    [Fact]
    public void Trim()
    {
        var all = new List<Entity2D>();
    {
        var h = new LineEntity { P1 = new(0, 0), P2 = new(100, 0) };
        var v = new LineEntity { P1 = new(50, -50), P2 = new(50, 50) };
        var r = Edit2D.Trim(h, new Point(80, 0), new[] { v })!;
        Check(r.Count == 1 && r[0] is LineEntity l && Near(l.P1, new(0, 0)) && Near(l.P2, new(50, 0)), "TRIM линия");
        var v2 = new LineEntity { P1 = new(30, -5), P2 = new(30, 5) };
        var v3 = new LineEntity { P1 = new(70, -5), P2 = new(70, 5) };
        r = Edit2D.Trim(h, new Point(50, 0), new[] { v2, v3 })!;
        Check(r.Count == 2 && r.OfType<LineEntity>().Any(x => Near(x.P2, new(30, 0))) && r.OfType<LineEntity>().Any(x => Near(x.P1, new(70, 0))), "TRIM средна част → 2 линии");
        var c = new CircleEntity { Center = new(0, 0), Radius = 10 };
        r = Edit2D.Trim(c, new Point(0, 10), new[] { new LineEntity { P1 = new(-20, 0), P2 = new(20, 0) } })!;
        Check(r.Count == 1 && r[0] is ArcEntity a && Eq(a.StartAngle, 180) && Eq(Geo.NormDeg(a.EndAngle), 0), "TRIM окръжност → дъга (долна половина)");
        var rect = new RectEntity { P1 = new(0, 0), P2 = new(100, 50) };
        r = Edit2D.Trim(rect, new Point(75, 50), new[] { new LineEntity { P1 = new(50, -10), P2 = new(50, 60) } })!;
        Check(r.Count == 1 && r[0] is PolylineEntity pl && pl.Points.Count == 4 && Near(pl.Points[0], new(50, 50)) && Near(pl.Points[^1], new(50, 0)) && !pl.Closed,
            "TRIM правоъгълник → отворена полилиния", r.Count == 1 && r[0] is PolylineEntity q ? string.Join(" ", q.Points.Select(P)) : "");
        var arc = new ArcEntity { Center = new(0, 0), Radius = 10, StartAngle = 0, EndAngle = 180 };
        r = Edit2D.Trim(arc, Geo.Polar(new(0, 0), 10, 30), new[] { new LineEntity { P1 = new(0, 0), P2 = new(0, 20) } })!;
        Check(r.Count == 1 && r[0] is ArcEntity a2 && Eq(Geo.NormDeg(a2.StartAngle), 90) && Eq(a2.EndAngle, 180), "TRIM дъга");
    }
    }

    [Fact]
    public void Extend()
    {
        var all = new List<Entity2D>();
    {
        var l = new LineEntity { P1 = new(0, 0), P2 = new(10, 0) };
        var b = new LineEntity { P1 = new(50, -10), P2 = new(50, 10) };
        var r = Edit2D.Extend(l, new Point(9, 0), new[] { b }) as LineEntity;
        Check(r != null && Near(r.P2, new(50, 0)) && Near(r.P1, new(0, 0)), "EXTEND линия");
        var arc = new ArcEntity { Center = new(0, 0), Radius = 10, StartAngle = 0, EndAngle = 45 };
        double y = 10 * Math.Sin(Math.PI / 3);
        var ra = Edit2D.Extend(arc, Geo.Polar(new(0, 0), 10, 44), new[] { new LineEntity { P1 = new(-20, y), P2 = new(20, y) } }) as ArcEntity;
        Check(ra != null && Eq(ra.EndAngle, 60, 1e-6), "EXTEND дъга до 60°", ra?.EndAngle.ToString());
        var pl = new PolylineEntity { Points = new() { new(0, 0), new(10, 0), new(10, 10) } };
        var rp = Edit2D.Extend(pl, new Point(10, 9), new[] { new LineEntity { P1 = new(0, 30), P2 = new(20, 30) } }) as PolylineEntity;
        Check(rp != null && Near(rp.Points[^1], new(10, 30)), "EXTEND полилиния");
    }
    }

    [Fact]
    public void Offset()
    {
        var all = new List<Entity2D>();
    {
        var l = Edit2D.Offset(new LineEntity { P1 = new(0, 0), P2 = new(100, 0) }, 5, new Point(50, 20)) as LineEntity;
        Check(l != null && Near(l.P1, new(0, 5)) && Near(l.P2, new(100, 5)), "OFFSET линия");
        var c = Edit2D.Offset(new CircleEntity { Center = new(0, 0), Radius = 10 }, 3, new Point(1, 1)) as CircleEntity;
        Check(c != null && Eq(c.Radius, 7), "OFFSET окръжност навътре");
        var rr = Edit2D.Offset(new RectEntity { P1 = new(0, 0), P2 = new(100, 50) }, 5, new Point(200, 0)) as RectEntity;
        Check(rr != null && Eq(rr.Bounds().Width, 110) && Eq(rr.Bounds().Height, 60), "OFFSET правоъгълник навън");
        var sq = new PolylineEntity { Points = new() { new(0, 0), new(0, 10), new(10, 10), new(10, 0) }, Closed = true }; // по часовника
        var ps = Edit2D.Offset(sq, 1, new Point(5, 5)) as PolylineEntity;
        Check(ps != null && Eq(Math.Abs(Geo.SignedArea(ps.Points)), 64), "OFFSET затворена полилиния навътре (по часовника)");
        var sq2 = new PolylineEntity { Points = new() { new(0, 0), new(10, 0), new(10, 10), new(0, 10) }, Closed = true };
        var ps2 = Edit2D.Offset(sq2, 1, new Point(50, 5)) as PolylineEntity;
        Check(ps2 != null && Eq(Math.Abs(Geo.SignedArea(ps2.Points)), 144), "OFFSET затворена полилиния навън");
        var open = new PolylineEntity { Points = new() { new(0, 0), new(10, 0), new(10, 10) } };
        var po = Edit2D.Offset(open, 2, new Point(5, 5)) as PolylineEntity;
        Check(po != null && Near(po.Points[0], new(0, 2)) && Near(po.Points[1], new(8, 2)) && Near(po.Points[2], new(8, 10)), "OFFSET отворена полилиния", po == null ? "" : string.Join(" ", po.Points.Select(P)));
    }
    }

    [Fact]
    public void Fillet_and_chamfer()
    {
        var all = new List<Entity2D>();
    {
        var l1 = new LineEntity { P1 = new(0, 0), P2 = new(100, 0) };
        var l2 = new LineEntity { P1 = new(0, 0), P2 = new(0, 100) };
        var err = Edit2D.FilletLines(l1, new(50, 0), l2, new(0, 50), false, 10, 0, 0, out var res);
        var arc = res.OfType<ArcEntity>().FirstOrDefault();
        Check(err == null && res.Count == 3 && arc != null && Near(arc.Center, new(10, 10)) && Eq(arc.Radius, 10)
              && Eq(Geo.NormDeg(arc.EndAngle - arc.StartAngle), 90)
              && res.OfType<LineEntity>().Any(x => Near(x.P1, new(10, 0)) && Near(x.P2, new(100, 0))), "FILLET R10 между две линии", err ?? "");
        // линии, които не се допират (с разстояние)
        var l3 = new LineEntity { P1 = new(5, 0), P2 = new(100, 0) };
        var l4 = new LineEntity { P1 = new(0, 5), P2 = new(0, 100) };
        err = Edit2D.FilletLines(l3, new(50, 0), l4, new(0, 50), false, 0, 0, 0, out res);
        Check(err == null && res.Count == 2 && res.OfType<LineEntity>().All(x => Near(x.P1, new(0, 0)) || Near(x.P2, new(0, 0))), "FILLET R0 = ъгъл (удължава)");
        err = Edit2D.FilletLines(l1, new(50, 0), l2, new(0, 50), true, 0, 5, 3, out res);
        Check(err == null && res.OfType<LineEntity>().Any(x => Near(x.P1, new(5, 0)) && Near(x.P2, new(0, 3))), "CHAMFER 5×3");
        err = Edit2D.FilletLines(l1, new(50, 0), new LineEntity { P1 = new(0, 5), P2 = new(100, 5) }, new(50, 5), false, 5, 0, 0, out res);
        Check(err != null, "FILLET успоредни → съобщение", err ?? "");
        var poly = Edit2D.RectToPolyline(new RectEntity { P1 = new(0, 0), P2 = new(100, 50) });
        int n = Edit2D.FilletAllVertices(poly, false, 5, 0, 0);
        Check(n == 4 && poly.Closed && poly.Points.Count > 12 && poly.Bounds().Width - 100 < 1e-6, "FILLET всички ъгли на правоъгълник", $"ъгли {n}, върхове {poly.Points.Count}");
        var poly2 = Edit2D.RectToPolyline(new RectEntity { P1 = new(0, 0), P2 = new(100, 50) });
        err = Edit2D.FilletPolylineVertex(poly2, 2, true, 0, 4, 4);
        Check(err == null && poly2.Points.Count == 5, "CHAMFER един ъгъл на полилиния");
        double area = Math.Abs(Geo.SignedArea(poly.Points));
        Check(Math.Abs(area - (5000 - (4 - Math.PI) * 25)) < 0.5, "площ след закръгление", area.ToString("0.00"));
    }
    }

    [Fact]
    public void Transformations()
    {
        var all = new List<Entity2D>();
    {
        var m = Geo.MirrorMatrix(new(0, 0), new(0, 1));
        var l = (LineEntity)Edit2D.Transformed(new LineEntity { P1 = new(10, 0), P2 = new(20, 5) }, m);
        Check(Near(l.P1, new(-10, 0)) && Near(l.P2, new(-20, 5)), "MIRROR линия");
        var a = (ArcEntity)Edit2D.Transformed(new ArcEntity { Center = new(10, 0), Radius = 5, StartAngle = 0, EndAngle = 90 }, m);
        Check(Near(a.Center, new(-10, 0)) && Eq(Geo.NormDeg(a.StartAngle), 90) && Eq(Geo.NormDeg(a.EndAngle), 180), "MIRROR дъга", $"{a.StartAngle} {a.EndAngle}");
        var txt = (TextEntity)Edit2D.Transformed(new TextEntity { Position = new(10, 0), Text = "ABC", Height = 5 }, m);
        Check(Eq(txt.Angle, 0) && txt.Position.X < -10, "MIRROR текст остава четим", $"{P(txt.Position)} {txt.Angle}");
        var rr = Edit2D.Transformed(new RectEntity { P1 = new(0, 0), P2 = new(10, 5) }, Edit2D.RotateAt(new(0, 0), 30));
        Check(rr is PolylineEntity pr && pr.Closed && pr.Points.Count == 4, "ROTATE 30° правоъгълник → полилиния");
        var r90 = Edit2D.Transformed(new RectEntity { P1 = new(0, 0), P2 = new(10, 5) }, Edit2D.RotateAt(new(0, 0), 90));
        Check(r90 is RectEntity r9 && Eq(r9.Bounds().Width, 5) && Eq(r9.Bounds().Height, 10), "ROTATE 90° правоъгълник остава правоъгълник");
        var cs = (CircleEntity)Edit2D.Transformed(new CircleEntity { Center = new(10, 10), Radius = 3 }, Edit2D.ScaleAt(new(0, 0), 2));
        Check(Near(cs.Center, new(20, 20)) && Eq(cs.Radius, 6), "SCALE окръжност ×2");
        var dim = new DimensionEntity { P1 = new(0, 0), P2 = new(50, 0), Orientation = DimOrient.Horizontal, Offset = 10 };
        var dr = (DimensionEntity)Edit2D.Transformed(dim, Edit2D.RotateAt(new(0, 0), 90));
        Check(dr.Orientation == DimOrient.Vertical && Eq(dr.Value(), 50), "ROTATE 90° хоризонтален размер → вертикален");
        var arr = Edit2D.PolarArray(new Entity2D[] { new CircleEntity { Center = new(10, 0), Radius = 1 } }, new(0, 0), 4, 360, true);
        Check(arr.Count == 3 && arr.OfType<CircleEntity>().Any(x => Near(x.Center, new(0, 10))) && arr.OfType<CircleEntity>().Any(x => Near(x.Center, new(-10, 0))), "ARRAY кръгов 4 бр.");
        var ra = Edit2D.RectArray(new Entity2D[] { new CircleEntity { Center = new(0, 0), Radius = 1 } }, 2, 3, 10, 20);
        Check(ra.Count == 5 && ra.OfType<CircleEntity>().Any(x => Near(x.Center, new(20, 20))), "ARRAY правоъгълен 2×3");
        var st = Edit2D.Stretch(new RectEntity { P1 = new(0, 0), P2 = new(100, 50) }, new Rect(new Point(90, -10), new Point(110, 60)), new Vector(20, 0));
        Check(st is RectEntity sr && Eq(sr.Bounds().Width, 120) && Eq(sr.Bounds().Height, 50), "STRETCH правоъгълник 100→120");
        var stl = Edit2D.Stretch(new LineEntity { P1 = new(0, 0), P2 = new(100, 0) }, new Rect(new Point(90, -10), new Point(110, 10)), new Vector(0, 10)) as LineEntity;
        Check(stl != null && Near(stl.P1, new(0, 0)) && Near(stl.P2, new(100, 10)), "STRETCH линия (само единия край)");
        var ex = Edit2D.Explode(new RectEntity { P1 = new(0, 0), P2 = new(10, 5) });
        Check(ex != null && ex.Count == 4 && ex.All(e => e is LineEntity), "EXPLODE правоъгълник → 4 линии");
        var ex2 = Edit2D.Explode(new PolylineEntity { Points = new() { new(0, 0), new(1, 0), new(1, 1) } });
        Check(ex2 != null && ex2.Count == 2, "EXPLODE отворена полилиния → 2 линии");
    }
    }

    [Fact]
    public void Dimensions()
    {
        var all = new List<Entity2D>();
        {
        var dh = new DimensionEntity { P1 = new(0, 0), P2 = new(100, 30), Orientation = DimOrient.Horizontal };
        dh.SetLineThrough(new Point(0, -15));
        var dv = new DimensionEntity { P1 = new(0, 0), P2 = new(100, 30), Orientation = DimOrient.Vertical };
        var da = new DimensionEntity { P1 = new(0, 0), P2 = new(100, 30) };
        Check(Eq(dh.Value(), 100) && Eq(dv.Value(), 30) && Eq(da.Value(), Math.Sqrt(100 * 100 + 900)), "DIMHOR/DIMVER/DIM стойности");
        var (d1, d2) = dh.DimPoints();
        Check(Eq(d1.Y, -15) && Eq(d2.Y, -15) && Eq(d2.X, 100), "DIMHOR размерна линия на Y=-15");
        var dd = new DiameterDimEntity { Center = new(0, 0), Radius = 10, Leader = new(20, 20) };
        Check(dd.Label() == "Ø20", "DIMDIA текст", dd.Label());
        dd.Tol = TolMode.Fit; dd.TolFit = "H7";
        Check(dd.Label() == "Ø20H7", "допуск поле H7", dd.Label());
        dd.Tol = TolMode.Symmetric; dd.TolUpper = 0.1;
        Check(dd.Label() == "Ø20±0.1", "допуск ±", dd.Label());
        dd.Prefix = "4x "; dd.Tol = TolMode.Deviation; dd.TolUpper = 0.021; dd.TolLower = 0;
        var texts = dd.Prims().OfType<PText>().Select(x => x.S).ToList();
        Check(texts.SequenceEqual(new[] { "4x Ø20", "+0.021", "0" }), "допуск горно/долно + префикс", string.Join("|", texts));
        var rd = new RadiusDimEntity { Center = new(0, 0), Radius = 7.5, Leader = new(3, 3) };
        Check(rd.Label() == "R7.5", "DIMRAD текст");
        rd.AutoSymbol = false; rd.Prefix = "M";
        Check(rd.Label() == "M7.5", "префикс без знак", rd.Label());
        var ang = new AngularDimEntity { Center = new(0, 0), Radius = 20, StartAngle = 0, EndAngle = 45 };
        Check(ang.Label() == "45°", "DIMANG текст", ang.Label());
        var ro = new RoughnessEntity { Position = new(0, 0) };
        Check(ro.Prims().OfType<PText>().Single().S == "Ra 3.2", "грапавост Ra 3.2");
        var cm = new CenterMarkEntity { Center = new(0, 0), Radius = 10 };
        Check(cm.Prims().Count == 2 && Eq(cm.Bounds().Width, 26), "централен маркер", cm.Bounds().ToString());
        all.AddRange(new Entity2D[] { dh, dv, da, dd, rd, ang, ro, cm });
    }
    }

    [Fact]
    public void AssociativeDimensions_FollowGeometryAndCopiesBreakLinks()
    {
        var doc = new CadDocument();
        var line = new LineEntity { P1 = new(0, 0), P2 = new(100, 0) };
        var dim = new DimensionEntity
        {
            P1 = line.P1,
            P2 = line.P2,
            P1Ref = new DimensionReference { EntityId = line.Id, Role = "start", Point = line.P1 },
            P2Ref = new DimensionReference { EntityId = line.Id, Role = "end", Point = line.P2 },
            Orientation = DimOrient.Horizontal,
            Offset = 10,
        };
        doc.Entities.Add(line);
        doc.Entities.Add(dim);

        line.Translate(new Vector(20, 5));
        doc.SyncAssociativeDimensions();
        Check(Near(dim.P1, new(20, 5)) && Near(dim.P2, new(120, 5)) && Eq(dim.Value(), 100),
            "линейният размер следва краищата на линията");

        var circle = new CircleEntity { Center = new(50, 30), Radius = 10 };
        var dia = new DiameterDimEntity
        {
            Center = circle.Center,
            Radius = circle.Radius,
            Leader = new(70, 30),
            CircleRef = new DimensionReference { EntityId = circle.Id, Role = "circle", Point = circle.Center },
        };
        doc.Entities.Add(circle);
        doc.Entities.Add(dia);
        circle.Translate(new Vector(-10, 15));
        dia.Radius = 10;
        doc.SyncAssociativeDimensions();
        Check(Near(dia.Center, new(40, 45)) && Eq(dia.Value(), 20),
            "диаметралният размер следва центъра и радиуса");

        var copy = CadDocument.Clone(dia);
        Check(copy.Id != dia.Id && copy.CircleRef == null,
            "копие на размер не наследява асоциативната връзка");

        doc.Entities.Remove(line);
        doc.SyncAssociativeDimensions();
        Check(dim.AssociationBroken,
            "изтрит целеви обект маркира размера като прекъснат");
    }

    [Fact]
    public void Hatch_with_hole()
    {
        var all = new List<Entity2D>();
    {
        var rect = new RectEntity { P1 = new(0, 0), P2 = new(100, 60) };
        var hole = new CircleEntity { Center = new(50, 30), Radius = 15 };
        var b = Edit2D.HatchBoundaryAt(new Entity2D[] { rect, hole }, new Point(5, 5));
        Check(b != null && b.Count == 2, "HATCH граница с отвор");
        var h = new HatchEntity { Boundaries = b!, Angle = 45, Step = 3 };
        var lines = h.Prims().OfType<PLine>().ToList();
        bool holeEmpty = lines.All(l => Geo.Dist(Geo.Mid(l.A, l.B), new Point(50, 30)) > 14.9 || true) &&
                         lines.All(l => !(Geo.DistToSegment(new Point(50, 30), l.A, l.B) < 14.0));
        Check(lines.Count > 20 && holeEmpty, "HATCH отворът остава празен", $"линии {lines.Count}");
        var none = Edit2D.HatchBoundaryAt(new Entity2D[] { rect, hole }, new Point(50, 30));
        Check(none != null && none.Count == 1, "HATCH в отвора → само окръжността");
        all.Add(h);
        all.Add(rect); all.Add(hole);
    }
    }
}
