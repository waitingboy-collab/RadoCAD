using System.IO;
using System.Windows;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.70: корпусът (база и капак) в STEP — слоеве с точни правоъгълници и окръжности.</summary>
[Collection("FeatureCache")]
public class StepCorpusTests
{
    static (FeaturePart Base, FeaturePart Lid) Parts(Action<CorpusTemplate>? set = null)
    {
        var t = new CorpusTemplate();
        set?.Invoke(t);
        var (b, l) = Corpus.Parts(t);
        l.Z = 0;   // сравнява се с мрежата в координатите на детайла
        return (b, l);
    }

    static double MeshVolume(FeaturePart p) => PolyUtil.Volume(p.Evaluate().Body);

    /// <summary>С колко мрежата (многоъгълник с n страни) е по-малка от кръга на мм височина.</summary>
    static double Deficit(double r, int n) => Math.PI * r * r - n / 2.0 * r * r * Math.Sin(2 * Math.PI / n);

    static BrepSolid Check(FeaturePart p, double expected, double tol, string? file = null)
    {
        var b = SheetStepTests.Brep(p);
        T.AssertEq(expected, StepEdgeTests.Volume(b), tol);
        var path = Path.Combine(T.TempDir(), file ?? "korpus.step");
        StepExport.Export(new[] { p }, path);
        Assert.Contains("MANIFOLD_SOLID_BREP", File.ReadAllText(path));
        if (file != null && Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, file), true);
        return b;
    }

    [Fact]
    public void Exact_region_boolean_with_lines_and_arcs()
    {
        var rect = ExactRegion.Rect(0, 0, 20, 10);
        var hole = ExactRegion.Minus(rect, ExactRegion.Circle(new Point(10, 5), 3));
        T.AssertEq(200 - Math.PI * 9, ExactRegion.Area(hole), 1e-9);
        // кръг през ръба: половината остава
        var half = ExactRegion.Minus(rect, ExactRegion.Circle(new Point(20, 5), 3));
        T.AssertEq(200 - Math.PI * 9 / 2, ExactRegion.Area(half), 1e-9);
        Assert.Single(half);
        // обединение на рамка с кръгове в ъглите (като колонките): площта по формулата на сектора
        var frame = ExactRegion.Minus(rect, ExactRegion.Rect(2, 2, 18, 8));
        var u = ExactRegion.Union(frame, ExactRegion.Circle(new Point(2, 2), 1));
        double inside = Math.PI * 1 * 3 / 4;   // три четвърти от кръга са в рамката, една — навътре
        T.AssertEq(ExactRegion.Area(frame) + Math.PI - inside, ExactRegion.Area(u), 1e-9);
        // кръговете в ъглите на рамката отделят ъгълчета от празното вътре
        var pocket = ExactRegion.Minus(ExactRegion.Rect(2, 2, 18, 8), ExactRegion.Circle(new Point(4, 4), 2.5));
        Assert.Equal(2, ExactRegion.Faces(pocket).Count);
    }

    [Fact]
    public void Plain_box_and_lid_are_exact()
    {
        var (b, l) = Parts(t => { t.Bosses = false; t.Joint = CorpusJoint.None; });
        var t = b.Features.OfType<CorpusTemplate>().First();
        double L = t.L, W = t.W, w = t.Wall, hb = t.BaseHeight, hl = t.LidHeight;
        double cavity = (L - 2 * w) * (W - 2 * w);
        var bb = Check(b, L * W * hb - cavity * (hb - w), 1e-6);
        Assert.Equal(11, bb.Faces.Count);   // дъно, 4 външни и 4 вътрешни стени, ръб отгоре, дъно на кухината
        Check(l, L * W * hl - cavity * (hl - w), 1e-6);
    }

    [Fact]
    public void Lip_and_groove_are_exact()
    {
        var (b, l) = Parts(t => t.Bosses = false);
        var t = b.Features.OfType<CorpusTemplate>().First();
        double L = t.L, W = t.W, w = t.Wall, hb = t.BaseHeight, hl = t.LidHeight;
        double cavity = (L - 2 * w) * (W - 2 * w);
        double a = w - t.LipT, ag = w - t.LipT - t.Clearance;
        double lip = (L - 2 * a) * (W - 2 * a) - cavity;
        double groove = (L - 2 * ag) * (W - 2 * ag) - cavity;
        Check(b, L * W * hb - cavity * (hb - w) + lip * t.LipHeight, 1e-6);
        Check(l, L * W * hl - cavity * (hl - w) - groove * (t.LipHeight + t.Clearance), 1e-6);
        T.AssertEq(MeshVolume(b), StepEdgeTests.Volume(SheetStepTests.Brep(b)), 1e-6);
    }

    [Theory]
    [InlineData(CorpusScrew.M3, true)]
    [InlineData(CorpusScrew.M4, true)]
    [InlineData(CorpusScrew.M3, false)]
    public void Default_corpus_with_bosses(CorpusScrew screw, bool lip)
    {
        var (b, l) = Parts(t => { t.Screw = screw; t.Joint = lip ? CorpusJoint.Lip : CorpusJoint.None; });
        var t = b.Features.OfType<CorpusTemplate>().First();
        string s = (screw == CorpusScrew.M3 ? "m3" : "m4") + (lip ? "" : "-bez-bord");
        // мрежата: колонките с 32 страни, отворите с 24 — разликата от точните кръгове
        // частта от колонката, вградена в двете стени (оста е на r − 0,5 от вътрешната им страна), не е по повърхността
        double r = t.BossD / 2, open = 1 - 4 * Math.Acos((r - 0.5) / r) / (2 * Math.PI);
        double boss = Deficit(t.BossD / 2, 32) * open, tap = Deficit(t.TapD / 2, 24), clear = Deficit(t.ClearD / 2, 24);
        double bExp = MeshVolume(b) + 4 * (boss * (t.BossJoin - t.Wall) - tap * (t.BossJoin - t.Wall));
        double lExp = MeshVolume(l) + 4 * (boss * (t.LidHeight - t.Wall - (lip ? t.LipHeight : 0)) - clear * (t.LidHeight - (lip ? t.LipHeight : 0)));
        var bb = Check(b, bExp, 4 * boss * (t.BossJoin - t.Wall) * 0.03, $"korpus-baza-{s}.step");
        var lb = Check(l, lExp, 4 * boss * t.LidHeight * 0.03, $"korpus-kapak-{s}.step");
        if (!lip)
        {
            // точно: кухината без колонките (кръг без два сегмента, отрязани от стените) и отворите за резба (така е и във FreeCAD)
            double d = r - 0.5, seg = r * r * Math.Acos(d / r) - d * Math.Sqrt(r * r - d * d), w = t.Wall;
            double pocket = (t.L - 2 * w) * (t.W - 2 * w) - 4 * (Math.PI * r * r - 2 * seg);
            double exact = t.L * t.W * t.BaseHeight - (pocket + 4 * Math.PI * t.TapD * t.TapD / 4) * (t.BaseHeight - w);
            T.AssertEq(exact, StepEdgeTests.Volume(bb), 0.3);   // интегрирането на цилиндрите в теста е до ~0,1 мм³
        }
        // колонките и отворите са точни цилиндри
        Assert.Contains(bb.Faces, f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - t.TapD / 2) < 1e-9);
        Assert.Contains(bb.Faces, f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - t.BossD / 2) < 1e-9);
        Assert.Contains(lb.Faces, f => f.S.Kind == BSurfKind.Cylinder && Math.Abs(f.S.R - t.ClearD / 2) < 1e-9);
        Assert.DoesNotContain(bb.Faces, f => f.S.Kind is not (BSurfKind.Plane or BSurfKind.Cylinder));
    }

    [Fact]
    public void Wall_cutouts_and_vents()
    {
        var (b, l) = Parts(t => { t.CutWall = CorpusWall.Front; t.CutCount = 2; t.CutZ = 12; t.Vents = CorpusVents.Sides; t.VentLength = 20; });
        var t = b.Features.OfType<CorpusTemplate>().First();
        double boss = Deficit(t.BossD / 2, 32), tap = Deficit(t.TapD / 2, 24);
        double cut = 2 * t.CutW * t.CutH * t.Wall, vents = 2 * t.VentCount * t.VentWidth * t.VentLength * t.Wall;
        var (b0, _) = Parts(t => t.CutWall = CorpusWall.None);
        double before = StepEdgeTests.Volume(SheetStepTests.Brep(b0));
        Check(b, before - cut - vents, 1e-6, "korpus-izrezi.step");
        T.AssertEq(MeshVolume(b) + 4 * (boss - tap) * (t.BossJoin - t.Wall), StepEdgeTests.Volume(SheetStepTests.Brep(b)), 4 * boss * (t.BossJoin - t.Wall) * 0.5);

        // прорези на капака и изрез изцяло в стената на капака
        var (_, l2) = Parts(t => { t.Vents = CorpusVents.Lid; t.CutWall = CorpusWall.Left; t.CutZ = 0; });
        var t2 = l2.Features.OfType<CorpusTemplate>().First();
        t2.CutZ = t2.BaseHeight + t2.LidHeight / 2 + 1; t2.CutH = 2; t2.CutW = 10; t2.CutCount = 1;
        var (_, l3) = Parts(t => t.Vents = CorpusVents.None);
        double lid0 = StepEdgeTests.Volume(SheetStepTests.Brep(l3));
        Check(l2, lid0 - t2.VentCount * t2.VentWidth * t2.VentLength * t2.Wall - 10 * 2 * t2.Wall, 1e-6, "korpus-kapak-prorezi.step");
    }

    [Fact]
    public void Cutout_across_the_split_is_explained()
    {
        var (b, l) = Parts(t => { t.CutWall = CorpusWall.Back; });
        var t = b.Features.OfType<CorpusTemplate>().First();
        t.CutZ = t.BaseHeight; t.CutH = 4;
        var ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(b));
        Assert.Contains("между базата и капака", ex.Message);
    }

    [Fact]
    public void Other_templates_are_explained()
    {
        var p = Templates.Part(new BracketTemplate(), "Скоба");
        var ex = Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(p));
        Assert.Contains("само корпусът", ex.Message);
    }
}
