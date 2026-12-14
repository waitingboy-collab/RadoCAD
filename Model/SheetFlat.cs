using System.Windows;
using System.Windows.Media.Media3D;
using Clipper2Lib;

namespace RadoCAD.Model;

/// <summary>Отвор или изрязване от огънатия детайл, пренесено в развивката: кръг (Center, R) или контури.</summary>
public sealed record FlatCut(string From, Point Center, double R, List<List<Point>> Loops)
{
    public bool IsCircle => Loops.Count == 0;
}

/// <summary>0.61: отворите и изрязванията след огъването — обратно в развивката.</summary>
public partial class SheetFeature
{
    /// <summary>Плоска част от развивката (между огъвките) и къде отива тя в огънатия детайл.</summary>
    sealed record FlatRegion(List<Point> Poly, Frame3D Fold);

    /// <summary>Къде отива точка от плоския лист (z от 0 до t) в огънатия детайл.</summary>
    public Point3D Forward(Point3D p)
    {
        var (loops, bends) = Flat();
        return Forward(p, Steps(loops, bends));
    }

    Point3D Forward(Point3D p, List<Step> steps)
    {
        foreach (var s in steps) p = Bender.MapPoint(p, s.A, s.At, s.B, Radius, s.Angle, KValue, s.Inner, Thickness);
        return p;
    }

    /// <summary>Плоските части: развивката без ивиците на огъвките; за всяка — твърдото преместване в огънатия детайл.</summary>
    List<FlatRegion> Regions(List<List<Point>> loops, List<Step> steps)
    {
        var subj = new PathsD(loops.Select(l => new PathD(l.Select(p => new PointD(p.X, p.Y)))));
        var box = Geo.BoundsOf(loops.SelectMany(l => l));
        double big = 4 * (box.Width + box.Height) + 100;
        var clip = new PathsD();
        foreach (var s in steps)
        {
            var a = new Vector(s.A.X, s.A.Y);
            var d = new Vector(-a.Y, a.X);
            var p0 = (Point)(a * s.At); var p1 = (Point)(a * (s.At + s.Ba));
            clip.Add(new PathD(new[] { p0 - d * big, p0 + d * big, p1 + d * big, p1 - d * big }.Select(p => new PointD(p.X, p.Y))));
        }
        var res = steps.Count == 0 ? subj : Clipper.Difference(subj, clip, FillRule.EvenOdd, 6);
        var regions = new List<FlatRegion>();
        foreach (var path in res)
        {
            if (!Clipper.IsPositive(path) || Math.Abs(Clipper.Area(path)) < 1e-6) continue;
            var poly = path.Select(p => new Point(p.x, p.y)).ToList();
            if (Interior(poly) is not { } s) continue;
            regions.Add(new FlatRegion(poly, FoldFrame(s, steps)));
        }
        return regions;
    }

    /// <summary>Точка вътре в многоъгълника, поне на 0,05 мм от ръба, до който е намерена.</summary>
    static Point? Interior(List<Point> poly)
    {
        double ar = 0, cx = 0, cy = 0;
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
            double c = a.X * b.Y - b.X * a.Y;
            ar += c; cx += (a.X + b.X) * c; cy += (a.Y + b.Y) * c;
        }
        if (Math.Abs(ar) > 1e-12)
        {
            var g = new Point(cx / (3 * ar), cy / (3 * ar));
            if (Geo.PointInPolygon(g, poly) && DistTo(g, poly) > 0.05) return g;
        }
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
            var d = b - a; if (d.Length < 0.2) continue;
            var n = new Vector(-d.Y, d.X); n.Normalize();
            var m = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            foreach (var q in new[] { m + n * 0.05, m - n * 0.05 })
                if (Geo.PointInPolygon(q, poly) && DistTo(q, poly) > 0.049) return q;
        }
        return null;
    }

    static double DistTo(Point p, List<Point> poly)
    {
        double best = double.MaxValue;
        for (int i = 0; i < poly.Count; i++) best = Math.Min(best, Geo.DistToSegment(p, poly[i], poly[(i + 1) % poly.Count]));
        return best;
    }

    /// <summary>Твърдото преместване на плоската част около s (от изображенията на s и три съседни точки).</summary>
    Frame3D FoldFrame(Point s, List<Step> steps)
    {
        const double d = 0.01;
        double z = Thickness / 2;
        var o = Forward(new Point3D(s.X, s.Y, z), steps);
        var ex = (Forward(new Point3D(s.X + d, s.Y, z), steps) - o) / d;
        var ey = (Forward(new Point3D(s.X, s.Y + d, z), steps) - o) / d;
        var ez = (Forward(new Point3D(s.X, s.Y, z + d), steps) - o) / d;
        var m = new Frame3D(ex.X, ey.X, ez.X, ex.Y, ey.Y, ez.Y, ex.Z, ey.Z, ez.Z, new Vector3D());
        return m.WithT(o - m.Transform(new Point3D(s.X, s.Y, z)));
    }

    // ───────────── Отворите и изрязванията от историята ─────────────

    /// <summary>Отвор (центърът на стената P, навън N) или изрязване (контури в 3D, посока навътре n, интервал [Z0, Z1] по n от равнината на скицата).</summary>
    abstract record Item(string Name)
    {
        public abstract Item Transform(Frame3D f);
    }
    sealed record HoleItem(string Name, Point3D P, Vector3D N, double R, bool Through, double Depth) : Item(Name)
    {
        public override Item Transform(Frame3D f) => this with { P = f.Transform(P), N = f.Rotate(N) };
    }
    sealed record CutItem(string Name, List<List<Point3D>> Loops, Point3D O, Vector3D N, double Z0, double Z1, bool Through) : Item(Name)
    {
        public override Item Transform(Frame3D f) => this with
        {
            Loops = Loops.Select(l => l.Select(f.Transform).ToList()).ToList(), O = f.Transform(O), N = f.Rotate(N),
        };
    }

    /// <summary>Отворите (HOLE) и изрязванията от скица след ламарината, с масивите и огледалата им — в координатите на развивката.
    /// Skipped — какво не може да се пренесе и защо.</summary>
    public (List<FlatCut> Cuts, List<string> Skipped) FlatCuts(FeaturePart part)
    {
        var cuts = new List<FlatCut>();
        var skipped = new List<string>();
        int start = part.Features.IndexOf(this);
        if (start < 0) return (cuts, skipped);
        part.Evaluate();
        var (loops, bends) = Flat();
        var steps = Steps(loops, bends);
        var regions = Regions(loops, steps);
        var byId = new Dictionary<string, List<Item>>();
        foreach (var f in part.Features.Skip(start + 1))
        {
            if (f.Suppressed || f.Error != null) continue;
            List<Item>? items = null;
            switch (f)
            {
                case HoleFeature hf:
                    items = hf.Spots.Select(sp => (Item)new HoleItem(f.Name, sp.P, sp.N, hf.DrillD() / 2, hf.ThroughAll, hf.Depth)).ToList();
                    if (hf.Type is HoleType.Counterbore or HoleType.Countersink)
                        skipped.Add($"„{f.Name}“: зенкерът не се вижда в развивката — изрязан е само отворът Ø{Geo.F(hf.DrillD())}.");
                    break;
                case ExtrudeFeature ex when ex.Cut:
                    items = CutItems(part, ex, skipped);
                    break;
                case PatternFeature pf:
                    items = new();
                    foreach (var id in pf.TargetIds)
                        if (byId.TryGetValue(id, out var src))
                            foreach (var fr in pf.Frames()) items.AddRange(src.Select(i => i.Transform(fr) with { Name = f.Name }));
                    break;
                case ToolFeature tf when tf.IsCut:
                    skipped.Add($"„{f.Name}“ ({f.Kind()}) не се пренася в развивката — начертайте го в 2D.");
                    break;
            }
            if (items == null) continue;
            byId[f.Id] = items;
            foreach (var it in items)
            {
                string? why = it switch
                {
                    HoleItem h => FlatHole(h, regions, steps, cuts),
                    CutItem c => FlatCutOut(c, regions, steps, cuts),
                    _ => null,
                };
                if (why != null && !skipped.Contains($"„{it.Name}“: {why}")) skipped.Add($"„{it.Name}“: {why}");
            }
        }
        return (cuts, skipped);
    }

    List<Item> CutItems(FeaturePart part, ExtrudeFeature ex, List<string> skipped)
    {
        var sk = part.Features.OfType<SketchFeature>().FirstOrDefault(x => x.Id == ex.SketchId);
        if (sk == null) return new();
        var fr = sk.Frame();
        var n = sk.PlaneNormal(); n.Normalize();
        double z0, z1;
        bool through = ex.End != ExtrudeEnd.Depth;
        if (through) (z0, z1) = (-1e6, 1e6);
        else (z0, z1) = ex.Span(new FeatureContext(part, part.Features.IndexOf(ex)), sk);
        var res = new List<Item>();
        foreach (var (outer, holes) in sk.Regions())
        {
            var l3 = holes.Prepend(outer).Select(l => l.Select(p => fr.Transform(new Point3D(p.X, p.Y, 0))).ToList()).ToList();
            res.Add(new CutItem(ex.Name, l3, fr.Transform(new Point3D()), n, Math.Min(z0, z1), Math.Max(z0, z1), through));
        }
        return res;
    }

    /// <summary>В ивица на огъвка ли е кръгът (c, r) — тогава отворът би се изкривил при огъването.</summary>
    static bool InBend(Point c, double r, List<Step> steps)
        => steps.Any(s => { double u = s.A.X * c.X + s.A.Y * c.Y; return u > s.At - r && u < s.At + s.Ba + r; });

    string? FlatHole(HoleItem h, List<FlatRegion> regions, List<Step> steps, List<FlatCut> cuts)
    {
        double t = Thickness;
        foreach (var rg in regions)
        {
            var inv = rg.Fold.Inverse();
            var q = inv.Transform(h.P);
            var nq = inv.Rotate(h.N); nq.Normalize();
            if (!(Math.Abs(q.Z) < 1e-3 || Math.Abs(q.Z - t) < 1e-3)) continue;
            var c = new Point(q.X, q.Y);
            if (!Geo.PointInPolygon(c, rg.Poly) && DistTo(c, rg.Poly) > 1e-6) continue;
            if ((Forward(q, steps) - h.P).Length > 1e-4) continue;
            if (Math.Abs(nq.Z) < 0.999) return "отворът е наклонен спрямо ламарината — не се пренася (начертайте го в развивката).";
            if (!h.Through && h.Depth < t - 1e-6) return $"отворът е глух ({Geo.F(h.Depth)} мм < t{Geo.F(t)}) — не минава през ламарината.";
            if (InBend(c, h.R, steps)) return "отворът засяга огъвка — при огъването би се изкривил; преместете го или го начертайте в развивката.";
            cuts.Add(new FlatCut(h.Name, c, h.R, new()));
            return null;
        }
        return "отворът не е върху плоска част на ламарината.";
    }

    string? FlatCutOut(CutItem c, List<FlatRegion> regions, List<Step> steps, List<FlatCut> cuts)
    {
        double t = Thickness;
        foreach (var rg in regions)
        {
            var inv = rg.Fold.Inverse();
            var nq = inv.Rotate(c.N); nq.Normalize();
            if (Math.Abs(nq.Z) < 0.999) continue;
            var flat = c.Loops.Select(l => l.Select(inv.Transform).ToList()).ToList();
            var outer = flat[0].Select(p => new Point(p.X, p.Y)).ToList();
            if (!outer.All(p => Geo.PointInPolygon(p, rg.Poly) || DistTo(p, rg.Poly) < 1e-6)) continue;
            // инструментът по z на развивката трябва да покрие целия лист
            double zs = inv.Transform(c.O).Z, sg = Math.Sign(nq.Z);
            double lo = Math.Min(zs + sg * c.Z0, zs + sg * c.Z1), hi = Math.Max(zs + sg * c.Z0, zs + sg * c.Z1);
            if (!c.Through && (lo > 1e-6 || hi < t - 1e-6)) return "изрязването не минава през цялата дебелина — не се пренася.";
            if (outer.Any(p => InBend(p, 0, steps))) return "изрязването засяга огъвка — начертайте го в развивката.";
            cuts.Add(new FlatCut(c.Name, default, 0, flat.Select(l => l.Select(p => new Point(p.X, p.Y)).ToList()).ToList()));
            return null;
        }
        return "изрязването не е върху една плоска част на ламарината (или е наклонено спрямо нея).";
    }
}
