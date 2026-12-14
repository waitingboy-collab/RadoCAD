using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>0.71: простите шаблони в STEP — кутия, капак, скоба, фланец, профил, ребро (слоеве и призми с точни
/// дъги и окръжности), втулка и стъпален вал (тела на въртене).</summary>
public static partial class StepModel
{
    static BrepSolid TemplateBrep(TemplateFeature t)
    {
        if (t.Validate() is { } err) throw new StepUnsupportedException(err);
        string name = t.PartName();
        switch (t)
        {
            case CorpusTemplate c:
                return CorpusBrep(c);
            case BoxTemplate b:
            {
                var outer = ExactRegion.Rect(0, 0, b.Width, b.Depth);
                if (!b.Hollow) return Layered(new[] { 0.0, b.Height }, new[] { outer }, name);
                double w = b.Wall;
                var shell = ExactRegion.Minus(outer, ExactRegion.Rect(w, w, b.Width - w, b.Depth - w));
                return b.OpenTop
                    ? Layered(new[] { 0, w, b.Height }, new[] { outer, shell }, name)
                    : Layered(new[] { 0, w, b.Height - w, b.Height }, new[] { outer, shell, outer }, name);
            }
            case LidTemplate l:
            {
                var plate = ExactRegion.Rect(0, 0, l.Width, l.Depth);
                if (!l.Lip) return Layered(new[] { 0.0, l.Thickness }, new[] { plate }, name);
                double a = l.Wall + l.Clearance, c = a + l.LipWidth;
                var ring = ExactRegion.Minus(ExactRegion.Rect(a, a, l.Width - a, l.Depth - a), ExactRegion.Rect(c, c, l.Width - c, l.Depth - c));
                return Layered(new[] { -l.LipHeight, 0, l.Thickness }, new[] { ring, plate }, name);
            }
            case FlangeTemplate f:
            {
                var o = new Point(0, 0);
                var reg = ExactRegion.Circle(o, f.OuterD / 2);
                if (f.CenterD > 0) reg = ExactRegion.Minus(reg, ExactRegion.Circle(o, f.CenterD / 2));
                if (f.Bolts > 0) reg = ExactRegion.Minus(reg, ExactRegion.Circles(f.BoltCenters(), f.BoltD / 2));
                return Layered(new[] { 0.0, f.Thickness }, new[] { reg }, name);
            }
            case ProfileTemplate p:
                return Extruded(ExactRegion.Polygon(p.Section()), p.Length,
                                PolyUtil.Basis(new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Point3D()), name);
            case RibTemplate r:
                return Extruded(ExactRegion.Polygon(r.Profile()), r.Thickness,
                                PolyUtil.Basis(new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0), new Point3D(0, r.Thickness, 0)), name);
            case BracketTemplate br:
                return Bracket(br, name);
            case BushingTemplate bu:
                return Revolve(ExactRegion.Polygon(bu.Profile())[0], 360, Frame3D.Identity, name);
            case ShaftTemplate s:
                return Shaft(s, name);
            case CarrierTemplate or GearTemplate or RackTemplate or InternalGearTemplate or WormTemplate:
                throw new StepUnsupportedException($"„{t.Title()}“ — зъбите (еволвента) още не се изнасят в STEP.");
            default:
                throw new StepUnsupportedException($"Шаблонът „{t.Title()}“ още не се изнася в STEP.");
        }
    }

    /// <summary>Призма от точна област (в XY), висока h по Z, после в рамката frame.</summary>
    static BrepSolid Extruded(List<List<LoopSeg>> region, double h, Frame3D frame, string name)
    {
        var s = Layered(new[] { 0.0, h }, new[] { region }, name);
        s.Transform(frame);
        s.Orient();
        return s;
    }

    static BrepSolid Bracket(BracketTemplate b, string name)
    {
        double t = b.Thickness, r = Math.Max(0, b.Radius);
        var loop = new List<LoopSeg>
        {
            new(new(0, 0), new(b.Leg1, 0)),
            new(new(b.Leg1, 0), new(b.Leg1, t)),
        };
        if (r > 1e-9)
        {
            loop.Add(new(new(b.Leg1, t), new(t + r, t)));
            loop.Add(new(new(t + r, t), new(t, t + r), true, new(t + r, t + r), false));
            loop.Add(new(new(t, t + r), new(t, b.Leg2)));
        }
        else
        {
            loop.Add(new(new(b.Leg1, t), new(t, t)));
            loop.Add(new(new(t, t), new(t, b.Leg2)));
        }
        loop.Add(new(new(t, b.Leg2), new(0, b.Leg2)));
        loop.Add(new(new(0, b.Leg2), new(0, 0)));
        var frame = PolyUtil.Basis(new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0), new Point3D(0, b.Width, 0));
        var solid = Extruded(new() { loop }, b.Width, frame, name);
        if (b.Holes > 0)
        {
            double hr = b.HoleD / 2, y = b.Width / 2;
            var holes = b.HolePositions(b.Leg1).Select(x => new BHole(new Point3D(x, y, 0), new Vector3D(0, 0, -1), hr, true, 0, 0))
                        .Concat(b.HolePositions(b.Leg2).Select(z => new BHole(new Point3D(0, y, z), new Vector3D(-1, 0, 0), hr, true, 0, 0))).ToList();
            AddHoles(solid, holes, new MeshInside(b.Mesh()).Inside);
            solid.Orient();
        }
        return solid;
    }

    /// <summary>Стъпален вал: профилът (x по оста, r) с фаските, резбите и зегерковите канали — точни области, после въртене около X.</summary>
    static BrepSolid Shaft(ShaftTemplate s, string name)
    {
        if (s.ParseKeys(out var keys) == null && keys.Count > 0)
            throw new StepUnsupportedException("Шпонковият канал на вала не се изнася в STEP (джоб в извита стена) — махнете каналите или изнесете STL.");
        double len = s.Length();
        var pts = new List<Point> { new(0, 0) };
        pts.AddRange(s.Outline());
        pts.Add(new Point(len, 0));
        var reg = ExactRegion.Polygon(pts);
        foreach (var c in s.RingCuts())
        {
            reg = ExactRegion.Minus(reg, ExactRegion.Rect(c.X0, 0, c.X1, c.Out));
            if (c.C1 - c.C0 > 1e-9) reg = ExactRegion.Union(reg, ExactRegion.Rect(c.C0, 0, c.C1, c.Core));
        }
        if (reg.Count != 1) throw new StepUnsupportedException("Профилът на вала се разпада на части (резба или канал през целия вал).");
        // (x, r) → (r, z) за въртенето; оста на въртене (Z) → X на вала
        var prof = reg[0].Select(q => q with { A = new Point(q.A.Y, q.A.X), B = new Point(q.B.Y, q.B.X) }).ToList();
        var frame = PolyUtil.Basis(new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Point3D());
        return Revolve(prof, 360, frame, name);
    }
}
