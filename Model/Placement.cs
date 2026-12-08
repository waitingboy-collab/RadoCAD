using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Къде ляга новият детайл: точка и нормала навън (в координатите на тялото/детайла под курсора).
/// Hole &gt; 0 = радиусът на отвора (или вала), към чийто център е привлечено.</summary>
public readonly record struct Seat(Point3D P, Vector3D N, double Hole, bool Ground);

/// <summary>Как детайлът сяда: точката от него, която ляга на стената, и дали оста му (+Z) влиза в стената.</summary>
public readonly record struct PlaceSpec(Point3D Anchor, bool Into)
{
    /// <summary>Обикновено тяло: долу в средата, оста навън от стената.</summary>
    public static PlaceSpec Bottom(Rect3D b) => b.IsEmpty ? new(new Point3D(), false)
        : new(new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z), false);

    /// <summary>Обърнато: горната страна ляга на стената.</summary>
    public static PlaceSpec Top(Rect3D b) => b.IsEmpty ? new(new Point3D(), true)
        : new(new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ), true);
}

/// <summary>
/// Етап 0.17 — поставяне с щракване: детайлът (шаблон, стандартен детайл, компонент) ляга върху стената
/// под курсора, оста му е по нормалата; до кръгъл отвор се привлича към центъра му; извън телата — на пода (z = 0).
/// Чиста геометрия (без WPF) — тества се и на Linux.
/// </summary>
public static class Placement
{
    /// <summary>Стъпка на привличане по стената и по пода (мм).</summary>
    public const double Step = 0.5;

    /// <summary>Стандартен детайл: болтът сяда с опорната повърхност на главата и стеблото влиза в отвора;
    /// гайка, шайба и лагер лягат с долната си страна. Обърнато: болтът стои на главата си.</summary>
    public static PlaceSpec ForStandard(string spec, Rect3D bounds, bool flipped)
    {
        var p = spec.Split('|');
        if (p[0] == "bolt" && p.Length >= 2 && StdParts.Sizes.FirstOrDefault(x => x.Name == p[1]) is { } m)
            return flipped ? new(new Point3D(0, 0, 0), false) : new(new Point3D(0, 0, m.K), true);
        return flipped ? PlaceSpec.Top(bounds) : new(new Point3D(0, 0, bounds.IsEmpty ? 0 : bounds.Z), false);
    }

    /// <summary>Ортонормирана основа с ос z: x е проекцията на световната X (или Y, ако z е почти по X).</summary>
    public static Frame3D Basis(Vector3D z)
    {
        z.Normalize();
        var c = Math.Abs(z.X) < 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        var x = c - z * Vector3D.DotProduct(c, z);
        x.Normalize();
        var y = Vector3D.CrossProduct(z, x);
        return new Frame3D(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z, new Vector3D());
    }

    /// <summary>Положението на детайла: Anchor отива в seat, оста +Z — по n (или срещу n при Into), завъртане spin° около нормалата.</summary>
    public static Frame3D Pose(Point3D seat, Vector3D n, PlaceSpec spec, double spinDeg)
    {
        var r = Basis(spec.Into ? -n : n);
        var spin = Frame3D.AxisAngle(new Vector3D(0, 0, 1), spinDeg * Math.PI / 180);
        return Frame3D.Translation((Vector3D)seat).Compose(r).Compose(spin).Compose(Frame3D.Translation(-(Vector3D)spec.Anchor));
    }

    /// <summary>
    /// Мястото върху тялото: q — точката под курсора, tri — триъгълникът (в координатите на g).
    /// Плоска стена: точката (през Step по стената) или центърът на кръгъл ръб до нея (до snap мм или 1.25 R).
    /// Стена на отвор/вал: центърът на онзи край, който гледа към view (посоката към зрителя), нормалата — навън по оста.
    /// </summary>
    public static Seat? Find(PartGeometry g, int tri, Point3D q, double snap, Vector3D view)
    {
        if (tri < 0 || tri >= g.Count) return null;
        if (PushPull.IsPlanar(g, tri))
        {
            var face = g.PlanarFace(tri);
            var n = face.N; n.Normalize();
            int id = g.PlaneOf(tri);
            var near = g.Circles().Where(c => c.Plane == id)
                .Select(c => (c, d: (c.P - q).Length))
                .Where(x => x.d <= Math.Max(snap, x.c.R * 1.25))
                .OrderBy(x => x.d).FirstOrDefault();
            if (near.c.R > 0) return new Seat(near.c.P, n, near.c.R, false);
            return new Seat(OnGrid(q, n), n, 0, false);
        }
        var ax = g.Axis(tri, q);
        if (ax == null || !ax.IsAxis) return null;
        var a = ax.N; a.Normalize();
        var ends = g.Circles().Where(c =>
        {
            if (Math.Abs(Math.Abs(Vector3D.DotProduct(c.N, a)) - 1) > 2e-3) return false;
            if (Math.Abs(c.R - ax.Radius) > 0.02 * ax.Radius + 0.01) return false;
            var d = c.P - ax.P;
            return (d - a * Vector3D.DotProduct(d, a)).Length < 0.02 * ax.Radius + 0.01;
        }).ToList();
        if (ends.Count == 0) return null;
        var best = ends.OrderByDescending(c => Vector3D.DotProduct(c.N, view)).First();
        var bn = best.N; bn.Normalize();
        return new Seat(best.P, bn, best.R, false);
    }

    /// <summary>Пресичането на лъча с пода (z = 0), през Step; null, ако лъчът не стига пода.</summary>
    public static Seat? Ground(Point3D o, Vector3D d)
    {
        if (d.Z > -1e-6) return null;
        double t = -o.Z / d.Z;
        if (t <= 0 || t > 1e6) return null;
        var p = o + d * t;
        return new Seat(new Point3D(Math.Round(p.X / Step) * Step, Math.Round(p.Y / Step) * Step, 0), new Vector3D(0, 0, 1), 0, true);
    }

    /// <summary>Точката, закръглена през Step в координатите на стената (нормалната ѝ компонента не се мени).</summary>
    public static Point3D OnGrid(Point3D q, Vector3D n)
    {
        var b = Basis(n);
        var l = b.Inverse().Transform(q);
        return b.Transform(new Point3D(Math.Round(l.X / Step) * Step, Math.Round(l.Y / Step) * Step, l.Z));
    }

    /// <summary>
    /// Сглобка: стандартен детайл, поставен в отвор — „Съосност“ (оста му ↔ оста на отвора) и „Лице към лице“
    /// (опорната му повърхност ↔ лицето около отвора). hole и face са в координатите на детайла на target.
    /// </summary>
    public static List<Mate> SeatMates(Assembly asm, AsmComponent target, GeomRef hole, GeomRef face, AsmComponent placed, PlaceSpec spec)
    {
        var axis = new GeomRef { P = new Point3D(0, 0, spec.Anchor.Z), N = new Vector3D(0, 0, 1), IsAxis = true, Radius = hole.Radius };
        var seat = new GeomRef { P = spec.Anchor, N = new Vector3D(0, 0, spec.Into ? 1 : -1) };
        var conc = new Mate { Name = asm.NextMateName(MateType.Concentric), Type = MateType.Concentric, CompA = target.Id, RefA = hole, CompB = placed.Id, RefB = axis };
        asm.Mates.Add(conc);
        var mate = new Mate { Name = asm.NextMateName(MateType.Mate), Type = MateType.Mate, CompA = target.Id, RefA = face, CompB = placed.Id, RefB = seat };
        asm.Mates.Add(mate);
        return new() { conc, mate };
    }

    /// <summary>Мястото в света: seat от координатите на тялото с положение world.</summary>
    public static Seat ToWorld(Seat s, Frame3D world)
    {
        var n = world.Rotate(s.N); n.Normalize();
        return s with { P = world.Transform(s.P), N = n };
    }
}
