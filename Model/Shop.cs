using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

// Етап 0.15 — лесен режим за цеха: прости размери в 3D, технологична карта, водач стъпка по стъпка.

/// <summary>Размер в 3D: линии (размерна и помощни), точката на текста и текстът.</summary>
public sealed record Dim3D(List<(Point3D A, Point3D B)> Lines, Point3D TextAt, string Text, bool IsDiameter = false, bool IsPosition = false);

/// <summary>Прости размери върху детайла: габарит (дължина × ширина × височина) и диаметрите на отворите/валовете.</summary>
public static class ShopDims
{
    /// <summary>Габаритът на тялото в света (с положението му).</summary>
    public static Rect3D WorldBounds(Solid3D s)
    {
        var m = s.BuildMesh();
        var f = Frame3D.From(s.GetTransform());
        var b = Rect3D.Empty;
        foreach (var p in m.Positions) b.Union(f.Transform(p));
        return b;
    }

    /// <summary>Трите габаритни размера: по X — отпред долу, по Y — вдясно долу, по Z — отпред вдясно.</summary>
    public static List<Dim3D> Overall(Rect3D b)
    {
        var res = new List<Dim3D>();
        if (b.IsEmpty) return res;
        double size = Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ));
        double off = Math.Max(5, size * 0.12), ext = off * 0.25;
        double x0 = b.X, x1 = b.X + b.SizeX, y0 = b.Y, y1 = b.Y + b.SizeY, z0 = b.Z, z1 = b.Z + b.SizeZ;
        if (b.SizeX > 1e-6)
        {
            double y = y0 - off;
            res.Add(new Dim3D(new()
            {
                (new Point3D(x0, y, z0), new Point3D(x1, y, z0)),
                (new Point3D(x0, y0, z0), new Point3D(x0, y - ext, z0)),
                (new Point3D(x1, y0, z0), new Point3D(x1, y - ext, z0)),
            }, new Point3D((x0 + x1) / 2, y, z0), Geo.F(Math.Round(b.SizeX, 1))));
        }
        if (b.SizeY > 1e-6)
        {
            double x = x1 + off;
            res.Add(new Dim3D(new()
            {
                (new Point3D(x, y0, z0), new Point3D(x, y1, z0)),
                (new Point3D(x1, y0, z0), new Point3D(x + ext, y0, z0)),
                (new Point3D(x1, y1, z0), new Point3D(x + ext, y1, z0)),
            }, new Point3D(x, (y0 + y1) / 2, z0), Geo.F(Math.Round(b.SizeY, 1))));
        }
        if (b.SizeZ > 1e-6)
        {
            double x = x1 + off, y = y0 - off * 0.0;
            res.Add(new Dim3D(new()
            {
                (new Point3D(x, y, z0), new Point3D(x, y, z1)),
                (new Point3D(x1, y0, z1), new Point3D(x + ext, y, z1)),
            }, new Point3D(x, y, (z0 + z1) / 2), Geo.F(Math.Round(b.SizeZ, 1))));
        }
        return res;
    }

    /// <summary>Диаметрите на цилиндричните стени (отвори, валове) — по един надпис за ос и радиус, на горния край
    /// на оста; най-много max. Закръгленията и сферите не се броят (не са цели цилиндри).</summary>
    /// <summary>Целите цилиндри на тялото (по един за ос и радиус) — в координатите на тялото.</summary>
    public static List<CylinderInfo> Cylinders(Solid3D s, int max = 40)
    {
        var body = s is FeaturePart fp ? fp.Evaluate().Body : PolyUtil.FromMesh(s.BuildMesh(), Frame3D.Identity);
        var g = PartGeometry.FromTriangles(PolyUtil.Tris(body));
        var seen = new List<CylinderInfo>();
        var done = new bool[g.Count];
        for (int t = 0; t < g.Count && seen.Count < max; t++)
        {
            if (done[t] || PushPull.IsPlanar(g, t)) continue;
            var region = g.SmoothRegion(t);
            foreach (int r in region) done[r] = true;
            var (c, _) = PushPull.CylinderAt(g, t, g.Centroid(t), g.N[t]);
            if (c == null) continue;
            bool dup = seen.Any(o =>
            {
                if (Math.Abs(o.R - c.R) > 0.01 + 1e-3 * c.R || Math.Abs(Math.Abs(Vector3D.DotProduct(o.Axis, c.Axis)) - 1) > 1e-3) return false;
                var d = c.Center - o.Center;
                return (d - c.Axis * Vector3D.DotProduct(d, c.Axis)).Length < 0.01 + 1e-3 * c.R;
            });
            if (!dup) seen.Add(c);
        }
        return seen;
    }

    /// <summary>Горният край на оста на цилиндъра в света и посоката на оста.</summary>
    static (Point3D Top, Vector3D Axis) TopEnd(CylinderInfo c, Frame3D world)
    {
        var e0 = world.Transform(c.Center + c.Axis * c.T0);
        var e1 = world.Transform(c.Center + c.Axis * c.T1);
        var ax = world.Rotate(c.Axis); ax.Normalize();
        // „горе“: по-високият край; при хоризонтална ос — краят по-далеч по X+Y (към зрителя в изометрия)
        bool firstIsTop = Math.Abs(e0.Z - e1.Z) > 1e-6 ? e0.Z > e1.Z : e0.X + e0.Y > e1.X + e1.Y;
        return (firstIsTop ? e0 : e1, ax);
    }

    /// <summary>Диаметрите на цилиндричните стени (отвори, валове) — по един надпис за ос и радиус, на горния край
    /// на оста; най-много max. Закръгленията и сферите не се броят (не са цели цилиндри).</summary>
    public static List<Dim3D> Diameters(Solid3D s, int max = 12)
    {
        var world = Frame3D.From(s.GetTransform());
        var res = new List<Dim3D>();
        foreach (var c in Cylinders(s).Take(max))
        {
            var (top, ax) = TopEnd(c, world);
            var u = Math.Abs(ax.Z) > 0.9 ? new Vector3D(1, 0, 0) : Vector3D.CrossProduct(ax, new Vector3D(0, 0, 1));
            u -= ax * Vector3D.DotProduct(u, ax); u.Normalize();
            res.Add(new Dim3D(new() { (top - u * c.R, top + u * c.R) }, top + u * (c.R * 0.15), "Ø" + Geo.F(Math.Round(2 * c.R, 1)), true));   // до 0.1 мм — отворът е многоъгълник
        }
        return res;
    }

    /// <summary>Къде са отворите: разстоянията от ръбовете на габарита до центъра на всеки отвор (по двете оси,
    /// напречни на оста на отвора), за отвори по X, Y или Z. Еднаквите разстояния се пишат веднъж.</summary>
    public static List<Dim3D> HolePositions(Solid3D s, int maxHoles = 10)
    {
        var world = Frame3D.From(s.GetTransform());
        var b = WorldBounds(s);
        var res = new List<Dim3D>();
        if (b.IsEmpty) return res;
        var axes = new[] { new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), new Vector3D(0, 0, 1) };
        double[] lo = { b.X, b.Y, b.Z };
        var shown = new HashSet<(int, int, long)>();
        foreach (var c in Cylinders(s).Where(c => c.IsHole).Take(maxHoles))
        {
            var (top, ax) = TopEnd(c, world);
            int along = Array.FindIndex(axes, a => Math.Abs(Vector3D.DotProduct(a, ax)) > 0.999);
            if (along < 0) continue;                                                       // наклонен отвор
            double[] pc = { top.X, top.Y, top.Z };
            for (int k = 0; k < 3; k++)
            {
                if (k == along) continue;
                double dist = pc[k] - lo[k];
                if (dist < 0.05) continue;
                // разстоянието за това направление и тази „височина“ на отвора — веднъж
                if (!shown.Add((along, k, (long)Math.Round(dist * 10)))) continue;
                var from = top - axes[k] * dist;
                res.Add(new Dim3D(new() { (from, top) }, from + axes[k] * (dist / 2), Geo.F(Math.Round(dist, 1)), false, true));
            }
        }
        return res;
    }

    public static List<Dim3D> For(Solid3D s, bool diameters = true)
    {
        var res = Overall(WorldBounds(s));
        if (diameters)
        {
            try { res.AddRange(Diameters(s)); res.AddRange(HolePositions(s)); }
            catch { /* размерите са помощни — без диаметри при грешка */ }
        }
        return res;
    }
}

/// <summary>Ред от технологичната карта.</summary>
public sealed record TechStep(int No, string Operation, string Detail);

/// <summary>Технологична карта на детайл: заготовка, операциите от историята (с думи от цеха), контрол.</summary>
public sealed class TechCard
{
    public string Part { get; init; } = "";
    public string Material { get; init; } = "";
    public double MassKg { get; init; }
    public double VolumeCm3 { get; init; }
    public string Size { get; init; } = "";
    public int Quantity { get; set; } = 1;
    public DateTime Date { get; init; } = DateTime.Today;
    public List<TechStep> Steps { get; } = new();
    /// <summary>Операции с грешка или изключени — не влизат в картата, но се споменават.</summary>
    public List<string> Warnings { get; } = new();

    public double TotalMassKg => MassKg * Math.Max(1, Quantity);

    static string F(double v) => Geo.F(v);

    public static string SizeText(Rect3D b) => b.IsEmpty ? "—" : $"{F(Math.Round(b.SizeX, 1))} × {F(Math.Round(b.SizeY, 1))} × {F(Math.Round(b.SizeZ, 1))} мм";

    public static TechCard For(Solid3D s, int quantity = 1)
    {
        var b = ShopDims.WorldBounds(s);
        var m = MassCalc.Of(s);
        string mat = s.Material == MaterialKind.Custom ? $"плътност {F(s.Density)} kg/m³" : Materials.Name(s.Material);
        var card = new TechCard
        {
            Part = s.Name,
            Material = mat,
            MassKg = m.Mass,
            VolumeCm3 = m.Volume / 1000,
            Size = SizeText(b),
            Quantity = Math.Max(1, quantity),
        };
        int no = 1;
        card.Steps.Add(new TechStep(no++, "Заготовка", $"{mat}, габарит {card.Size} (+ припуск по технолог)"));
        if (s is FeaturePart fp)
        {
            foreach (var f in fp.Features)
            {
                if (f.Suppressed) continue;
                if (f.Error != null) { card.Warnings.Add($"„{f.Name}“ е с грешка и не е в картата: {f.Error}"); continue; }
                if (Operation(f) is (string op, string detail)) card.Steps.Add(new TechStep(no++, op, detail));
            }
        }
        else card.Steps.Add(new TechStep(no++, "Оформяне", s.Kind()));
        card.Steps.Add(new TechStep(no, "Контрол", $"габарит {card.Size}; размерите по чертежа"));
        return card;
    }

    /// <summary>Операцията с думи от цеха, или null за помощните (скица, основа без форма).</summary>
    public static (string Op, string Detail)? Operation(Feature f) => f switch
    {
        SketchFeature => null,
        BaseFeature bf => bf.Solid == null ? null : ("Оформяне", bf.Summary() + " " + SizeText(ShopDims.WorldBounds(bf.Solid))),
        TemplateFeature t => ("Оформяне", t.Kind().Replace("Шаблон: ", "") + " " + t.Summary()),
        HoleFeature h => ("Пробиване", h.Summary()),
        PushPullFeature { Surface: PushSurface.Cone } p => p.IsCut ? ("Струговане / зенкероване (конус)", p.Summary()) : ("Наваряване (конус)", p.Summary()),
        PushPullFeature { Surface: PushSurface.Cylinder } p => p.IsCut ? ("Струговане / разстъргване", p.Summary()) : ("Наваряване (по-голям вал, по-тесен отвор)", p.Summary()),
        PushPullFeature p => p.Distance < 0 ? ("Фрезоване", p.Summary()) : ("Добавяне на материал (заварка/наварка)", p.Summary()),
        FilletFeature fl => ("Закръгляне на ръбове", fl.Summary()),
        ChamferFeature c => ("Фаска на ръбове", c.Summary()),
        ThreadFeature th => (th.Type == ThreadKind.Internal ? "Нарязване на резба (метчик)" : "Нарязване на резба (плашка / струг)", th.Summary()),
        RibFeature r => ("Заваряване на ребро", r.Summary()),
        _ => (f.Kind(), f.Summary()),
    };

    /// <summary>Картата като обикновен текст (за копиране и за проверка).</summary>
    public string Text()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"ТЕХНОЛОГИЧНА КАРТА — {Part}");
        sb.AppendLine($"Материал: {Material}; брой: {Quantity}; маса: {F(Math.Round(MassKg, 3))} кг/бр. ({F(Math.Round(TotalMassKg, 3))} кг общо)");
        sb.AppendLine($"Габарит: {Size}; дата: {Date:dd.MM.yyyy}");
        foreach (var s in Steps) sb.AppendLine($"{s.No}. {s.Operation} — {s.Detail}");
        foreach (var w in Warnings) sb.AppendLine("⚠ " + w);
        return sb.ToString();
    }
}

/// <summary>Стъпка от водача: заглавие, обяснение, команда за бутона „Направи“ и проверка дали е направена.</summary>
public sealed record GuideStep(string Title, string Text, string? Command, Func<CadDocument, bool>? Done = null);

public sealed record Guide(string Name, string Goal, IReadOnlyList<GuideStep> Steps);

/// <summary>Водачи стъпка по стъпка за най-честите задачи в цеха.</summary>
public static class Guides
{
    static IEnumerable<FeaturePart> Parts(CadDocument d) => d.Solids.OfType<FeaturePart>();
    static bool Has<T>(CadDocument d) where T : Feature => Parts(d).Any(p => p.Features.OfType<T>().Any(f => !f.Suppressed));

    public static bool HasSolid(CadDocument d) => d.Solids.Count > 0;
    public static bool HasHole(CadDocument d) => Has<HoleFeature>(d);
    public static bool HasPush(CadDocument d) => Has<PushPullFeature>(d);
    public static bool HasChamfer(CadDocument d) => Has<ChamferFeature>(d) || Has<FilletFeature>(d);
    public static bool HasDrawing(CadDocument d) => d.Entities.Count > 0;
    public static bool HasLid(CadDocument d) => Has<LidTemplate>(d);
    public static bool HasTemplate(CadDocument d) => Has<TemplateFeature>(d);

    public static readonly IReadOnlyList<Guide> All = new[]
    {
        new Guide("Първи детайл", "От готов шаблон до чертеж и технологична карта.", new[]
        {
            new GuideStep("Изберете готов детайл", "Натиснете „Направи“ и изберете шаблон (кутия, скоба, фланец, вал…). Въведете размерите и „Създай“.", "TEMPLATE", d => HasTemplate(d) || HasSolid(d)),
            new GuideStep("Проверете размерите", "Натиснете „📐 Размери“ — върху детайла се виждат дължината, ширината, височината и диаметрите. Размер се сменя в „Свойства“ вдясно.", "DIMS3D"),
            new GuideStep("Издърпайте или натиснете стена", "„Направи“, после щракнете стена и влачете: навън добавя материал, навътре изрязва. Число + Enter = точно разстояние.", "PUSH", HasPush),
            new GuideStep("Пробийте отвор", "„Направи“, щракнете стената, където е отворът, после Enter и изберете размер (M3–M24).", "HOLE", HasHole),
            new GuideStep("Направете чертеж", "„Направи“ — изгледите отпред, отгоре, отстрани и разрез се появяват в „2D Чертеж“.", "VIEWS", HasDrawing),
            new GuideStep("Технологична карта", "„Направи“ — картата с материала, масата и операциите; „Печат“ или „Запази картинка“.", "CARD"),
        }),
        new Guide("Кутия с капак", "Корпус с капак (по желание с фалц) и чертеж.", new[]
        {
            new GuideStep("Шаблон „Кутия / корпус“", "„Направи“, изберете „Кутия / корпус“, отметнете „Куха“, „С капак“ и „С фалц“, въведете размерите.", "TEMPLATE", HasLid),
            new GuideStep("Сменете размер", "В „🌳 История“ щракнете „Кутия / корпус“ и сменете ширината в „Свойства“ — капакът и чертежът се променят сами.", null),
            new GuideStep("Отвор за кабел", "„Направи“, щракнете страничната стена на кутията и изберете размер.", "HOLE", HasHole),
            new GuideStep("Технологична карта", "„Направи“ — изберете кутията и отпечатайте картата.", "CARD"),
        }),
        new Guide("Плоча с отвори", "Плоча, отвори, фаска и печат.", new[]
        {
            new GuideStep("Плоча", "„Направи“ — въведете размерите, броя на отворите и отстоянието; изберете 3D тяло.", "PLATE", HasSolid),
            new GuideStep("Фаска на ръбовете", "„Направи“, щракнете ръбовете на плочата, Enter и въведете размера на фаската.", "CHAMFER3D", HasChamfer),
            new GuideStep("Размери върху детайла", "„📐 Размери“ — проверете габарита и диаметрите на отворите.", "DIMS3D"),
            new GuideStep("Технологична карта", "„Направи“ — картата за цеха с операциите.", "CARD"),
        }),
    };

    /// <summary>Първата стъпка, която още не е направена (проверимите), считано от start; Count = всички са готови.</summary>
    public static int NextUndone(Guide g, CadDocument d, int start = 0)
    {
        for (int i = Math.Max(0, start); i < g.Steps.Count; i++)
            if (g.Steps[i].Done is not { } done || !done(d)) return i;
        return g.Steps.Count;
    }
}
