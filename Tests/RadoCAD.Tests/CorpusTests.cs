using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.42: корпус (база + капак), черупка на кутия, сглобяване на капака върху базата.</summary>
[Collection("FeatureCache")]
public class CorpusTests
{
    static bool In(FeaturePart p, double x, double y, double z) => PolyUtil.Inside(p.Evaluate().Body, new Point3D(x, y, z));

    static void NoErrors(FeaturePart p)
    {
        p.Evaluate();
        foreach (var f in p.Features) Assert.True(f.Error == null, f.Error);
    }

    /// <summary>Проверката от заданието: 120×80×40, стена 2, капак с борд, 4 колонки M3, изрез за конектор.</summary>
    static CorpusTemplate Spec() => new()
    {
        Length = 120, Width = 80, Height = 40, Wall = 2, LidHeight = 12, Joint = CorpusJoint.Lip, LipHeight = 3, Clearance = 0.2,
        Bosses = true, Screw = CorpusScrew.M3, CutWall = CorpusWall.Front, CutW = 12, CutH = 6, CutZ = 12,
    };

    [Fact]
    public void Shell_Box_OpenTop_IsTray()
    {
        var b = FeaturePart.FromSolid(new BoxSolid { Width = 100, Depth = 60, Height = 30 });
        b.Features.Add(new ShellFeature { Thickness = 2, Open = ShellOpen.Top });
        NoErrors(b);
        T.AssertEq(100 * 60 * 30 - 96 * 56 * 28, T.Volume(b), 1e-3);
        Assert.True(In(b, 50, 30, 1));      // дъно
        Assert.False(In(b, 50, 30, 15));    // кухо
        Assert.False(In(b, 50, 30, 29.5));  // отворено отгоре
        Assert.True(In(b, 1, 30, 29.5));    // стена до горе
    }

    [Fact]
    public void Corpus_BaseAndLid_Geometry()
    {
        var t = Spec();
        Assert.Null(t.Validate());
        var (bp, lp) = Corpus.Parts(t);
        NoErrors(bp); NoErrors(lp);
        var lt = (CorpusTemplate)lp.Features[0];
        Assert.Equal(CorpusPiece.Lid, lt.Piece);
        Assert.Equal(t.PairLink, lt.PairLink);
        Assert.Equal("Корпус-база", bp.Name);
        Assert.Equal("Корпус-капак", lp.Name);

        var bb = PolyUtil.Bounds(bp.Evaluate().Body);
        T.AssertEq(120, bb.SizeX, 1e-6); T.AssertEq(80, bb.SizeY, 1e-6);
        T.AssertEq(28 + 3, bb.SizeZ, 1e-6);                   // база 28 + борд 3
        var lb = PolyUtil.Bounds(lp.Evaluate().Body);
        T.AssertEq(12, lb.SizeZ, 1e-6); T.AssertEq(0, lb.Z, 1e-6);

        // база: дъно, кухина, борд (вътрешната половина на стената над ръба), колонка с отвор
        Assert.True(In(bp, 60, 40, 1));
        Assert.False(In(bp, 60, 40, 15));
        Assert.True(In(bp, 1.5, 40, 29.5));   // бордът
        Assert.False(In(bp, 0.5, 40, 29.5));  // външната половина — свободна за капака
        var c = t.BossCenters()[0];
        Assert.True(In(bp, c.X + 2.5, c.Y, 15));        // стена на колонката
        Assert.False(In(bp, c.X, c.Y, 15));             // отвор Ø2,5
        Assert.True(In(bp, c.X, c.Y, 1));               // дъното под отвора е цяло
        // изрез на предната стена (център x 60, z 12)
        Assert.False(In(bp, 60, 1, 12));
        Assert.True(In(bp, 60 + 10, 1, 12));

        // капак: горе плътно, жлеб отдолу, колонка с минаващ отвор
        Assert.True(In(lp, 60, 40, 11));
        Assert.False(In(lp, 60, 40, 5));
        Assert.True(In(lp, 0.4, 40, 1));      // външната част на стената
        Assert.False(In(lp, 1.5, 40, 1));     // жлебът
        Assert.False(In(lp, c.X, c.Y, 11));   // отвор Ø3,4 през капака
        Assert.True(In(lp, c.X + 2.5, c.Y, 8));
    }

    [Fact]
    public void Corpus_InnerDims_AddWalls()
    {
        var t = new CorpusTemplate { Length = 100, Width = 60, Height = 30, Outer = false, Wall = 3, LidHeight = 10 };
        T.AssertEq(106, t.L); T.AssertEq(66, t.W); T.AssertEq(36, t.H);
        T.AssertEq(26, t.BaseHeight);
    }

    [Fact]
    public void Corpus_Validate_Messages()
    {
        Assert.Contains("тънка", new CorpusTemplate { Wall = 0.8, Joint = CorpusJoint.Lip }.Validate());
        Assert.Contains("ниска", new CorpusTemplate { Height = 14, LidHeight = 12 }.Validate());
        Assert.Contains("извън", new CorpusTemplate { CutWall = CorpusWall.Left, CutW = 70 }.Validate());
        Assert.Contains("дъното", new CorpusTemplate { CutWall = CorpusWall.Front, CutZ = 2 }.Validate());
        Assert.Contains("не се побират", new CorpusTemplate { Vents = CorpusVents.Lid, VentCount = 40 }.Validate());
        Assert.Null(new CorpusTemplate { Vents = CorpusVents.Sides, VentLength = 15 }.Validate());
    }

    [Fact]
    public void Corpus_Vents_CutLidAndSides()
    {
        var t = Spec(); t.Vents = CorpusVents.Lid; t.VentCount = 5; t.VentWidth = 2; t.VentLength = 30;
        var (_, lp) = Corpus.Parts(t);
        NoErrors(lp);
        Assert.False(In(lp, 60, 40, 11));     // средният прорез
        Assert.True(In(lp, 62, 40, 11));      // между прорезите

        var s = Spec(); s.Vents = CorpusVents.Sides; s.VentCount = 3; s.VentLength = 12; s.CutWall = CorpusWall.None;
        var (bp, _) = Corpus.Parts(s);
        NoErrors(bp);
        Assert.False(In(bp, 1, 40, (2 + 28) / 2.0));
        Assert.False(In(bp, 119, 40, (2 + 28) / 2.0));
    }

    [Fact]
    public void Corpus_EditBase_LidFollows()
    {
        var doc = new CadDocument();
        var t = Spec();
        var (bp, lp) = Corpus.Parts(t);
        doc.Solids.Add(bp); doc.Solids.Add(lp);
        double z0 = lp.Z;
        t.Height = 50; t.Wall = 3;
        Templates.Sync(doc, t);
        var lt = (CorpusTemplate)lp.Features[0];
        T.AssertEq(50, lt.Height); T.AssertEq(3, lt.Wall);
        T.AssertEq(z0 + 10, lp.Z, 1e-9);                       // базата е по-висока с 10
        T.AssertEq(12, PolyUtil.Bounds(lp.Evaluate().Body).SizeZ, 1e-6);

        // и обратно: смяна в капака сменя базата
        lt.LidHeight = 15;
        Templates.Sync(doc, lt);
        T.AssertEq(15, t.LidHeight);
        T.AssertEq(z0 + 7, lp.Z, 1e-9);

        // копие на детайла не е свързано
        var copy = CadDocument.Clone<Solid3D>(lp) as FeaturePart;
        Templates.Relink(copy!);
        Assert.Null(((CorpusTemplate)copy!.Features[0]).PairLink);
    }

    [Fact]
    public void Corpus_SaveLoad_RoundTrip()
    {
        var doc = new CadDocument();
        var (bp, lp) = Corpus.Parts(Spec());
        doc.Solids.Add(bp); doc.Solids.Add(lp);
        double v = T.Volume(lp);
        var back = CadDocument.FromJson(doc.ToJson());
        var l2 = (FeaturePart)back.Solids[1];
        var t2 = Assert.IsType<CorpusTemplate>(l2.Features[0]);
        Assert.Equal(CorpusPiece.Lid, t2.Piece);
        T.AssertEq(v, T.Volume(l2), 1e-6);
    }

    [Fact]
    public void Corpus_Assemble_LidSitsOnBase_NoInterference()
    {
        var t = Spec();
        var (bp, lp) = Corpus.Parts(t);
        bp.X = 30; lp.X = 30; lp.RotZ = 0;
        var asm = new Assembly();
        var (cb, cl) = Corpus.Assemble(asm, bp, lp);
        Assert.True(cb.Fixed);
        Assert.Equal(3, asm.Mates.Count);
        foreach (var m in asm.Mates)
        {
            var (lin, ang) = MateSolver.Residual(asm, m);
            Assert.True(lin < 1e-3 && ang < 1e-3, $"{m.Name}: {lin} / {ang}");
        }
        // капакът е точно над базата: дъното му е на равнината на разделяне
        var lb = AssemblyOps.Bounds(asm, cl);
        var bb = AssemblyOps.Bounds(asm, cb);
        T.AssertEq(bb.X, lb.X, 1e-4); T.AssertEq(bb.Y, lb.Y, 1e-4);
        T.AssertEq(bb.Z + t.BaseHeight, lb.Z, 1e-4);
        T.AssertEq(bb.Z + 40, lb.Z + lb.SizeZ, 1e-4);
        Assert.Empty(AssemblyOps.Interferences(asm));
    }

    [Fact]
    public void Corpus_NoBosses_FlushMates()
    {
        var t = Spec(); t.Bosses = false; t.Joint = CorpusJoint.None; t.CutWall = CorpusWall.None;
        var (bp, lp) = Corpus.Parts(t);
        var asm = new Assembly();
        var (cb, cl) = Corpus.Assemble(asm, bp, lp);
        Assert.Contains(asm.Mates, m => m.Type == MateType.Flush);
        var lb = AssemblyOps.Bounds(asm, cl);
        var bb = AssemblyOps.Bounds(asm, cb);
        T.AssertEq(bb.X, lb.X, 1e-4); T.AssertEq(bb.Z + 28, lb.Z, 1e-4);
        Assert.Empty(AssemblyOps.Interferences(asm));
    }

    [Fact]
    public void Corpus_ScrewLength_Standard()
    {
        var t = Spec();
        // през капака: 40 − 31 = 9, + ~7,5 навиване → 16
        T.AssertEq(16, t.ScrewLength());
        Assert.Contains("M3×16", t.LidOf().Drawing().OfType<TextEntity>().First().Text);
        Assert.True(t.Drawing().OfType<DimensionEntity>().Count() >= 4);
    }
}
