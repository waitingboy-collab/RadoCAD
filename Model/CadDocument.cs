using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

public class Layer
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#111827";
    public double Thickness { get; set; } = 1;
    /// <summary>solid | dashed | center</summary>
    public string LineType { get; set; } = "solid";
    public bool Visible { get; set; } = true;
    /// <summary>Заключен слой: обектите се виждат, но не могат да се избират и променят.</summary>
    public bool Locked { get; set; }

    public static List<Layer> Defaults() => new()
    {
        new() { Name = "Контур",  Color = "#111827", Thickness = 2,   LineType = "solid"  },
        new() { Name = "Тънки",   Color = "#2563EB", Thickness = 1,   LineType = "solid"  },
        new() { Name = "Оси",     Color = "#DC2626", Thickness = 1,   LineType = "center" },
        new() { Name = "Скрити",  Color = "#6B7280", Thickness = 1,   LineType = "dashed" },
        new() { Name = "Размери", Color = "#059669", Thickness = 1,   LineType = "solid"  },
    };
}

public class CadDocument
{
    public int Version { get; set; } = 1;
    public List<Layer> Layers { get; set; } = Layer.Defaults();
    public List<Entity2D> Entities { get; set; } = new();
    public List<Solid3D> Solids { get; set; } = new();
    /// <summary>Спецификация (печата се над щампата).</summary>
    public List<BomItem> Bom { get; set; } = new();
    /// <summary>Сглобка (от 0.8). Старите файлове нямат това поле → празна сглобка.</summary>
    public Assembly Assembly { get; set; } = new();

    public static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public Layer GetLayer(string name) => Layers.FirstOrDefault(l => l.Name == name) ?? Layers[0];

    /// <summary>Видим ли е обектът (група — ако поне един обект в нея е на видим слой).</summary>
    public bool Shown(Entity2D e) => e is GroupEntity g ? g.Children.Leaves().Any(c => GetLayer(c.Layer).Visible) : GetLayer(e.Layer).Visible;

    /// <summary>Заключен ли е обектът (група — ако поне един обект в нея е на заключен слой).</summary>
    public bool IsLocked(Entity2D e) => e is GroupEntity g ? g.Children.Leaves().Any(c => GetLayer(c.Layer).Locked) : GetLayer(e.Layer).Locked;

    /// <summary>Може ли обектът да се избира и променя.</summary>
    public bool Editable(Entity2D e) => Shown(e) && !IsLocked(e);

    /// <summary>Брой обекти на слоя (включително в групи).</summary>
    public int CountOn(string layer) => Entities.Leaves().Count(e => e.Layer == layer);

    /// <summary>Обновява асоциативните размери след преместване или промяна на геометрията.</summary>
    public void SyncAssociativeDimensions()
    {
        var all = Entities.Leaves().ToDictionary(e => e.Id, e => e);
        foreach (var dim in Entities.Leaves().OfType<DimBase>())
        {
            dim.AssociationBroken = false;
            switch (dim)
            {
                case DimensionEntity d:
                    if (d.P1Ref != null)
                    {
                        if (ResolvePoint(all, d.P1Ref) is Point p1) d.P1 = p1;
                        else dim.AssociationBroken = true;
                    }
                    if (d.P2Ref != null)
                    {
                        if (ResolvePoint(all, d.P2Ref) is Point p2) d.P2 = p2;
                        else dim.AssociationBroken = true;
                    }
                    break;
                case DiameterDimEntity d:
                    if (d.CircleRef != null)
                    {
                        if (ResolveCircle(all, d.CircleRef) is (Point c, double r)) { d.Center = c; d.Radius = r; }
                        else dim.AssociationBroken = true;
                    }
                    break;
                case RadiusDimEntity d:
                    if (d.CircleRef != null)
                    {
                        if (ResolveCircle(all, d.CircleRef) is (Point c, double r)) { d.Center = c; d.Radius = r; }
                        else dim.AssociationBroken = true;
                    }
                    break;
                case AngularDimEntity d:
                    SyncAngular(all, d);
                    break;
            }
        }
    }

    static Point? ResolvePoint(IReadOnlyDictionary<string, Entity2D> all, DimensionReference r)
    {
        if (!all.TryGetValue(r.EntityId, out var e)) return null;
        return r.Role switch
        {
            "start" => e switch { LineEntity l => l.P1, PolylineEntity p when r.Index >= 0 && r.Index < p.Points.Count => p.Points[r.Index], RectEntity q => q.Corners()[Math.Clamp(r.Index, 0, 3)], _ => null },
            "end" => e switch { LineEntity l => l.P2, PolylineEntity p when r.Index >= 0 && r.Index < p.Points.Count => p.Points[r.Index], RectEntity q => q.Corners()[Math.Clamp(r.Index, 0, 3)], _ => null },
            "center" => e switch { CircleEntity c => c.Center, ArcEntity a => a.Center, _ => null },
            "point" => e switch
            {
                RectEntity q => q.Corners()[Math.Clamp(r.Index, 0, 3)],
                PolylineEntity p when r.Index >= 0 && r.Index < p.Points.Count => p.Points[r.Index],
                _ => r.Point,
            },
            _ => null,
        };
    }

    static (Point, double)? ResolveCircle(IReadOnlyDictionary<string, Entity2D> all, DimensionReference r)
    {
        if (!all.TryGetValue(r.EntityId, out var e)) return null;
        return e switch
        {
            CircleEntity c => (c.Center, c.Radius),
            ArcEntity a => (a.Center, a.Radius),
            _ => null,
        };
    }

    static void SyncAngular(IReadOnlyDictionary<string, Entity2D> all, AngularDimEntity d)
    {
        if (d.Target1 == null || d.Target2 == null || !all.TryGetValue(d.Target1.EntityId, out var e1) || !all.TryGetValue(d.Target2.EntityId, out var e2))
        {
            d.AssociationBroken = true;
            return;
        }
        if (SegmentAt(e1, d.Target1.Index) is not (Point a1, Point b1) ||
            SegmentAt(e2, d.Target2.Index) is not (Point a2, Point b2))
        {
            d.AssociationBroken = true;
            return;
        }
        var x = Curves.LineLine(a1, b1, a2, b2);
        if (x == null) { d.AssociationBroken = true; return; }
        var center = a1 + (b1 - a1) * x.Value.t;
        var u1 = Geo.Unit(b1 - a1);
        var u2 = Geo.Unit(b2 - a2);
        double oldStart = d.StartAngle, oldEnd = d.EndAngle;
        d.Center = center;
        d.StartAngle = ChooseAngle(center, u1, -u1, oldStart);
        d.EndAngle = ChooseAngle(center, u2, -u2, oldEnd);
        d.Ext1 = Geo.Polar(center, d.Radius, d.StartAngle);
        d.Ext2 = Geo.Polar(center, d.Radius, d.EndAngle);
    }

    static double ChooseAngle(Point center, Vector a, Vector b, double old)
    {
        double aa = Geo.AngleDeg(center, center + a);
        double bb = Geo.AngleDeg(center, center + b);
        double da = Math.Abs(Geo.NormDeg(aa - old));
        double db = Math.Abs(Geo.NormDeg(bb - old));
        return da <= db ? aa : bb;
    }

    static (Point, Point)? SegmentAt(Entity2D e, int index)
    {
        if (e is LineEntity l) return (l.P1, l.P2);
        if (e is RectEntity r)
        {
            var c = r.Corners(); int i = Math.Clamp(index, 0, 3); return (c[i], c[(i + 1) % 4]);
        }
        if (e is PolylineEntity p && p.Points.Count >= 2)
        {
            int i = Math.Clamp(index, 0, p.Points.Count - 1);
            int j = (i + 1) % p.Points.Count;
            return (p.Points[i], p.Points[j]);
        }
        return null;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Opts);

    public static CadDocument FromJson(string json)
    {
        var d = JsonSerializer.Deserialize<CadDocument>(json, Opts) ?? new CadDocument();
        if (d.Layers.Count == 0) d.Layers = Layer.Defaults();
        d.Assembly ??= new Assembly();
        var used = new HashSet<string>();
        foreach (var e in d.Entities.Leaves())
        {
            if (string.IsNullOrWhiteSpace(e.Id) || !used.Add(e.Id))
                e.Id = Guid.NewGuid().ToString("N");
        }
        d.SyncAssociativeDimensions();
        return d;
    }

    /// <summary>Копие през JSON. Копие на 2D обект не принадлежи на шаблона (Source = null) —
    /// така обновяването на чертежа от шаблона не трие копията, направени от потребителя.</summary>
    public static T Clone<T>(T obj) where T : class
    {
        var c = JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(obj, Opts), Opts)!;
        if (c is Entity2D e)
        {
            e.Source = null;
            e.Id = Guid.NewGuid().ToString("N");
            foreach (var child in e is GroupEntity g ? g.Children.Leaves() : Array.Empty<Entity2D>())
                child.Id = Guid.NewGuid().ToString("N");
            switch (e)
            {
                case DimensionEntity d: d.P1Ref = d.P2Ref = null; break;
                case DiameterDimEntity d: d.CircleRef = null; break;
                case RadiusDimEntity d: d.CircleRef = null; break;
                case AngularDimEntity d: d.Target1 = d.Target2 = null; break;
            }
        }
        return c;
    }
}

/// <summary>Отмяна/връщане чрез снимки на документа.</summary>
public class UndoStack
{
    readonly LinkedList<string> undo = new();
    readonly Stack<string> redo = new();
    const int Max = 200;

    public void Push(CadDocument d)
    {
        undo.AddLast(d.ToJson());
        if (undo.Count > Max) undo.RemoveFirst();
        redo.Clear();
    }

    /// <summary>Маха последното Push (действието е отказано и нищо не е променено).</summary>
    public void Drop() { if (undo.Count > 0) undo.RemoveLast(); }

    public CadDocument? Undo(CadDocument current)
    {
        if (undo.Count == 0) return null;
        redo.Push(current.ToJson());
        var s = undo.Last!.Value;
        undo.RemoveLast();
        return CadDocument.FromJson(s);
    }

    public CadDocument? Redo(CadDocument current)
    {
        if (redo.Count == 0) return null;
        undo.AddLast(current.ToJson());
        return CadDocument.FromJson(redo.Pop());
    }

    public void Clear() { undo.Clear(); redo.Clear(); }
}
