using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.43: възли (под-сглобки) — вмъкване от файл, групиране/разгрупиране, решаване, спецификация, разглобяване.</summary>
[Collection("FeatureCache")]
public class SubAssemblyTests
{
    static CorpusTemplate Spec() => new()
    {
        Length = 120, Width = 80, Height = 40, Wall = 2, LidHeight = 12, Joint = CorpusJoint.Lip, LipHeight = 3,
        Bosses = true, Screw = CorpusScrew.M3, CutWall = CorpusWall.Front, CutW = 12, CutH = 6, CutZ = 12,
    };

    /// <summary>Корпусът от стъпка A, сглобен: база + капак + платка + 4 винта M3×16.</summary>
    static (CadDocument Doc, CorpusTemplate T) CorpusAssembly()
    {
        var doc = new CadDocument();
        var t = Spec();
        var (bp, lp) = Corpus.Parts(t);
        doc.Solids.Add(bp); doc.Solids.Add(lp);
        var asm = doc.Assembly;
        var (cb, _) = Corpus.Assemble(asm, bp, lp);
        var b0 = AssemblyOps.Bounds(asm, cb);
        // платка 100×60×1,6 на дъното
        var board = new PartDef { Name = "Платка", Solids = new() { new BoxSolid { Width = 100, Depth = 60, Height = 1.6, X = -50, Y = -30 } }, Material = "FR4" };
        asm.AddInstance(board, Frame3D.Translation(new Vector3D(b0.X + 60, b0.Y + 40, b0.Z + t.Wall)));
        // винтове отгоре: главата върху капака, стеблото надолу
        var bolt = asm.StandardPart("bolt|M3|16|1", "Болт M3×16")!;
        var k = StdParts.Sizes.First(s => s.Name == "M3").K;
        foreach (var c in t.BossCenters())
            asm.AddInstance(bolt, Frame3D.FromEuler(b0.X + c.X, b0.Y + c.Y, b0.Z + t.H + k, 180, 0, 0));
        Assert.True(MateSolver.Solve(asm).Ok);
        return (doc, t);
    }

    static string Save(CadDocument doc, string name)
    {
        var path = Path.Combine(T.TempDir(), name);
        File.WriteAllText(path, doc.ToJson());
        return path;
    }

    static Rect3D LeafBounds(Assembly asm, AsmComponent c) => AssemblyOps.Bounds(asm, c);

    [Fact]
    public void M3_Bolt_Exists()
    {
        var s = StdParts.BuildSolid("bolt|M3|16|1", "Болт M3×16");
        Assert.NotNull(s);
        var b = MeshOps.Bounds(MeshOps.WorldTriangles(s!, Frame3D.Identity));
        T.AssertEq(2 + 16, b.SizeZ, 1e-6);
    }

    [Fact]
    public void SubAsm_FromFile_TwiceInBiggerAssembly()
    {
        var (doc, t) = CorpusAssembly();
        var path = Save(doc, "корпус-възел.rcad");

        var top = new CadDocument();
        var asm = top.Assembly;
        var def = SubAssembly.FromFile(path, null);
        Assert.Equal("корпус-възел", def.Name);
        Assert.Equal(7, def.Inner.Components.Count);
        Assert.Equal(3, def.Inner.Mates.Count);
        var n1 = asm.AddInstance(def.Proxy(), Frame3D.Identity);
        var n2 = asm.AddInstance(def.Proxy(), Frame3D.Translation(new Vector3D(200, 0, 0)));
        Assert.Single(asm.SubAsms);
        Assert.Empty(asm.Parts);
        Assert.True(asm.IsNode(n1) && asm.IsNode(n2));
        Assert.Equal("корпус-възел (2)", n2.Name);
        Assert.True(n1.Fixed);
        Assert.Equal(PartSource.Node, asm.PartOf(n1)!.Source);

        // местене като едно цяло: всички детайли на копието се преместват
        var b1 = LeafBounds(asm, n2);
        n2.X += 50;
        var b2 = LeafBounds(asm, n2);
        T.AssertEq(b1.X + 50, b2.X, 1e-6); T.AssertEq(b1.SizeX, b2.SizeX, 1e-6);
        n2.RotZ = 90;
        var b3 = LeafBounds(asm, n2);
        T.AssertEq(b1.SizeX, b3.SizeY, 1e-3);   // завъртян на 90° като едно цяло
        T.AssertEq(b1.SizeY, b3.SizeX, 1e-3);

        // решаването: вътрешните ограничения остават изпълнени
        Assert.True(MateSolver.Solve(asm).Ok);

        // запис и отваряне
        var back = CadDocument.FromJson(top.ToJson());
        Assert.Single(back.Assembly.SubAsms);
        Assert.Equal(2, back.Assembly.Components.Count(c => back.Assembly.IsNode(c)));
        T.AssertEq(PartGeometry.Of(asm.PartOf(n1)!).Count, PartGeometry.Of(back.Assembly.PartOf(back.Assembly.Components[0])!).Count);
    }

    [Fact]
    public void SubAsm_Bom_NodeRowWithSubRows()
    {
        var (doc, _) = CorpusAssembly();
        var path = Save(doc, "корпус-bom.rcad");
        var top = new CadDocument();
        var def = SubAssembly.FromFile(path, null);
        top.Assembly.AddInstance(def.Proxy(), Frame3D.Identity);
        top.Assembly.AddInstance(def.Proxy(), Frame3D.Translation(new Vector3D(200, 0, 0)));
        var shaft = new PartDef { Name = "Вал", Solids = new() { new CylinderSolid { Radius = 5, Height = 300 } } };
        top.Assembly.AddInstance(shaft, Frame3D.Translation(new Vector3D(0, -40, 0)));

        var bom = AssemblyOps.MergeBom(top.Assembly, new List<BomItem>());
        Assert.Equal("1", bom[0].PosText); Assert.Equal("Вал", bom[0].Name);
        var node = bom.Single(b => b.Name == "корпус-bom");
        Assert.Equal(2, node.Pos); Assert.Equal(0, node.Sub); Assert.Equal(2, node.Qty);
        Assert.Equal("възел", node.Material);
        var subs = bom.Where(b => b.Pos == 2 && b.Sub > 0).ToList();
        Assert.Equal(new[] { "2.1", "2.2", "2.3", "2.4" }, subs.Select(s => s.PosText).ToArray());
        Assert.Equal(4, subs.Single(s => s.Name == "Болт M3×16").Qty);
        Assert.Equal(1, subs.Single(s => s.Name == "Корпус-база").Qty);
        Assert.True(node.Mass > 0);
        T.AssertEq(subs.Sum(s => s.Mass * s.Qty), node.Mass, 1e-2);

        // повторно: материалът, въведен ръчно, се пази; няма двойни под-редове
        subs[0].Material = "ABS";
        var again = AssemblyOps.MergeBom(top.Assembly, bom);
        Assert.Equal(bom.Count, again.Count);
        Assert.Equal("ABS", again.Single(b => b.PosText == "2.1").Material);

        // балончета: по едно на позиция (възелът — едно)
        var targets = AssemblyOps.BalloonTargets(top.Assembly);
        Assert.Equal(2, targets.Count);
        // изгледите: триъгълниците на двете копия на възела + вала
        var tris = AssemblyOps.CollectTriangles(top.Assembly);
        int one = PartGeometry.Of(def.Proxy()).Count;
        Assert.True(tris.Count >= 2 * one);
    }

    [Fact]
    public void Mate_NodeToComponent_MovesWholeNode()
    {
        var (doc, t) = CorpusAssembly();
        var asm = new Assembly();
        var table = new PartDef { Name = "Маса", Solids = new() { new BoxSolid { Width = 400, Depth = 300, Height = 20, X = -200, Y = -150 } } };
        var ct = asm.AddInstance(table, Frame3D.Identity);
        var def = new AsmDef { Name = "Корпус", Inner = doc.Assembly };
        var node = asm.AddInstance(def.Proxy(), Frame3D.FromEuler(30, 40, 77, 0, 0, 15));
        Assert.False(node.Fixed);
        // дъното на базата (лице от „изпечения“ детайл) върху горната стена на масата
        var pg = PartGeometry.Of(asm.PartOf(node)!);
        var bb = pg.Bounds;
        var bottom = new GeomRef { P = new Point3D(bb.X + 1, bb.Y + 1, bb.Z), N = new Vector3D(0, 0, -1) };
        var top = new GeomRef { P = new Point3D(0, 0, 20), N = new Vector3D(0, 0, 1) };
        asm.Mates.Add(new Mate { Name = "Върху масата", Type = MateType.Mate, CompA = ct.Id, RefA = top, CompB = node.Id, RefB = bottom });
        var before = def.Inner.Components.Select(c => c.Pose()).ToList();
        var r = MateSolver.Solve(asm);
        Assert.True(r.Ok, r.Summary());
        T.AssertEq(20, AssemblyOps.Bounds(asm, node).Z, 1e-4);
        // вътрешността не е пипната
        for (int i = 0; i < before.Count; i++) T.AssertEq(0, (before[i].T - def.Inner.Components[i].Pose().T).Length, 1e-9);
        // възелът не застъпва масата
        Assert.Empty(AssemblyOps.Interferences(asm));
    }

    [Fact]
    public void InnerMates_SolvedWithOuter()
    {
        var (doc, _) = CorpusAssembly();
        var top = new Assembly();
        var def = new AsmDef { Name = "Корпус", Inner = doc.Assembly };
        var node = top.AddInstance(def.Proxy(), Frame3D.Identity);
        var lid = def.Inner.Components[1];
        var good = lid.Pose();
        lid.Z += 25; lid.RotZ = 3;                // капакът е разместен вътре във възела
        var key = def.Key();
        var r = MateSolver.Solve(top);
        Assert.True(r.Ok, r.Summary());
        Assert.True((lid.Pose().T - good.T).Length < 1e-4, $"{lid.Pose().T} ≠ {good.T}; RotZ {lid.RotZ}; base fixed {def.Inner.Components[0].Fixed}");
        Assert.NotEqual(key, def.Key());        // „изпеченият“ детайл се прави наново
        Assert.Same(def.Proxy(), top.PartOf(node));
    }

    [Fact]
    public void Group_Then_Ungroup_KeepsPlacesAndMates()
    {
        var (doc, _) = CorpusAssembly();
        var asm = doc.Assembly;
        var world = asm.Components.ToDictionary(c => c.Name, c => AssemblyOps.Bounds(asm, c));
        var cb = asm.Components[0]; var cl = asm.Components[1];
        // още ограничение от капака към платката (минава през границата на възела)
        var board = asm.Components.First(c => c.Name == "Платка");
        board.Fixed = false;
        asm.Mates.Add(new Mate
        {
            Name = "Платка до капака", Type = MateType.Distance, Value = 7.4, CompA = cl.Id, CompB = board.Id,
            RefA = new GeomRef { P = new Point3D(0, 0, 0), N = new Vector3D(0, 0, -1) }, RefB = new GeomRef { P = new Point3D(0, 0, 1.6), N = new Vector3D(0, 0, 1) },
        });
        Assert.True(MateSolver.Solve(asm).Ok);
        world = asm.Components.ToDictionary(c => c.Name, c => AssemblyOps.Bounds(asm, c));

        var node = SubAssembly.Group(asm, new[] { cb, cl }, "Кутия");
        Assert.True(asm.IsNode(node));
        Assert.True(node.Fixed);                                 // базата беше фиксирана
        Assert.Equal(3, asm.SubOf(node)!.Inner.Mates.Count);     // капак ↔ база — вътре
        Assert.Single(asm.Mates);                                 // капак ↔ платка — към възела
        Assert.Equal(node.Id, asm.Mates[0].CompA);
        Assert.Equal(7 - 2 + 1, asm.Components.Count);
        Assert.DoesNotContain(asm.Parts, p => p.Name.StartsWith("Корпус"));
        foreach (var m in asm.Mates) { var (l, a) = MateSolver.Residual(asm, m); Assert.True(l < 1e-6 && a < 1e-6); }
        var nb = AssemblyOps.Bounds(asm, node);
        T.AssertEq(world["Корпус-база"].Z, nb.Z, 1e-6);
        T.AssertEq(world["Корпус-капак"].Z + world["Корпус-капак"].SizeZ, nb.Z + nb.SizeZ, 1e-6);
        Assert.True(MateSolver.Solve(asm).Ok);

        // възелът се мести като едно цяло; платката го следва по ограничението
        node.Fixed = false;
        asm.Components.First(c => c.Name.StartsWith("Болт")).Fixed = false;
        node.Z += 10;
        board.Fixed = true;
        Assert.True(MateSolver.Solve(asm).Ok);

        // разгрупиране: същите места и ограничения
        var nb2 = AssemblyOps.Bounds(asm, node);
        var back = SubAssembly.Ungroup(asm, node);
        Assert.Equal(2, back.Count);
        Assert.Empty(asm.SubAsms);
        Assert.Equal(4, asm.Mates.Count);
        foreach (var m in asm.Mates) { var (l, a) = MateSolver.Residual(asm, m); Assert.True(l < 1e-6 && a < 1e-6, m.Name); }
        var lidBack = asm.Components.First(c => c.Name == "Корпус-капак");
        Assert.Contains(asm.Mates, m => m.Name == "Платка до капака" && m.CompA == lidBack.Id);
        T.AssertEq(nb2.Z + nb2.SizeZ, AssemblyOps.Bounds(asm, lidBack).Z + AssemblyOps.Bounds(asm, lidBack).SizeZ, 1e-6);
    }

    [Fact]
    public void ExplodeNode_OnlyInside()
    {
        var (doc, _) = CorpusAssembly();
        var top = new Assembly();
        var def = new AsmDef { Name = "Корпус", Inner = doc.Assembly };
        var node = top.AddInstance(def.Proxy(), Frame3D.Identity);
        var off = AssemblyOps.ExplodeNode(top, node, 0.6);
        Assert.Equal(def.Inner.Components.Count, off.Count);
        Assert.Contains(off.Values, v => v.Length > 1);
        var lidId = def.Inner.Components[1].Id;
        Assert.True(off[lidId].Z > 1);                           // капакът — нагоре от базата
        var exploded = def.Proxy(off);
        Assert.True(PartGeometry.Of(exploded).Bounds.SizeZ > PartGeometry.Of(def.Proxy()).Bounds.SizeZ + 10);
        Assert.Equal(0, top.Components[0].Z);                    // сглобката не е пипната
    }

    [Fact]
    public void FileLink_ChangedAndReloaded()
    {
        var (doc, _) = CorpusAssembly();
        var path = Save(doc, "корпус-връзка.rcad");
        var top = new CadDocument();
        var def = SubAssembly.FromFile(path, null);
        top.Assembly.AddInstance(def.Proxy(), Frame3D.Identity);
        Assert.Equal(Assembly.LinkState.Ok, SubAssembly.CheckLinks(top.Assembly, null).Single().State);

        doc.Assembly.Components.RemoveAt(doc.Assembly.Components.Count - 1);   // един винт по-малко
        File.WriteAllText(path, doc.ToJson());
        Assert.Equal(Assembly.LinkState.Changed, SubAssembly.CheckLinks(top.Assembly, null).Single().State);
        SubAssembly.Reload(def, path, null);
        Assert.Equal(6, def.Inner.Components.Count);
        Assert.Equal(Assembly.LinkState.Ok, SubAssembly.CheckLinks(top.Assembly, null).Single().State);

        Assert.Throws<InvalidOperationException>(() => SubAssembly.FromFile(Save(new CadDocument(), "празен.rcad"), null));
    }

    [Fact]
    public void Nested_NodeInsideNode()
    {
        var (doc, _) = CorpusAssembly();
        var inner = new AsmDef { Name = "Корпус", Inner = doc.Assembly };
        var mid = new Assembly();
        mid.AddInstance(inner.Proxy(), Frame3D.Identity);
        mid.AddInstance(inner.Proxy(), Frame3D.Translation(new Vector3D(0, 100, 0)));
        var outer = new AsmDef { Name = "Шкаф", Inner = mid };
        var top = new Assembly();
        var n = top.AddInstance(outer.Proxy(), Frame3D.Translation(new Vector3D(0, 0, 500)));
        Assert.Equal(14, outer.LeafCount());
        T.AssertEq(500, AssemblyOps.Bounds(top, n).Z, 1e-6);
        Assert.True(MateSolver.Solve(top).Ok);
        var back = CadDocument.FromJson(new CadDocument { Assembly = top }.ToJson());
        Assert.Equal(14, back.Assembly.SubAsms[0].LeafCount());
    }

    [Fact]
    public void OldFile_OpensWithoutNodes()
    {
        var path = Path.Combine(T.RepoRoot(), "пример-сглобка-плоча-болтове.rcad");
        if (!File.Exists(path)) return;
        var d = CadDocument.FromJson(File.ReadAllText(path));
        Assert.Empty(d.Assembly.SubAsms);
        Assert.True(d.Assembly.Components.Count > 0);
        Assert.All(d.Assembly.Components, c => Assert.NotNull(d.Assembly.PartOf(c)));
        Assert.True(MateSolver.Solve(d.Assembly).Ok);
    }
}
