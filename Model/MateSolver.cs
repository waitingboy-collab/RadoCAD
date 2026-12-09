using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Неизпълнено ограничение след решаването.</summary>
public sealed record MateIssue(Mate Mate, double Linear, double AngleDeg, string Message);

public sealed class SolveResult
{
    public List<MateIssue> Issues { get; } = new();
    public int Iterations { get; set; }
    public bool Ok => Issues.Count == 0;
    /// <summary>Компоненти, чието положение е сменено.</summary>
    public int Moved { get; set; }

    public string Summary()
        => Ok ? "Всички ограничения са изпълнени."
              : "Ограниченията не могат да се изпълнят:\n" + string.Join("\n", Issues.Select(i => "• " + i.Message));
}

/// <summary>
/// Решава ограниченията на сглобката. Фиксираните компоненти не се местят. За всяко
/// ограничение се мести компонентът, по-далечен (по веригата от ограничения) от фиксирания,
/// с най-малкото завъртане около собственото лице/ос и най-малкото преместване. Обхожда се
/// многократно (Гаус–Зайдел), докато всичко се изпълни.
/// </summary>
public static class MateSolver
{
    public const double LinTol = 1e-4;     // мм
    public const double AngTol = 1e-4;     // радиана
    const int MaxIter = 300;

    sealed class Ctx
    {
        public required Assembly Asm;
        public required Dictionary<string, Frame3D> Pose;
        public required HashSet<string> Fixed;
        public required Dictionary<string, int> Depth;
        public List<Mate> Active = new();
    }

    public static SolveResult Solve(Assembly asm)
    {
        var res = new SolveResult();
        // 0.43: първо вътрешността на възлите (в техните рамки), после горната сглобка — възелът е едно твърдо тяло
        foreach (var d in asm.SubAsms)
        {
            var sub = Solve(d.Inner);
            foreach (var i in sub.Issues) res.Issues.Add(i with { Message = $"Възел „{d.Name}“: {i.Message}" });
            res.Moved += sub.Moved;
        }
        foreach (var m in asm.Mates) m.Error = "";
        var active = ActiveMates(asm);
        if (active.Count == 0) return res;

        var start = asm.Components.ToDictionary(c => c.Id, c => c.Pose());
        // вече изпълнени (напр. след отваряне на файла) — нищо не се пипа
        if (active.All(m => { var (l, a) = Residual(m, start); return l < LinTol * 0.1 && a < AngTol * 0.1; })) return res;
        var ctx = MakeCtx(asm, start, active);
        res.Iterations = Run(ctx, active);

        foreach (var m in active)
        {
            var (lin, ang) = Residual(m, ctx.Pose);
            if (lin <= LinTol * 10 && ang <= AngTol * 10) continue;
            string why = Explain(asm, start, active, m, ctx);
            var msg = $"„{m.Name}“ ({Names(asm, m)}) — отклонение {Geo.F(Math.Round(lin, 3))} мм / {Geo.F(Math.Round(ang * 180 / Math.PI, 2))}°. {why}";
            m.Error = why;
            res.Issues.Add(new MateIssue(m, lin, ang * 180 / Math.PI, msg));
        }

        foreach (var c in asm.Components)
        {
            var p = ctx.Pose[c.Id];
            var old = start[c.Id];
            if ((p.T - old.T).Length < 1e-8 && old.Inverse().Compose(p).RotationAngle() < 1e-9) continue;
            c.SetPose(p);
            res.Moved++;
        }
        return res;
    }

    static List<Mate> ActiveMates(Assembly asm)
        => asm.Mates.Where(m => m.Enabled && m.CompA != m.CompB && asm.Comp(m.CompA) != null && asm.Comp(m.CompB) != null).ToList();

    static string Names(Assembly asm, Mate m) => $"{asm.Comp(m.CompA)?.Name} ↔ {asm.Comp(m.CompB)?.Name}";

    static Ctx MakeCtx(Assembly asm, Dictionary<string, Frame3D> start, List<Mate> mates)
    {
        var fixedSet = asm.Components.Where(c => c.Fixed).Select(c => c.Id).ToHashSet();
        // без фиксиран компонент първият в сглобката играе ролята на основа
        if (fixedSet.Count == 0 && asm.Components.Count > 0) fixedSet.Add(asm.Components[0].Id);
        var depth = asm.Components.ToDictionary(c => c.Id, c => fixedSet.Contains(c.Id) ? 0 : int.MaxValue / 2);
        var q = new Queue<string>(fixedSet);
        while (q.Count > 0)
        {
            var id = q.Dequeue();
            foreach (var m in mates)
            {
                string? o = m.CompA == id ? m.CompB : m.CompB == id ? m.CompA : null;
                if (o == null || depth[o] <= depth[id] + 1) continue;
                depth[o] = depth[id] + 1;
                q.Enqueue(o);
            }
        }
        return new Ctx { Asm = asm, Pose = new Dictionary<string, Frame3D>(start), Fixed = fixedSet, Depth = depth, Active = mates };
    }

    static int Run(Ctx ctx, List<Mate> mates)
    {
        var order = mates.OrderBy(m => Math.Max(ctx.Depth[m.CompA], ctx.Depth[m.CompB])).ToList();
        int it;
        for (it = 1; it <= MaxIter; it++)
        {
            foreach (var m in order) Apply(ctx, m);
            double worst = 0;
            foreach (var m in order)
            {
                var (lin, ang) = Residual(m, ctx.Pose);
                worst = Math.Max(worst, Math.Max(lin, ang * 10));
            }
            if (worst < 1e-9) break;
        }
        return it;
    }

    /// <summary>Изпълнява едно ограничение, като мести единия компонент.</summary>
    static void Apply(Ctx ctx, Mate m)
    {
        bool fa = ctx.Fixed.Contains(m.CompA), fb = ctx.Fixed.Contains(m.CompB);
        if (fa && fb) return;
        bool moveB = !fb && (fa || ctx.Depth[m.CompB] >= ctx.Depth[m.CompA]);
        string mover = moveB ? m.CompB : m.CompA;
        var refR = (moveB ? m.RefA : m.RefB).World(ctx.Pose[moveB ? m.CompA : m.CompB]);
        var movR = (moveB ? m.RefB : m.RefA).World(ctx.Pose[mover]);
        ctx.Pose[mover] = Move(m, refR, movR, ctx.Pose[mover]);
        if (m.Type == MateType.Concentric) TwinAxis(ctx, m, mover, refR);
    }

    /// <summary>
    /// 0.43: втора съосност между същите два компонента с успоредна ос (напр. две колонки на капак) —
    /// подвижният се завърта около оста на първата, така че втората ос да застане на мястото си
    /// (самото преместване по ограничение не завърта около оста).
    /// </summary>
    static void TwinAxis(Ctx ctx, Mate m, string mover, GeomRef axis)
    {
        string other = mover == m.CompA ? m.CompB : m.CompA;
        var n = U(axis.N);
        foreach (var m2 in ctx.Active)
        {
            if (m2 == m || m2.Type != MateType.Concentric) continue;
            if (!((m2.CompA == mover && m2.CompB == other) || (m2.CompB == mover && m2.CompA == other))) continue;
            var fixedRef = (m2.CompA == other ? m2.RefA : m2.RefB).World(ctx.Pose[other]);
            var movRef = (m2.CompA == mover ? m2.RefA : m2.RefB).World(ctx.Pose[mover]);
            if (Math.Abs(Math.Abs(Vector3D.DotProduct(U(fixedRef.N), n)) - 1) > 1e-6) continue;
            var a = fixedRef.P - axis.P; a -= n * Vector3D.DotProduct(a, n);
            var b = movRef.P - axis.P; b -= n * Vector3D.DotProduct(b, n);
            if (a.Length < 1e-9 || b.Length < 1e-9 || Math.Abs(a.Length - b.Length) > Math.Max(1e-3, a.Length * 1e-3)) continue;
            double ang = Math.Atan2(Vector3D.DotProduct(Vector3D.CrossProduct(b, a), n), Vector3D.DotProduct(b, a));
            if (Math.Abs(ang) < 1e-12) return;
            ctx.Pose[mover] = Frame3D.AxisAngleAt(axis.P, n, ang).Compose(ctx.Pose[mover]);
            return;
        }
    }

    static Vector3D U(Vector3D v) => v.LengthSquared < 1e-24 ? v : v / v.Length;

    /// <summary>Новото положение на подвижния компонент (r — неподвижната препратка, s — подвижната).</summary>
    public static Frame3D Move(Mate m, GeomRef r, GeomRef s, Frame3D pose)
    {
        var nr = U(r.N); var ns = U(s.N);
        Frame3D rot = Frame3D.Identity;
        switch (m.Type)
        {
            case MateType.Mate: rot = Frame3D.RotationBetween(ns, -nr); break;
            case MateType.Flush: rot = Frame3D.RotationBetween(ns, nr); break;
            case MateType.Concentric:
            case MateType.Distance:
            {
                double d = Vector3D.DotProduct(ns, nr);
                var target = m.Type == MateType.Concentric && m.Flip ? (d >= 0 ? -nr : nr) : (d >= 0 ? nr : -nr);
                rot = Frame3D.RotationBetween(ns, target);
                break;
            }
            case MateType.Angle:
            {
                double th = Math.Clamp(m.Value, 0, 180) * Math.PI / 180;
                var w = ns - nr * Vector3D.DotProduct(ns, nr);
                w = w.LengthSquared < 1e-18 ? Frame3D.AnyPerpendicular(nr) : U(w);
                rot = Frame3D.RotationBetween(ns, nr * Math.Cos(th) + w * Math.Sin(th));
                break;
            }
        }
        // завъртане около собствената точка на лицето/оста
        var piv = s.P;
        var W = rot.WithT((Vector3D)piv - rot.Rotate((Vector3D)piv));
        pose = W.Compose(pose);
        ns = U(rot.Rotate(ns));

        Vector3D delta = new();
        var dp = s.P - r.P;
        switch (m.Type)
        {
            case MateType.Mate:
            case MateType.Flush:
                delta = nr * (m.Value - Vector3D.DotProduct(dp, nr));
                break;
            case MateType.Distance:
            {
                double cur = Vector3D.DotProduct(dp, nr);
                double side = Math.Abs(cur) < 1e-12 ? 1 : Math.Sign(cur);
                if (m.Flip) side = -side;
                delta = nr * (side * Math.Abs(m.Value) - cur);
                break;
            }
            case MateType.Concentric:
                delta = -(dp - nr * Vector3D.DotProduct(dp, nr));
                break;
        }
        return pose.WithT(pose.T + delta);
    }

    /// <summary>Отклонение на ограничението: мм и радиани.</summary>
    public static (double Lin, double Ang) Residual(Mate m, IReadOnlyDictionary<string, Frame3D> pose)
    {
        var r = m.RefA.World(pose[m.CompA]);
        var s = m.RefB.World(pose[m.CompB]);
        var nr = U(r.N); var ns = U(s.N);
        double Ang(Vector3D a, Vector3D b) => Math.Acos(Math.Clamp(Vector3D.DotProduct(a, b), -1, 1));
        var dp = s.P - r.P;
        double along = Vector3D.DotProduct(dp, nr);
        return m.Type switch
        {
            MateType.Mate => (Math.Abs(along - m.Value), Ang(ns, -nr)),
            MateType.Flush => (Math.Abs(along - m.Value), Ang(ns, nr)),
            MateType.Concentric => ((dp - nr * along).Length, Math.Min(Ang(ns, nr), Ang(ns, -nr))),
            MateType.Distance => (Math.Abs(Math.Abs(along) - Math.Abs(m.Value)), Math.Min(Ang(ns, nr), Ang(ns, -nr))),
            _ => (0, Math.Abs(Ang(nr, ns) - Math.Clamp(m.Value, 0, 180) * Math.PI / 180)),
        };
    }

    public static (double Lin, double Ang) Residual(Assembly asm, Mate m)
        => Residual(m, asm.Components.ToDictionary(c => c.Id, c => c.Pose()));

    /// <summary>Кое пречи на ограничението: опитва без всяко от съседните ограничения.</summary>
    static string Explain(Assembly asm, Dictionary<string, Frame3D> start, List<Mate> active, Mate bad, Ctx solved)
    {
        if (solved.Fixed.Contains(bad.CompA) && solved.Fixed.Contains(bad.CompB))
            return "И двата компонента са фиксирани — махнете „Фиксиран“ от единия.";
        var related = active.Where(o => o != bad && (o.CompA == bad.CompA || o.CompA == bad.CompB || o.CompB == bad.CompA || o.CompB == bad.CompB)).ToList();
        var culprits = new List<Mate>();
        foreach (var o in related)
        {
            var trial = active.Where(x => x != o).ToList();
            var ctx = MakeCtx(asm, start, trial);
            Run(ctx, trial);
            if (trial.All(x => { var (l, a) = Residual(x, ctx.Pose); return l <= LinTol * 10 && a <= AngTol * 10; }))
                culprits.Add(o);
        }
        if (culprits.Count > 0)
            return "Противоречи на " + string.Join(", ", culprits.Select(c => $"„{c.Name}“")) + " — изтрийте, изключете или сменете стойността на едното.";
        if (related.Count == 0) return "Лицата/осите не позволяват това положение.";
        return "Противоречи на останалите ограничения на същите компоненти (" + string.Join(", ", related.Select(c => $"„{c.Name}“")) + ").";
    }
}
