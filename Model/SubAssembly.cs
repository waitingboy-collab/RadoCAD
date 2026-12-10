using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

/// <summary>Откъде идва възелът.</summary>
public enum AsmDefSource
{
    /// <summary>Направен от компоненти на сглобката (GROUPASM).</summary>
    Group,
    /// <summary>Друг .rcad файл, който е сглобка (SUBASM).</summary>
    File,
}

/// <summary>
/// Възел (под-сглобка), 0.43: собствени детайли, компоненти, ограничения и вложени възли, в собствени
/// координати. Компонентите-възли в горната сглобка са копия на възела и се местят като едно цяло.
/// За изгледа, избора на лица/оси, ограниченията и застъпването възелът се вижда като един „изпечен“
/// детайл (Proxy) — телата на вътрешните детайли в рамката на възела; той не се записва.
/// </summary>
public class AsmDef
{
    public const string Prefix = "asm:";

    public string Id { get; set; } = PartDef.NewId();
    public string Name { get; set; } = "";
    public AsmDefSource Source { get; set; }
    public string FilePath { get; set; } = "";
    public string FileRelPath { get; set; } = "";
    public string FileHash { get; set; } = "";
    public Assembly Inner { get; set; } = new();

    [JsonIgnore] public string ProxyId => Prefix + Id;

    PartDef? proxy;
    string proxyKey = "";

    /// <summary>Сменя се с всяко положение, видимост или форма вътре във възела.</summary>
    public string Key()
    {
        var sb = new StringBuilder(Name);
        foreach (var c in Inner.Components)
        {
            sb.Append('|').Append(c.Id).Append(c.Visible ? '1' : '0').Append(c.Color);
            foreach (var v in new[] { c.X, c.Y, c.Z, c.RotX, c.RotY, c.RotZ }) sb.Append(',').Append(v.ToString("R", Geo.Inv));
            var d = Inner.SubOf(c);
            sb.Append('#').Append(d != null ? d.Key() : Inner.PartOf(c)?.GeometryKey());
        }
        return sb.ToString();
    }

    /// <summary>„Изпеченият“ детайл (кеширан); с explode — с отместени вътрешни компоненти (не се кешира).</summary>
    public PartDef Proxy(IReadOnlyDictionary<string, Vector3D>? explode = null)
    {
        if (explode != null) return Build(explode);
        var k = Key();
        if (proxy != null && k == proxyKey) return proxy;
        proxy = Build(null);
        proxyKey = k;
        return proxy;
    }

    PartDef Build(IReadOnlyDictionary<string, Vector3D>? explode)
    {
        var solids = new List<Solid3D>();
        foreach (var c in Inner.Components.Where(c => c.Visible))
        {
            var p = Inner.PartOf(c);
            if (p == null) continue;
            var f = AssemblyOps.WorldFrame(c, explode);
            bool own = string.IsNullOrWhiteSpace(c.Color);
            foreach (var s in p.Solids)
            {
                var m = MeshOps.Bake(s, f);
                m.Name = c.Name;
                m.Color = own ? s.Color : c.Color;
                m.Material = s.Material;
                m.Density = s.Density;
                solids.Add(m);
            }
        }
        return new PartDef { Id = ProxyId, Name = Name, Source = PartSource.Node, Solids = solids, Node = this, Material = "" };
    }

    /// <summary>Брой детайли във възела (с вложените).</summary>
    public int LeafCount() => Inner.Components.Sum(c => Inner.SubOf(c)?.LeafCount() ?? 1);
}

/// <summary>Операции с възли: групиране, разгрупиране, вмъкване от файл, връзки, спецификация.</summary>
public static class SubAssembly
{
    static AsmComponent Copy(AsmComponent c) => new()
    {
        Id = c.Id, PartId = c.PartId, Name = c.Name, Color = c.Color, X = c.X, Y = c.Y, Z = c.Z,
        RotX = c.RotX, RotY = c.RotY, RotZ = c.RotZ, Fixed = c.Fixed, Visible = c.Visible,
    };

    static Mate Copy(Mate m) => new()
    {
        Id = PartDef.NewId(), Name = m.Name, Type = m.Type, CompA = m.CompA, RefA = m.RefA, CompB = m.CompB, RefB = m.RefB,
        Value = m.Value, Flip = m.Flip, Enabled = m.Enabled,
    };

    public static string NextNodeName(Assembly asm)
    {
        int n = 1;
        while (asm.SubAsms.Any(d => d.Name == $"Възел {n}") || asm.Components.Any(c => c.Name == $"Възел {n}")) n++;
        return $"Възел {n}";
    }

    /// <summary>
    /// „Направи възел“ (GROUPASM): компонентите стават един възел. Началото на възела е в центъра на основата
    /// на габарита им; ограниченията между тях влизат във възела, а тези към други компоненти — към възела
    /// (лицето/оста се пренася в координатите на възела). Връща новия компонент-възел.
    /// </summary>
    public static AsmComponent Group(Assembly asm, IEnumerable<AsmComponent> comps, string name)
    {
        var sel = asm.Components.Where(c => comps.Contains(c)).ToList();
        if (sel.Count == 0) throw new InvalidOperationException("Изберете компоненти за възела.");
        var set = sel.Select(c => c.Id).ToHashSet();
        var b = Rect3D.Empty;
        foreach (var c in sel) b.Union(AssemblyOps.Bounds(asm, c));
        var origin = b.IsEmpty ? sel[0].Pose().T
            : new Vector3D(Math.Round(b.X + b.SizeX / 2, 6), Math.Round(b.Y + b.SizeY / 2, 6), Math.Round(b.Z, 6));
        var nf = Frame3D.Translation(origin);
        var inv = nf.Inverse();

        var def = new AsmDef { Name = name, Source = AsmDefSource.Group };
        var inner = new Dictionary<string, Frame3D>();
        foreach (var c in sel)
        {
            var ic = Copy(c);
            ic.Selected = false;
            ic.SetPose(inv.Compose(c.Pose()));
            inner[c.Id] = ic.Pose();
            def.Inner.Components.Add(ic);
            if (asm.SubOf(c) is AsmDef d) { if (!def.Inner.SubAsms.Contains(d)) def.Inner.SubAsms.Add(d); }
            else if (asm.PartOf(c) is PartDef p && !def.Inner.Parts.Contains(p)) def.Inner.Parts.Add(p);
        }
        // основа вътре във възела: фиксираният (или първият)
        if (!def.Inner.Components.Any(c => c.Fixed)) def.Inner.Components[0].Fixed = true;

        var node = new AsmComponent { PartId = def.ProxyId, Name = name, Fixed = sel.Any(c => c.Fixed), Visible = true };
        node.SetPose(nf);
        foreach (var m in asm.Mates.ToList())
        {
            bool a = set.Contains(m.CompA), bb = set.Contains(m.CompB);
            if (a && bb) { asm.Mates.Remove(m); def.Inner.Mates.Add(m); }
            else if (a) { m.RefA = m.RefA.World(inner[m.CompA]); m.CompA = node.Id; }
            else if (bb) { m.RefB = m.RefB.World(inner[m.CompB]); m.CompB = node.Id; }
        }
        int at = asm.Components.IndexOf(sel[0]);
        asm.Components.RemoveAll(c => set.Contains(c.Id));
        asm.Components.Insert(Math.Min(at, asm.Components.Count), node);
        asm.SubAsms.Add(def);
        Prune(asm);
        return node;
    }

    /// <summary>Маха детайлите и възлите без копия.</summary>
    static void Prune(Assembly asm)
    {
        asm.Parts.RemoveAll(p => !asm.Components.Any(x => x.PartId == p.Id));
        asm.SubAsms.RemoveAll(d => !asm.Components.Any(x => x.PartId == d.ProxyId));
    }

    /// <summary>Вътрешният компонент на възела, най-близък до точката p (в координатите на възела).</summary>
    public static AsmComponent? Nearest(AsmDef def, Point3D p)
    {
        AsmComponent? best = null;
        double bd = double.MaxValue, bv = double.MaxValue;
        foreach (var c in def.Inner.Components)
        {
            var b = AssemblyOps.Bounds(def.Inner, c);
            if (b.IsEmpty) continue;
            double dx = Math.Max(0, Math.Max(b.X - p.X, p.X - (b.X + b.SizeX)));
            double dy = Math.Max(0, Math.Max(b.Y - p.Y, p.Y - (b.Y + b.SizeY)));
            double dz = Math.Max(0, Math.Max(b.Z - p.Z, p.Z - (b.Z + b.SizeZ)));
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz), v = b.SizeX * b.SizeY * b.SizeZ;
            if (d < bd - 1e-6 || (Math.Abs(d - bd) <= 1e-6 && v < bv)) { best = c; bd = d; bv = v; }
        }
        return best ?? def.Inner.Components.FirstOrDefault();
    }

    /// <summary>
    /// „Разгрупирай“: компонентите на възела се връщат в сглобката на същите места (нови копия), с
    /// вътрешните ограничения; ограниченията към възела минават към най-близкия вътрешен компонент.
    /// </summary>
    public static List<AsmComponent> Ungroup(Assembly asm, AsmComponent node)
    {
        var def = asm.SubOf(node) ?? throw new InvalidOperationException("Компонентът не е възел.");
        var nf = node.Pose();
        var map = new Dictionary<string, AsmComponent>();
        var added = new List<AsmComponent>();
        foreach (var ic in def.Inner.Components)
        {
            var c = Copy(ic);
            c.Id = PartDef.NewId();
            c.SetPose(nf.Compose(ic.Pose()));
            c.Fixed = ic.Fixed && node.Fixed;
            c.Visible = ic.Visible && node.Visible;
            map[ic.Id] = c;
            added.Add(c);
            if (def.Inner.SubOf(ic) is AsmDef d) { if (asm.SubAsms.All(x => x.Id != d.Id)) asm.SubAsms.Add(d); }
            else if (def.Inner.PartOf(ic) is PartDef p && asm.Parts.All(x => x.Id != p.Id)) asm.Parts.Add(p);
        }
        foreach (var im in def.Inner.Mates)
        {
            if (!map.TryGetValue(im.CompA, out var a) || !map.TryGetValue(im.CompB, out var b)) continue;
            var m = Copy(im);
            m.CompA = a.Id; m.CompB = b.Id;
            asm.Mates.Add(m);
        }
        foreach (var m in asm.Mates.Where(m => m.CompA == node.Id || m.CompB == node.Id))
        {
            if (m.CompA == node.Id && Nearest(def, m.RefA.P) is AsmComponent ia)
            {
                m.RefA = m.RefA.World(ia.Pose().Inverse());
                m.CompA = map[ia.Id].Id;
            }
            if (m.CompB == node.Id && Nearest(def, m.RefB.P) is AsmComponent ib)
            {
                m.RefB = m.RefB.World(ib.Pose().Inverse());
                m.CompB = map[ib.Id].Id;
            }
        }
        int at = asm.Components.IndexOf(node);
        asm.Components.Remove(node);
        asm.Components.InsertRange(Math.Max(0, at), added);
        asm.Mates.RemoveAll(m => m.CompA == node.Id || m.CompB == node.Id);
        Prune(asm);
        return added;
    }

    // ───────────── 0.52: сглобка чрез възли — нов, добави, извади, редакция, запис ─────────────

    /// <summary>Възелът d съдържа ли (или е ли) възела target — за да не влезе възел в самия себе си.</summary>
    public static bool Contains(AsmDef d, AsmDef target)
        => d == target || d.Id == target.Id || d.Inner.SubAsms.Any(s => Contains(s, target));

    /// <summary>Нов празен възел (NEWNODE) — компонент в сглобката с начало в pose; детайли влизат в него после.</summary>
    public static AsmComponent NewNode(Assembly asm, string name, Frame3D pose)
    {
        var def = new AsmDef { Name = name, Source = AsmDefSource.Group };
        asm.SubAsms.Add(def);
        var node = new AsmComponent { PartId = def.ProxyId, Name = name, Fixed = asm.Components.Count == 0, Visible = true };
        node.SetPose(pose);
        asm.Components.Add(node);
        return node;
    }

    /// <summary>Възелът вече не е свързан с файла си (промените остават само в тази сглобка).</summary>
    public static void Detach(AsmDef d)
    {
        d.Source = AsmDefSource.Group;
        d.FilePath = d.FileRelPath = d.FileHash = "";
    }

    /// <summary>
    /// „Добави във възел“ (NODEADD): компонентите влизат във възела на същите места (в рамката му).
    /// Ограниченията между тях и към възела стават вътрешни; тези към други компоненти — към възела.
    /// Промяната важи за всички копия на възела. Връща вътрешните компоненти.
    /// </summary>
    public static List<AsmComponent> AddToNode(Assembly asm, AsmComponent node, IEnumerable<AsmComponent> comps)
    {
        var def = asm.SubOf(node) ?? throw new InvalidOperationException("Целта не е възел.");
        var sel = asm.Components.Where(c => c != node && comps.Contains(c)).ToList();
        if (sel.Count == 0) throw new InvalidOperationException("Изберете компоненти, които да влязат във възела.");
        if (sel.Any(c => asm.SubOf(c) is AsmDef d && Contains(d, def)))
            throw new InvalidOperationException("Възел не може да влезе в самия себе си (или в свое копие).");
        var set = sel.Select(c => c.Id).ToHashSet();
        var inv = node.Pose().Inverse();
        var before = def.Inner.Components.ToList();
        bool hasFixed = before.Any(c => c.Fixed);

        // ограниченията към възела: страната на възела отива към най-близкия му вътрешен компонент (преди добавянето)
        foreach (var m in asm.Mates.ToList())
        {
            bool a = set.Contains(m.CompA), b = set.Contains(m.CompB);
            if (a && m.CompB == node.Id || b && m.CompA == node.Id)
            {
                bool nodeIsB = m.CompB == node.Id;
                var r = nodeIsB ? m.RefB : m.RefA;
                var ic = Nearest(before, def.Inner, r.P);
                asm.Mates.Remove(m);
                if (ic == null) continue;
                var local = r.World(ic.Pose().Inverse());
                if (nodeIsB) { m.RefB = local; m.CompB = ic.Id; } else { m.RefA = local; m.CompA = ic.Id; }
                def.Inner.Mates.Add(m);
            }
        }
        var added = new List<AsmComponent>();
        foreach (var c in sel)
        {
            var ic = Copy(c);
            ic.Selected = false;
            ic.SetPose(inv.Compose(c.Pose()));
            ic.Fixed = !hasFixed && added.Count == 0;
            def.Inner.Components.Add(ic);
            added.Add(ic);
            if (asm.SubOf(c) is AsmDef d) { if (def.Inner.SubAsms.All(x => x.Id != d.Id)) def.Inner.SubAsms.Add(d); }
            else if (asm.PartOf(c) is PartDef p && def.Inner.Parts.All(x => x.Id != p.Id)) def.Inner.Parts.Add(p);
        }
        var inner = added.ToDictionary(c => c.Id, c => c.Pose());
        foreach (var m in asm.Mates.ToList())
        {
            bool a = set.Contains(m.CompA), b = set.Contains(m.CompB);
            if (a && b) { asm.Mates.Remove(m); def.Inner.Mates.Add(m); }
            else if (a) { m.RefA = m.RefA.World(inner[m.CompA]); m.CompA = node.Id; }
            else if (b) { m.RefB = m.RefB.World(inner[m.CompB]); m.CompB = node.Id; }
        }
        // ограничение между две копия на един и същ компонент вече е към самия възел — маха се
        asm.Mates.RemoveAll(m => m.CompA == node.Id && m.CompB == node.Id);
        asm.Components.RemoveAll(c => set.Contains(c.Id));
        Prune(asm);
        return added;
    }

    static AsmComponent? Nearest(List<AsmComponent> comps, Assembly inner, Point3D p)
    {
        AsmComponent? best = null;
        double bd = double.MaxValue, bv = double.MaxValue;
        foreach (var c in comps)
        {
            var b = AssemblyOps.Bounds(inner, c);
            if (b.IsEmpty) continue;
            double dx = Math.Max(0, Math.Max(b.X - p.X, p.X - (b.X + b.SizeX)));
            double dy = Math.Max(0, Math.Max(b.Y - p.Y, p.Y - (b.Y + b.SizeY)));
            double dz = Math.Max(0, Math.Max(b.Z - p.Z, p.Z - (b.Z + b.SizeZ)));
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz), v = b.SizeX * b.SizeY * b.SizeZ;
            if (d < bd - 1e-6 || (Math.Abs(d - bd) <= 1e-6 && v < bv)) { best = c; bd = d; bv = v; }
        }
        return best ?? comps.FirstOrDefault();
    }

    /// <summary>
    /// „Извади от възел“ (NODEOUT): вътрешните компоненти излизат в сглобката на същите места (нови копия).
    /// Вътрешните ограничения към останалите във възела стават ограничения към възела; тези от сглобката към
    /// извадените детайли минават към новите компоненти. Празен възел се маха. Връща новите компоненти.
    /// </summary>
    public static List<AsmComponent> TakeOut(Assembly asm, AsmComponent node, IEnumerable<AsmComponent> innerComps)
    {
        var def = asm.SubOf(node) ?? throw new InvalidOperationException("Компонентът не е възел.");
        var sel = def.Inner.Components.Where(c => innerComps.Contains(c)).ToList();
        if (sel.Count == 0) throw new InvalidOperationException("Изберете компоненти от възела.");
        var set = sel.Select(c => c.Id).ToHashSet();
        var nf = node.Pose();
        var map = new Dictionary<string, AsmComponent>();
        var added = new List<AsmComponent>();
        foreach (var ic in sel)
        {
            var c = Copy(ic);
            c.Id = PartDef.NewId();
            c.SetPose(nf.Compose(ic.Pose()));
            c.Fixed = ic.Fixed && node.Fixed;
            c.Visible = ic.Visible && node.Visible;
            map[ic.Id] = c;
            added.Add(c);
            if (def.Inner.SubOf(ic) is AsmDef d) { if (asm.SubAsms.All(x => x.Id != d.Id)) asm.SubAsms.Add(d); }
            else if (def.Inner.PartOf(ic) is PartDef p && asm.Parts.All(x => x.Id != p.Id)) asm.Parts.Add(p);
        }
        // ограниченията от сглобката към възела, чиято точка е на изваден детайл — към новия компонент
        foreach (var m in asm.Mates.Where(m => m.CompA == node.Id || m.CompB == node.Id))
        {
            if (m.CompA == node.Id && Nearest(def, m.RefA.P) is AsmComponent ia && set.Contains(ia.Id))
            { m.RefA = m.RefA.World(ia.Pose().Inverse()); m.CompA = map[ia.Id].Id; }
            if (m.CompB == node.Id && Nearest(def, m.RefB.P) is AsmComponent ib && set.Contains(ib.Id))
            { m.RefB = m.RefB.World(ib.Pose().Inverse()); m.CompB = map[ib.Id].Id; }
        }
        foreach (var im in def.Inner.Mates.ToList())
        {
            bool a = set.Contains(im.CompA), b = set.Contains(im.CompB);
            if (!a && !b) continue;
            def.Inner.Mates.Remove(im);
            var m = Copy(im);
            if (a) m.CompA = map[im.CompA].Id;
            else if (def.Inner.Comp(im.CompA) is AsmComponent ra) { m.RefA = im.RefA.World(ra.Pose()); m.CompA = node.Id; }
            if (b) m.CompB = map[im.CompB].Id;
            else if (def.Inner.Comp(im.CompB) is AsmComponent rb) { m.RefB = im.RefB.World(rb.Pose()); m.CompB = node.Id; }
            asm.Mates.Add(m);
        }
        def.Inner.Components.RemoveAll(c => set.Contains(c.Id));
        Prune(def.Inner);
        if (def.Inner.Components.Count > 0 && !def.Inner.Components.Any(c => c.Fixed)) def.Inner.Components[0].Fixed = true;

        int at = asm.Components.IndexOf(node) + 1;
        if (def.Inner.Components.Count == 0)
        {
            // празен възел — всичките му копия се махат
            foreach (var x in asm.Components.Where(x => x.PartId == def.ProxyId).ToList())
            {
                asm.Mates.RemoveAll(m => m.CompA == x.Id || m.CompB == x.Id);
                if (x == node) at--;
                asm.Components.Remove(x);
            }
        }
        asm.Components.InsertRange(Math.Clamp(at, 0, asm.Components.Count), added);
        Prune(asm);
        return added;
    }

    /// <summary>Веригата от възли по пътя от Id-та (редакция вътре във възел); спира при първия липсващ.</summary>
    public static List<AsmDef> ResolvePath(Assembly top, IEnumerable<string> ids)
    {
        var res = new List<AsmDef>();
        var cur = top;
        foreach (var id in ids)
        {
            var d = cur.SubAsms.FirstOrDefault(x => x.Id == id);
            if (d == null) break;
            res.Add(d);
            cur = d.Inner;
        }
        return res;
    }

    /// <summary>Самостоятелен чертеж-сглобка с вътрешността на възела (за „Запиши възела като файл“).</summary>
    public static CadDocument NodeDocument(AsmDef d, string path)
    {
        var doc = new CadDocument { Assembly = CadDocument.Clone(d.Inner) };
        foreach (var c in doc.Assembly.Components) c.Selected = false;
        // детайлите и вложените възли от файлове — относителните пътища спрямо новото място
        doc.Assembly.UpdateRelPaths(path);
        return doc;
    }

    /// <summary>Записва възела като .rcad сглобка и го свързва с файла (SAVENODE).</summary>
    public static void SaveToFile(AsmDef d, string path, string? assemblyPath)
    {
        path = Path.GetFullPath(path);
        File.WriteAllText(path, NodeDocument(d, path).ToJson());
        d.Source = AsmDefSource.File;
        d.FilePath = path;
        d.FileRelPath = Assembly.RelPath(path, assemblyPath);
        d.FileHash = Assembly.HashFile(path);
    }

    // ───────────── Възел от файл ─────────────

    /// <summary>Възел от друг .rcad файл, който е сглобка (с вътрешните му детайли, ограничения и възли).</summary>
    public static AsmDef FromFile(string path, string? assemblyPath)
    {
        var other = CadDocument.FromJson(File.ReadAllText(path));
        if (other.Assembly.Components.Count == 0)
            throw new InvalidOperationException("Файлът не е сглобка (няма компоненти в раздел „Сглобка“). За отделен детайл ползвайте „Детайл от файл“ (ASMFILE).");
        var inner = other.Assembly;
        // вложените възли от файлове — спрямо папката на вмъкнатия файл
        foreach (var d in inner.SubAsms.Where(d => d.Source == AsmDefSource.File && d.FilePath.Length == 0 && d.FileRelPath.Length > 0))
            d.FilePath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", d.FileRelPath));
        return new AsmDef
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Source = AsmDefSource.File,
            FilePath = Path.GetFullPath(path),
            FileRelPath = Assembly.RelPath(path, assemblyPath),
            FileHash = Assembly.HashFile(path),
            Inner = inner,
        };
    }

    public static string? ResolveFile(AsmDef d, string? assemblyPath)
    {
        if (d.FilePath.Length > 0 && File.Exists(d.FilePath)) return d.FilePath;
        if (assemblyPath != null && d.FileRelPath.Length > 0)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(assemblyPath));
            if (dir != null)
            {
                var q = Path.GetFullPath(Path.Combine(dir, d.FileRelPath));
                if (File.Exists(q)) return q;
            }
        }
        return null;
    }

    /// <summary>Състоянието на връзките на възлите от файлове (за въпроса при отваряне).</summary>
    public static List<(AsmDef Node, Assembly.LinkState State, string? Path)> CheckLinks(Assembly asm, string? assemblyPath)
    {
        var res = new List<(AsmDef, Assembly.LinkState, string?)>();
        foreach (var d in asm.SubAsms.Where(d => d.Source == AsmDefSource.File))
        {
            var path = ResolveFile(d, assemblyPath);
            if (path == null) { res.Add((d, Assembly.LinkState.Missing, null)); continue; }
            string h;
            try { h = Assembly.HashFile(path); } catch { res.Add((d, Assembly.LinkState.Missing, path)); continue; }
            res.Add((d, h == d.FileHash ? Assembly.LinkState.Ok : Assembly.LinkState.Changed, path));
        }
        return res;
    }

    /// <summary>Презарежда възела от файла (всички копия се сменят; положенията на копията остават).</summary>
    public static void Reload(AsmDef d, string path, string? assemblyPath)
    {
        var fresh = FromFile(path, assemblyPath);
        d.Inner = fresh.Inner;
        d.FileHash = fresh.FileHash;
        d.FilePath = fresh.FilePath;
        d.FileRelPath = fresh.FileRelPath;
    }

    /// <summary>Маса на един възел (сбор на детайлите вътре, с вложените).</summary>
    public static double Mass(AsmDef d)
    {
        double m = 0;
        foreach (var c in d.Inner.Components)
        {
            if (d.Inner.SubOf(c) is AsmDef s) m += Mass(s);
            else if (d.Inner.PartOf(c) is PartDef p && p.Solids.Count > 0) m += MassCalc.Of(p).Mass;
        }
        return m;
    }
}
