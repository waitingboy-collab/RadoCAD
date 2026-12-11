using System.ComponentModel;
using System.Reflection;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

// Етап 0.44 — водещи размери: размерите, които идват от операциите на детайла (височина на кутията,
// дълбочина на екструзията, Ø на отвора, радиус на закръглението…), показани върху модела и сменяни с двоен клик.

/// <summary>Водещ размер: кое свойство на коя операция (или тяло) го задава и как се рисува.</summary>
public sealed class DriveDim
{
    /// <summary>Операцията, от която идва (null — обикновено тяло без история).</summary>
    public Feature? Feature { get; init; }
    /// <summary>Обектът, чието свойство се сменя (операцията или основното тяло в нея).</summary>
    public required object Target { get; init; }
    public required string Prop { get; init; }
    /// <summary>Показвано = стойност × Scale (радиус → диаметър: 2).</summary>
    public double Scale { get; init; } = 1;
    /// <summary>Пълното име за подсказката: „Кутия 1 — Височина Z (мм)“.</summary>
    public required string Label { get; init; }
    /// <summary>Линиите и мястото на текста — в координатите на детайла (Dims) или на света (след For).</summary>
    public required Dim3D Dim { get; init; }
    /// <summary>Може ли да е отрицателен (издърпване/натискане).</summary>
    public bool AllowNegative { get; init; }
    /// <summary>Отвор: приема и „M10“ (сменя размера по ISO).</summary>
    public bool IsHole { get; init; }
    /// <summary>Размер по ISO (Prop е MetricSize): приема „M10“ или номиналния диаметър „10“.</summary>
    public bool IsSize { get; init; }

    PropertyInfo Info => Target.GetType().GetProperty(Prop)!;

    /// <summary>Сегашната стойност, както се показва (мм).</summary>
    public double Value => IsSize ? HoleTable.Get((MetricSize)Info.GetValue(Target)!).D
        : IsHole && Target is HoleFeature h && Prop == nameof(HoleFeature.Diameter)
        ? h.DrillD() : Convert.ToDouble(Info.GetValue(Target)) * Scale;

    /// <summary>Текстът за полето за редакция.</summary>
    public string EditText => IsSize ? Info.GetValue(Target)!.ToString()!
        : IsHole && Target is HoleFeature h && Prop == nameof(HoleFeature.Diameter) && h.Diameter <= 0 && h.Type == HoleType.Tapped
        ? h.Size.ToString() : Geo.F(Math.Round(Value, 3));

    /// <summary>Същият размер с други линии/място (напр. преместен в света).</summary>
    public DriveDim WithDim(Dim3D d) => new()
    {
        Feature = Feature, Target = Target, Prop = Prop, Scale = Scale, Label = Label, Dim = d,
        AllowNegative = AllowNegative, IsHole = IsHole, IsSize = IsSize,
    };
}

public static class DriveDims
{
    /// <summary>Свойствата на простите тела, които са размери (име, множител).</summary>
    static readonly Dictionary<Type, (string Prop, double Scale)[]> SolidProps = new()
    {
        [typeof(BoxSolid)] = new[] { (nameof(BoxSolid.Width), 1.0), (nameof(BoxSolid.Depth), 1.0), (nameof(BoxSolid.Height), 1.0) },
        [typeof(CylinderSolid)] = new[] { (nameof(CylinderSolid.Radius), 2.0), (nameof(CylinderSolid.Height), 1.0) },
        [typeof(ConeSolid)] = new[] { (nameof(ConeSolid.BottomRadius), 2.0), (nameof(ConeSolid.TopRadius), 2.0), (nameof(ConeSolid.Height), 1.0) },
        [typeof(SphereSolid)] = new[] { (nameof(SphereSolid.Radius), 2.0) },
        [typeof(ExtrudeSolid)] = new[] { (nameof(ExtrudeSolid.Height), 1.0) },
    };

    /// <summary>Защо размерите на тялото не се сменят с двоен клик (null — сменят се).</summary>
    public static string? NotEditable(Solid3D s)
    {
        if (s is MeshSolid) return "Слято или внесено тяло (STL/OBJ) — няма история с размери, затова размерите му не се сменят с двоен клик. Може да го мащабирате или да го начертаете наново като детайл с история.";
        if (Dims(s).Count == 0 && s is FeaturePart fp && fp.Features.Any(f => f is SheetFeature or BendFeature))
            return "Огънат детайл (ламарина или огъване) — рамената, ъглите и радиусът се сменят в „🌳 История“: двоен клик (или ✎) върху операцията.";
        if (Dims(s).Count == 0) return "Това тяло няма водещи размери (не е създадено с размери — напр. слято или начертано свободно). Размерите не се сменят с двоен клик.";
        return null;
    }

    /// <summary>Водещите размери в света (с положението на тялото).</summary>
    public static List<DriveDim> For(Solid3D s) => For(s, Frame3D.From(s.GetTransform()));

    /// <summary>Водещите размери, преместени с world (координати на детайла → света/сглобката).</summary>
    public static List<DriveDim> For(Solid3D s, Frame3D world)
    {
        var res = new List<DriveDim>();
        foreach (var d in Dims(s))
        {
            var lines = d.Dim.Lines.Select(l => (world.Transform(l.A), world.Transform(l.B))).ToList();
            res.Add(d.WithDim(d.Dim with { Lines = lines, TextAt = world.Transform(d.Dim.TextAt) }));
        }
        return res;
    }

    /// <summary>Водещите размери в координатите на детайла.</summary>
    public static List<DriveDim> Dims(Solid3D s)
    {
        var res = new List<DriveDim>();
        try
        {
            if (s is FeaturePart fp) FromPart(fp, res);
            else if (SolidProps.ContainsKey(s.GetType()))
                FromSolid(null, s, Bounds(PolyUtil.Tris(PolyUtil.FromMesh(s.BuildMesh(), Frame3D.Identity))), res, s.Name);
        }
        catch (Exception) { /* размерите са само помощ — повредено тяло не бива да чупи изгледа */ }
        return res;
    }

    static Rect3D Bounds(IEnumerable<(Point3D A, Point3D B, Point3D C)> tris) => MeshOps.Bounds(tris);

    static void FromPart(FeaturePart fp, List<DriveDim> res)
    {
        var body = Bounds(PolyUtil.Tris(fp.Evaluate().Body));
        if (body.IsEmpty) return;
        double size = Math.Max(body.SizeX, Math.Max(body.SizeY, body.SizeZ));
        int labels = 0;
        foreach (var f in fp.Features)
        {
            if (f.Suppressed) continue;
            switch (f)
            {
                case BaseFeature bf when bf.Solid != null && SolidProps.ContainsKey(bf.Solid.GetType()):
                    FromSolid(bf, bf.Solid, Bounds(PolyUtil.Tris(PolyUtil.FromSolid(bf.Solid, Frame3D.Identity))), res, f.Name);
                    break;
                case TemplateFeature tf:
                    FromTemplate(tf, body, res, ref labels);
                    break;
                case ExtrudeFeature ef when ef.End == ExtrudeEnd.Depth:
                    FromExtrude(fp, ef, res, size);
                    break;
                case HoleFeature hf when hf.Spots.Count > 0:
                    FromHole(hf, res, size);
                    break;
                case FilletFeature ff when ff.Edges.Count > 0:
                    res.Add(Edge(ff, ff.Edges[0], nameof(FilletFeature.Radius), "R" + Geo.F(ff.Radius), size));
                    break;
                case ChamferFeature cf when cf.Edges.Count > 0:
                    res.Add(Edge(cf, cf.Edges[0], nameof(ChamferFeature.Distance), Geo.F(cf.Distance) + "×45°", size));
                    break;
                case PushPullFeature pp:
                {
                    var n = pp.N; n.Normalize();
                    var b = pp.P + n * pp.Distance;
                    res.Add(new DriveDim
                    {
                        Feature = pp, Target = pp, Prop = nameof(PushPullFeature.Distance), AllowNegative = true,
                        Label = $"{pp.Name} — разстояние (мм; + навън, − навътре)",
                        Dim = new Dim3D(new() { (pp.P, b) }, b + n * Math.Max(2, size * 0.04), (pp.Distance < 0 ? "−" : "+") + Geo.F(Math.Abs(pp.Distance))),
                    });
                    break;
                }
                case ThreadFeature th:
                    FromThread(th, res, size);
                    break;
                case RibFeature rf:
                    FromRib(rf, res, size);
                    break;
                case ShellFeature sf:
                    res.Add(LabelDim(sf, sf, nameof(ShellFeature.Thickness), 1, "стена", body, ref labels));
                    break;
            }
        }
    }

    /// <summary>Размерите на просто тяло: всеки върху оста, по която габаритът е равен на стойността.</summary>
    static void FromSolid(Feature? f, Solid3D s, Rect3D b, List<DriveDim> res, string owner)
    {
        if (b.IsEmpty) return;
        var used = new bool[3];
        int labels = 0;
        foreach (var (prop, scale) in SolidProps[s.GetType()])
        {
            var pi = s.GetType().GetProperty(prop)!;
            double v = Convert.ToDouble(pi.GetValue(s)) * scale;
            if (v <= 0) continue;
            string label = $"{owner} — {DisplayName(pi)}" + (scale == 2 ? " (въведете диаметъра)" : "");
            string text = (scale == 2 ? "Ø" : "") + Geo.F(Math.Round(v, 2));
            int axis = MatchAxis(b, v, used, s is CylinderSolid or ConeSolid or ExtrudeSolid && prop == "Height" ? 2 : -1);
            object target = s;
            if (axis >= 0)
            {
                used[axis] = true;
                res.Add(new DriveDim { Feature = f, Target = target, Prop = prop, Scale = scale, Label = label, Dim = AxisDim(b, axis, text, scale == 2) });
            }
            else res.Add(LabelDim(f, target, prop, scale, (scale == 2 ? "Ø" : DisplayName(pi)), b, ref labels, text, label));
        }
    }

    /// <summary>Шаблон: числовите параметри в мм. Които съвпадат с габарита — върху ръба; останалите — надписи над детайла.</summary>
    static void FromTemplate(TemplateFeature tf, Rect3D b, List<DriveDim> res, ref int labels)
    {
        var used = new bool[3];
        foreach (var pi in tf.GetType().GetProperties())
        {
            if (pi.PropertyType != typeof(double) || !pi.CanWrite) continue;
            if (pi.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false }) continue;
            string name = DisplayName(pi);
            if (name == pi.Name || !name.Contains("мм") && !name.Contains("Ø")) continue;
            double v = (double)pi.GetValue(tf)!;
            if (v <= 0) continue;
            string label = $"{tf.Name} — {name}";
            int axis = MatchAxis(b, v, used, -1);
            if (axis >= 0)
            {
                used[axis] = true;
                res.Add(new DriveDim { Feature = tf, Target = tf, Prop = pi.Name, Label = label, Dim = AxisDim(b, axis, Geo.F(Math.Round(v, 2)), false) });
            }
            else res.Add(LabelDim(tf, tf, pi.Name, 1, Short(name), b, ref labels, null, label));
        }
    }

    static void FromExtrude(FeaturePart fp, ExtrudeFeature ef, List<DriveDim> res, double size)
    {
        if (fp.Features.FirstOrDefault(x => x.Id == ef.SketchId) is not SketchFeature sk) return;
        var pts = sk.SamplePoints();
        if (pts.Count == 0) return;
        // най-далечната от центъра точка на контура — линията да е до ръба, не вътре в тялото
        var c = new Point3D(pts.Average(p => p.X), pts.Average(p => p.Y), pts.Average(p => p.Z));
        var edge = pts.OrderByDescending(p => (p - c).LengthSquared).First();
        var n = sk.PlaneNormal(); n.Normalize();
        double sign = (ef.Cut ? -1 : 1) * (ef.Side == ExtrudeSide.Reverse ? -1 : 1);
        var d = n * sign;
        var out1 = edge - c; if (out1.LengthSquared > 1e-12) out1.Normalize();
        var o = edge + out1 * Math.Max(3, size * 0.06);
        string kind = ef.Cut ? "дълбочина на изрязването" : "височина на екструзията";
        var a0 = o; var a1 = o + d * ef.Depth;
        res.Add(new DriveDim
        {
            Feature = ef, Target = ef, Prop = nameof(ExtrudeFeature.Depth), Label = $"{ef.Name} — {kind} (мм)",
            Dim = new Dim3D(new() { (a0, a1), (edge, a0) }, a0 + d * (ef.Depth / 2), Geo.F(Math.Round(ef.Depth, 2))),
        });
        if (ef.Side == ExtrudeSide.Both && ef.Depth2 > 0)
        {
            var b1 = o - d * ef.Depth2;
            res.Add(new DriveDim
            {
                Feature = ef, Target = ef, Prop = nameof(ExtrudeFeature.Depth2), Label = $"{ef.Name} — {kind} обратно (мм)",
                Dim = new Dim3D(new() { (a0, b1) }, a0 - d * (ef.Depth2 / 2), Geo.F(Math.Round(ef.Depth2, 2))),
            });
        }
    }

    static void FromHole(HoleFeature hf, List<DriveDim> res, double size)
    {
        var s = hf.Spots[0];
        var n = s.N; n.Normalize();
        var u = Frame3D.AnyPerpendicular(n); u.Normalize();
        double r = hf.DrillD() / 2;
        string count = hf.Spots.Count > 1 ? $"{hf.Spots.Count}× " : "";
        string text = count + (hf.Type == HoleType.Tapped && hf.Diameter <= 0 ? hf.Size.ToString() : "Ø" + Geo.F(Math.Round(hf.DrillD(), 2)));
        res.Add(new DriveDim
        {
            Feature = hf, Target = hf, Prop = nameof(HoleFeature.Diameter), IsHole = true,
            Label = $"{hf.Name} — диаметър (мм) или размер по ISO (M3…M24)",
            Dim = new Dim3D(new() { (s.P - u * r, s.P + u * r) }, s.P + n * Math.Max(2, size * 0.05) + u * (r + Math.Max(2, size * 0.04)), text, true),
        });
        if (!hf.ThroughAll && hf.Depth > 0)
        {
            var side = s.P + u * (r + Math.Max(2, size * 0.03));
            var end = side - n * hf.Depth;
            res.Add(new DriveDim
            {
                Feature = hf, Target = hf, Prop = nameof(HoleFeature.Depth), Label = $"{hf.Name} — дълбочина (мм)",
                Dim = new Dim3D(new() { (side, end) }, side - n * (hf.Depth / 2), "↧" + Geo.F(Math.Round(hf.Depth, 2))),
            });
        }
    }

    static DriveDim Edge(EdgeFeature f, EdgeRef e, string prop, string text, double size)
    {
        Point3D at;
        if (e.Circle)
        {
            var u = Frame3D.AnyPerpendicular(e.N); u.Normalize();
            at = e.C + u * e.R;
        }
        else at = e.A + (e.B - e.A) * 0.5;
        var lift = new Vector3D(1, -1, 1); lift.Normalize();
        var t = at + lift * Math.Max(3, size * 0.06);
        string name = f is FilletFeature ? "радиус на закръглението" : "фаска 45°";
        return new DriveDim { Feature = f, Target = f, Prop = prop, Label = $"{f.Name} — {name} (мм)", Dim = new Dim3D(new() { (at, t) }, t, text, true) };
    }

    /// <summary>Надпис над детайла (за размери, които не лежат върху ръб на габарита).</summary>
    static DriveDim LabelDim(Feature? f, object target, string prop, double scale, string name, Rect3D b, ref int k, string? text = null, string? label = null)
    {
        var pi = target.GetType().GetProperty(prop)!;
        double v = Convert.ToDouble(pi.GetValue(target)) * scale;
        double size = Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ));
        double step = Math.Max(4, size * 0.08);
        var at = new Point3D(b.X, b.Y, b.Z + b.SizeZ + step * (0.8 + k));
        var foot = new Point3D(b.X, b.Y, b.Z + b.SizeZ);
        k++;
        return new DriveDim
        {
            Feature = f, Target = target, Prop = prop, Scale = scale,
            Label = label ?? $"{f?.Name} — {DisplayName(pi)}",
            Dim = new Dim3D(k == 1 ? new() { (foot, at) } : new(), at, text ?? $"{name} {Geo.F(Math.Round(v, 2))}", false, true),
        };
    }

    static int MatchAxis(Rect3D b, double v, bool[] used, int prefer)
    {
        double[] s = { b.SizeX, b.SizeY, b.SizeZ };
        double tol = Math.Max(0.02, v * 1e-3);
        if (prefer >= 0 && !used[prefer] && Math.Abs(s[prefer] - v) < tol) return prefer;
        for (int i = 2; i >= 0; i--)   // височината (Z) първа: „кутия 40 висока“ е най-честият случай
            if (!used[i] && Math.Abs(s[i] - v) < tol) return i;
        return -1;
    }

    /// <summary>Размер по ос на габарита (като DIMS3D: X отпред долу, Y вдясно долу, Z отпред вдясно).</summary>
    static Dim3D AxisDim(Rect3D b, int axis, string text, bool dia)
    {
        var all = ShopDims.Overall(b);
        // Overall пропуска нулевите оси — намираме по посоката
        foreach (var d in all)
        {
            var v = d.Lines[0].B - d.Lines[0].A;
            int ax = Math.Abs(v.X) > 1e-9 ? 0 : Math.Abs(v.Y) > 1e-9 ? 1 : 2;
            if (ax == axis) return d with { Text = (dia ? "Ø" : "") + text.TrimStart('Ø') };
        }
        return new Dim3D(new(), b.Location, text);
    }

    static string DisplayName(PropertyInfo pi) => pi.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? pi.Name;
    static void FromThread(ThreadFeature th, List<DriveDim> res, double size)
    {
        var n = th.N; n.Normalize();
        var u = Frame3D.AnyPerpendicular(n); u.Normalize();
        double r = HoleTable.Get(th.Size).D / 2;
        var top = th.P + u * r;
        var at = th.P - n * Math.Max(2, size * 0.05) + u * (r + Math.Max(3, size * 0.05));   // −n = навън
        res.Add(new DriveDim
        {
            Feature = th, Target = th, Prop = nameof(ThreadFeature.Size), IsSize = true,
            Label = $"{th.Name} — размер на резбата (M3 … M24)",
            Dim = new Dim3D(new() { (top, at) }, at, th.Size.ToString(), true),
        });
        var side = th.P - u * (r + Math.Max(2, size * 0.03));
        var end = side + n * th.Len();
        res.Add(new DriveDim
        {
            Feature = th, Target = th, Prop = nameof(ThreadFeature.Length), Label = $"{th.Name} — дължина на резбата (мм)",
            Dim = new Dim3D(new() { (side, end) }, side + n * (th.Len() / 2), "≋" + Geo.F(Math.Round(th.Len(), 2))),
        });
    }

    static void FromRib(RibFeature rf, List<DriveDim> res, double size)
    {
        var cs = rf.Centers();
        if (cs.Count == 0) return;
        var c = cs[0];
        var u1 = rf.U1; u1.Normalize();
        var u2 = rf.U2; u2.Normalize();
        var e = rf.B - rf.A; if (e.LengthSquared > 1e-12) e.Normalize();
        var off = e * (rf.Thickness / 2 + Math.Max(2, size * 0.03));
        var p0 = c + off;
        res.Add(new DriveDim
        {
            Feature = rf, Target = rf, Prop = nameof(RibFeature.Leg1), Label = $"{rf.Name} — рамо по първата стена (мм)",
            Dim = new Dim3D(new() { (p0, p0 + u1 * rf.Leg1) }, p0 + u1 * (rf.Leg1 / 2), Geo.F(Math.Round(rf.Leg1, 2))),
        });
        res.Add(new DriveDim
        {
            Feature = rf, Target = rf, Prop = nameof(RibFeature.Leg2), Label = $"{rf.Name} — рамо по втората стена (мм)",
            Dim = new Dim3D(new() { (p0, p0 + u2 * rf.Leg2) }, p0 + u2 * (rf.Leg2 / 2), Geo.F(Math.Round(rf.Leg2, 2))),
        });
        var mid = c + u1 * (rf.Leg1 / 3) + u2 * (rf.Leg2 / 3);
        var lab = mid + (u1 + u2) * Math.Max(4, size * 0.06);
        res.Add(new DriveDim
        {
            Feature = rf, Target = rf, Prop = nameof(RibFeature.Thickness), Label = $"{rf.Name} — дебелина на реброто (мм)",
            Dim = new Dim3D(new() { (mid, lab) }, lab, "t" + Geo.F(Math.Round(rf.Thickness, 2)), false, true),
        });
    }

    static string Short(string name) { int i = name.IndexOf(" ("); return (i > 0 ? name[..i] : name).ToLowerInvariant(); }

    /// <summary>Сменя размера с въведения текст. При грешка (невалидно число или операцията дава грешка)
    /// връща старата стойност и текста на грешката. Отворите приемат и „M10“.</summary>
    public static string? Apply(Solid3D s, DriveDim d, string input)
    {
        input = input.Trim().Replace(',', '.');
        var pi = d.Target.GetType().GetProperty(d.Prop)!;
        object old = pi.GetValue(d.Target)!;
        HoleFeature? hole = d.IsHole ? d.Target as HoleFeature : null;
        var oldSize = hole?.Size;
        if (d.IsSize)
        {
            string t = input.TrimStart('M', 'm', 'М', 'м').Trim();
            if (!Enum.TryParse<MetricSize>("M" + t, out var ms) || !Enum.IsDefined(ms))
                return "Непознат размер — въведете M3, M4, M5, M6, M8, M10, M12 … M24.";
            pi.SetValue(d.Target, ms);
        }
        else if (hole != null && input.Length > 1 && (input[0] == 'M' || input[0] == 'm' || input[0] == 'М' || input[0] == 'м'))
        {
            if (!Enum.TryParse<MetricSize>("M" + input[1..].Trim(), out var ms) || !Enum.IsDefined(ms))
                return "Непознат размер — въведете M3, M4, M5, M6, M8, M10, M12 … M24 или диаметър в мм.";
            hole.Size = ms;
            hole.Diameter = 0;
        }
        else
        {
            if (!Geo.TryNum(input.TrimStart('Ø', 'R', 'r'), out var v) || double.IsNaN(v) || double.IsInfinity(v))
                return "Въведете число (мм).";
            if (!d.AllowNegative && v <= 0) return "Размерът трябва да е по-голям от 0.";
            if (d.AllowNegative && Math.Abs(v) < 1e-9) return "Разстоянието не може да е 0.";
            if (hole != null)
            {
                // ако съвпада със стандартния отвор за размера — пазим „по стандарта“
                bool std = Math.Abs(v - StdD(hole, hole.Size)) < 1e-6;
                hole.Diameter = std ? 0 : v;
            }
            else pi.SetValue(d.Target, Convert.ChangeType(v / d.Scale, pi.PropertyType));
        }
        if (s is FeaturePart fp && d.Feature != null)
        {
            fp.Evaluate();
            if (d.Feature.Error is string err)
            {
                pi.SetValue(d.Target, old);
                if (hole != null && oldSize is MetricSize os) hole.Size = os;
                fp.Evaluate();
                return $"Размерът не е приложен: {err}";
            }
        }
        return null;
    }

    static double StdD(HoleFeature h, MetricSize s) => h.Type == HoleType.Tapped ? HoleTable.TapDrill(s) : HoleTable.Get(s).Clearance;
}
