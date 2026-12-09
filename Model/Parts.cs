using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace RadoCAD.Model;

/// <summary>Група от обекти, които се избират и местят като едно цяло (напр. стандартен детайл).
/// Всеки обект в групата пази своя слой.</summary>
public class GroupEntity : Entity2D
{
    [DisplayName("Име")] public string Name { get; set; } = "Група";
    [Browsable(false)] public List<Entity2D> Children { get; set; } = new();
    /// <summary>Параметрите на стандартния детайл (напр. „bolt|M10|50|1“), за 3D модела. Празно за обикновена група.</summary>
    [Browsable(false)] public string Part { get; set; } = "";

    public override string Kind() => "Група";
    public override double Distance(Point p) => Children.Count == 0 ? double.MaxValue : Children.Min(c => c.Distance(p));
    public override IEnumerable<SnapPoint> Snaps() => Children.SelectMany(c => c.Snaps());
    public override void Translate(Vector v) { foreach (var c in Children) c.Translate(v); }
    public override void Transform(Matrix m) => Children = Children.Select(c => Edit2D.Transformed(c, m)).ToList();
    public override Rect Bounds()
    {
        var r = Rect.Empty;
        foreach (var c in Children) r.Union(c.Bounds());
        return r;
    }
}

public static class EntityExt
{
    /// <summary>Обектите с разгънати групи (за рисуване, печат и DXF).</summary>
    public static IEnumerable<Entity2D> Leaves(this IEnumerable<Entity2D> ents)
    {
        foreach (var e in ents)
        {
            if (e is GroupEntity g) { foreach (var c in g.Children.Leaves()) yield return c; }
            else yield return e;
        }
    }
}

/// <summary>Балонче с номер на позиция и изводна линия до детайла.</summary>
public class BalloonEntity : PrimEntity
{
    [DisplayName("Номер")] public string Number { get; set; } = "1";
    [DisplayName("Точка върху детайла")] public Point Target { get; set; }
    [DisplayName("Център на балончето")] public Point Position { get; set; }
    [DisplayName("Височина текст")] public double TextHeight { get; set; } = 5;

    public BalloonEntity() { Layer = "Размери"; }
    public override string Kind() => "Позиция";

    public double Radius() => Math.Max(TextHeight * 1.1, TextMetrics.Width(Number, TextHeight) / 2 + TextHeight * 0.5);

    public override List<Prim> Prims()
    {
        double r = Radius();
        var l = new List<Prim> { new PArc(Position, r, 0, 360) };
        if (Geo.Dist(Target, Position) > r + 1e-6)
        {
            var dir = Geo.Unit(Target - Position);
            l.Add(new PLine(Position + dir * r, Target));
            l.Add(new PDisk(Target, Math.Max(0.5, TextHeight * 0.15)));
        }
        double w = TextMetrics.Width(Number, TextHeight);
        l.Add(new PText(new Point(Position.X - w / 2, Position.Y - TextHeight / 2), TextHeight, 0, Number));
        return l;
    }

    public override void Translate(Vector v) { Target += v; Position += v; }
    public override void Transform(Matrix m) { Target = m.Transform(Target); Position = m.Transform(Position); }
}

/// <summary>Ред от спецификацията.</summary>
public class BomItem
{
    public int Pos { get; set; }
    /// <summary>0.43: ред от под-спецификацията на възела с позиция Pos (1, 2, …); 0 = ред от горното ниво.</summary>
    public int Sub { get; set; }
    /// <summary>„3“ или „3.1“.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string PosText => Sub > 0 ? $"{Pos}.{Sub}" : Pos.ToString();
    public string Name { get; set; } = "";
    public int Qty { get; set; } = 1;
    public string Material { get; set; } = "";
    /// <summary>Маса на един брой, кг (0 = не е посочена).</summary>
    public double Mass { get; set; }
}
