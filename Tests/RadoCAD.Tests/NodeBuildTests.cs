using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.52: сглобка чрез възли — нов празен възел, добави/извади, път на редакция, запис на възел като файл.</summary>
[Collection("FeatureCache")]
public class NodeBuildTests
{
    static readonly GeomRef Top = new() { P = new Point3D(10, 10, 10), N = new Vector3D(0, 0, 1) };
    static readonly GeomRef Bottom = new() { P = new Point3D(10, 10, 0), N = new Vector3D(0, 0, -1) };

    /// <summary>Три кутии 20×20×10 една върху друга: a (фиксирана) ← b ← c, с „Лице към лице“.</summary>
    static (Assembly Asm, AsmComponent A, AsmComponent B, AsmComponent C) Stack()
    {
        var asm = new Assembly();
        var part = new PartDef { Name = "Кутия", Solids = new() { new BoxSolid { Width = 20, Depth = 20, Height = 10 } } };
        var a = asm.AddInstance(part, Frame3D.Identity);
        var b = asm.AddInstance(part, Frame3D.Translation(new Vector3D(3, 4, 10)));
        var c = asm.AddInstance(part, Frame3D.Translation(new Vector3D(-2, 1, 20)));
        asm.Mates.Add(new Mate { Name = "Лице към лице 1", Type = MateType.Mate, CompA = a.Id, RefA = Top, CompB = b.Id, RefB = Bottom });
        asm.Mates.Add(new Mate { Name = "Лице към лице 2", Type = MateType.Mate, CompA = b.Id, RefA = Top, CompB = c.Id, RefB = Bottom });
        Assert.True(MateSolver.Solve(asm).Ok);
        return (asm, a, b, c);
    }

    static Point3D Min(Assembly asm, AsmComponent c) { var r = AssemblyOps.Bounds(asm, c); return new Point3D(r.X, r.Y, r.Z); }

    static void Near(Point3D e, Point3D a) => Assert.True((e - a).Length < 1e-6, $"очаквано {e}, получено {a}");

    static AsmComponent Inner(Assembly asm, AsmComponent node, string id) => asm.SubOf(node)!.Inner.Comp(id)!;

    [Fact]
    public void NewNode_IsEmptyComponent()
    {
        var asm = new Assembly();
        var n = SubAssembly.NewNode(asm, "Възел 1", Frame3D.Translation(new Vector3D(50, 0, 0)));
        Assert.True(asm.IsNode(n));
        Assert.True(n.Fixed);   // първият компонент в сглобката
        Assert.Empty(asm.SubOf(n)!.Inner.Components);
        Assert.True(AssemblyOps.Bounds(asm).IsEmpty);
        Assert.True(MateSolver.Solve(asm).Ok);
        // втори нов възел вече не е фиксиран
        Assert.False(SubAssembly.NewNode(asm, "Възел 2", Frame3D.Identity).Fixed);
    }

    [Fact]
    public void AddToNode_KeepsPlacesAndMovesMatesInside()
    {
        var (asm, a, b, c) = Stack();
        var pa = Min(asm, a); var pb = Min(asm, b); var pc = Min(asm, c);
        var node = SubAssembly.NewNode(asm, "Възел", Frame3D.Translation(new Vector3D(100, 0, 0)));
        var added = SubAssembly.AddToNode(asm, node, new[] { a, b });
        Assert.Equal(2, added.Count);
        var def = asm.SubOf(node)!;
        Assert.Equal(new[] { c.Id, node.Id }, asm.Components.Select(x => x.Id).ToArray());
        Assert.Single(def.Inner.Mates);                         // a↔b — вътрешно
        Assert.Single(asm.Mates);                               // b↔c → възел↔c
        Assert.Equal(node.Id, asm.Mates[0].CompA);
        Assert.Single(def.Inner.Components, x => x.Fixed);      // основа във възела
        Assert.Single(def.Inner.Parts);
        Assert.Single(asm.Parts);                               // c още ползва кутията

        // на същите места в света
        var r = MateSolver.Solve(asm);
        Assert.True(r.Ok, r.Summary());
        Near(pc, Min(asm, c));
        var nf = node.Pose();
        var ia = Inner(asm, node, a.Id); var ib = Inner(asm, node, b.Id);
        Near(pa, nf.Transform(Min(def.Inner, ia)));
        Near(pb, nf.Transform(Min(def.Inner, ib)));

        // възелът се вдига → c го следва по ограничението (лице към лице)
        node.Z += 30;
        node.Fixed = true;
        Assert.True(MateSolver.Solve(asm).Ok);
        Assert.True(Math.Abs(pc.Z + 30 - Min(asm, c).Z) < 1e-6);
    }

    [Fact]
    public void AddToNode_MateToNodeBecomesInner()
    {
        var (asm, a, b, c) = Stack();
        var node = SubAssembly.Group(asm, new[] { a, b }, "Възел");   // b↔c е вече към възела
        var pc = Min(asm, c);
        SubAssembly.AddToNode(asm, node, new[] { c });
        var def = asm.SubOf(node)!;
        Assert.Equal(3, def.Inner.Components.Count);
        Assert.Equal(2, def.Inner.Mates.Count);
        Assert.Empty(asm.Mates);
        Assert.All(def.Inner.Mates, m => Assert.NotNull(def.Inner.Comp(m.CompA)));
        Assert.True(MateSolver.Solve(asm).Ok);
        Near(pc, node.Pose().Transform(Min(def.Inner, Inner(asm, node, c.Id))));
        Assert.Single(asm.Components);
        Assert.Empty(asm.Parts);
    }

    [Fact]
    public void AddToNode_RefusesItself()
    {
        var (asm, a, b, _) = Stack();
        var node = SubAssembly.Group(asm, new[] { a, b }, "Възел");
        var copy = asm.AddInstance(asm.SubOf(node)!.Proxy(), Frame3D.Translation(new Vector3D(100, 0, 0)));
        Assert.Throws<InvalidOperationException>(() => SubAssembly.AddToNode(asm, node, new[] { copy }));
        // възел в друг възел — може
        var other = SubAssembly.NewNode(asm, "Голям", Frame3D.Identity);
        SubAssembly.AddToNode(asm, other, new[] { node, copy });
        var big = asm.SubOf(other)!;
        Assert.Equal(2, big.Inner.Components.Count);
        Assert.Single(big.Inner.SubAsms);
        Assert.Equal(4, big.LeafCount());
        Assert.Throws<InvalidOperationException>(() => SubAssembly.AddToNode(big.Inner, big.Inner.Components[0], new[] { big.Inner.Components[1] }));
    }

    [Fact]
    public void TakeOut_KeepsPlaceAndTurnsInnerMateToNodeMate()
    {
        var (asm, a, b, c) = Stack();
        var node = SubAssembly.Group(asm, new[] { a, b, c }, "Възел");
        node.X += 40; node.RotZ = 90;     // възелът е преместен и завъртян
        var def = asm.SubOf(node)!;
        var ic = def.Inner.Comp(c.Id)!;
        var expected = node.Pose().Compose(ic.Pose());
        var back = SubAssembly.TakeOut(asm, node, new[] { ic });
        var nc = Assert.Single(back);
        Assert.Equal(2, def.Inner.Components.Count);
        Assert.Single(def.Inner.Mates);
        var m = Assert.Single(asm.Mates);                 // b↔c → възел↔c
        Assert.Equal(node.Id, m.CompA);
        Assert.Equal(nc.Id, m.CompB);
        Assert.Equal(new[] { node.Id, nc.Id }, asm.Components.Select(x => x.Id).ToArray());
        // на същото място в света (и след решаването — ограничението вече е изпълнено)
        Assert.True(MateSolver.Solve(asm).Ok);
        foreach (var p in new[] { new Point3D(0, 0, 0), new Point3D(20, 0, 0), new Point3D(0, 20, 10) })
            Near(expected.Transform(p), nc.Pose().Transform(p));
    }

    [Fact]
    public void TakeOut_RetargetsOuterMateAndRemovesEmptyNode()
    {
        var (asm, a, b, c) = Stack();
        var node = SubAssembly.Group(asm, new[] { b, c }, "Възел");       // a↔b → a↔възел
        var def = asm.SubOf(node)!;
        Assert.Equal(node.Id, asm.Mates.Single().CompB);
        var ib = def.Inner.Comp(b.Id)!;
        var nb = SubAssembly.TakeOut(asm, node, new[] { ib }).Single();
        Assert.Equal(nb.Id, asm.Mates.Single(m => m.CompA == a.Id).CompB);  // ограничението минава към изваденото b
        Assert.True(MateSolver.Solve(asm).Ok);
        // последният излиза → възелът се маха
        var nc = SubAssembly.TakeOut(asm, node, def.Inner.Components.ToList()).Single();
        Assert.DoesNotContain(asm.Components, x => x.Id == node.Id);
        Assert.Empty(asm.SubAsms);
        Assert.Equal(3, asm.Components.Count);
        Assert.Equal(2, asm.Mates.Count);
        Assert.True(MateSolver.Solve(asm).Ok);
        Assert.Contains(asm.Mates, m => m.CompA == nb.Id && m.CompB == nc.Id);
    }

    [Fact]
    public void ContextMenus_OfferNodeCommands()
    {
        var part = ContextMenus.ForAsm(true, false);
        Assert.Contains("ASM/NODEADD", part);
        Assert.DoesNotContain("ASM/NODEOUT", part);
        Assert.DoesNotContain("ASM/NODEEXIT", part);
        var node = ContextMenus.ForAsm(true, true, editing: true);
        Assert.Equal("ASM/NODEEDIT", node[0]);
        Assert.Contains("ASM/NODEOUT", node);
        Assert.Contains("ASM/SAVENODE", node);
        Assert.Contains("ASM/NODEEXIT", node);
        Assert.Equal("ASM/NODEEXIT", ContextMenus.ForAsm(false, false, editing: true)[0]);
        Assert.Contains("ASM/NEWNODE", ContextMenus.ForAsm(false, false));
    }

    [Fact]
    public void ResolvePath_SurvivesJsonRoundTrip()
    {
        var doc = new CadDocument();
        var (asm, a, b, c) = Stack();
        doc.Assembly = asm;
        var inner = SubAssembly.Group(asm, new[] { a, b }, "Малък");
        var outer = SubAssembly.Group(asm, new[] { inner, c }, "Голям");
        var big = asm.SubOf(outer)!;
        var small = big.Inner.SubOf(big.Inner.Comp(inner.Id)!)!;
        var path = new[] { big.Id, small.Id };
        Assert.Equal(new[] { big, small }, SubAssembly.ResolvePath(asm, path));

        var copy = CadDocument.FromJson(doc.ToJson());
        var chain = SubAssembly.ResolvePath(copy.Assembly, path);
        Assert.Equal(new[] { "Голям", "Малък" }, chain.Select(d => d.Name).ToArray());
        Assert.Equal(2, chain[^1].Inner.Components.Count);
        // липсващ възел — пътят спира преди него
        Assert.Single(SubAssembly.ResolvePath(copy.Assembly, new[] { big.Id, "няма" }));
    }

    [Fact]
    public void SaveToFile_LinksNodeAndLoadsElsewhere()
    {
        var (asm, a, b, _) = Stack();
        var node = SubAssembly.Group(asm, new[] { a, b }, "Възел");
        var def = asm.SubOf(node)!;
        var dir = T.TempDir();
        var path = Path.Combine(dir, "възел.rcad");
        SubAssembly.SaveToFile(def, path, Path.Combine(dir, "сглобка.rcad"));
        Assert.Equal(AsmDefSource.File, def.Source);
        Assert.Equal("възел.rcad", def.FileRelPath);
        Assert.Equal(Assembly.HashFile(path), def.FileHash);
        Assert.All(SubAssembly.CheckLinks(asm, Path.Combine(dir, "сглобка.rcad")), l => Assert.Equal(Assembly.LinkState.Ok, l.State));

        var loaded = SubAssembly.FromFile(path, null);
        Assert.Equal(2, loaded.Inner.Components.Count);
        Assert.Single(loaded.Inner.Mates);
        Assert.Equal(def.Proxy().Solids.Count, loaded.Proxy().Solids.Count);

        SubAssembly.Detach(def);
        Assert.Equal(AsmDefSource.Group, def.Source);
        Assert.Empty(SubAssembly.CheckLinks(asm, null));
    }
}
