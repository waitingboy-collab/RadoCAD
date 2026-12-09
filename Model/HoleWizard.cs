using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

// Етап 0.45 — отвор с един бутон: малък диалог (M3–M24, през/на дълбочина, зенкер, резба, подредба),
// който пълни съществуващия HoleFeature (операцията в историята остава същата).

public enum HoleHead
{
    [Description("Без — прав отвор")] None,
    [Description("Цилиндричен зенкер (винт с вътрешен шестостен)")] Counterbore,
    [Description("Конусен зенкер 90° (винт с потъваща глава)")] Countersink,
}

public enum HoleLayout
{
    [Description("Където щракнах")] Clicked,
    [Description("4 в ъглите на стената")] Corners,
    [Description("1 в центъра на стената")] Center,
}

/// <summary>Простите избори за отвор — за диалога; превръщат се в HoleFeature.</summary>
public class HoleSpec
{
    [DisplayName("Размер (M3 … M24)")] public MetricSize Size { get; set; } = MetricSize.M5;
    [DisplayName("С резба (козметична, ISO)")] public bool Thread { get; set; }
    [DisplayName("Глава на винта (зенкер)")] public HoleHead Head { get; set; }
    [DisplayName("През цялата стена")] public bool Through { get; set; } = true;
    [DisplayName("Дълбочина (мм, ако не е през)")] public double Depth { get; set; } = 12;
    [DisplayName("Подредба")] public HoleLayout Layout { get; set; }
    [DisplayName("Отстояние от ръба (мм, за ъглите)")] public double Inset { get; set; } = 10;

    public HoleType Type => Thread ? HoleType.Tapped : Head switch
    {
        HoleHead.Counterbore => HoleType.Counterbore,
        HoleHead.Countersink => HoleType.Countersink,
        _ => HoleType.Simple,
    };

    public static HoleSpec From(HoleFeature h) => new()
    {
        Size = h.Size, Thread = h.Type == HoleType.Tapped, Through = h.ThroughAll, Depth = h.Depth,
        Head = h.Type switch { HoleType.Counterbore => HoleHead.Counterbore, HoleType.Countersink => HoleHead.Countersink, _ => HoleHead.None },
    };

    /// <summary>Грешка в изборите (null = наред).</summary>
    public string? Validate()
    {
        if (Thread && Head != HoleHead.None) return "Резба и зенкер в един отвор не се правят — изберете или резба (винтът се завива), или зенкер (винтът минава и главата потъва).";
        if (!Through && !(Depth > 0)) return "Дълбочината трябва да е по-голяма от 0.";
        if (Layout == HoleLayout.Corners && !(Inset > 0)) return "Отстоянието от ръба трябва да е по-голямо от 0.";
        return null;
    }

    /// <summary>Записва изборите в операцията. Собственият диаметър се нулира, ако се смени размерът или видът.</summary>
    public void ApplyTo(HoleFeature h)
    {
        if (h.Size != Size || h.Type != Type) h.Diameter = 0;
        h.Size = Size;
        h.Type = Type;
        h.ThroughAll = Through;
        if (Depth > 0) h.Depth = Depth;
    }

    /// <summary>Най-големият радиус на отвора на стената (с главата) — за проверка на отстоянието.</summary>
    public double OuterRadius()
    {
        var row = HoleTable.Get(Size);
        return Type switch
        {
            HoleType.Counterbore => row.CbD / 2,
            HoleType.Countersink => row.CsD / 2,
            HoleType.Tapped => row.D / 2,
            _ => row.Clearance / 2,
        };
    }

    public string Text() => $"{Size}" + (Thread ? " с резба" : Head == HoleHead.Counterbore ? " със зенкер" : Head == HoleHead.Countersink ? " с конус" : "")
                            + (Through ? ", през" : $", {Geo.F(Depth)} мм");
}

public static class HoleWizard
{
    /// <summary>
    /// Центровете на отворите по подредбата: щракнатите, 4 в ъглите на стената (отстояние inset от ръбовете на
    /// габарита ѝ) или 1 в центъра. Стената е тази на първото щракване. Грешка → null и текст.
    /// </summary>
    public static List<HoleSpot>? Spots(List<Csg.Poly> body, List<HoleSpot> clicked, HoleSpec spec, out string? error)
    {
        error = null;
        if (clicked.Count == 0) { error = "Няма щракната стена."; return null; }
        if (spec.Layout == HoleLayout.Clicked) return clicked.Select(s => new HoleSpot { P = s.P, N = s.N }).ToList();
        var first = clicked[0];
        var face = PushPull.FindFace(body, first.P, first.N);
        if (face == null || face.Outer.Count < 3) { error = "Стената не е намерена — щракнете плоска стена."; return null; }
        var b = Geo.BoundsOf(face.Outer);
        var pts = new List<Point>();
        if (spec.Layout == HoleLayout.Center) pts.Add(new Point(b.X + b.Width / 2, b.Y + b.Height / 2));
        else
        {
            double r = spec.OuterRadius();
            if (spec.Inset < r + 0.5)
            {
                error = $"Отстоянието {Geo.F(spec.Inset)} мм е твърде малко за {spec.Size} — трябва поне {Geo.F(Math.Ceiling((r + 0.5) * 2) / 2)} мм.";
                return null;
            }
            if (b.Width < 2 * spec.Inset + 2 * r || b.Height < 2 * spec.Inset + 2 * r)
            {
                error = $"Стената ({Geo.F(Math.Round(b.Width, 1))} × {Geo.F(Math.Round(b.Height, 1))} мм) е твърде малка за 4 отвора с отстояние {Geo.F(spec.Inset)} мм.";
                return null;
            }
            double x0 = b.X + spec.Inset, x1 = b.X + b.Width - spec.Inset, y0 = b.Y + spec.Inset, y1 = b.Y + b.Height - spec.Inset;
            pts.AddRange(new[] { new Point(x0, y0), new Point(x1, y0), new Point(x1, y1), new Point(x0, y1) });
        }
        foreach (var p in pts)
            if (!Geo.PointInPolygon(p, face.Outer) || face.Holes.Any(h => Geo.PointInPolygon(p, h)))
            {
                error = "Някой от отворите пада извън стената (стената не е правоъгълна или има изрез) — изберете „Където щракнах“.";
                return null;
            }
        var n = face.Frame.Rotate(new Vector3D(0, 0, 1)); n.Normalize();
        return pts.Select(p => new HoleSpot { P = Round(face.Frame.Transform(new Point3D(p.X, p.Y, 0))), N = n }).ToList();
    }

    static Point3D Round(Point3D p) => new(Math.Round(p.X, 4), Math.Round(p.Y, 4), Math.Round(p.Z, 4));

    /// <summary>Нов отвор по изборите (името се дава при добавяне).</summary>
    public static HoleFeature Make(HoleSpec spec, List<HoleSpot> spots)
    {
        var h = new HoleFeature { Spots = spots };
        spec.ApplyTo(h);
        return h;
    }
}
