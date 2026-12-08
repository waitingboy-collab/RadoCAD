using System.Text.Encodings.Web;
using System.Text.Json;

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

    public string ToJson() => JsonSerializer.Serialize(this, Opts);

    public static CadDocument FromJson(string json)
    {
        var d = JsonSerializer.Deserialize<CadDocument>(json, Opts) ?? new CadDocument();
        if (d.Layers.Count == 0) d.Layers = Layer.Defaults();
        d.Assembly ??= new Assembly();
        return d;
    }

    /// <summary>Копие през JSON. Копие на 2D обект не принадлежи на шаблона (Source = null) —
    /// така обновяването на чертежа от шаблона не трие копията, направени от потребителя.</summary>
    public static T Clone<T>(T obj) where T : class
    {
        var c = JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(obj, Opts), Opts)!;
        if (c is Entity2D e) e.Source = null;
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
