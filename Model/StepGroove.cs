using System.Windows;
using System.Windows.Media.Media3D;
using Clipper2Lib;

namespace RadoCAD.Model;

/// <summary>0.66: изрязване със завъртане (канал на вал) в STEP — профилът на тялото на въртене минус профила
/// на изрязването около същата ос, в равнината (r, z); после завъртане както досега.</summary>
public static partial class StepModel
{
    /// <summary>Изрязване със завъртане: контурите на профила (r = X, z = Y) в равнината на frame (ос — Z на frame).</summary>
    sealed record RevCut(string Name, List<List<Point>> Loops, Frame3D Frame);

    const int GroovePrec = 8;

    /// <summary>Контурите на изрязването със завъртане (всички области, с отворите им) в (r, z) и рамката на оста.</summary>
    static RevCut RevolveCut(FeaturePart fp, RevolveFeature rv)
    {
        if (rv.Angle < 359.999) throw new StepUnsupportedException($"„{rv.Name}“ е изрязване със завъртане на {rv.Angle:0.#}° — в STEP се изнася само пълното (360°).");
        var sk = Sketch(fp, rv.SketchId, rv);
        var (a, u) = sk.AxisLine() ?? (new Point(0, 0), new Vector(0, 1));
        if (rv.Reverse) u = -u;
        var regions = sk.Regions();
        if (regions.Count == 0) throw new StepUnsupportedException($"Скицата на „{rv.Name}“ няма затворен контур.");
        var loops = regions.SelectMany(r => r.Holes.Prepend(r.Outer)).ToList();
        var cr = loops.SelectMany(l => l).Select(p => Geo.Cross(u, p - a)).ToList();
        double side = cr.Max() > 1e-6 ? 1 : -1;
        var w = new Vector(-u.Y, u.X) * side;
        var f = sk.Frame();
        var z3 = f.Rotate(new Vector3D(u.X, u.Y, 0));
        var x3 = f.Rotate(new Vector3D(w.X, w.Y, 0));
        var frame = PolyUtil.Basis(x3, Vector3D.CrossProduct(z3, x3), z3, f.Transform(new Point3D(a.X, a.Y, 0)));
        var prof = loops.Select(l => l.Select(p => new Point(Math.Abs(Geo.Cross(u, p - a)), (p - a) * u)).ToList()).ToList();
        return new RevCut(rv.Name, prof, frame);
    }

    /// <summary>Профилът на основата без каналите. Изрязванията трябва да са около оста на основата.</summary>
    static List<LoopSeg> Grooved(List<LoopSeg> baseProf, Frame3D baseFrame, IReadOnlyList<RevCut> cuts)
    {
        if (cuts.Count == 0) return baseProf;
        var zB = baseFrame.Rotate(new Vector3D(0, 0, 1)); zB.Normalize();
        var oB = baseFrame.Transform(new Point3D());
        var inv = baseFrame.Inverse();
        var cur = Sample(baseProf);
        // точните върхове и правите отсечки на всички контури — за да се върнат точно след Clipper
        var verts = new List<Point>(cur);
        var lines = Segments(cur).ToList();
        foreach (var c in cuts)
        {
            var zC = c.Frame.Rotate(new Vector3D(0, 0, 1)); zC.Normalize();
            var d = c.Frame.Transform(new Point3D()) - oB;
            if (Vector3D.CrossProduct(zB, zC).Length > 1e-9 || Vector3D.CrossProduct(d, zB).Length > 1e-6)
                throw new StepUnsupportedException($"„{c.Name}“ не е около оста на тялото на въртене — в STEP се изнася само канал около същата ос.");
            var clip = new List<List<Point>>();
            foreach (var l in c.Loops)
            {
                var m = l.Select(p =>
                {
                    var q = inv.Transform(c.Frame.Transform(new Point3D(p.X, 0, p.Y)));
                    double r = Math.Sqrt(q.X * q.X + q.Y * q.Y);
                    return new Point(r < 1e-9 ? 0 : r, q.Z);
                }).ToList();
                clip.Add(m);
                verts.AddRange(m);
                if (m.Count >= 3) lines.AddRange(Segments(m));
            }
            var res = Clipper.Difference(Paths(new[] { cur }), Paths(clip), FillRule.EvenOdd, GroovePrec);
            res = new PathsD(res.Where(p => Math.Abs(Clipper.Area(p)) > 1e-10));
            if (res.Count == 0) throw new StepUnsupportedException($"„{c.Name}“ изрязва цялото тяло.");
            int outers = res.Count(p => Clipper.Area(p) > 0);
            if (res.Count > outers) throw new StepUnsupportedException($"„{c.Name}“ оставя кухина вътре в тялото — не се изнася в STEP.");
            if (outers > 1) throw new StepUnsupportedException($"„{c.Name}“ разделя тялото на части — STEP се прави за едно тяло.");
            cur = res[0].Select(p => Snap(new Point(p.x, p.y), verts, lines, c.Name)).ToList();
        }
        return Segments(cur);
    }

    static PathsD Paths(IEnumerable<List<Point>> loops) => new(loops.Select(l => new PathD(l.Select(p => new PointD(p.X, p.Y)))));

    /// <summary>Точката от Clipper обратно към точен връх или към точното пресичане на две прави отсечки;
    /// пресичане с дъга (новата точка би била хорда, не дъга) не се изнася.</summary>
    static Point Snap(Point p, List<Point> verts, List<LoopSeg> segs, string name)
    {
        const double tol = 1e-6;
        Point best = p; double bd = tol;
        foreach (var v in verts) { double dd = Geo.Dist(v, p); if (dd < bd) { bd = dd; best = v; } }
        if (bd < tol) return best;
        var on = new List<LoopSeg>();
        foreach (var s in segs)
        {
            if (s.Arc)
            {
                double rho = Geo.Dist(s.A, s.C);
                // по дъгата или по хорда от нея (Clipper реже многоъгълника — хордите са до 20°)
                double dc = Geo.Dist(p, s.C);
                if (dc < rho + tol && dc > rho * Math.Cos(10 * Math.PI / 180) - tol && OnArc(s, p))
                    throw new StepUnsupportedException($"„{name}“ пресича дъга от профила — в STEP каналът трябва да пресича само прави части на профила (или дъгата да свършва точно на ръба).");
                continue;
            }
            var ab = s.B - s.A; double len = ab.Length;
            if (len < 1e-12) continue;
            double t = ((p - s.A) * ab) / (len * len);
            if (t < -1e-9 || t > 1 + 1e-9) continue;
            if (Math.Abs(Geo.Cross(ab, p - s.A)) / len < tol) on.Add(s);
        }
        for (int i = 0; i < on.Count; i++)
            for (int j = i + 1; j < on.Count; j++)
            {
                var d1 = on[i].B - on[i].A; var d2 = on[j].B - on[j].A;
                double den = Geo.Cross(d1, d2);
                if (Math.Abs(den) < 1e-12 * d1.Length * d2.Length) continue;
                double t = Geo.Cross(on[j].A - on[i].A, d2) / den;
                return on[i].A + d1 * t;
            }
        return p;
    }

    static bool OnArc(LoopSeg s, Point p)
    {
        double a0 = Math.Atan2(s.A.Y - s.C.Y, s.A.X - s.C.X), a1 = Math.Atan2(s.B.Y - s.C.Y, s.B.X - s.C.X), ap = Math.Atan2(p.Y - s.C.Y, p.X - s.C.X);
        double Norm(double x) { while (x < 0) x += 2 * Math.PI; while (x >= 2 * Math.PI) x -= 2 * Math.PI; return x; }
        double sw = Norm(s.Ccw ? a1 - a0 : a0 - a1), sp = Norm(s.Ccw ? ap - a0 : a0 - ap);
        return sp > 1e-9 && sp < sw - 1e-9;
    }
}
