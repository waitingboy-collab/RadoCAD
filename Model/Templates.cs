using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>
/// Готов шаблон на чест детайл (TEMPLATE): първата операция на детайл с история.
/// Размерите са свойства на операцията — смяна в „Свойства“ преизчислява тялото,
/// а след шаблона могат да се добавят още операции (издърпване, отвори, фаски…).
/// </summary>
public abstract class TemplateFeature : ToolFeature
{
    [JsonIgnore, Browsable(false)] public override bool IsCut => false;

    /// <summary>Заглавие на шаблона (в диалога и в името на детайла).</summary>
    public abstract string Title();
    /// <summary>Името на новия детайл, напр. „Корпус 200×150×100“.</summary>
    public abstract string PartName();
    /// <summary>Проверка на размерите: null = наред, иначе съобщение на български.</summary>
    public abstract string? Validate();
    /// <summary>Тялото като многоъгълници (в координатите на детайла).</summary>
    protected abstract List<Csg.Poly> Body();
    /// <summary>2D чертеж (характерен изглед с размери), с начало (0, 0).</summary>
    public abstract List<Entity2D> Drawing();

    public override string Icon() => "★";

    /// <summary>Копие (през базовия тип Feature, който знае всички видове шаблони).</summary>
    public TemplateFeature Copy() => (TemplateFeature)CadDocument.Clone<Feature>(this);

    public override ToolBody BuildTool(FeatureContext ctx)
    {
        var err = Validate();
        if (err != null) throw new InvalidOperationException(err);
        return new ToolBody { Polys = Body() };
    }

    // ───────────── Помощни ─────────────

    /// <summary>Призма от 2D контур (x, y) в координатна система frame, височина h по оста z на frame.</summary>
    protected static List<Csg.Poly> Prism(List<Point> outer, List<List<Point>> holes, double h, Frame3D frame)
        => PolyUtil.FromMesh(new ExtrudeSolid { Outline = outer, Holes = holes, Height = h }.BuildMesh(), frame);

    protected static List<Csg.Poly> Block(double x0, double y0, double z0, double x1, double y1, double z1)
        => Prism(Rect2(x0, y0, x1, y1), new(), z1 - z0, Frame3D.Translation(new Vector3D(0, 0, z0)));

    /// <summary>Цилиндър (за отвор) с център c, ос axis, радиус r, от c на дължина len по оста.</summary>
    protected static List<Csg.Poly> Cylinder(Point3D c, Vector3D axis, double r, double len, int seg = 48)
    {
        axis.Normalize();
        var x = Frame3D.AnyPerpendicular(axis);
        var frame = PolyUtil.Basis(x, Vector3D.CrossProduct(axis, x), axis, c);
        return Prism(Geo.CirclePoints(new Point(0, 0), r, seg), new(), len, frame);
    }

    protected static List<Point> Rect2(double x0, double y0, double x1, double y1)
        => new() { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) };

    protected static List<Csg.Poly> Minus(List<Csg.Poly> a, List<Csg.Poly> b) => b.Count == 0 ? a : Csg.Subtract(a, b);

    protected static PolylineEntity Poly(IEnumerable<Point> pts, string layer = "Контур")
        => new() { Points = pts.ToList(), Closed = true, Layer = layer };

    protected static RectEntity Rc(double x0, double y0, double x1, double y1, string layer = "Контур")
        => new() { P1 = new Point(x0, y0), P2 = new Point(x1, y1), Layer = layer };

    protected static DimensionEntity Dim(Point a, Point b, double off) => new() { P1 = a, P2 = b, Offset = off };

    protected static IEnumerable<Entity2D> Cross(Point c, double r)
    {
        double e = r + Math.Max(2, r * 0.3);
        yield return new LineEntity { P1 = c - new Vector(e, 0), P2 = c + new Vector(e, 0), Layer = "Оси" };
        yield return new LineEntity { P1 = c - new Vector(0, e), P2 = c + new Vector(0, e), Layer = "Оси" };
    }

    protected static TextEntity Note(double x, double y, double size, string text)
        => new() { Position = new Point(x, y), Height = Math.Clamp(size * 0.045, 2.5, 7), Text = text };

    protected static double Off(double size) => Math.Max(8, size * 0.12);
}

/// <summary>Кутия/корпус: ширина × дълбочина × височина; по желание куха (отворена отгоре) с дебелина на стената.</summary>
public class BoxTemplate : TemplateFeature
{
    [DisplayName("Ширина X (мм)")] public double Width { get; set; } = 200;
    [DisplayName("Дълбочина Y (мм)")] public double Depth { get; set; } = 150;
    [DisplayName("Височина Z (мм)")] public double Height { get; set; } = 100;
    [DisplayName("Куха (корпус)")] public bool Hollow { get; set; } = true;
    [DisplayName("Дебелина на стената (мм)")] public double Wall { get; set; } = 3;
    [DisplayName("Отворена отгоре")] public bool OpenTop { get; set; } = true;

    public override string Kind() => "Шаблон: кутия";
    public override string Title() => "Кутия / корпус";
    public override string PartName() => (Hollow ? "Корпус " : "Кутия ") + $"{F(Width)}×{F(Depth)}×{F(Height)}";
    public override string Summary() => $"{F(Width)}×{F(Depth)}×{F(Height)}" + (Hollow ? $", стена {F(Wall)}" + (OpenTop ? ", отворена" : ", затворена") : "");

    public override string? Validate()
    {
        if (Width <= 0 || Depth <= 0 || Height <= 0) return "Ширината, дълбочината и височината трябва да са по-големи от 0.";
        if (Hollow)
        {
            if (Wall <= 0) return "Дебелината на стената трябва да е по-голяма от 0.";
            if (2 * Wall >= Math.Min(Width, Depth) || Wall * (OpenTop ? 1 : 2) >= Height)
                return "Стената е твърде дебела за тези размери — намалете я или увеличете кутията.";
        }
        return null;
    }

    protected override List<Csg.Poly> Body()
    {
        var b = Block(0, 0, 0, Width, Depth, Height);
        if (!Hollow) return b;
        double top = OpenTop ? Height + 1 : Height - Wall;
        return Minus(b, Block(Wall, Wall, Wall, Width - Wall, Depth - Wall, top));
    }

    public override List<Entity2D> Drawing()
    {
        double off = Off(Math.Max(Width, Math.Max(Depth, Height)));
        var l = new List<Entity2D>();
        // изглед отпред (X–Z)
        l.Add(Rc(0, 0, Width, Height));
        if (Hollow) l.Add(Rc(Wall, Wall, Width - Wall, OpenTop ? Height : Height - Wall, "Скрити"));
        l.Add(Dim(new Point(0, 0), new Point(Width, 0), -off));
        l.Add(Dim(new Point(Width, 0), new Point(Width, Height), -off));
        // изглед отгоре (X–Y), вдясно от изгледа отпред (над него остава място за капака)
        double x0 = Width + 2.5 * off;
        l.Add(Rc(x0, 0, x0 + Width, Depth));
        if (Hollow) l.Add(Rc(x0 + Wall, Wall, x0 + Width - Wall, Depth - Wall, OpenTop ? "Контур" : "Скрити"));
        l.Add(Dim(new Point(x0 + Width, 0), new Point(x0 + Width, Depth), -off));
        if (Hollow) l.Add(Dim(new Point(x0, Depth), new Point(x0 + Wall, Depth), off * 0.6));
        l.Add(Note(0, -off - Math.Max(6, off * 0.8), Math.Max(Width, Depth), PartName() + (Hollow ? $", стена {F(Wall)}" : "")));
        return l;
    }
}

/// <summary>Г-образна скоба (ъгъл): хоризонтално рамо по X, вертикално по Z, ширина по Y.</summary>
public class BracketTemplate : TemplateFeature
{
    [DisplayName("Хоризонтално рамо (мм)")] public double Leg1 { get; set; } = 80;
    [DisplayName("Вертикално рамо (мм)")] public double Leg2 { get; set; } = 60;
    [DisplayName("Ширина (мм)")] public double Width { get; set; } = 40;
    [DisplayName("Дебелина (мм)")] public double Thickness { get; set; } = 5;
    [DisplayName("Закръгление вътре R (мм)")] public double Radius { get; set; } = 5;
    [DisplayName("Отвори на рамо (брой)")] public int Holes { get; set; } = 1;
    [DisplayName("Диаметър на отворите (мм)")] public double HoleD { get; set; } = 9;

    public override string Kind() => "Шаблон: Г-скоба";
    public override string Title() => "Г-образна скоба (ъгъл)";
    public override string PartName() => $"Скоба {F(Leg1)}×{F(Leg2)}×{F(Width)}×{F(Thickness)}";
    public override string Summary() => $"{F(Leg1)}×{F(Leg2)}, шир. {F(Width)}, деб. {F(Thickness)}" + (Holes > 0 ? $", {Holes}+{Holes} отв. Ø{F(HoleD)}" : "");

    /// <summary>Откъдето започва свободната част на рамото (след дебелината и закръглението).</summary>
    double Free => Thickness + Math.Max(0, Radius);

    /// <summary>Позициите на отворите по рамото с дължина len (от вътрешния ъгъл).</summary>
    public double[] HolePositions(double len)
    {
        int n = Math.Max(0, Holes);
        return Enumerable.Range(0, n).Select(i => Free + (len - Free) * (i + 0.5) / n).ToArray();
    }

    public override string? Validate()
    {
        if (Leg1 <= 0 || Leg2 <= 0 || Width <= 0 || Thickness <= 0) return "Рамената, ширината и дебелината трябва да са по-големи от 0.";
        if (Radius < 0) return "Закръглението не може да е отрицателно (0 = остър ъгъл).";
        if (Thickness >= Math.Min(Leg1, Leg2)) return "Дебелината трябва да е по-малка от рамената.";
        if (Free >= Math.Min(Leg1, Leg2) - 1e-6) return "Закръглението е твърде голямо за тези рамена.";
        if (Holes < 0 || Holes > 20) return "Броят отвори на рамо трябва да е от 0 до 20.";
        if (Holes > 0)
        {
            if (HoleD <= 0) return "Диаметърът на отворите трябва да е по-голям от 0.";
            if (HoleD >= Width - 1e-6) return "Отворите са по-широки от скобата — намалете диаметъра.";
            foreach (var len in new[] { Leg1, Leg2 })
                if ((len - Free) / Holes <= HoleD + 1e-6) return "Отворите не се побират на рамото — намалете броя или диаметъра.";
        }
        return null;
    }

    /// <summary>Профилът (сечение в равнината X–Z) — Г с вътрешно закръгление.</summary>
    public List<Point> Profile()
    {
        double t = Thickness, r = Math.Max(0, Radius);
        var p = new List<Point> { new(0, 0), new(Leg1, 0), new(Leg1, t) };
        if (r > 1e-9)
        {
            int n = 12;
            var c = new Point(t + r, t + r);
            for (int i = 0; i <= n; i++)
            {
                double a = (-90 - 90.0 * i / n) * Math.PI / 180;
                p.Add(new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
            }
        }
        else p.Add(new Point(t, t));
        p.Add(new Point(t, Leg2));
        p.Add(new Point(0, Leg2));
        return p;
    }

    protected override List<Csg.Poly> Body()
    {
        // профилът в X–Z, екструдиран по Y от 0 до Width: локалните (x, y, h) → (x, Width − h, y)
        var frame = PolyUtil.Basis(new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0), new Point3D(0, Width, 0));
        var body = Prism(Profile(), new(), Width, frame);
        double r = HoleD / 2;
        foreach (var x in HolePositions(Leg1)) body = Minus(body, Cylinder(new Point3D(x, Width / 2, -1), new Vector3D(0, 0, 1), r, Thickness + 2));
        foreach (var z in HolePositions(Leg2)) body = Minus(body, Cylinder(new Point3D(-1, Width / 2, z), new Vector3D(1, 0, 0), r, Thickness + 2));
        return body;
    }

    public override List<Entity2D> Drawing()
    {
        double off = Off(Math.Max(Leg1, Leg2));
        var l = new List<Entity2D> { Poly(Profile()) };
        double r = HoleD / 2;
        // отворите в сечението: осови линии и скрити ръбове
        foreach (var x in HolePositions(Leg1))
        {
            l.Add(new LineEntity { P1 = new Point(x, -2), P2 = new Point(x, Thickness + 2), Layer = "Оси" });
            l.Add(new LineEntity { P1 = new Point(x - r, 0), P2 = new Point(x - r, Thickness), Layer = "Скрити" });
            l.Add(new LineEntity { P1 = new Point(x + r, 0), P2 = new Point(x + r, Thickness), Layer = "Скрити" });
        }
        foreach (var z in HolePositions(Leg2))
        {
            l.Add(new LineEntity { P1 = new Point(-2, z), P2 = new Point(Thickness + 2, z), Layer = "Оси" });
            l.Add(new LineEntity { P1 = new Point(0, z - r), P2 = new Point(Thickness, z - r), Layer = "Скрити" });
            l.Add(new LineEntity { P1 = new Point(0, z + r), P2 = new Point(Thickness, z + r), Layer = "Скрити" });
        }
        l.Add(Dim(new Point(0, 0), new Point(Leg1, 0), -off));
        l.Add(Dim(new Point(0, Leg2), new Point(0, 0), -off));
        l.Add(Dim(new Point(Leg1, 0), new Point(Leg1, Thickness), -off * 0.6));
        var ph = HolePositions(Leg1);
        if (ph.Length > 0) l.Add(Dim(new Point(0, Thickness), new Point(ph[0], Thickness), off * 0.6));
        string text = $"Ширина {F(Width)}, дебелина {F(Thickness)}" + (Radius > 0 ? $", R{F(Radius)} вътре" : "") + (Holes > 0 ? $"; {Holes}+{Holes} отв. Ø{F(HoleD)} в средата на ширината" : "");
        l.Add(Note(0, -off - Math.Max(6, off * 0.8), Math.Max(Leg1, Leg2), text));
        return l;
    }
}

/// <summary>Кръгъл фланец: външен диаметър, централен отвор, болтови отвори по окръжност, дебелина.</summary>
public class FlangeTemplate : TemplateFeature
{
    [DisplayName("Външен диаметър (мм)")] public double OuterD { get; set; } = 160;
    [DisplayName("Централен отвор Ø (мм, 0 = няма)")] public double CenterD { get; set; } = 60;
    [DisplayName("Болтови отвори (брой)")] public int Bolts { get; set; } = 6;
    [DisplayName("Болтов отвор Ø (мм)")] public double BoltD { get; set; } = 14;
    [DisplayName("Болтова окръжност Ø (мм)")] public double BoltCircle { get; set; } = 120;
    [DisplayName("Дебелина (мм)")] public double Thickness { get; set; } = 16;
    [DisplayName("Ъгъл на първия отвор (°)")] public double StartAngle { get; set; }
    [DisplayName("Сегменти на окръжностите")] public int Segments { get; set; } = 72;

    public override string Kind() => "Шаблон: фланец";
    public override string Title() => "Фланец";
    public override string PartName() => $"Фланец Ø{F(OuterD)}×{F(Thickness)}";
    public override string Summary() => $"Ø{F(OuterD)}×{F(Thickness)}, {Bolts} отв. Ø{F(BoltD)} на Ø{F(BoltCircle)}";

    public List<Point> BoltCenters()
    {
        int n = Math.Max(0, Bolts);
        return Enumerable.Range(0, n).Select(i => Geo.Polar(new Point(0, 0), BoltCircle / 2, StartAngle + 360.0 * i / n)).ToList();
    }

    public override string? Validate()
    {
        if (OuterD <= 0 || Thickness <= 0) return "Диаметърът и дебелината трябва да са по-големи от 0.";
        if (CenterD < 0) return "Централният отвор не може да е отрицателен (0 = няма).";
        if (CenterD >= OuterD - 1e-6) return "Централният отвор е по-голям от фланеца.";
        if (Bolts < 0 || Bolts > 64) return "Броят болтови отвори трябва да е от 0 до 64.";
        if (Bolts > 0)
        {
            if (BoltD <= 0) return "Диаметърът на болтовите отвори трябва да е по-голям от 0.";
            if (BoltCircle + BoltD >= OuterD - 1e-6) return "Болтовите отвори излизат извън фланеца — намалете болтовата окръжност или диаметъра.";
            if (BoltCircle - BoltD <= CenterD + 1e-6) return "Болтовите отвори се застъпват с централния отвор — увеличете болтовата окръжност.";
            if (Bolts > 1 && BoltCircle * Math.Sin(Math.PI / Bolts) <= BoltD + 1e-6) return "Болтовите отвори се застъпват — намалете броя или диаметъра.";
        }
        return null;
    }

    protected override List<Csg.Poly> Body()
    {
        int seg = Math.Clamp(Segments, 16, 256);
        var holes = BoltCenters().Select(c => Geo.CirclePoints(c, BoltD / 2, Math.Max(16, seg / 2))).ToList();
        if (CenterD > 0) holes.Add(Geo.CirclePoints(new Point(0, 0), CenterD / 2, seg));
        return Prism(Geo.CirclePoints(new Point(0, 0), OuterD / 2, seg), holes, Thickness, Frame3D.Identity);
    }

    public override List<Entity2D> Drawing()
    {
        double R = OuterD / 2, off = Off(OuterD);
        var o = new Point(0, 0);
        var l = new List<Entity2D> { new CircleEntity { Center = o, Radius = R } };
        if (CenterD > 0) l.Add(new CircleEntity { Center = o, Radius = CenterD / 2 });
        l.AddRange(Cross(o, R));
        if (Bolts > 0) l.Add(new CircleEntity { Center = o, Radius = BoltCircle / 2, Layer = "Оси" });
        foreach (var c in BoltCenters())
        {
            l.Add(new CircleEntity { Center = c, Radius = BoltD / 2 });
            l.AddRange(Cross(c, BoltD / 2));
        }
        l.Add(Dim(new Point(-R, -R), new Point(R, -R), -off));
        if (CenterD > 0) l.Add(Dim(new Point(-CenterD / 2, R), new Point(CenterD / 2, R), off));
        // страничен изглед вдясно: правоъгълник дебелина × диаметър
        double x0 = R + 2 * off;
        l.Add(Rc(x0, -R, x0 + Thickness, R));
        if (CenterD > 0) l.Add(Rc(x0, -CenterD / 2, x0 + Thickness, CenterD / 2, "Скрити"));
        l.Add(new LineEntity { P1 = new Point(x0 - 3, 0), P2 = new Point(x0 + Thickness + 3, 0), Layer = "Оси" });
        l.Add(Dim(new Point(x0, -R), new Point(x0 + Thickness, -R), -off));
        string text = $"Ø{F(OuterD)}, дебелина {F(Thickness)}" + (CenterD > 0 ? $", централен Ø{F(CenterD)}" : "")
                      + (Bolts > 0 ? $"; {Bolts} отв. Ø{F(BoltD)} на болтова окръжност Ø{F(BoltCircle)}" : "");
        l.Add(Note(-R, -R - off - Math.Max(6, off * 0.8), OuterD, text));
        return l;
    }
}

public enum ProfileShape
{
    [Description("Г (ъглов)")] L,
    [Description("П (швелер)")] U,
    [Description("Т")] T,
}

/// <summary>Профил по сечение (Г, П, Т) с размери, издърпан на дължина по X.</summary>
public class ProfileTemplate : TemplateFeature
{
    [DisplayName("Сечение")] public ProfileShape Shape { get; set; } = ProfileShape.L;
    [DisplayName("Ширина B (мм)")] public double Width { get; set; } = 50;
    [DisplayName("Височина H (мм)")] public double Height { get; set; } = 50;
    [DisplayName("Дебелина t (мм)")] public double Thickness { get; set; } = 5;
    [DisplayName("Дължина L (мм)")] public double Length { get; set; } = 500;

    public override string Kind() => "Шаблон: профил";
    public override string Title() => "Профил по сечение (Г, П, Т)";
    string ShapeName => Shape switch { ProfileShape.U => "П", ProfileShape.T => "Т", _ => "Г" };
    public override string PartName() => $"{ShapeName}-профил {F(Width)}×{F(Height)}×{F(Thickness)} L={F(Length)}";
    public override string Summary() => $"{ShapeName} {F(Width)}×{F(Height)}×{F(Thickness)}, L {F(Length)}";

    public override string? Validate()
    {
        if (Width <= 0 || Height <= 0 || Thickness <= 0 || Length <= 0) return "Ширината, височината, дебелината и дължината трябва да са по-големи от 0.";
        double minW = Shape == ProfileShape.U ? 2 * Thickness : Thickness;
        if (Width <= minW + 1e-6 || Height <= Thickness + 1e-6) return "Дебелината е твърде голяма за това сечение.";
        return null;
    }

    /// <summary>Сечението (2D: x = по ширината, y = по височината).</summary>
    public List<Point> Section()
    {
        double b = Width, h = Height, t = Thickness;
        return Shape switch
        {
            ProfileShape.U => new() { new(0, 0), new(t, 0), new(t, h - t), new(b - t, h - t), new(b - t, 0), new(b, 0), new(b, h), new(0, h) },
            ProfileShape.T => new() { new(b / 2 - t / 2, 0), new(b / 2 + t / 2, 0), new(b / 2 + t / 2, h - t), new(b, h - t), new(b, h), new(0, h), new(0, h - t), new(b / 2 - t / 2, h - t) },
            _ => new() { new(0, 0), new(b, 0), new(b, t), new(t, t), new(t, h), new(0, h) },
        };
    }

    public double Area() => Math.Abs(Geo.SignedArea(Section()));

    protected override List<Csg.Poly> Body()
    {
        // сечението в равнината Y–Z, издърпано по X: локалните (x, y, h) → (h, x, y)
        var frame = PolyUtil.Basis(new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Point3D());
        return Prism(Section(), new(), Length, frame);
    }

    public override List<Entity2D> Drawing()
    {
        double off = Off(Math.Max(Width, Height));
        var l = new List<Entity2D> { Poly(Section()) };
        l.Add(Dim(new Point(0, 0), new Point(Width, 0), -off));
        double xr = Shape == ProfileShape.T ? Width : Shape == ProfileShape.U ? Width : 0;
        if (Shape == ProfileShape.L) l.Add(Dim(new Point(0, Height), new Point(0, 0), -off));
        else l.Add(Dim(new Point(xr, 0), new Point(xr, Height), -off));
        if (Shape == ProfileShape.T) l.Add(Dim(new Point(Width / 2 - Thickness / 2, 0), new Point(Width / 2 + Thickness / 2, 0), -off * 0.5));
        else l.Add(Dim(new Point(0, Height), new Point(Thickness, Height), off * 0.6));
        // изглед отстрани (дължината), вдясно от сечението
        double x0 = Width + 2.5 * off, len = Math.Min(Length, Math.Max(Width, Height) * 4);
        l.Add(Rc(x0, 0, x0 + len, Height));
        double edge = Shape == ProfileShape.L ? Thickness : Height - Thickness;
        l.Add(new LineEntity { P1 = new Point(x0, edge), P2 = new Point(x0 + len, edge), Layer = "Контур" });
        if (len < Length)
        {
            l.Add(new TextEntity { Position = new Point(x0 + len / 2 - off, Height + off * 0.4), Height = Math.Clamp(Math.Max(Width, Height) * 0.05, 2.5, 7), Text = "(скъсен)" });
        }
        l.Add(Note(0, -off - Math.Max(6, off * 0.8), Math.Max(Width, Height), $"{ShapeName}-профил {F(Width)}×{F(Height)}×{F(Thickness)}, дължина L = {F(Length)}"));
        return l;
    }
}

/// <summary>Създаване на детайлите от шаблон.</summary>
public static class Templates
{
    public static TemplateFeature[] All() => new TemplateFeature[] { new BoxTemplate(), new BracketTemplate(), new FlangeTemplate(), new ProfileTemplate() };

    /// <summary>Детайл с история с шаблона като първа операция.</summary>
    public static FeaturePart Part(TemplateFeature t, string? name = null)
    {
        t.Name = t.Title();
        var p = new FeaturePart { Name = name ?? t.PartName() };
        p.Features.Add(t);
        return p;
    }

    /// <summary>Капак за кутия: плоча със същата ширина и дълбочина, повдигната над кутията с gap.</summary>
    public static FeaturePart Lid(BoxTemplate box, double thickness, double gap = 20)
    {
        var lid = new BoxTemplate { Width = box.Width, Depth = box.Depth, Height = thickness, Hollow = false };
        var p = Part(lid, $"Капак {F(box.Width)}×{F(box.Depth)}×{F(thickness)}");
        lid.Name = "Капак";
        p.Z = box.Height + gap;
        return p;
    }

    /// <summary>2D на капака (изглед отпред), над изгледа отпред на кутията.</summary>
    public static List<Entity2D> LidDrawing(BoxTemplate box, double thickness, double gap = 20)
    {
        double z0 = box.Height + gap;
        return new List<Entity2D>
        {
            new RectEntity { P1 = new Point(0, z0), P2 = new Point(box.Width, z0 + thickness), Layer = "Контур" },
            new DimensionEntity { P1 = new Point(box.Width, z0), P2 = new Point(box.Width, z0 + thickness), Offset = -Math.Max(8, Math.Max(box.Width, box.Height) * 0.12) },
        };
    }

    static string F(double v) => Geo.F(v);
}
