using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Откъде идва детайлът.</summary>
public enum PartSource
{
    [Description("тяло от файла")] Body,
    [Description("стандартен детайл")] Standard,
    [Description("друг .rcad файл")] File,
    [Description("възел (под-сглобка)")] Node,
}

/// <summary>
/// Детайл: едно или няколко тела в собствени координати. Компонентите на сглобката
/// са копия на детайла — промяната на детайла сменя всички копия.
/// </summary>
public class PartDef
{
    [Browsable(false)] public string Id { get; set; } = NewId();
    [DisplayName("Име на детайла")] public string Name { get; set; } = "";
    [DisplayName("Материал")] public string Material { get; set; } = "";
    [Browsable(false)] public PartSource Source { get; set; }
    /// <summary>Стандартен детайл: „bolt|M10|50|1“, „nut|M10“…</summary>
    [Browsable(false)] public string Spec { get; set; } = "";
    /// <summary>Спецификацията, от която са изградени телата (за да се разбере дали Spec е сменен).</summary>
    [Browsable(false)] public string BuiltSpec { get; set; } = "";
    /// <summary>Тяло от файла: имената на телата в раздел „3D Модел“ (живо свързване по име).</summary>
    [Browsable(false)] public List<string> BodyNames { get; set; } = new();
    /// <summary>Тяло от файла: точката от „3D Модел“, която е начало на детайла.</summary>
    [Browsable(false)] public Point3D Origin { get; set; }
    [Browsable(false)] public string FilePath { get; set; } = "";
    [Browsable(false)] public string FileRelPath { get; set; } = "";
    [Browsable(false)] public string FileHash { get; set; } = "";
    [Browsable(false)] public List<Solid3D> Solids { get; set; } = new();
    /// <summary>„Изпеченият“ детайл на възел (не се записва): обратна връзка към възела.</summary>
    [JsonIgnore, Browsable(false)] public AsmDef? Node { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Сменя се с формата на детайла (за кеша на лицата и осите).</summary>
    public string GeometryKey()
        => string.Join("#", Solids.Select(s => s.GeometryKey() + "@" + string.Join(",", new[] { s.X, s.Y, s.Z, s.RotZ, s.RotX, s.RotY }.Select(v => v.ToString("R", Geo.Inv)))));

    public string SourceText() => Source switch
    {
        PartSource.Standard => "стандартен детайл",
        PartSource.File => "от файл " + System.IO.Path.GetFileName(FilePath),
        PartSource.Node => "възел (под-сглобка)",
        _ => "тяло от 3D модела",
    };
}

/// <summary>Компонент на сглобката: копие на детайл с име, цвят и положение.</summary>
public class AsmComponent
{
    [Browsable(false)] public string Id { get; set; } = PartDef.NewId();
    [Browsable(false)] public string PartId { get; set; } = "";
    [DisplayName("Име")] public string Name { get; set; } = "";
    [DisplayName("Цвят (#RRGGBB, празно = на детайла)")] public string Color { get; set; } = "";
    [DisplayName("Позиция X")] public double X { get; set; }
    [DisplayName("Позиция Y")] public double Y { get; set; }
    [DisplayName("Позиция Z")] public double Z { get; set; }
    [DisplayName("Завъртане около X°")] public double RotX { get; set; }
    [DisplayName("Завъртане около Y°")] public double RotY { get; set; }
    [DisplayName("Завъртане около Z°")] public double RotZ { get; set; }
    [DisplayName("Фиксиран (не се мести)")] public bool Fixed { get; set; }
    [DisplayName("Видим")] public bool Visible { get; set; } = true;
    [JsonIgnore, Browsable(false)] public bool Selected { get; set; }

    /// <summary>Положението: първо завъртане около X, Y, Z, после преместване.</summary>
    public Frame3D Pose() => Frame3D.FromEuler(X, Y, Z, RotX, RotY, RotZ);

    public void SetPose(Frame3D f)
    {
        f = f.Orthonormalized();
        (RotX, RotY, RotZ) = f.ToEuler();
        X = Math.Round(f.T.X, 9); Y = Math.Round(f.T.Y, 9); Z = Math.Round(f.T.Z, 9);
    }
}

public enum MateType
{
    [Description("Лице към лице")] Mate,
    [Description("Подравни")] Flush,
    [Description("Съосност")] Concentric,
    [Description("Разстояние")] Distance,
    [Description("Ъгъл")] Angle,
}

/// <summary>Плоско лице (точка + нормала) или ос (точка + посока + радиус) в координатите на детайла.</summary>
public class GeomRef
{
    public Point3D P { get; set; }
    public Vector3D N { get; set; }
    public bool IsAxis { get; set; }
    public double Radius { get; set; }

    public GeomRef World(Frame3D f) => new() { P = f.Transform(P), N = f.Rotate(N), IsAxis = IsAxis, Radius = Radius };
}

/// <summary>Ограничение между лица/оси на два компонента. Пази се и се преизчислява при промяна.</summary>
public class Mate
{
    [Browsable(false)] public string Id { get; set; } = PartDef.NewId();
    [DisplayName("Име")] public string Name { get; set; } = "";
    [Browsable(false)] public MateType Type { get; set; }
    [Browsable(false)] public string CompA { get; set; } = "";
    [Browsable(false)] public GeomRef RefA { get; set; } = new();
    [Browsable(false)] public string CompB { get; set; } = "";
    [Browsable(false)] public GeomRef RefB { get; set; } = new();
    /// <summary>Отстояние (Лице към лице, Подравни), разстояние (мм) или ъгъл (°).</summary>
    [DisplayName("Стойност (мм или °)")] public double Value { get; set; }
    /// <summary>Съосност: обратна посока на осите. Разстояние: от другата страна.</summary>
    [DisplayName("Обърни")] public bool Flip { get; set; }
    [DisplayName("Включено")] public bool Enabled { get; set; } = true;
    /// <summary>Съобщение от последното решаване (празно = изпълнено).</summary>
    [JsonIgnore, Browsable(false)] public string Error { get; set; } = "";

    public static string TypeName(MateType t) => t switch
    {
        MateType.Mate => "Лице към лице",
        MateType.Flush => "Подравни",
        MateType.Concentric => "Съосност",
        MateType.Distance => "Разстояние",
        _ => "Ъгъл",
    };

    public bool HasValue => Type != MateType.Concentric;
    public string ValueText() => Type switch
    {
        MateType.Concentric => Flip ? "обърната" : "",
        MateType.Angle => Geo.F(Value) + "°",
        _ => Geo.F(Value) + " мм",
    };
}

/// <summary>Сглобка: детайли, компоненти (копия на детайлите) и ограничения.</summary>
public class Assembly
{
    public List<PartDef> Parts { get; set; } = new();
    public List<AsmComponent> Components { get; set; } = new();
    public List<Mate> Mates { get; set; } = new();
    /// <summary>Възли (под-сглобки), 0.43. Компонент-възел има PartId = „asm:“ + Id на възела.</summary>
    public List<AsmDef> SubAsms { get; set; } = new();

    [JsonIgnore] public bool IsEmpty => Components.Count == 0 && Parts.Count == 0;

    /// <summary>Детайлът на компонента; за възел — „изпеченият“ му детайл (телата на вътрешните детайли в рамката на възела).</summary>
    public PartDef? PartOf(AsmComponent c)
        => Parts.FirstOrDefault(p => p.Id == c.PartId) ?? SubOf(c)?.Proxy();
    /// <summary>Възелът на компонента или null (обикновен детайл).</summary>
    public AsmDef? SubOf(AsmComponent c)
        => c.PartId.StartsWith(AsmDef.Prefix, StringComparison.Ordinal) ? SubAsms.FirstOrDefault(d => d.ProxyId == c.PartId) : null;
    public bool IsNode(AsmComponent c) => SubOf(c) != null;
    public AsmComponent? Comp(string id) => Components.FirstOrDefault(c => c.Id == id);
    public int CopiesOf(PartDef p) => Components.Count(c => c.PartId == p.Id);
    public int CopiesOf(AsmDef d) => Components.Count(c => c.PartId == d.ProxyId);

    public string ColorOf(AsmComponent c)
        => !string.IsNullOrWhiteSpace(c.Color) ? c.Color : PartOf(c)?.Solids.FirstOrDefault()?.Color ?? "#7FA7D9";

    /// <summary>Добавя компонент (копие) на детайла. Първият компонент в сглобката е фиксиран.
    /// „Изпечен“ детайл на възел добавя копие на възела.</summary>
    public AsmComponent AddInstance(PartDef p, Frame3D pose)
    {
        if (p.Node != null) { if (!SubAsms.Contains(p.Node)) SubAsms.Add(p.Node); }
        else if (!Parts.Contains(p)) Parts.Add(p);
        int n = CopiesOf(p) + 1;
        var c = new AsmComponent { PartId = p.Id, Name = n == 1 ? p.Name : $"{p.Name} ({n})", Fixed = Components.Count == 0 };
        c.SetPose(pose);
        Components.Add(c);
        return c;
    }

    /// <summary>Изтрива компонента и ограниченията му; детайл без копия също се маха.</summary>
    public void Remove(AsmComponent c)
    {
        Components.Remove(c);
        Mates.RemoveAll(m => m.CompA == c.Id || m.CompB == c.Id);
        Parts.RemoveAll(p => !Components.Any(x => x.PartId == p.Id));
        SubAsms.RemoveAll(d => !Components.Any(x => x.PartId == d.ProxyId));
    }

    public string NextMateName(MateType t) => $"{Mate.TypeName(t)} {Mates.Count(m => m.Type == t) + 1}";

    /// <summary>Стандартен детайл: съществуващ със същия Spec или нов.</summary>
    public PartDef? StandardPart(string spec, string name)
    {
        var p = Parts.FirstOrDefault(x => x.Source == PartSource.Standard && x.Spec == spec);
        if (p != null) return p;
        var s = StdParts.BuildSolid(spec, name);
        if (s == null) return null;
        return new PartDef { Name = name, Source = PartSource.Standard, Spec = spec, BuiltSpec = spec, Solids = new() { s }, Material = "Стомана" };
    }

    /// <summary>Детайл от телата в „3D Модел“: копие с начало в центъра на основата им.</summary>
    public static PartDef FromBodies(IList<Solid3D> bodies, string name)
    {
        var copies = bodies.Select(s => CadDocument.Clone(s)).ToList();
        var b = Rect3D.Empty;
        foreach (var s in copies) b.Union(MeshOps.Bounds(MeshOps.WorldTriangles(s, Frame3D.Identity)));
        var origin = b.IsEmpty ? new Point3D() : new Point3D(Math.Round(b.X + b.SizeX / 2, 6), Math.Round(b.Y + b.SizeY / 2, 6), Math.Round(b.Z, 6));
        foreach (var s in copies) { s.X -= origin.X; s.Y -= origin.Y; s.Z -= origin.Z; s.Selected = false; }
        return new PartDef { Name = name, Source = PartSource.Body, BodyNames = bodies.Select(s => s.Name).ToList(), Origin = origin, Solids = copies };
    }

    /// <summary>
    /// Живо свързване на детайлите от „3D Модел“: ако тяло със същото име е променено,
    /// детайлът (и всичките му копия) се обновява. Връща броя обновени детайли.
    /// </summary>
    public int SyncBodies(IList<Solid3D> modelSolids)
    {
        int n = 0;
        foreach (var p in Parts.Where(p => p.Source == PartSource.Body && p.BodyNames.Count > 0))
        {
            var src = p.BodyNames.Select(name => modelSolids.FirstOrDefault(s => s.Name == name)).ToList();
            if (src.Any(s => s == null) || src.Count != p.Solids.Count) continue;
            bool changed = false;
            for (int i = 0; i < src.Count; i++)
            {
                var s = src[i]!; var d = p.Solids[i];
                if (s.GeometryKey() != d.GeometryKey() || s.GetType() != d.GetType() || s.Color != d.Color ||
                    Math.Abs(s.X - p.Origin.X - d.X) > 1e-9 || Math.Abs(s.Y - p.Origin.Y - d.Y) > 1e-9 ||
                    Math.Abs(s.Z - p.Origin.Z - d.Z) > 1e-9 || Math.Abs(s.RotZ - d.RotZ) > 1e-9 ||
                    Math.Abs(s.RotX - d.RotX) > 1e-9 || Math.Abs(s.RotY - d.RotY) > 1e-9) { changed = true; break; }
            }
            if (!changed) continue;
            var oldGeom = PartGeometry.Of(p);
            p.Solids = src.Select(s =>
            {
                var c = CadDocument.Clone(s!);
                c.X -= p.Origin.X; c.Y -= p.Origin.Y; c.Z -= p.Origin.Z; c.Selected = false;
                return c;
            }).ToList();
            RefitMates(p, oldGeom);
            n++;
        }
        return n;
    }

    /// <summary>След смяна на тялото на детайл: препратките на ограниченията към него, които вече не лежат
    /// на лице/ос, се преместват на съответното ново лице/ос (виж PartGeometry.Refit).</summary>
    public void RefitMates(PartDef p, PartGeometry old)
    {
        var g = PartGeometry.Of(p);
        var comps = Components.Where(c => c.PartId == p.Id).Select(c => c.Id).ToHashSet();
        foreach (var m in Mates)
        {
            if (comps.Contains(m.CompA) && g.Refit(m.RefA, old) is GeomRef a) m.RefA = a;
            if (comps.Contains(m.CompB) && g.Refit(m.RefB, old) is GeomRef b) m.RefB = b;
        }
    }

    /// <summary>0.78: стандартен детайл с променен Spec — изгражда го наново и мести ограниченията към новите лица.</summary>
    public string? Rebuild(PartDef p)
    {
        if (p.Source != PartSource.Standard || p.Spec == p.BuiltSpec) return null;
        var old = PartGeometry.Of(p);
        var err = RebuildStandard(p);
        if (err == null) RefitMates(p, old);
        return err;
    }

    /// <summary>0.78: презарежда детайла от файла и мести ограниченията към новите лица.</summary>
    public void Reload(PartDef p, string path, string? assemblyPath)
    {
        var old = PartGeometry.Of(p);
        ReloadFile(p, path, assemblyPath);
        RefitMates(p, old);
    }

    /// <summary>Стандартен детайл с променен Spec → телата се изграждат наново. Грешка = съобщение.</summary>
    public static string? RebuildStandard(PartDef p)
    {
        if (p.Source != PartSource.Standard || p.Spec == p.BuiltSpec) return null;
        var s = StdParts.BuildSolid(p.Spec, p.Name);
        if (s == null)
        {
            string bad = p.Spec;
            p.Spec = p.BuiltSpec;
            return $"Непознат стандартен детайл „{bad}“. Примери: bolt|M10|50|1, nut|M10, washer|M10, bearing|6204.";
        }
        var old = p.Solids.FirstOrDefault();
        if (old != null) s.Color = old.Color;
        p.Solids = new() { s };
        p.BuiltSpec = p.Spec;
        return null;
    }

    // ───────────── Детайл от друг .rcad файл ─────────────

    public static string HashFile(string path)
        => Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path)));

    /// <summary>Телата на друг чертеж (а ако е сглобка — „изпечените“ ѝ компоненти).</summary>
    public static List<Solid3D> SolidsOf(CadDocument other)
    {
        if (other.Solids.Count > 0) return other.Solids.Select(s => { var c = CadDocument.Clone(s); c.Selected = false; return c; }).ToList();
        var list = new List<Solid3D>();
        foreach (var c in other.Assembly.Components.Where(c => c.Visible))
        {
            var p = other.Assembly.PartOf(c);
            if (p == null) continue;
            foreach (var s in p.Solids)
            {
                var m = MeshOps.Bake(s, c.Pose());
                m.Color = other.Assembly.ColorOf(c);
                list.Add(m);
            }
        }
        return list;
    }

    public static PartDef FromFile(string path, string? assemblyPath)
    {
        var other = CadDocument.FromJson(System.IO.File.ReadAllText(path));
        var solids = SolidsOf(other);
        if (solids.Count == 0) throw new InvalidOperationException("Във файла няма 3D тела.");
        return new PartDef
        {
            Name = System.IO.Path.GetFileNameWithoutExtension(path),
            Source = PartSource.File,
            FilePath = System.IO.Path.GetFullPath(path),
            FileRelPath = RelPath(path, assemblyPath),
            FileHash = HashFile(path),
            Solids = solids,
        };
    }

    /// <summary>След „Запиши като“: относителните пътища на детайлите от файлове спрямо новото място.</summary>
    public void UpdateRelPaths(string assemblyPath)
    {
        foreach (var p in Parts.Where(p => p.Source == PartSource.File && p.FilePath.Length > 0))
            p.FileRelPath = RelPath(p.FilePath, assemblyPath);
        foreach (var d in SubAsms.Where(d => d.Source == AsmDefSource.File && d.FilePath.Length > 0))
            d.FileRelPath = RelPath(d.FilePath, assemblyPath);
    }

    internal static string RelPath(string path, string? assemblyPath)
    {
        if (assemblyPath == null) return "";
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(assemblyPath));
        return dir == null ? "" : System.IO.Path.GetRelativePath(dir, System.IO.Path.GetFullPath(path));
    }

    /// <summary>Къде е файлът на детайла: пълният път, иначе спрямо папката на сглобката.</summary>
    public static string? ResolveFile(PartDef p, string? assemblyPath)
    {
        if (p.FilePath.Length > 0 && System.IO.File.Exists(p.FilePath)) return p.FilePath;
        if (assemblyPath != null && p.FileRelPath.Length > 0)
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(assemblyPath));
            if (dir != null)
            {
                var q = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, p.FileRelPath));
                if (System.IO.File.Exists(q)) return q;
            }
        }
        return null;
    }

    public enum LinkState { Ok, Changed, Missing }

    /// <summary>Състоянието на връзките към файлове (за въпроса при отваряне).</summary>
    public List<(PartDef Part, LinkState State, string? Path)> CheckFileLinks(string? assemblyPath)
    {
        var res = new List<(PartDef, LinkState, string?)>();
        foreach (var p in Parts.Where(p => p.Source == PartSource.File))
        {
            var path = ResolveFile(p, assemblyPath);
            if (path == null) { res.Add((p, LinkState.Missing, null)); continue; }
            string h;
            try { h = HashFile(path); } catch { res.Add((p, LinkState.Missing, path)); continue; }
            res.Add((p, h == p.FileHash ? LinkState.Ok : LinkState.Changed, path));
        }
        return res;
    }

    /// <summary>Презарежда детайла от файла (всички копия се сменят).</summary>
    public static void ReloadFile(PartDef p, string path, string? assemblyPath)
    {
        var fresh = FromFile(path, assemblyPath);
        p.Solids = fresh.Solids;
        p.FileHash = fresh.FileHash;
        p.FilePath = fresh.FilePath;
        p.FileRelPath = fresh.FileRelPath;
    }
}
