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

    /// <summary>Показва ли се полето в „Свойства“ и диалозите (напр. само за колело на същия вал).</summary>
    public virtual bool Shows(string property) => true;

    /// <summary>Заглавие на шаблона (в диалога и в името на детайла).</summary>
    public abstract string Title();
    /// <summary>Името на новия детайл, напр. „Корпус 200×150×100“.</summary>
    public abstract string PartName();
    /// <summary>Проверка на размерите: null = наред, иначе съобщение на български.</summary>
    public abstract string? Validate();
    /// <summary>Тялото като многоъгълници (в координатите на детайла).</summary>
    protected abstract List<Csg.Poly> Body();
    /// <summary>Тялото като мрежа (за проверките на STEP).</summary>
    internal List<Csg.Poly> Mesh() => Body();
    /// <summary>2D чертеж (характерен изглед с размери), с начало (0, 0).</summary>
    public abstract List<Entity2D> Drawing();

    public override string Icon() => "★";

    /// <summary>Връзка на шаблона с 2D чертежа му и с капака (за кутия).</summary>
    [Browsable(false)] public string? Link { get; set; }
    /// <summary>Отместването, с което е поставен 2D чертежът, и долният ляв ъгъл на габарита му след поставянето
    /// (по разликата се разбира дали потребителят е преместил чертежа).</summary>
    [Browsable(false)] public double DrawX { get; set; }
    [Browsable(false)] public double DrawY { get; set; }
    [Browsable(false)] public double DrawMinX { get; set; }
    [Browsable(false)] public double DrawMinY { get; set; }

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
    protected static DimensionEntity DiaDim(Point a, Point b, double off) => new() { P1 = a, P2 = b, Offset = off, Prefix = "Ø" };
    protected static LineEntity Ln(Point a, Point b, string layer = "Контур") => new() { P1 = a, P2 = b, Layer = layer };

    /// <summary>Тяло на въртене: профил (радиус, височина) около оста, после във frame.</summary>
    protected static List<Csg.Poly> Revolve(List<Point> profile, int seg, Frame3D frame)
        => PolyUtil.FromMesh(new RevolveSolid { Profile = profile, Segments = Math.Clamp(seg, 16, 256) }.BuildMesh(), frame);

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

/// <summary>Капак за кутия: плоча с размерите на кутията; по желание с фалц — ръб отдолу, който влиза в
/// отвора на кухата кутия с хлабина. Ширината, дълбочината и стената идват от кутията и я следват.</summary>
public class LidTemplate : TemplateFeature
{
    [DisplayName("Дебелина на капака (мм)")] public double Thickness { get; set; } = 4;
    [DisplayName("Фалц (ръб, който влиза в кутията)")] public bool Lip { get; set; }
    [DisplayName("Височина на фалца (мм)")] public double LipHeight { get; set; } = 5;
    [DisplayName("Дебелина на фалца (мм)")] public double LipWidth { get; set; } = 2;
    [DisplayName("Хлабина към стената (мм)")] public double Clearance { get; set; } = 0.2;

    // от кутията
    [Browsable(false)] public double Width { get; set; } = 200;
    [Browsable(false)] public double Depth { get; set; } = 150;
    /// <summary>Стената на отвора на кутията (0 = кутията е плътна или затворена — няма къде да влезе фалц).</summary>
    [Browsable(false)] public double Wall { get; set; }
    [Browsable(false)] public double BoxHeight { get; set; } = 100;
    /// <summary>Разстояние над кутията (в 3D и в 2D).</summary>
    [Browsable(false)] public double Gap { get; set; } = 20;
    [Browsable(false)] public string? BoxLink { get; set; }

    public void Follow(BoxTemplate box)
    {
        Width = box.Width; Depth = box.Depth; BoxHeight = box.Height;
        Wall = box.Hollow && box.OpenTop ? box.Wall : 0;
    }

    public override string Kind() => "Шаблон: капак";
    public override string Title() => "Капак за кутия";
    public override string PartName() => $"Капак {F(Width)}×{F(Depth)}×{F(Thickness)}" + (Lip ? " с фалц" : "");
    public override string Summary() => $"{F(Width)}×{F(Depth)}×{F(Thickness)}" + (Lip ? $", фалц {F(LipHeight)}×{F(LipWidth)}, хлабина {F(Clearance)}" : "");

    /// <summary>Отместването на външния ръб на фалца от ръба на капака.</summary>
    double LipIn => Wall + Clearance;

    public override string? Validate()
    {
        if (Width <= 0 || Depth <= 0 || Thickness <= 0) return "Размерите и дебелината на капака трябва да са по-големи от 0.";
        if (!Lip) return null;
        if (Wall <= 0) return "Фалц може само при куха кутия, отворена отгоре — няма отвор, в който да влезе.";
        if (LipHeight <= 0 || LipWidth <= 0) return "Височината и дебелината на фалца трябва да са по-големи от 0.";
        if (Clearance < 0) return "Хлабината не може да е отрицателна.";
        if (LipHeight >= BoxHeight - Wall) return "Фалцът е по-висок от вътрешността на кутията.";
        if (2 * (LipIn + LipWidth) >= Math.Min(Width, Depth) - 1e-6) return "Фалцът не се побира — намалете дебелината му или хлабината.";
        return null;
    }

    protected override List<Csg.Poly> Body()
    {
        var plate = Block(0, 0, 0, Width, Depth, Thickness);
        if (!Lip) return plate;
        double a = LipIn, b = LipIn + LipWidth;
        var ring = Prism(Rect2(a, a, Width - a, Depth - a), new() { Rect2(b, b, Width - b, Depth - b) }, LipHeight + Thickness / 2,
                         Frame3D.Translation(new Vector3D(0, 0, -LipHeight)));
        return Csg.Union(plate, ring);
    }

    public override List<Entity2D> Drawing()
    {
        // изглед отпред (X–Z), над изгледа отпред на кутията
        double z0 = BoxHeight + Gap, off = Off(Math.Max(Width, BoxHeight));
        var l = new List<Entity2D> { Rc(0, z0, Width, z0 + Thickness) };
        l.Add(Dim(new Point(Width, z0), new Point(Width, z0 + Thickness), -off));
        if (Lip)
        {
            double a = LipIn, b = LipIn + LipWidth;
            l.Add(Ln(new Point(a, z0), new Point(a, z0 - LipHeight)));
            l.Add(Ln(new Point(a, z0 - LipHeight), new Point(Width - a, z0 - LipHeight)));
            l.Add(Ln(new Point(Width - a, z0 - LipHeight), new Point(Width - a, z0)));
            l.Add(Ln(new Point(b, z0), new Point(b, z0 - LipHeight), "Скрити"));
            l.Add(Ln(new Point(Width - b, z0), new Point(Width - b, z0 - LipHeight), "Скрити"));
            l.Add(Dim(new Point(a, z0 - LipHeight), new Point(a, z0), off * 0.6));
            l.Add(Dim(new Point(0, z0 + Thickness), new Point(a, z0 + Thickness), off * 0.6));
            l.Add(Note(0, z0 + Thickness + off * 0.9, Width, $"Капак с фалц {F(LipWidth)} мм, хлабина {F(Clearance)} мм от стената"));
        }
        return l;
    }
}

/// <summary>Стъпален вал: стъпала „Ø×дължина“ по оста X, по желание фаска на двата края.</summary>
public partial class ShaftTemplate : TemplateFeature
{
    [DisplayName("Стъпала: Ø×дължина; … (мм)")] public string Steps { get; set; } = "30×40; 40×60; 30×40";
    [DisplayName("Фаска на краищата (мм, 0 = няма)")] public double Chamfer { get; set; } = 1;
    [DisplayName("Сегменти на окръжността")] public int Segments { get; set; } = 64;

    public override string Kind() => "Шаблон: стъпален вал";
    public override string Title() => "Стъпален вал";
    public override string PartName() => Parse() is { } st ? $"Вал Ø{F(st.Max(x => x.D))} L={F(st.Sum(x => x.L))}" : "Вал";
    public override string Summary() => Parse() is { } st ? string.Join(" | ", st.Select(x => $"Ø{F(x.D)}×{F(x.L)}")) : Steps;

    /// <summary>Стъпалата (диаметър, дължина) или null при грешен запис. Разделители: „;“ или нов ред; „×“, „x“, „*“.</summary>
    public List<(double D, double L)>? Parse()
    {
        var res = new List<(double, double)>();
        foreach (var raw in (Steps ?? "").Split(new[] { ';', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var s = raw.Trim().TrimStart('Ø', 'ø', 'Ф', 'ф', 'D', 'd').Trim();
            if (s.Length == 0) continue;
            var q = s.Split(new[] { '×', 'x', 'X', '*', 'х', 'Х' }, StringSplitOptions.RemoveEmptyEntries);
            if (q.Length != 2 || !Geo.TryNum(q[0].Trim().Replace(',', '.'), out var d) || !Geo.TryNum(q[1].Trim().Replace(',', '.'), out var len)) return null;
            res.Add((d, len));
        }
        return res.Count > 0 ? res : null;
    }

    public override string? Validate()
    {
        var st = Parse();
        if (st == null) return "Стъпалата се пишат като Ø×дължина, разделени с „;“ — напр. 30×40; 40×60; 30×40.";
        if (st.Count > 30) return "Най-много 30 стъпала.";
        if (st.Any(x => x.D <= 0 || x.L <= 0)) return "Диаметрите и дължините трябва да са по-големи от 0.";
        if (Chamfer < 0) return "Фаската не може да е отрицателна (0 = няма).";
        foreach (var e in new[] { st[0], st[^1] })
            if (Chamfer >= Math.Min(e.D / 2, e.L) - 1e-6) return "Фаската е твърде голяма за крайното стъпало.";
        if (st.Count == 1 && 2 * Chamfer >= st[0].L - 1e-6) return "Фаската е твърде голяма за дължината на вала.";
        return KeyValidate();
    }

    /// <summary>Горният контур (x по оста, y = радиус), от левия до десния край, без точките върху оста.</summary>
    public List<Point> Outline()
    {
        var st = Parse()!;
        double c = Math.Max(0, Chamfer), x = 0;
        var p = new List<Point>();
        for (int i = 0; i < st.Count; i++)
        {
            double r = st[i].D / 2, x1 = x + st[i].L;
            if (i == 0 && c > 0) { p.Add(new Point(0, r - c)); p.Add(new Point(c, r)); }
            else p.Add(new Point(x, r));
            if (i == st.Count - 1 && c > 0) { p.Add(new Point(x1 - c, r)); p.Add(new Point(x1, r - c)); }
            else p.Add(new Point(x1, r));
            x = x1;
        }
        return p;
    }

    public double Length() => Parse()!.Sum(x => x.L);

    protected override List<Csg.Poly> Body()
    {
        // профил (радиус, x) около оста Z на RevolveSolid, после оста → X
        var top = Outline();
        var prof = new List<Point> { new(0, 0) };
        prof.AddRange(top.Select(q => new Point(q.Y, q.X)));
        prof.Add(new Point(0, Length()));
        var frame = PolyUtil.Basis(new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Point3D());
        return CutShaftDetails(CutKeyways(Revolve(prof, Segments, frame)));
    }

    public override List<Entity2D> Drawing()
    {
        var st = Parse()!;
        var top = Outline();
        double len = Length(), rmax = st.Max(x => x.D) / 2, off = Off(Math.Max(len, 2 * rmax));
        var pts = new List<Point>(top);
        pts.AddRange(top.AsEnumerable().Reverse().Select(q => new Point(q.X, -q.Y)));
        var l = new List<Entity2D> { Poly(pts) };
        l.Add(Ln(new Point(-3, 0), new Point(len + 3, 0), "Оси"));
        // ръбовете на стъпалата и на фаските (видими отпред)
        double x = 0;
        for (int i = 0; i + 1 < st.Count; i++)
        {
            x += st[i].L;
            double r = Math.Min(st[i].D, st[i + 1].D) / 2;
            l.Add(Ln(new Point(x, -r), new Point(x, r)));
        }
        if (Chamfer > 0)
        {
            l.Add(Ln(new Point(Chamfer, -(st[0].D / 2 - Chamfer)), new Point(Chamfer, st[0].D / 2 - Chamfer)));
            l.Add(Ln(new Point(len - Chamfer, -(st[^1].D / 2 - Chamfer)), new Point(len - Chamfer, st[^1].D / 2 - Chamfer)));
        }
        // размери: диаметрите на стъпалата, дължините (верига) и общата дължина
        x = 0;
        foreach (var (d, sl) in st)
        {
            double xm = x + sl / 2;
            l.Add(DiaDim(new Point(xm, -d / 2), new Point(xm, d / 2), 0));
            if (st.Count > 1) l.Add(Dim(new Point(x, -rmax), new Point(x + sl, -rmax), -off));
            x += sl;
        }
        l.Add(Dim(new Point(0, -rmax), new Point(len, -rmax), -off * (st.Count > 1 ? 2 : 1)));
        l.Add(Note(0, -rmax - off * (st.Count > 1 ? 2 : 1) - Math.Max(6, off * 0.8), Math.Max(len, 2 * rmax),
            $"Стъпален вал L = {F(len)}" + (Chamfer > 0 ? $", фаска {F(Chamfer)}×45° на краищата" : "")));
        KeyDrawing(l, -rmax - off * (st.Count > 1 ? 2 : 1) - Math.Max(6, off * 0.8), Math.Max(len, 2 * rmax));
        ShaftDetailsDrawing(l, -rmax - off * (st.Count > 1 ? 2 : 1) - Math.Max(8, off), Math.Max(len, 2 * rmax));
        return l;
    }
}

/// <summary>Втулка: външен и вътрешен диаметър, дължина; по желание яка (по-голям диаметър в единия край).</summary>
public class BushingTemplate : TemplateFeature
{
    [DisplayName("Външен диаметър (мм)")] public double OuterD { get; set; } = 40;
    [DisplayName("Вътрешен диаметър (мм)")] public double InnerD { get; set; } = 25;
    [DisplayName("Дължина (мм)")] public double Length { get; set; } = 40;
    [DisplayName("Яка Ø (мм, 0 = без яка)")] public double CollarD { get; set; }
    [DisplayName("Дебелина на яката (мм)")] public double CollarT { get; set; } = 5;
    [DisplayName("Сегменти на окръжността")] public int Segments { get; set; } = 64;

    public override string Kind() => "Шаблон: втулка";
    public override string Title() => "Втулка";
    bool HasCollar => CollarD > 0;
    public override string PartName() => $"Втулка Ø{F(OuterD)}/Ø{F(InnerD)}×{F(Length)}" + (HasCollar ? $" яка Ø{F(CollarD)}" : "");
    public override string Summary() => $"Ø{F(OuterD)}/Ø{F(InnerD)}, L {F(Length)}" + (HasCollar ? $", яка Ø{F(CollarD)}×{F(CollarT)}" : "");

    public override string? Validate()
    {
        if (OuterD <= 0 || InnerD <= 0 || Length <= 0) return "Диаметрите и дължината трябва да са по-големи от 0.";
        if (InnerD >= OuterD - 1e-6) return "Вътрешният диаметър трябва да е по-малък от външния.";
        if (CollarD < 0) return "Диаметърът на яката не може да е отрицателен (0 = без яка).";
        if (HasCollar)
        {
            if (CollarD <= OuterD + 1e-6) return "Яката трябва да е по-голяма от външния диаметър.";
            if (CollarT <= 0 || CollarT >= Length - 1e-6) return "Дебелината на яката трябва да е между 0 и дължината.";
        }
        return null;
    }

    /// <summary>Профилът (радиус, височина) — от вътрешния диаметър навън; оста е Z, яката е долу.</summary>
    public List<Point> Profile()
    {
        double ri = InnerD / 2, ro = OuterD / 2;
        if (!HasCollar) return new() { new(ri, 0), new(ro, 0), new(ro, Length), new(ri, Length) };
        double rc = CollarD / 2;
        return new() { new(ri, 0), new(rc, 0), new(rc, CollarT), new(ro, CollarT), new(ro, Length), new(ri, Length) };
    }

    public double Area() => Math.Abs(Geo.SignedArea(Profile()));

    protected override List<Csg.Poly> Body() => Revolve(Profile(), Segments, Frame3D.Identity);

    public override List<Entity2D> Drawing()
    {
        double ri = InnerD / 2, ro = OuterD / 2, rmax = HasCollar ? CollarD / 2 : ro, off = Off(Math.Max(Length, 2 * rmax));
        // изглед отпред (x — напречно, y — по оста)
        var prof = Profile().Skip(1).Take(Profile().Count - 2).ToList();   // без точките на отвора
        var pts = new List<Point>(prof);
        pts.AddRange(prof.AsEnumerable().Reverse().Select(q => new Point(-q.X, q.Y)));
        var l = new List<Entity2D> { Poly(pts) };
        l.Add(Ln(new Point(-ri, 0), new Point(-ri, Length), "Скрити"));
        l.Add(Ln(new Point(ri, 0), new Point(ri, Length), "Скрити"));
        l.Add(Ln(new Point(0, -3), new Point(0, Length + 3), "Оси"));
        l.Add(DiaDim(new Point(-ro, Length), new Point(ro, Length), off));
        l.Add(DiaDim(new Point(-ri, Length), new Point(ri, Length), off * 1.8));
        l.Add(Dim(new Point(rmax, 0), new Point(rmax, Length), -off));
        if (HasCollar)
        {
            l.Add(DiaDim(new Point(-rmax, 0), new Point(rmax, 0), -off));
            l.Add(Dim(new Point(-rmax, 0), new Point(-rmax, CollarT), off));
        }
        // изглед отгоре вдясно: окръжностите
        double cx = rmax * 2 + 2.5 * off, cy = Length / 2;
        var c = new Point(cx, cy);
        l.Add(new CircleEntity { Center = c, Radius = ro });
        l.Add(new CircleEntity { Center = c, Radius = ri });
        if (HasCollar) l.Add(new CircleEntity { Center = c, Radius = rmax });
        l.AddRange(Cross(c, rmax));
        l.Add(Note(-rmax, -off * (HasCollar ? 2 : 1) - Math.Max(6, off * 0.8), Math.Max(Length, 2 * rmax), PartName()));
        return l;
    }
}

/// <summary>Ребро (косинка) за заваряване в ъгъл: правоъгълен триъгълник с отсечени краища и изрез в ъгъла.</summary>
public class RibTemplate : TemplateFeature
{
    [DisplayName("Основа (мм)")] public double Leg1 { get; set; } = 80;
    [DisplayName("Височина (мм)")] public double Leg2 { get; set; } = 80;
    [DisplayName("Дебелина (мм)")] public double Thickness { get; set; } = 6;
    [DisplayName("Отсечен край (мм, 0 = остър)")] public double EndFlat { get; set; } = 10;
    [DisplayName("Изрез в ъгъла за шева (мм, 0 = няма)")] public double Notch { get; set; } = 10;

    public override string Kind() => "Шаблон: ребро";
    public override string Title() => "Ребро (косинка)";
    public override string PartName() => $"Ребро {F(Leg1)}×{F(Leg2)}×{F(Thickness)}";
    public override string Summary() => $"{F(Leg1)}×{F(Leg2)}, деб. {F(Thickness)}" + (EndFlat > 0 ? $", край {F(EndFlat)}" : "") + (Notch > 0 ? $", изрез {F(Notch)}" : "");

    public override string? Validate()
    {
        if (Leg1 <= 0 || Leg2 <= 0 || Thickness <= 0) return "Основата, височината и дебелината трябва да са по-големи от 0.";
        if (EndFlat < 0 || Notch < 0) return "Отсеченият край и изрезът не могат да са отрицателни.";
        if (EndFlat >= Math.Min(Leg1, Leg2) * 0.5) return "Отсеченият край е твърде голям — най-много половината от по-късата страна.";
        if (Notch >= Math.Min(Leg1, Leg2) * 0.4) return "Изрезът в ъгъла е твърде голям.";
        return null;
    }

    /// <summary>Профилът в равнината X–Z (x — основата, y — височината).</summary>
    public List<Point> Profile()
    {
        var p = new List<Point>();
        if (Notch > 0) { p.Add(new Point(Notch, 0)); }
        else p.Add(new Point(0, 0));
        if (EndFlat > 0) { p.Add(new Point(Leg1, 0)); p.Add(new Point(Leg1, EndFlat)); p.Add(new Point(EndFlat, Leg2)); p.Add(new Point(0, Leg2)); }
        else { p.Add(new Point(Leg1, 0)); p.Add(new Point(0, Leg2)); }
        if (Notch > 0) p.Add(new Point(0, Notch));
        return p;
    }

    public double Area() => Math.Abs(Geo.SignedArea(Profile()));

    protected override List<Csg.Poly> Body()
    {
        var frame = PolyUtil.Basis(new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0), new Point3D(0, Thickness, 0));
        return Prism(Profile(), new(), Thickness, frame);
    }

    public override List<Entity2D> Drawing()
    {
        double off = Off(Math.Max(Leg1, Leg2));
        var l = new List<Entity2D> { Poly(Profile()) };
        l.Add(Dim(new Point(0, 0), new Point(Leg1, 0), -off));
        l.Add(Dim(new Point(0, Leg2), new Point(0, 0), -off));
        if (EndFlat > 0)
        {
            l.Add(Dim(new Point(Leg1, 0), new Point(Leg1, EndFlat), -off * 0.6));
            l.Add(Dim(new Point(0, Leg2), new Point(EndFlat, Leg2), off * 0.6));
        }
        if (Notch > 0) l.Add(Dim(new Point(0, 0), new Point(Notch, 0), -off * 0.5));
        l.Add(Note(0, -off - Math.Max(6, off * 0.8), Math.Max(Leg1, Leg2), $"Ребро, дебелина {F(Thickness)}" + (Notch > 0 ? $", изрез {F(Notch)}×45° за шева" : "")));
        return l;
    }
}

/// <summary>Създаване на детайлите от шаблон.</summary>
public static class Templates
{
    public static TemplateFeature[] All() => new TemplateFeature[] { new BoxTemplate(), new BracketTemplate(), new FlangeTemplate(), new ProfileTemplate(), new ShaftTemplate(), new BushingTemplate(), new RibTemplate(),
                                                                    new GearTemplate(), new RackTemplate(), new InternalGearTemplate(), new CarrierTemplate(), new WormTemplate(), new RingDieTemplate(), new FlatDieTemplate() };

    /// <summary>Детайл с история с шаблона като първа операция.</summary>
    public static FeaturePart Part(TemplateFeature t, string? name = null)
    {
        t.Name = t.Title();
        t.Link ??= NewLink();
        var p = new FeaturePart { Name = name ?? t.PartName() };
        p.Features.Add(t);
        return p;
    }

    /// <summary>Капак, който следва кутията (без или с фалц).</summary>
    public static LidTemplate LidFor(BoxTemplate box, double thickness, bool lip = false, double lipHeight = 5, double gap = 20)
    {
        var lid = new LidTemplate { Thickness = thickness, Lip = lip, LipHeight = lipHeight, Gap = gap };
        lid.Follow(box);
        return lid;
    }

    /// <summary>Капак за кутия: плоча със същата ширина и дълбочина, повдигната над кутията с gap.</summary>
    public static FeaturePart Lid(BoxTemplate box, double thickness, double gap = 20) => LidPart(box, LidFor(box, thickness, false, 5, gap));

    /// <summary>Детайлът на капака, свързан с кутията — при смяна на кутията капакът я следва.</summary>
    public static FeaturePart LidPart(BoxTemplate box, LidTemplate lid)
    {
        box.Link ??= NewLink();
        lid.BoxLink = box.Link;
        lid.Follow(box);
        var p = Part(lid, lid.PartName());
        lid.Name = "Капак";
        p.Z = box.Height + lid.Gap;
        return p;
    }

    /// <summary>2D на капака (изглед отпред), над изгледа отпред на кутията.</summary>
    public static List<Entity2D> LidDrawing(BoxTemplate box, double thickness, double gap = 20) => LidFor(box, thickness, false, 5, gap).Drawing();

    // ───────────── Връзка с 2D чертежа и с капака ─────────────

    public static string NewLink() => Guid.NewGuid().ToString("N")[..12];

    public static string Tag(TemplateFeature t) => "tpl:" + t.Link;

    static Rect BoundsOf(IEnumerable<Entity2D> ents)
    {
        var b = Rect.Empty;
        foreach (var e in ents) b.Union(e.Bounds());
        return b;
    }

    /// <summary>Поставя чертежа на шаблона в документа с отместване shift и го свързва с шаблона.</summary>
    public static void Place(CadDocument doc, TemplateFeature t, List<Entity2D> ents, Vector shift, int at = -1)
    {
        t.Link ??= NewLink();
        string tag = Tag(t);
        foreach (var e in ents)
        {
            e.Translate(shift);
            e.Source = tag;
            if (doc.Layers.All(l => l.Name != e.Layer)) e.Layer = doc.Layers[0].Name;
        }
        if (at < 0 || at > doc.Entities.Count) doc.Entities.AddRange(ents);
        else doc.Entities.InsertRange(at, ents);
        var b = BoundsOf(ents);
        t.DrawX = shift.X; t.DrawY = shift.Y;
        t.DrawMinX = b.IsEmpty ? shift.X : b.X; t.DrawMinY = b.IsEmpty ? shift.Y : b.Y;
    }

    /// <summary>Обектите от чертежа на шаблона в документа.</summary>
    public static List<Entity2D> DrawingOf(CadDocument doc, TemplateFeature t)
    {
        if (t.Link == null) return new();
        string tag = Tag(t);
        return doc.Entities.Where(e => e.Source == tag).ToList();
    }

    /// <summary>Начертава наново 2D чертежа на шаблона с новите размери, на същото място (и ако е преместен —
    /// там, където е сега). Връща броя нови обекти (0 = няма чертеж или размерите са грешни).</summary>
    public static int Redraw(CadDocument doc, TemplateFeature t)
    {
        var old = DrawingOf(doc, t);
        if (old.Count == 0 || t.Validate() != null) return 0;
        var ob = BoundsOf(old);
        var moved = ob.IsEmpty ? new Vector() : new Vector(ob.X - t.DrawMinX, ob.Y - t.DrawMinY);
        bool sel = old.Any(e => e.Selected);
        int at = doc.Entities.IndexOf(old[0]);
        var set = old.ToHashSet();
        doc.Entities.RemoveAll(set.Contains);
        var ents = t.Drawing();
        foreach (var e in ents) e.Selected = sel;
        Place(doc, t, ents, new Vector(t.DrawX + moved.X, t.DrawY + moved.Y), Math.Min(at, doc.Entities.Count));
        return ents.Count;
    }

    /// <summary>След смяна на размерите на шаблона: обновява 2D чертежа му, а за кутия — и свързаните капаци
    /// (размери, височина над кутията, техния чертеж). Връща детайлите на капаците (вече преизчислени).</summary>
    public static List<FeaturePart> Sync(CadDocument doc, TemplateFeature t)
    {
        Redraw(doc, t);
        var changed = new List<FeaturePart>();
        // червяк: колелото се нагажда към него (β = γ, модул), после всичко от колелото
        if (t is WormTemplate wt && GearPart(doc, wt.MateLink) is { } wp && wp.Features[0] is GearTemplate wg)
        {
            WormPair.AdaptWheel(wt, wg);
            wp.Name = wg.PartName(); wp.Evaluate(); Redraw(doc, wg);
            if (!changed.Contains(wp)) changed.Add(wp);
            GearSync(doc, wg, changed, 0);
        }
        // конично следващо колело: водещото взема новия му брой зъби (δ на двете се сменя)
        else if (t is GearTemplate bf && bf.IsBevel && !bf.Coaxial && GearPart(doc, bf.MateLink) is { } bp && bp.Features[0] is GearTemplate bd && bd.IsBevel && bd.BevelMate != bf.Teeth)
        {
            bd.BevelMate = bf.Teeth;
            bp.Name = bd.PartName(); bp.Evaluate(); Redraw(doc, bd);
            if (!changed.Contains(bp)) changed.Add(bp);
            GearSync(doc, bd, changed, 0);
        }
        else if (t is GearTemplate or RackTemplate or InternalGearTemplate or CarrierTemplate or WormTemplate or ShaftTemplate) GearSync(doc, t, changed, 0);
        if (t is GearTemplate pl && pl.Planet && pl.MateLink != null) PlanetSiblings(doc, pl, changed);
        if (t is CorpusTemplate ct && Corpus.Sync(doc, ct) is { } cp && !changed.Contains(cp)) changed.Add(cp);
        if (t is not BoxTemplate box || box.Link == null) return changed;
        foreach (var p in doc.Solids.OfType<FeaturePart>())
            foreach (var lid in p.Features.OfType<LidTemplate>().Where(l => l.BoxLink == box.Link).ToList())
            {
                double dz = box.Height - lid.BoxHeight;
                lid.Follow(box);
                p.Z += dz;
                if (p.Features.IndexOf(lid) == 0) p.Name = lid.PartName();
                p.Evaluate();
                Redraw(doc, lid);
                if (!changed.Contains(p)) changed.Add(p);
            }
        return changed;
    }

    /// <summary>Нови връзки за копие на детайл (иначе копието би управлявало капака/чертежа на оригинала).</summary>
    public static void Relink(FeaturePart p)
    {
        foreach (var t in p.Features.OfType<TemplateFeature>()) t.Link = null;
        foreach (var l in p.Features.OfType<LidTemplate>()) l.BoxLink = null;
        foreach (var c in p.Features.OfType<CorpusTemplate>()) c.PairLink = null;
        foreach (var g in p.Features.OfType<GearTemplate>()) { g.MateLink = null; g.Coaxial = false; }
        foreach (var r in p.Features.OfType<RackTemplate>()) r.MateLink = null;
        foreach (var r in p.Features.OfType<InternalGearTemplate>()) r.MateLink = null;
        foreach (var c in p.Features.OfType<CarrierTemplate>()) c.MateLink = null;
        foreach (var w in p.Features.OfType<WormTemplate>()) w.MateLink = null;
        foreach (var s in p.Features.OfType<ShaftTemplate>()) s.MateLink = null;
    }

    /// <summary>Посоката (° в координатите на колелото в part) за следващото колело във верига: продължава
    /// направо от водещото на part към part; ако part не следва друго колело — 0 (по оста X на part).</summary>
    public static double ChainAngle(CadDocument doc, FeaturePart part)
    {
        if (part.Features.Count == 0 || part.Features[0] is not GearTemplate g || g.MateLink == null) return 0;
        var dp = doc.Solids.OfType<FeaturePart>().FirstOrDefault(p => p.Features.Count > 0 && p.Features[0] is GearTemplate d && d.Link == g.MateLink);
        if (dp == null) return 0;
        // рамката на колелото без завъртането му (Spin) — посоката не зависи от фазата на зъбите
        var me = Frame3D.From(part.GetTransform()).Compose(Frame3D.AxisAngle(new System.Windows.Media.Media3D.Vector3D(0, 0, 1), -g.Spin));
        var dir = me.T - Frame3D.From(dp.GetTransform()).T;
        if (dir.LengthSquared < 1e-12) return 0;
        var local = me.Inverse().Rotate(dir);
        return Math.Atan2(local.Y, local.X) * 180 / Math.PI;
    }

    static FeaturePart? PartOf(CadDocument doc, TemplateFeature f)
        => doc.Solids.OfType<FeaturePart>().FirstOrDefault(p => p.Features.Count > 0 && p.Features[0] == f);

    /// <summary>
    /// Зъбни двойки (0.23): колелата и рейките, свързани с колелото t, вземат модула, ъгъла и (обратния) наклон
    /// и се преместват на междуосието; ако самото t следва друго колело — и то се връща на мястото си. Веригите
    /// (колело → колело → …) се обновяват по ред.
    /// </summary>
    /// <summary>Водещото колело, което f следва (MateLink), или null.</summary>
    public static string? MateLinkOf(TemplateFeature f) => f switch
    {
        GearTemplate g => g.MateLink,
        RackTemplate r => r.MateLink,
        InternalGearTemplate i => i.MateLink,
        CarrierTemplate c => c.MateLink,
        WormTemplate w => w.MateLink,
        ShaftTemplate s => s.MateLink,
        _ => null,
    };

    static FeaturePart? GearPart(CadDocument doc, string? link)
        => link == null ? null : doc.Solids.OfType<FeaturePart>().FirstOrDefault(p => p.Features.Count > 0 && p.Features[0] is GearTemplate d && d.Link == link);

    static void GearSync(CadDocument doc, TemplateFeature t, List<FeaturePart> changed, int depth) => GearSync(doc, t, changed, depth, false);

    /// <summary>
    /// Зъбни двойки (0.23): колелата, рейките, венците и водилата, свързани с колелото t, вземат модула, ъгъла и наклона
    /// и се преместват на мястото си; ако самото t следва друго колело — и то се връща на мястото си. Веригите
    /// (колело → колело → …) се обновяват по ред. poseOnly — само местата (при завъртане), без преизчисляване на телата.
    /// </summary>
    static void GearSync(CadDocument doc, TemplateFeature t, List<FeaturePart> changed, int depth, bool poseOnly)
    {
        if (depth > 16) return;
        void Done(FeaturePart p, TemplateFeature f)
        {
            if (!poseOnly)
            {
                p.Name = f.PartName();
                p.Evaluate();
                Redraw(doc, f);
            }
            if (!changed.Contains(p)) changed.Add(p);
        }
        // t следва колело: връща се на мястото си спрямо него
        if (depth == 0 && !poseOnly && GearPart(doc, MateLinkOf(t)) is { } dp && PartOf(doc, t) is { } own)
        {
            var d = (GearTemplate)dp.Features[0];
            Follow(doc, d, Frame3D.From(dp.GetTransform()), t, own);
            Done(own, t);
        }
        // всичко, което следва t
        if (t is not GearTemplate g || g.Link == null || PartOf(doc, g) is not { } gp) return;
        var pose = Frame3D.From(gp.GetTransform());
        foreach (var p in doc.Solids.OfType<FeaturePart>().ToList())
        {
            if (p.Features.Count == 0 || p.Features[0] == g || p.Features[0] is not TemplateFeature f || MateLinkOf(f) != g.Link) continue;
            Follow(doc, g, pose, f, p);
            Done(p, f);
            GearSync(doc, f, changed, depth + 1, poseOnly);
        }
    }

    /// <summary>Параметрите и мястото на f според водещото колело g (с поза pose).</summary>
    static void Follow(CadDocument doc, GearTemplate g, Frame3D pose, TemplateFeature f, FeaturePart p)
    {
        var z = new System.Windows.Media.Media3D.Vector3D(0, 0, 1);
        switch (f)
        {
            case GearTemplate m:
                if (m.Coaxial)   // на същия вал: върти се с водещото, отместено по оста
                {
                    m.MateSpin = g.Spin;
                    p.SetPose(pose.Compose(Frame3D.Translation(new System.Windows.Media.Media3D.Vector3D(0, 0, m.ShaftOffset))));
                    break;
                }
                m.Module = g.Module; m.PressureAngle = g.PressureAngle; m.HelixAngle = -g.HelixAngle;
                if (g.IsBevel && m.IsBevel) { m.BevelMate = g.Teeth; m.Teeth = g.BevelMate; }   // конична двойка: „насрещното“ на водещото е броят зъби на следващото
                if (g.Validate() == null && m.Validate() == null && (!g.IsBevel && !m.IsBevel || BevelPair.Check(g, m) == null)) p.SetPose(GearPair.Pose(pose, g, m));
                break;
            case RackTemplate r:
                r.Module = g.Module; r.PressureAngle = g.PressureAngle;
                if (g.Validate() == null && r.Validate() == null && RackPair.Check(g, r) == null) p.SetPose(RackPair.Pose(pose, g, r));
                break;
            case InternalGearTemplate ig:
                ig.Module = g.Module; ig.PressureAngle = g.PressureAngle; ig.HelixAngle = g.HelixAngle;
                // венец на планетарна предавка: zr = zs + 2·zp (слънчевото е водещото на сателита g)
                if (ig.PlanetRing && GearPart(doc, g.MateLink)?.Features[0] is GearTemplate sun) ig.Teeth = sun.Teeth + 2 * g.Teeth;
                if (g.Validate() == null && ig.Validate() == null && InternalPair.Check(g, ig) == null) p.SetPose(InternalPair.Pose(pose, g, ig));
                break;
            case WormTemplate w:
                // червякът взема осовия модул от челния модул на колелото
                w.Module = Math.Round(g.TransverseModule, 9);
                if (g.Validate() == null && w.Validate() == null && WormPair.Check(g, w) == null) p.SetPose(WormPair.Pose(pose, g, w));
                break;
            case ShaftTemplate sh:
                // валът: на оста на колелото, върти се с него
                p.SetPose(ShaftTemplate.OnGear(pose, sh.Start));
                break;
            case CarrierTemplate c:
                // водилото: в центъра на слънчевото колело, в рамката му без завъртането (не се върти със слънчевото)
                c.Module = g.Module; c.HelixAngle = g.HelixAngle; c.SunTeeth = g.Teeth;
                p.SetPose(pose.Compose(Frame3D.AxisAngle(z, -g.Spin + c.FirstAngle * Math.PI / 180)));
                break;
        }
    }

    /// <summary>Водещото колело на цялата верига, в която е part (нагоре по MateLink), или null.</summary>
    public static FeaturePart? ChainRoot(CadDocument doc, FeaturePart part)
    {
        var cur = part;
        for (int i = 0; i < 32; i++)
        {
            if (cur.Features.Count == 0 || cur.Features[0] is not TemplateFeature f) return null;
            var up = GearPart(doc, MateLinkOf(f));
            if (up == null) return cur.Features[0] is GearTemplate ? cur : null;
            cur = up;
        }
        return null;
    }

    /// <summary>
    /// Завърта водещото колело root около оста му с d радиана; всичко свързано се завърта/премества
    /// според зацепването (само местата — телата не се преизчисляват). Връща преместените детайли.
    /// </summary>
    public static List<FeaturePart> Turn(CadDocument doc, FeaturePart root, double d, double carrier = 0)
    {
        var g = (GearTemplate)root.Features[0];
        root.SetPose(Frame3D.From(root.GetTransform()).Compose(Frame3D.AxisAngle(new System.Windows.Media.Media3D.Vector3D(0, 0, 1), d)));
        // водещото се завърта с d, а „незавъртяната“ му рамка (посоките на сателитите, водилото) — с carrier:
        // при планетарна предавка с неподвижен венец carrier = d·zs/(zs + zr)
        g.Turn += d - carrier;
        var moved = new List<FeaturePart> { root };
        GearSync(doc, g, moved, 0, true);
        return moved;
    }

    /// <summary>
    /// Сателитите на една планетарна предавка са еднакви: смяна на зъбите (ширината, отвора, изместването) на един
    /// сменя и останалите, а водилото взема новия zp и ширината; венецът следва през първия сателит.
    /// </summary>
    static void PlanetSiblings(CadDocument doc, GearTemplate pl, List<FeaturePart> changed)
    {
        foreach (var p in doc.Solids.OfType<FeaturePart>().ToList())
        {
            if (p.Features.Count == 0) continue;
            if (p.Features[0] is GearTemplate s && s != pl && s.Planet && s.MateLink == pl.MateLink)
            {
                bool same = s.Teeth == pl.Teeth && s.Width == pl.Width && s.BoreD == pl.BoreD && s.ProfileShift == pl.ProfileShift
                            && s.Keyway == pl.Keyway && s.HubD == pl.HubD && s.HubLength == pl.HubLength && s.HubBoth == pl.HubBoth
                            && s.LightHoles == pl.LightHoles && s.LightHoleD == pl.LightHoleD && s.LightCircleD == pl.LightCircleD;
                if (same) continue;
                s.Teeth = pl.Teeth; s.Width = pl.Width; s.BoreD = pl.BoreD; s.ProfileShift = pl.ProfileShift;
                s.Keyway = pl.Keyway; s.HubD = pl.HubD; s.HubLength = pl.HubLength; s.HubBoth = pl.HubBoth;
                s.LightHoles = pl.LightHoles; s.LightHoleD = pl.LightHoleD; s.LightCircleD = pl.LightCircleD;
                if (!changed.Contains(p)) changed.Add(p);
                GearSync(doc, s, changed, 0);
            }
            else if (p.Features[0] is CarrierTemplate c && c.MateLink == pl.MateLink && (c.PlanetTeeth != pl.Teeth || Math.Abs(c.PinLength - c.Gap - pl.Width) > 1e-9))
            {
                c.PlanetTeeth = pl.Teeth;
                c.PinLength = c.Gap + pl.Width;
                p.Name = c.PartName();
                p.Evaluate();
                Redraw(doc, c);
                if (!changed.Contains(p)) changed.Add(p);
            }
        }
    }

    /// <summary>
    /// След ръчно преместване/завъртане: всичко свързано застава на мястото си спрямо водещото колело
    /// (само местата). Преместено водещо колело мести цялата предавка; преместено следващо колело се връща.
    /// Връща детайлите, чието място се е сменило.
    /// </summary>
    public static List<FeaturePart> FollowAll(CadDocument doc)
    {
        var moved = new List<FeaturePart>();
        var parts = doc.Solids.OfType<FeaturePart>().Where(p => p.Features.Count > 0 && p.Features[0] is TemplateFeature).ToList();
        if (!parts.Any(p => MateLinkOf((TemplateFeature)p.Features[0]) != null)) return moved;
        var before = parts.ToDictionary(p => p, p => p.GetTransform());
        foreach (var p in parts)
            if (p.Features[0] is GearTemplate g && g.Link != null && GearPart(doc, g.MateLink) == null)
            {
                var tmp = new List<FeaturePart>();
                GearSync(doc, g, tmp, 0, true);
            }
        foreach (var p in parts)
        {
            var a = before[p]; var b = p.GetTransform();
            if ((a.Offset - b.Offset).Length > 1e-9 || Math.Abs(a.RotX - b.RotX) + Math.Abs(a.RotY - b.RotY) + Math.Abs(a.RotZ - b.RotZ) > 1e-9) moved.Add(p);
        }
        return moved;
    }

    /// <summary>Планетарната предавка на водещото колело root: (zs, zr), ако root е слънчево колело с венец (PlanetRing).</summary>
    public static (int Zs, int Zr)? PlanetSet(CadDocument doc, FeaturePart root)
    {
        if (root.Features.Count == 0 || root.Features[0] is not GearTemplate sun || sun.Link == null) return null;
        var planets = doc.Solids.OfType<FeaturePart>().Select(p => p.Features.Count > 0 ? p.Features[0] as GearTemplate : null)
                         .Where(g => g != null && g.MateLink == sun.Link && g.Link != null).Select(g => g!.Link).ToHashSet();
        var ring = doc.Solids.OfType<FeaturePart>().Select(p => p.Features.Count > 0 ? p.Features[0] as InternalGearTemplate : null)
                      .FirstOrDefault(r => r != null && r.PlanetRing && planets.Contains(r.MateLink));
        return ring == null ? null : (sun.Teeth, ring.Teeth);
    }

    static string F(double v) => Geo.F(v);
}
