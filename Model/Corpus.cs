using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Коя част на корпуса е детайлът.</summary>
public enum CorpusPiece
{
    [Description("База")] Base,
    [Description("Капак")] Lid,
}

/// <summary>Как капакът ляга върху базата.</summary>
public enum CorpusJoint
{
    [Description("Челно (без борд)")] None,
    [Description("Борд на базата + жлеб в капака")] Lip,
}

public enum CorpusScrew
{
    [Description("M3")] M3,
    [Description("M4")] M4,
}

/// <summary>Стена на корпуса: предна = Y 0, задна = Y макс., лява = X 0, дясна = X макс.</summary>
public enum CorpusWall
{
    [Description("Няма")] None,
    [Description("Предна")] Front,
    [Description("Задна")] Back,
    [Description("Лява")] Left,
    [Description("Дясна")] Right,
}

public enum CorpusVents
{
    [Description("Няма")] None,
    [Description("На капака (отгоре)")] Lid,
    [Description("На лявата и дясната стена")] Sides,
}

/// <summary>
/// Корпус (кутия с капак), 0.42: един шаблон, два детайла — база и капак (Piece). Двата пазят еднакви
/// размери и са свързани с PairLink: смяна на размер в единия сменя и другия. Координати: X — дължина,
/// Y — ширина, Z — височина; базата е от z = 0, капакът — от равнината на разделяне (z = 0 на капака
/// = горният ръб на базата). Колонките за винтове са в ъглите, съосни в базата и капака.
/// </summary>
public class CorpusTemplate : TemplateFeature
{
    [DisplayName("Дължина X (мм)")] public double Length { get; set; } = 120;
    [DisplayName("Ширина Y (мм)")] public double Width { get; set; } = 80;
    [DisplayName("Височина Z (мм)")] public double Height { get; set; } = 40;
    [DisplayName("Размерите са външни (иначе — вътрешни)")] public bool Outer { get; set; } = true;
    [DisplayName("Дебелина на стената (мм)")] public double Wall { get; set; } = 2;
    [DisplayName("Височина на капака (мм, външна)")] public double LidHeight { get; set; } = 12;
    [DisplayName("Захлупване")] public CorpusJoint Joint { get; set; } = CorpusJoint.Lip;
    [DisplayName("Височина на борда (мм)")] public double LipHeight { get; set; } = 3;
    [DisplayName("Хлабина борд/жлеб (мм)")] public double Clearance { get; set; } = 0.2;
    [DisplayName("Колонки за винтове в ъглите")] public bool Bosses { get; set; } = true;
    [DisplayName("Винт")] public CorpusScrew Screw { get; set; } = CorpusScrew.M3;
    [DisplayName("Изрез на стена")] public CorpusWall CutWall { get; set; } = CorpusWall.None;
    [DisplayName("Изрез: ширина (мм)")] public double CutW { get; set; } = 12;
    [DisplayName("Изрез: височина (мм)")] public double CutH { get; set; } = 6;
    [DisplayName("Изрез: отместване от средата (мм)")] public double CutX { get; set; }
    [DisplayName("Изрез: височина на центъра от дъното (мм)")] public double CutZ { get; set; } = 12;
    [DisplayName("Изрез: брой")] public int CutCount { get; set; } = 1;
    [DisplayName("Изрез: стъпка (мм)")] public double CutStep { get; set; } = 20;
    [DisplayName("Вентилация")] public CorpusVents Vents { get; set; } = CorpusVents.None;
    [DisplayName("Прорези: брой")] public int VentCount { get; set; } = 6;
    [DisplayName("Прорези: ширина (мм)")] public double VentWidth { get; set; } = 2;
    [DisplayName("Прорези: дължина (мм)")] public double VentLength { get; set; } = 30;

    [Browsable(false)] public CorpusPiece Piece { get; set; }
    /// <summary>Обща връзка на базата и капака (смяна в единия → и в другия).</summary>
    [Browsable(false)] public string? PairLink { get; set; }
    /// <summary>Разстояние на капака над базата в „3D Модел“ и в 2D (капакът е повдигнат, за да се вижда).</summary>
    [Browsable(false)] public double Gap { get; set; } = 20;

    public override bool Shows(string property) => property switch
    {
        nameof(LipHeight) or nameof(Clearance) => Joint == CorpusJoint.Lip,
        nameof(Screw) => Bosses,
        nameof(CutW) or nameof(CutH) or nameof(CutX) or nameof(CutZ) or nameof(CutCount) => CutWall != CorpusWall.None,
        nameof(CutStep) => CutWall != CorpusWall.None && CutCount > 1,
        nameof(VentCount) or nameof(VentWidth) or nameof(VentLength) => Vents != CorpusVents.None,
        _ => true,
    };

    // ───────────── Изчислени размери ─────────────

    double Add => Outer ? 0 : 2 * Wall;
    /// <summary>Външни размери.</summary>
    public double L => Length + Add;
    public double W => Width + Add;
    public double H => Height + Add;
    /// <summary>Външна височина на базата (до равнината на разделяне).</summary>
    public double BaseHeight => H - LidHeight;
    public bool HasLip => Joint == CorpusJoint.Lip;
    /// <summary>Дебелина на борда (вътрешната половина на стената).</summary>
    public double LipT => Wall / 2;
    double LipH => HasLip ? LipHeight : 0;
    /// <summary>Колонките на базата стигат до тук (над борда), тези на капака започват оттук.</summary>
    public double BossJoin => BaseHeight + LipH;

    public double BossD => Screw == CorpusScrew.M3 ? 7 : 9;
    /// <summary>Отвор за резба (свредло) в колонката на базата.</summary>
    public double TapD => Screw == CorpusScrew.M3 ? 2.5 : 3.3;
    /// <summary>Отвор за минаване на винта в капака.</summary>
    public double ClearD => Screw == CorpusScrew.M3 ? 3.4 : 4.5;
    public string ScrewName => Screw == CorpusScrew.M3 ? "M3" : "M4";
    double Nominal => Screw == CorpusScrew.M3 ? 3 : 4;
    /// <summary>Колонката влиза малко в стените, за да се слее с тях.</summary>
    double Embed => Math.Min(0.5, Wall * 0.25);
    /// <summary>Отстояние на оста на колонката от външния ръб.</summary>
    public double BossInset => Wall + BossD / 2 - Embed;

    /// <summary>Осите на колонките (x, y) в ъглите: долу вляво, долу вдясно, горе вдясно, горе вляво.</summary>
    public List<Point> BossCenters()
    {
        double c = BossInset;
        return new() { new(c, c), new(L - c, c), new(L - c, W - c), new(c, W - c) };
    }

    static readonly double[] StdLengths = { 6, 8, 10, 12, 14, 16, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 80, 90, 100 };

    /// <summary>Препоръчителна дължина на винта: през капака до колонката на базата + ~2,5·d навиване,
    /// закръглена до стандартна дължина и не по-дълга от отвора в базата.</summary>
    public double ScrewLength()
    {
        double through = H - BossJoin;
        double depth = BossJoin - Wall;
        double want = through + Math.Min(2.5 * Nominal, depth - 1);
        double best = StdLengths.Where(s => s <= through + depth - 0.5).DefaultIfEmpty(StdLengths[0]).OrderBy(s => Math.Abs(s - want)).First();
        return best;
    }

    public override string Kind() => Piece == CorpusPiece.Base ? "Корпус: база" : "Корпус: капак";
    public override string Title() => "Корпус (база + капак)";
    public override string PartName() => Piece == CorpusPiece.Base ? "Корпус-база" : "Корпус-капак";
    public override string Icon() => "▣";
    public override string Summary()
        => $"{F(L)}×{F(W)}×{F(H)}, стена {F(Wall)}" + (HasLip ? ", борд" : "") + (Bosses ? $", 4×{ScrewName}" : "")
           + (CutWall != CorpusWall.None ? $", {Math.Max(1, CutCount)} изрез" : "") + (Vents != CorpusVents.None ? ", вентилация" : "");

    public override string? Validate()
    {
        if (Length <= 0 || Width <= 0 || Height <= 0) return "Дължината, ширината и височината трябва да са по-големи от 0.";
        if (Wall <= 0) return "Дебелината на стената трябва да е по-голяма от 0.";
        if (2 * Wall >= Math.Min(L, W) - 2) return "Стената е твърде дебела за тези размери.";
        if (LidHeight <= Wall) return "Капакът трябва да е по-висок от дебелината на стената.";
        if (BaseHeight <= Wall + 1) return "Базата е твърде ниска — намалете височината на капака или увеличете корпуса.";
        if (HasLip)
        {
            if (LipHeight <= 0) return "Височината на борда трябва да е по-голяма от 0.";
            if (Clearance < 0) return "Хлабината не може да е отрицателна.";
            if (Wall - LipT - Clearance < 0.3) return "Стената е твърде тънка за борд — увеличете я (поне 1,2 мм) или намалете хлабината.";
            if (LipHeight + Clearance >= LidHeight - Wall) return "Бордът е по-висок от стените на капака.";
        }
        if (Bosses)
        {
            if (2 * (BossInset + BossD / 2) >= Math.Min(L, W) - 1) return "Колонките не се побират — корпусът е твърде малък.";
            if (BossJoin - Wall < 3) return "Базата е твърде ниска за колонки.";
        }
        if (CutWall != CorpusWall.None)
        {
            if (CutW <= 0 || CutH <= 0) return "Ширината и височината на изреза трябва да са по-големи от 0.";
            if (CutCount < 1) return "Броят изрези трябва да е поне 1.";
            if (CutCount > 1 && CutStep <= CutW) return "Стъпката на изрезите трябва да е по-голяма от ширината им.";
            double along = CutWall is CorpusWall.Front or CorpusWall.Back ? L : W;
            double span = (CutCount - 1) * CutStep + CutW;
            double free = along / 2 - Wall - (Bosses ? 2 * BossInset - Wall : 0);
            if (Math.Abs(CutX) + span / 2 > free + 1e-9) return "Изрезите излизат извън стената (или върху колонките) — намалете ги или отместването.";
            if (CutZ - CutH / 2 < Wall - 1e-9 || CutZ + CutH / 2 > H - Wall + 1e-9) return "Изрезът излиза през дъното или горната стена — сменете височината на центъра.";
        }
        if (Vents != CorpusVents.None)
        {
            if (VentCount < 1 || VentWidth <= 0 || VentLength <= 0) return "Прорезите: броят, ширината и дължината трябва да са по-големи от 0.";
            double span = VentCount * 2 * VentWidth - VentWidth;
            double margin = Bosses ? 2 * (BossInset + BossD / 2) : 2 * Wall + 2;
            if (Vents == CorpusVents.Lid)
            {
                if (span > L - margin) return "Прорезите не се побират по дължината на капака — намалете броя или ширината.";
                if (VentLength > W - 2 * Wall - 2) return "Прорезите са по-дълги от капака.";
            }
            else
            {
                if (span > W - margin) return "Прорезите не се побират по ширината на стената — намалете броя или ширината.";
                if (VentLength > BaseHeight - 2 * Wall) return "Прорезите са по-дълги от височината на базата.";
            }
        }
        return null;
    }

    /// <summary>Еднакви размери в двете части (Piece, връзките и Gap не се пипат).</summary>
    public void CopyParams(CorpusTemplate s)
    {
        Length = s.Length; Width = s.Width; Height = s.Height; Outer = s.Outer; Wall = s.Wall; LidHeight = s.LidHeight;
        Joint = s.Joint; LipHeight = s.LipHeight; Clearance = s.Clearance; Bosses = s.Bosses; Screw = s.Screw;
        CutWall = s.CutWall; CutW = s.CutW; CutH = s.CutH; CutX = s.CutX; CutZ = s.CutZ; CutCount = s.CutCount; CutStep = s.CutStep;
        Vents = s.Vents; VentCount = s.VentCount; VentWidth = s.VentWidth; VentLength = s.VentLength;
    }

    /// <summary>Капак със същите размери, свързан с тази база.</summary>
    public CorpusTemplate LidOf()
    {
        var lid = new CorpusTemplate { Piece = CorpusPiece.Lid, Gap = Gap, PairLink = PairLink };
        lid.CopyParams(this);
        return lid;
    }

    // ───────────── Тяло ─────────────

    /// <summary>Правоъгълниците на изрезите в общите координати на корпуса (x0, y0, z0, x1, y1, z1).</summary>
    public List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)> CutBoxes()
    {
        var res = new List<(double, double, double, double, double, double)>();
        if (CutWall == CorpusWall.None) return res;
        double z0 = CutZ - CutH / 2, z1 = CutZ + CutH / 2;
        int n = Math.Max(1, CutCount);
        for (int i = 0; i < n; i++)
        {
            double off = CutX + (i - (n - 1) / 2.0) * CutStep;
            switch (CutWall)
            {
                case CorpusWall.Front: res.Add((L / 2 + off - CutW / 2, -1, z0, L / 2 + off + CutW / 2, Wall + 1, z1)); break;
                case CorpusWall.Back: res.Add((L / 2 + off - CutW / 2, W - Wall - 1, z0, L / 2 + off + CutW / 2, W + 1, z1)); break;
                case CorpusWall.Left: res.Add((-1, W / 2 + off - CutW / 2, z0, Wall + 1, W / 2 + off + CutW / 2, z1)); break;
                case CorpusWall.Right: res.Add((L - Wall - 1, W / 2 + off - CutW / 2, z0, L + 1, W / 2 + off + CutW / 2, z1)); break;
            }
        }
        return res;
    }

    /// <summary>Прорезите за вентилация в общите координати на корпуса.</summary>
    public List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)> VentBoxes()
    {
        var res = new List<(double, double, double, double, double, double)>();
        if (Vents == CorpusVents.None) return res;
        double pitch = 2 * VentWidth;
        for (int i = 0; i < VentCount; i++)
        {
            double off = (i - (VentCount - 1) / 2.0) * pitch;
            if (Vents == CorpusVents.Lid)
                res.Add((L / 2 + off - VentWidth / 2, W / 2 - VentLength / 2, H - Wall - 1, L / 2 + off + VentWidth / 2, W / 2 + VentLength / 2, H + 1));
            else
            {
                double zc = (Wall + BaseHeight) / 2;
                double y0 = W / 2 + off - VentWidth / 2, y1 = W / 2 + off + VentWidth / 2;
                res.Add((-1, y0, zc - VentLength / 2, Wall + 1, y1, zc + VentLength / 2));
                res.Add((L - Wall - 1, y0, zc - VentLength / 2, L + 1, y1, zc + VentLength / 2));
            }
        }
        return res;
    }

    static List<Csg.Poly> Boxes(IEnumerable<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)> boxes, double dz, double zMin, double zMax)
    {
        var l = new List<Csg.Poly>();
        foreach (var b in boxes)
        {
            double z0 = Math.Max(b.Z0, zMin - 1), z1 = Math.Min(b.Z1, zMax + 1);
            if (z1 - z0 <= 1e-6) continue;
            l.AddRange(Block(b.X0, b.Y0, z0 - dz, b.X1, b.Y1, z1 - dz));
        }
        return l;
    }

    List<Csg.Poly> Columns(double z0, double z1)
    {
        var l = new List<Csg.Poly>();
        foreach (var c in BossCenters()) l.AddRange(Cylinder(new Point3D(c.X, c.Y, z0), new Vector3D(0, 0, 1), BossD / 2, z1 - z0, 32));
        return l;
    }

    List<Csg.Poly> Holes(double d, double z0, double z1)
    {
        var l = new List<Csg.Poly>();
        foreach (var c in BossCenters()) l.AddRange(Cylinder(new Point3D(c.X, c.Y, z0), new Vector3D(0, 0, 1), d / 2, z1 - z0, 24));
        return l;
    }

    protected override List<Csg.Poly> Body() => Piece == CorpusPiece.Base ? BaseBody() : LidBody();

    List<Csg.Poly> BaseBody()
    {
        double hb = BaseHeight;
        var b = Minus(Block(0, 0, 0, L, W, hb), Block(Wall, Wall, Wall, L - Wall, W - Wall, hb + 1));
        if (HasLip)
        {
            double a = Wall - LipT;
            var ring = Prism(Rect2(a, a, L - a, W - a), new() { Rect2(Wall, Wall, L - Wall, W - Wall) }, LipHeight + 0.5,
                             Frame3D.Translation(new Vector3D(0, 0, hb - 0.5)));
            b = Csg.Union(b, ring);
        }
        if (Bosses)
        {
            b = Csg.Union(b, Columns(Wall - 0.5, BossJoin));
            b = Minus(b, Holes(TapD, Wall, BossJoin + 1));
        }
        b = Minus(b, Boxes(CutBoxes(), 0, 0, hb + LipH));
        b = Minus(b, Boxes(VentBoxes(), 0, 0, hb));
        return b;
    }

    List<Csg.Poly> LidBody()
    {
        double hl = LidHeight;
        var l = Minus(Block(0, 0, 0, L, W, hl), Block(Wall, Wall, -1, L - Wall, W - Wall, hl - Wall));
        if (HasLip)
        {
            // жлеб: вътрешната половина на стената отдолу (бордът на базата влиза в него с хлабина)
            double a = Wall - LipT - Clearance;
            var groove = Prism(Rect2(a, a, L - a, W - a), new() { Rect2(Wall + 1, Wall + 1, L - Wall - 1, W - Wall - 1) }, LipHeight + Clearance + 1,
                               Frame3D.Translation(new Vector3D(0, 0, -1)));
            l = Minus(l, groove);
        }
        if (Bosses)
        {
            l = Csg.Union(l, Columns(LipH, hl - Wall + 0.5));
            l = Minus(l, Holes(ClearD, -1, hl + 1));
        }
        double hb = BaseHeight;
        l = Minus(l, Boxes(CutBoxes(), hb, hb, H));
        l = Minus(l, Boxes(VentBoxes(), hb, hb, H));
        return l;
    }

    // ───────────── 2D чертеж ─────────────

    public override List<Entity2D> Drawing() => Piece == CorpusPiece.Base ? BaseDrawing() : LidDrawing();

    List<Entity2D> BaseDrawing()
    {
        double hb = BaseHeight, off = Off(Math.Max(L, Math.Max(W, H)));
        var l = new List<Entity2D>();
        // изглед отпред (X–Z)
        l.Add(Rc(0, 0, L, hb));
        l.Add(Rc(Wall, Wall, L - Wall, hb, "Скрити"));
        if (HasLip)
        {
            double a = Wall - LipT;
            l.Add(Ln(new Point(a, hb), new Point(a, hb + LipHeight)));
            l.Add(Ln(new Point(a, hb + LipHeight), new Point(L - a, hb + LipHeight)));
            l.Add(Ln(new Point(L - a, hb + LipHeight), new Point(L - a, hb)));
            l.Add(Dim(new Point(L - a, hb), new Point(L - a, hb + LipHeight), -off * 0.6));
        }
        if (Bosses)
            foreach (var c in BossCenters().Take(2))
            {
                l.Add(Ln(new Point(c.X - BossD / 2, Wall), new Point(c.X - BossD / 2, BossJoin), "Скрити"));
                l.Add(Ln(new Point(c.X + BossD / 2, Wall), new Point(c.X + BossD / 2, BossJoin), "Скрити"));
                l.Add(Ln(new Point(c.X, Wall - 1), new Point(c.X, BossJoin + 2), "Оси"));
            }
        foreach (var b in CutBoxes().Where(b => b.Z0 < hb + LipH))
            if (CutWall is CorpusWall.Front or CorpusWall.Back)
                l.Add(Rc(b.X0, b.Z0, b.X1, Math.Min(b.Z1, hb + LipH), CutWall == CorpusWall.Front ? "Контур" : "Скрити"));
        l.Add(Dim(new Point(0, 0), new Point(L, 0), -off));
        l.Add(Dim(new Point(L, 0), new Point(L, hb), -off));
        // изглед отгоре (X–Y), вдясно
        double x0 = L + 2.5 * off;
        l.Add(Rc(x0, 0, x0 + L, W));
        l.Add(Rc(x0 + Wall, Wall, x0 + L - Wall, W - Wall));
        if (HasLip) l.Add(Rc(x0 + Wall - LipT, Wall - LipT, x0 + L - Wall + LipT, W - Wall + LipT, "Тънки"));
        if (Bosses)
        {
            foreach (var c in BossCenters())
            {
                var p = new Point(x0 + c.X, c.Y);
                l.Add(new CircleEntity { Center = p, Radius = BossD / 2 });
                l.Add(new CircleEntity { Center = p, Radius = TapD / 2 });
                l.AddRange(Cross(p, BossD / 2));
            }
            var cs = BossCenters();
            l.Add(Dim(new Point(x0 + cs[0].X, cs[0].Y), new Point(x0 + cs[1].X, cs[1].Y), -off * 0.6 - cs[0].Y));
            l.Add(Dim(new Point(x0 + cs[1].X, cs[1].Y), new Point(x0 + cs[2].X, cs[2].Y), -off * 0.6 - (L - cs[1].X)));
        }
        foreach (var b in VentBoxes().Where(b => Vents == CorpusVents.Sides))
            l.Add(Rc(x0 + Math.Max(0, b.X0), b.Y0, x0 + Math.Min(L, b.X1), b.Y1, "Скрити"));
        foreach (var b in CutBoxes().Where(b => b.Z0 < hb + LipH))
            l.Add(Rc(x0 + Math.Max(0, b.X0), Math.Max(0, b.Y0), x0 + Math.Min(L, b.X1), Math.Min(W, b.Y1), "Скрити"));
        l.Add(Dim(new Point(x0 + L, 0), new Point(x0 + L, W), -off));
        l.Add(Note(0, -off - Math.Max(6, off * 0.8), Math.Max(L, W),
            $"Корпус-база {F(L)}×{F(W)}×{F(hb)}, стена {F(Wall)}" + (HasLip ? $", борд {F(LipT)}×{F(LipHeight)}" : "") +
            (Bosses ? $", 4 колонки Ø{F(BossD)} с отвор Ø{F(TapD)} за {ScrewName}" : "")));
        return l;
    }

    List<Entity2D> LidDrawing()
    {
        double hb = BaseHeight, hl = LidHeight, off = Off(Math.Max(L, Math.Max(W, H)));
        double z0 = hb + LipH + Gap + off;                 // над изгледа отпред на базата
        var l = new List<Entity2D> { Rc(0, z0, L, z0 + hl), Rc(Wall, z0, L - Wall, z0 + hl - Wall, "Скрити") };
        if (HasLip)
        {
            double a = Wall - LipT - Clearance;
            l.Add(Ln(new Point(a, z0), new Point(a, z0 + LipHeight + Clearance), "Скрити"));
            l.Add(Ln(new Point(L - a, z0), new Point(L - a, z0 + LipHeight + Clearance), "Скрити"));
        }
        if (Bosses)
            foreach (var c in BossCenters().Take(2))
            {
                l.Add(Ln(new Point(c.X - BossD / 2, z0 + LipH), new Point(c.X - BossD / 2, z0 + hl - Wall), "Скрити"));
                l.Add(Ln(new Point(c.X + BossD / 2, z0 + LipH), new Point(c.X + BossD / 2, z0 + hl - Wall), "Скрити"));
                l.Add(Ln(new Point(c.X, z0 - 2), new Point(c.X, z0 + hl + 2), "Оси"));
            }
        foreach (var b in CutBoxes().Where(b => b.Z1 > hb))
            if (CutWall is CorpusWall.Front or CorpusWall.Back)
                l.Add(Rc(b.X0, z0 + Math.Max(0, b.Z0 - hb), b.X1, z0 + Math.Min(hl, b.Z1 - hb), CutWall == CorpusWall.Front ? "Контур" : "Скрити"));
        l.Add(Dim(new Point(L, z0), new Point(L, z0 + hl), -off));
        // изглед отгоре на капака, вдясно (над изгледа отгоре на базата)
        double x0 = L + 2.5 * off, y0 = W + 2 * off;
        l.Add(Rc(x0, y0, x0 + L, y0 + W));
        if (Bosses)
            foreach (var c in BossCenters())
            {
                var p = new Point(x0 + c.X, y0 + c.Y);
                l.Add(new CircleEntity { Center = p, Radius = ClearD / 2 });
                l.Add(new CircleEntity { Center = p, Radius = BossD / 2, Layer = "Скрити" });
                l.AddRange(Cross(p, ClearD / 2));
            }
        if (Vents == CorpusVents.Lid)
            foreach (var b in VentBoxes()) l.Add(Rc(x0 + b.X0, y0 + b.Y0, x0 + b.X1, y0 + b.Y1));
        l.Add(Dim(new Point(x0, y0 + W), new Point(x0 + L, y0 + W), off * 0.8));
        l.Add(Note(x0, y0 + W + off * 1.6, Math.Max(L, W),
            $"Корпус-капак {F(L)}×{F(W)}×{F(hl)}" + (HasLip ? $", жлеб за борда, хлабина {F(Clearance)}" : "") +
            (Bosses ? $", 4 отвора Ø{F(ClearD)}, винт {ScrewName}×{F(ScrewLength())}" : "")));
        return l;
    }

    // ───────────── Сглобка ─────────────

    /// <summary>
    /// Ограниченията, с които капакът ляга върху базата, в координатите на шаблона (база: от z = 0,
    /// капак: от равнината на разделяне): лице към лице по ръба + съосност на две диагонални колонки;
    /// без колонки — подравняване на предната и лявата стена.
    /// </summary>
    public List<(MateType Type, string Name, GeomRef Base, GeomRef Lid)> LidMates()
    {
        double hb = BaseHeight;
        var l = new List<(MateType, string, GeomRef, GeomRef)>
        {
            (MateType.Mate, "Капак върху базата",
                new GeomRef { P = new Point3D(Wall / 4, W / 2, hb), N = new Vector3D(0, 0, 1) },
                new GeomRef { P = new Point3D(Wall / 4, W / 2, 0), N = new Vector3D(0, 0, -1) }),
        };
        if (Bosses)
        {
            var cs = BossCenters();
            foreach (var (c, i) in new[] { (cs[0], 1), (cs[2], 3) })
                l.Add((MateType.Concentric, $"Колонка {i} съосна",
                    new GeomRef { P = new Point3D(c.X, c.Y, BossJoin), N = new Vector3D(0, 0, 1), IsAxis = true, Radius = BossD / 2 },
                    new GeomRef { P = new Point3D(c.X, c.Y, BossJoin - hb), N = new Vector3D(0, 0, 1), IsAxis = true, Radius = BossD / 2 }));
        }
        else
        {
            l.Add((MateType.Flush, "Предна стена подравнена",
                new GeomRef { P = new Point3D(L / 2, 0, hb / 2), N = new Vector3D(0, -1, 0) },
                new GeomRef { P = new Point3D(L / 2, 0, LidHeight / 2), N = new Vector3D(0, -1, 0) }));
            l.Add((MateType.Flush, "Лява стена подравнена",
                new GeomRef { P = new Point3D(0, W / 2, hb / 2), N = new Vector3D(-1, 0, 0) },
                new GeomRef { P = new Point3D(0, W / 2, LidHeight / 2), N = new Vector3D(-1, 0, 0) }));
        }
        return l;
    }
}

/// <summary>Създаване на корпуса (CORPUS): двата детайла и сглобяването им.</summary>
public static class Corpus
{
    /// <summary>База и капак (детайли с история), свързани помежду си; капакът е повдигнат с Gap над базата.</summary>
    public static (FeaturePart Base, FeaturePart Lid) Parts(CorpusTemplate t)
    {
        t.Piece = CorpusPiece.Base;
        t.PairLink ??= Templates.NewLink();
        var lid = t.LidOf();
        var b = Templates.Part(t, t.PartName());
        var l = Templates.Part(lid, lid.PartName());
        t.Name = "Корпус-база"; lid.Name = "Корпус-капак";
        b.Color = "#7FA7D9"; l.Color = "#93C5A4";
        l.Z = t.BaseHeight + t.Gap;
        return (b, l);
    }

    /// <summary>Другата част на корпуса в документа (по PairLink) или null.</summary>
    public static (FeaturePart Part, CorpusTemplate T)? Partner(CadDocument doc, CorpusTemplate t)
    {
        if (t.PairLink == null) return null;
        foreach (var p in doc.Solids.OfType<FeaturePart>())
            foreach (var o in p.Features.OfType<CorpusTemplate>())
                if (o != t && o.PairLink == t.PairLink && o.Piece != t.Piece) return (p, o);
        return null;
    }

    /// <summary>След смяна на размер в едната част: другата взема същите размери; капакът се мести по
    /// новата височина на базата. Връща сменения детайл или null.</summary>
    public static FeaturePart? Sync(CadDocument doc, CorpusTemplate t)
    {
        if (Partner(doc, t) is not { } o) return null;
        double dz = t.BaseHeight - o.T.BaseHeight;   // другата част още е със старите размери
        o.T.CopyParams(t);
        var lidPart = t.Piece == CorpusPiece.Lid ? doc.Solids.OfType<FeaturePart>().FirstOrDefault(p => p.Features.Contains(t)) : o.Part;
        if (lidPart != null && Math.Abs(dz) > 1e-12) lidPart.Z += dz;
        o.Part.Evaluate();
        Templates.Redraw(doc, o.T);
        return o.Part;
    }

    /// <summary>Точка/посока от координатите на шаблона в координатите на детайла от сглобката (тялото
    /// body в „3D Модел“, началото на детайла origin).</summary>
    public static GeomRef ToPart(GeomRef r, Solid3D body, Point3D origin)
    {
        var f = Frame3D.From(body.GetTransform());
        var w = r.World(f);
        w.P = new Point3D(w.P.X - origin.X, w.P.Y - origin.Y, w.P.Z - origin.Z);
        return w;
    }

    /// <summary>
    /// Слага базата и капака в сглобката като два детайла с ограниченията от LidMates (базата е фиксирана,
    /// ако е първа) и решава. Връща компонентите.
    /// </summary>
    public static (AsmComponent Base, AsmComponent Lid) Assemble(Assembly asm, FeaturePart basePart, FeaturePart lidPart)
    {
        var bt = basePart.Features.OfType<CorpusTemplate>().First();
        var bp = Assembly.FromBodies(new List<Solid3D> { basePart }, basePart.Name);
        var lp = Assembly.FromBodies(new List<Solid3D> { lidPart }, lidPart.Name);
        var cb = asm.AddInstance(bp, Frame3D.Translation((Vector3D)bp.Origin));
        var cl = asm.AddInstance(lp, Frame3D.Translation((Vector3D)lp.Origin));
        foreach (var (type, name, rb, rl) in bt.LidMates())
            asm.Mates.Add(new Mate
            {
                Name = name, Type = type,
                CompA = cb.Id, RefA = ToPart(rb, basePart, bp.Origin),
                CompB = cl.Id, RefB = ToPart(rl, lidPart, lp.Origin),
            });
        MateSolver.Solve(asm);
        return (cb, cl);
    }
}
