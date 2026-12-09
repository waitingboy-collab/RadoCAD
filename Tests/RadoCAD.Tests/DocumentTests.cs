using System.Text;
using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Документ (.rcad JSON), стари файлове, слоеве, групи и стандартни детайли.</summary>
public class DocumentTests
{
    static bool Near(Point a, Point b, double t = 1e-6) => T.Near(a, b, t);
    static bool Eq(double a, double b, double t = 1e-6) => T.Eq(a, b, t);
    static void Check(bool ok, string name, string extra = "") => Assert.True(ok, $"{name} {extra}");

    [Fact]
    public void Standard_parts_to_3d()
    {
        var m10 = StdParts.Sizes.First(s => s.Name == "M10");
        foreach (var v in new[] { StdParts.View.Side, StdParts.View.Top })
        {
            var g = StdParts.Bolt(m10, 40, false, v);
            var spec = StdParts.PartSpec(g);
            Check(spec == "bolt|M10|40|0", "Болт: спецификация за 3D", spec ?? "null");
            var s = StdParts.BuildSolid(spec!, g.Name)!;
            var pos = s.BuildMesh().Positions.Select(p => p + new System.Windows.Media.Media3D.Vector3D(s.X, s.Y, s.Z)).ToList();
            double e = m10.S / Math.Cos(Math.PI / 6);
            Check(Eq(pos.Min(p => p.Z), 0, 1e-3) && Eq(pos.Max(p => p.Z), m10.K + 40, 1e-3), "Болт 3D: височина k + L", $"{pos.Max(p => p.Z)}");
            Check(Eq(pos.Max(p => p.X), e / 2, 1e-3) && Eq(pos.Min(p => p.X), -e / 2, 1e-3), "Болт 3D: главата е центрирана по оста");
        }
        // стар файл без поле Part — разпознава се по името
        Check(StdParts.PartSpec(new GroupEntity { Name = "Болт M12×55 ISO 4017" }) == "bolt|M12|55|1", "Болт: спецификация от името");
        Check(StdParts.PartSpec(new GroupEntity { Name = "Група 1" }) == null, "Обикновена група не е детайл");
        foreach (var g in new[] { StdParts.Nut(m10, StdParts.View.Side), StdParts.Washer(m10, StdParts.View.Top), StdParts.BearingPart(StdParts.Bearings62[4], StdParts.View.Side) })
        {
            var s = StdParts.BuildSolid(StdParts.PartSpec(g)!, g.Name);
            Check(s != null && s.BuildMesh().TriangleIndices.Count > 0, $"{g.Name}: 3D тяло");
        }
    }

    [Fact]
    public void Standard_parts_dimensions()
    {
    {
        var m12 = StdParts.Sizes.First(s => s.Name == "M12");
        var bolt = StdParts.Bolt(m12, 50, false, StdParts.View.Side);
        var bb = bolt.Bounds();
        double e = 18 / Math.Cos(Math.PI / 6);
        Check(Eq(bb.Height, e, 1e-6) && bb.Right >= 50 && Eq(bb.Left, -7.5 - 3), "Болт M12×50 отстрани: глава e = s/cos30°, k = 7.5", $"{bb}");
        var thinY = new[] { bolt }.Leaves().OfType<LineEntity>().Where(l => l.Layer == "Тънки").Select(l => Math.Abs(l.P1.Y)).Distinct().ToList();
        Check(thinY.Count == 1 && Eq(thinY[0], (12 - 1.2269 * 1.75) / 2, 1e-6), "Болт: резба с тънка линия на d1");
        var thrStart = new[] { bolt }.Leaves().OfType<LineEntity>().FirstOrDefault(l => l.Layer == "Тънки")!;
        Check(Eq(Math.Min(thrStart.P1.X, thrStart.P2.X), 50 - 30, 1e-6), "Болт ISO 4014: дължина на резбата b = 2d+6 = 30");
        var full = StdParts.Bolt(m12, 50, true, StdParts.View.Side);
        Check(new[] { full }.Leaves().OfType<LineEntity>().Any(l => l.Layer == "Тънки" && Eq(Math.Min(l.P1.X, l.P2.X), 0)), "Болт ISO 4017: резба по цялата дължина");
        var nutTop = StdParts.Nut(StdParts.Sizes.First(s => s.Name == "M6"), StdParts.View.Top);
        Check(nutTop.Children.OfType<PolylineEntity>().Any(p => p.Points.Count == 6) && nutTop.Children.OfType<ArcEntity>().Any(a => Eq(a.Radius, 3) && a.Layer == "Тънки"), "Гайка M6 отгоре: шестостен + 3/4 тънка дъга на d");
        var w = StdParts.Washer(StdParts.Sizes.First(s => s.Name == "M16"), StdParts.View.Top);
        Check(w.Children.OfType<CircleEntity>().Select(c => c.Radius).OrderBy(x => x).SequenceEqual(new[] { 8.5, 15.0 }), "Шайба M16 (ISO 7089): Ø17 / Ø30");
        var b6204 = StdParts.Bearings62.First(b => b.Name == "6204");
        var bs = StdParts.BearingPart(b6204, StdParts.View.Side);
        var bsb = new[] { bs }.Leaves().Where(x => x.Layer == "Контур").Select(x => x.Bounds()).Aggregate(Rect.Empty, (a, r) => Rect.Union(a, r));
        Check(Eq(bsb.Width, 14, 1e-6) && Eq(bsb.Height, 47, 1e-6), "Лагер 6204 сечение: B = 14, D = 47", bsb.ToString());
        Check(bs.Children.OfType<HatchEntity>().Count() == 4 && bs.Children.OfType<CircleEntity>().Count() == 2, "Лагер: 4 щриховки (пръстени) и 2 сачми");
        Check(new[] { bs }.Leaves().OfType<HatchEntity>().All(h => h.Prims().Count > 3), "Лагер: щриховката има линии");
        var bt = StdParts.BearingPart(StdParts.Bearings63.First(b => b.Name == "6310"), StdParts.View.Top);
        Check(bt.Children.OfType<CircleEntity>().Any(c => Eq(c.Radius, 55)) && bt.Children.OfType<CircleEntity>().Any(c => Eq(c.Radius, 25)), "Лагер 6310 отгоре: Ø110 / Ø50");
        var rot = StdParts.Rotated(StdParts.Bolt(m12, 50, false, StdParts.View.Side), 90);
        var rb = rot.Bounds();
        Check(Eq(rb.Width, e, 1e-6) && rb.Bottom >= 50 && Eq(rb.Top, -10.5), "Детайл завъртян на 90°", rb.ToString());
        Check(StdParts.Sizes.Length == 13 && StdParts.Sizes.First().Name == "M3" && StdParts.Sizes.Last().Name == "M24", "Размери M3–M24");
    }
    }

    [Fact]
    public void Groups()
    {
    {
        var g = StdParts.Bolt(StdParts.Sizes.First(s => s.Name == "M8"), 30, false, StdParts.View.Side);
        var b0 = g.Bounds();
        g.Translate(new Vector(100, 20));
        Check(Near(g.Bounds().TopLeft, b0.TopLeft + new Vector(100, 20)), "Група: преместване на всички обекти");
        var c = CadDocument.Clone<Entity2D>(g);
        Check(c is GroupEntity cg && cg.Children.Count == g.Children.Count && cg.Name == g.Name, "Група: JSON копие");
        var ex = Edit2D.Explode(g)!;
        Check(ex.Count == g.Children.Count && ex.All(x => x is not GroupEntity), "Група: X разбива на обектите");
        var m = Geo.MirrorMatrix(new(0, 0), new(0, 1));
        var mg = Edit2D.Transformed(g, m);
        Check(Eq(mg.Bounds().Right, -b0.Left - 100, 1e-6), "Група: огледално");
        Check(Curves.Pieces(g).Count > 5, "Група: парчета за привличане/пресичане");
    }
    }

    [Fact]
    public void Json_layers_and_locking()
    {
    {
        var d = new CadDocument();
        d.Entities.Add(StdParts.Nut(StdParts.Sizes.First(s => s.Name == "M12"), StdParts.View.Side));
        d.Entities.Add(new BalloonEntity { Number = "3", Target = new(1, 1), Position = new(30, 30) });
        d.Bom.Add(new BomItem { Pos = 3, Name = "Гайка", Qty = 2, Material = "Стомана" });
        d.Layers[1].Locked = true;
        var js = d.ToJson();
        var d2 = CadDocument.FromJson(js);
        Check(d2.Entities[0] is GroupEntity && d2.Entities[1] is BalloonEntity bn && bn.Number == "3" && d2.Bom.Count == 1 && d2.Bom[0].Material == "Стомана" && d2.Layers[1].Locked,
            "JSON: група, балонче, спецификация, заключен слой");
        // „стар“ файл: същият формат без новите полета Bom и Locked
        var oldDoc = new CadDocument();
        oldDoc.Entities.Add(new LineEntity { P1 = new(0, 0), P2 = new(10, 0) });
        var node = System.Text.Json.Nodes.JsonNode.Parse(oldDoc.ToJson())!.AsObject();
        node.Remove("Bom");
        foreach (var l in node["Layers"]!.AsArray()) l!.AsObject().Remove("Locked");
        string old = node.ToJsonString();
        CadDocument? od = null;
        try { od = CadDocument.FromJson(old); } catch (Exception ex) { Console.WriteLine(ex.Message); }
        Check(od != null && od.Entities.Count == 1 && od.Bom.Count == 0 && !od.Layers[0].Locked, "JSON: стар файл (0.5) се отваря");
        Check(d.CountOn("Контур") > 0 && d.CountOn("Скрити") == 2, "Брой обекти на слой (вкл. в групи)", d.CountOn("Скрити").ToString());
        var dl = new CadDocument();
        var a = new LineEntity { P1 = new(0, 0), P2 = new(10, 0), Layer = "Тънки" };
        dl.Entities.Add(a);
        dl.Layers.First(l => l.Name == "Тънки").Locked = true;
        Check(!dl.Editable(a) && dl.Shown(a), "Заключен слой: видим, но не се избира");
    }
    }

    [Fact]
    public void Json_roundtrip_and_old_files()
    {
        var all = new List<Entity2D> {
            new LineEntity { P1 = new(0, 0), P2 = new(10, 0) }, new CircleEntity { Center = new(5, 5), Radius = 3 },
            new DiameterDimEntity { Center = new(0, 0), Radius = 10, Leader = new(20, 20), Tol = TolMode.Deviation, TolUpper = 0.021, TolLower = 0, Prefix = "4x " },
            new AngularDimEntity { Center = new(0, 0), Radius = 20, StartAngle = 0, EndAngle = 45 },
            new RoughnessEntity { Position = new(0, 0) }, new CenterMarkEntity { Center = new(0, 0), Radius = 10 },
            new HatchEntity { Boundaries = new() { new() { new(0, 0), new(10, 0), new(10, 10) } }, Angle = 45, Step = 3 } };
        var doc = new CadDocument();
        doc.Entities.AddRange(all);
        var json = doc.ToJson();
        var back = CadDocument.FromJson(json);
        Check(back.Entities.Count == all.Count && back.Entities.Select(e => e.GetType()).SequenceEqual(all.Select(e => e.GetType())), "JSON запис/четене");
        var dd2 = back.Entities.OfType<DiameterDimEntity>().Single();
        Check(dd2.Tol == TolMode.Deviation && Eq(dd2.TolUpper, 0.021) && dd2.Prefix == "4x ", "JSON допуск и префикс");
        Check(json.Contains("\"Tol\": \"Deviation\""), "enum като текст в JSON");
        var old = CadDocument.FromJson("{\"Version\":1,\"Entities\":[{\"type\":\"dim\",\"P1\":{\"X\":0,\"Y\":0},\"P2\":{\"X\":40,\"Y\":0},\"Offset\":8,\"TextHeight\":3.5,\"TextOverride\":\"\",\"Layer\":\"Размери\"}]}");
        var od = old.Entities.OfType<DimensionEntity>().Single();
        Check(od.Orientation == DimOrient.Aligned && Eq(od.Value(), 40) && od.Label() == "40" && Eq(od.DimPoints().D1.Y, 8), "стар размер (0.4) се отваря");
        var sample = CadDocument.FromJson(File.ReadAllText(Path.Combine(T.RepoRoot(), "пример-плоча-и-вал.rcad")));
        Check(sample.Entities.Count > 0, "примерният .rcad се отваря");
    }
}
