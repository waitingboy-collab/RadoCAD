using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>0.70: корпусът (база и капак) в STEP — слоеве по височината с точни правоъгълници и окръжности,
/// после изрезите и прорезите в стените като изрязвания от плоска стена.</summary>
public static partial class StepModel
{
    static BrepSolid CorpusBrep(CorpusTemplate t)
    {
        if (t.Validate() is { } err) throw new StepUnsupportedException(err);
        double L = t.L, W = t.W, wall = t.Wall;
        var outer = ExactRegion.Rect(0, 0, L, W);
        var inner = ExactRegion.Rect(wall, wall, L - wall, W - wall);
        var cs = t.BossCenters();
        var disks = ExactRegion.Circles(cs, t.BossD / 2);
        var z = new List<double>();
        var regs = new List<List<List<LoopSeg>>>();
        void Layer(double z0, double z1, List<List<LoopSeg>> r)
        {
            if (z1 - z0 < 1e-9) return;
            if (z.Count == 0) z.Add(z0);
            z.Add(z1);
            regs.Add(r);
        }
        double hb = t.BaseHeight;
        var boxes = new List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)>();
        if (t.Piece == CorpusPiece.Base)
        {
            var taps = ExactRegion.Circles(cs, t.TapD / 2);
            Layer(0, wall, outer);
            Layer(wall, hb, t.Bosses ? ExactRegion.Minus(ExactRegion.Minus(outer, ExactRegion.Minus(inner, disks)), taps) : ExactRegion.Minus(outer, inner));
            if (t.HasLip)
            {
                double a = wall - t.LipT;
                var lip = ExactRegion.Minus(ExactRegion.Rect(a, a, L - a, W - a), inner);
                if (t.Bosses) lip = ExactRegion.Minus(ExactRegion.Union(lip, disks), taps);
                Layer(hb, hb + t.LipHeight, lip);
            }
            foreach (var b in t.CutBoxes().Where(b => b.Z0 < hb))
            {
                if (b.Z1 > hb + 1e-9) throw Split();
                boxes.Add(b);
            }
            if (t.Vents == CorpusVents.Sides) boxes.AddRange(t.VentBoxes());
        }
        else
        {
            double hl = t.LidHeight;
            var holes = t.Bosses ? ExactRegion.Circles(cs, t.ClearD / 2) : new();
            List<List<LoopSeg>> Bossy(List<List<LoopSeg>> r) => t.Bosses ? ExactRegion.Minus(ExactRegion.Union(r, disks), holes) : r;
            var shell = ExactRegion.Minus(outer, inner);
            if (t.HasLip)
            {
                double a = wall - t.LipT - t.Clearance, lipH = t.LipHeight;
                var skin = ExactRegion.Minus(outer, ExactRegion.Rect(a, a, L - a, W - a));
                Layer(0, lipH, skin);
                Layer(lipH, lipH + t.Clearance, Bossy(skin));
                Layer(lipH + t.Clearance, hl - wall, Bossy(shell));
            }
            else Layer(0, hl - wall, Bossy(shell));
            var top = ExactRegion.Minus(outer, holes);
            if (t.Vents == CorpusVents.Lid)
                top = ExactRegion.Minus(top, t.VentBoxes().SelectMany(b => ExactRegion.Rect(b.X0, b.Y0, b.X1, b.Y1)).ToList());
            Layer(hl - wall, hl, top);
            foreach (var b in t.CutBoxes().Where(b => b.Z1 > hb))
            {
                if (b.Z0 < hb - 1e-9) throw Split();
                boxes.Add(b with { Z0 = b.Z0 - hb, Z1 = b.Z1 - hb });
            }
        }
        var solid = Layered(z, regs, t.PartName());
        if (boxes.Count > 0)
        {
            var mesh = new MeshInside(t.Mesh());
            int i = 0;
            foreach (var b in boxes) AddPrismOp(solid, WallCut(b, L, W, wall, ++i), mesh);
            solid.Orient();
        }
        return solid;
    }

    static StepUnsupportedException Split()
        => new("Изрезът в стената минава през равнината между базата и капака — в STEP се изнася само изрез изцяло в стената на едната част.");

    /// <summary>Изрез/прорез през стена: правоъгълник в равнината на външната стена, навътре през дебелината ѝ.</summary>
    static BPrismOp WallCut((double X0, double Y0, double Z0, double X1, double Y1, double Z1) b, double L, double W, double wall, int i)
    {
        Vector3D n; Point3D o;
        if (b.Y0 < 0) { n = new(0, -1, 0); o = new(0, 0, 0); }
        else if (b.Y1 > W) { n = new(0, 1, 0); o = new(0, W, 0); }
        else if (b.X0 < 0) { n = new(-1, 0, 0); o = new(0, 0, 0); }
        else { n = new(1, 0, 0); o = new(L, 0, 0); }
        var y = new Vector3D(0, 0, 1);
        var x = Vector3D.CrossProduct(y, n);
        var fr = PolyUtil.Basis(x, y, n, o);
        Point Loc(double px, double py, double pz) { var d = new Point3D(px, py, pz) - o; return new Point(Vector3D.DotProduct(d, x), Vector3D.DotProduct(d, y)); }
        var outline = new List<Point>
        {
            Loc(b.X0, b.Y0, b.Z0), Loc(b.X1, b.Y1, b.Z0), Loc(b.X1, b.Y1, b.Z1), Loc(b.X0, b.Y0, b.Z1),
        };
        // правоъгълникът по стената: двата ъгъла с различни координати по нея
        var xs = outline.Select(p => p.X).ToList(); var ys = outline.Select(p => p.Y).ToList();
        var rect = new List<Point> { new(xs.Min(), ys.Min()), new(xs.Max(), ys.Min()), new(xs.Max(), ys.Max()), new(xs.Min(), ys.Max()) };
        return new BPrismOp($"Изрез {i}", fr, rect, new(), -wall - 1, 0, true, false);
    }
}
