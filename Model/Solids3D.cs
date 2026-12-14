using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RadoCAD.Model;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(BoxSolid), "box")]
[JsonDerivedType(typeof(CylinderSolid), "cylinder")]
[JsonDerivedType(typeof(ConeSolid), "cone")]
[JsonDerivedType(typeof(SphereSolid), "sphere")]
[JsonDerivedType(typeof(ExtrudeSolid), "extrude")]
[JsonDerivedType(typeof(RevolveSolid), "revolve")]
[JsonDerivedType(typeof(MeshSolid), "mesh")]
[JsonDerivedType(typeof(FeaturePart), "feature")]
public abstract class Solid3D
{
    [DisplayName("Име")] public string Name { get; set; } = "";
    [DisplayName("Цвят (#RRGGBB)")] public string Color { get; set; } = "#7FA7D9";
    [DisplayName("Позиция X")] public double X { get; set; }
    [DisplayName("Позиция Y")] public double Y { get; set; }
    [DisplayName("Позиция Z")] public double Z { get; set; }
    [DisplayName("Завъртане около Z°")] public double RotZ { get; set; }
    /// <summary>0.17: наклон (детайл, поставен върху вертикална или наклонена стена). Редът е като в сглобката: X, Y, после Z.</summary>
    [DisplayName("Наклон около X°")] public double RotX { get; set; }
    [DisplayName("Наклон около Y°")] public double RotY { get; set; }
    [DisplayName("Материал")] public MaterialKind Material { get; set; } = MaterialKind.Steel;
    [DisplayName("Плътност kg/m³ (при ръчна)")] public double Density { get; set; } = 7850;
    [JsonIgnore, Browsable(false)] public bool Selected { get; set; }

    public double DensityValue() => Materials.Density(Material, Density);

    public abstract string Kind();
    protected abstract void Build(MeshBuilder mb);

    /// <summary>Триъгълната мрежа в собствените координати на тялото.
    /// Кешира се по геометричния ключ — не я променяйте.</summary>
    public Mesh BuildMesh() => MeshCache.Get(GeometryKey(), BuildMeshUncached);

    /// <summary>Изгражда мрежата наново (без кеша).</summary>
    public Mesh BuildMeshUncached()
    {
        var mb = new MeshBuilder();
        Build(mb);
        return mb.ToMesh();
    }

    /// <summary>Низ, който се сменя само когато се сменя формата (не положението, името или цвета).</summary>
    public abstract string GeometryKey();

    protected static string K(params double[] v) => string.Join("|", v.Select(x => x.ToString("R", Geo.Inv)));
    protected static string K(IEnumerable<Point> pts) => string.Join(";", pts.Select(p => p.X.ToString("R", Geo.Inv) + "," + p.Y.ToString("R", Geo.Inv)));

    /// <summary>Положение в пространството: завъртане около X, Y, Z, после преместване.</summary>
    public Placement3D GetTransform() => new(RotX, RotY, RotZ, new Vector3D(X, Y, Z));

    /// <summary>Задава положението от твърдо преместване (0.17 — поставяне с щракване).</summary>
    public void SetPose(Frame3D f)
    {
        f = f.Orthonormalized();
        (RotX, RotY, RotZ) = f.ToEuler();
        X = Math.Round(f.T.X, 9); Y = Math.Round(f.T.Y, 9); Z = Math.Round(f.T.Z, 9);
    }
}

public class BoxSolid : Solid3D
{
    [DisplayName("Ширина (X)")] public double Width { get; set; } = 50;
    [DisplayName("Дълбочина (Y)")] public double Depth { get; set; } = 30;
    [DisplayName("Височина (Z)")] public double Height { get; set; } = 20;
    public override string Kind() => "Кутия";
    public override string GeometryKey() => "box|" + K(Width, Depth, Height);
    protected override void Build(MeshBuilder mb)
        => mb.Box(new Point3D(0, 0, 0), new Point3D(Math.Max(Width, 0.01), Math.Max(Depth, 0.01), Math.Max(Height, 0.01)));
}

public class CylinderSolid : Solid3D
{
    [DisplayName("Радиус")] public double Radius { get; set; } = 15;
    [DisplayName("Височина")] public double Height { get; set; } = 40;
    [DisplayName("Сегменти")] public int Segments { get; set; } = 64;
    public override string Kind() => "Цилиндър";
    public override string GeometryKey() => "cyl|" + K(Radius, Height, Segments);
    protected override void Build(MeshBuilder mb)
        => mb.Frustum(Math.Max(Radius, 0.01), Math.Max(Radius, 0.01), Math.Max(Height, 0.01), Math.Clamp(Segments, 3, 512));
}

public class ConeSolid : Solid3D
{
    [DisplayName("Долен радиус")] public double BottomRadius { get; set; } = 20;
    [DisplayName("Горен радиус")] public double TopRadius { get; set; } = 0;
    [DisplayName("Височина")] public double Height { get; set; } = 40;
    [DisplayName("Сегменти")] public int Segments { get; set; } = 64;
    public override string Kind() => "Конус";
    public override string GeometryKey() => "cone|" + K(BottomRadius, TopRadius, Height, Segments);
    protected override void Build(MeshBuilder mb)
        => mb.Frustum(Math.Max(BottomRadius, 0), Math.Max(TopRadius, 0), Math.Max(Height, 0.01), Math.Clamp(Segments, 3, 512));
}

public class SphereSolid : Solid3D
{
    [DisplayName("Радиус")] public double Radius { get; set; } = 20;
    public override string Kind() => "Сфера";
    public override string GeometryKey() => "sph|" + K(Radius);
    protected override void Build(MeshBuilder mb) => mb.Sphere(Math.Max(Radius, 0.01), 32, 64);
}

/// <summary>Екструдиран 2D контур (с отвори) по Z.</summary>
public class ExtrudeSolid : Solid3D
{
    [Browsable(false)] public List<Point> Outline { get; set; } = new();
    [Browsable(false)] public List<List<Point>> Holes { get; set; } = new();
    [DisplayName("Височина")] public double Height { get; set; } = 20;
    public override string Kind() => "Екструзия";
    public override string GeometryKey() => "ext|" + K(Height) + "|" + K(Outline) + "|" + string.Join("/", Holes.Select(K));

    protected override void Build(MeshBuilder mb)
    {
        if (Outline.Count < 3) return;
        double h = Math.Max(Height, 0.01);
        var outer = new List<Point>(Outline);
        if (Geo.SignedArea(outer) < 0) outer.Reverse();
        var holes = Holes.Where(x => x.Count >= 3).Select(x =>
        {
            var l = new List<Point>(x);
            if (Geo.SignedArea(l) > 0) l.Reverse();
            return l;
        }).ToList();

        foreach (var loop in holes.Prepend(outer))
        {
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i]; var b = loop[(i + 1) % loop.Count];
                var n = new Vector3D(b.Y - a.Y, -(b.X - a.X), 0);
                if (n.Length < 1e-12) continue;
                n.Normalize();
                mb.Quad(new Point3D(a.X, a.Y, 0), new Point3D(b.X, b.Y, 0),
                        new Point3D(b.X, b.Y, h), new Point3D(a.X, a.Y, h), n);
            }
        }
        foreach (var t in Triangulator.Triangulate(outer, holes))
        {
            mb.FlatTri(new Point3D(t[0].X, t[0].Y, h), new Point3D(t[1].X, t[1].Y, h), new Point3D(t[2].X, t[2].Y, h), new Vector3D(0, 0, 1));
            mb.FlatTri(new Point3D(t[0].X, t[0].Y, 0), new Point3D(t[1].X, t[1].Y, 0), new Point3D(t[2].X, t[2].Y, 0), new Vector3D(0, 0, -1));
        }
    }
}

/// <summary>Профил (r, z), завъртян около оста Z.</summary>
public class RevolveSolid : Solid3D
{
    [Browsable(false)] public List<Point> Profile { get; set; } = new();
    [DisplayName("Ъгъл на завъртане°")] public double Angle { get; set; } = 360;
    [DisplayName("Сегменти")] public int Segments { get; set; } = 64;
    public override string Kind() => "Завъртане";
    public override string GeometryKey() => "rev|" + K(Angle, Segments) + "|" + K(Profile);

    protected override void Build(MeshBuilder mb)
    {
        if (Profile.Count < 3) return;
        var prof = new List<Point>(Profile);
        if (Geo.SignedArea(prof) < 0) prof.Reverse();
        double ang = Math.Clamp(Angle, 1, 360);
        int seg = Math.Clamp((int)Math.Ceiling(Segments * ang / 360), 3, 1024);
        double full = ang * Math.PI / 180;

        Point3D P(Point p, double th) => new(p.X * Math.Cos(th), p.X * Math.Sin(th), p.Y);

        for (int i = 0; i < prof.Count; i++)
        {
            var a = prof[i]; var b = prof[(i + 1) % prof.Count];
            if (Math.Abs(a.X) < 1e-9 && Math.Abs(b.X) < 1e-9) continue; // ръб върху оста
            var n2 = new Vector(b.Y - a.Y, -(b.X - a.X));
            if (n2.Length < 1e-12) continue;
            n2.Normalize();
            for (int k = 0; k < seg; k++)
            {
                double t0 = full * k / seg, t1 = full * (k + 1) / seg;
                var n0 = new Vector3D(n2.X * Math.Cos(t0), n2.X * Math.Sin(t0), n2.Y);
                var n1 = new Vector3D(n2.X * Math.Cos(t1), n2.X * Math.Sin(t1), n2.Y);
                int i0 = mb.V(P(a, t0), n0), i1 = mb.V(P(b, t0), n0), i2 = mb.V(P(b, t1), n1), i3 = mb.V(P(a, t1), n1);
                mb.Tri(i0, i1, i2);
                mb.Tri(i0, i2, i3);
            }
        }
        if (ang < 359.999)
        {
            var tris = Triangulator.Triangulate(prof, null);
            var nS = new Vector3D(0, -1, 0);
            var nE = new Vector3D(-Math.Sin(full), Math.Cos(full), 0);
            foreach (var t in tris)
            {
                mb.FlatTri(P(t[0], 0), P(t[1], 0), P(t[2], 0), nS);
                mb.FlatTri(P(t[0], full), P(t[1], full), P(t[2], full), nE);
            }
        }
    }
}

/// <summary>Тяло, получено от сливане на други тела: пази готовата триъгълна мрежа.</summary>
public class MeshSolid : Solid3D
{
    // Компактно съхранение (base64), за да не раздуват файла и стъпките за отмяна:
    /// <summary>Уникални върхове: float32 × 6 (x, y, z, nx, ny, nz), base64.</summary>
    [Browsable(false)] public string Vertices { get; set; } = "";
    /// <summary>Индекси на триъгълниците: int32 × 3, base64.</summary>
    [Browsable(false)] public string Indices { get; set; } = "";

    /// <summary>0.56: откъде е мрежата — „STL“ за внесено тяло; празно = слято (CSG).</summary>
    [Browsable(false)] public string Source { get; set; } = "";
    public const string StlSource = "STL";

    /// <summary>0.67: телата, от които е слято/извадено (копия в собствените координати на това тяло) — за точния STEP.
    /// null — старо слято тяло или внесено от STL.</summary>
    [Browsable(false)] public List<Solid3D>? Operands { get; set; }
    /// <summary>0.67: операцията между Operands.</summary>
    [Browsable(false)] public Csg.Op Op { get; set; }

    public override string Kind() => Source == StlSource ? "Внесено тяло (STL)" : "Слято тяло";
    public override string GeometryKey()
        => $"mesh|{Vertices.Length}|{Indices.Length}|{Vertices.GetHashCode()}|{Indices.GetHashCode()}|{Vertices[..Math.Min(64, Vertices.Length)]}";

    [JsonIgnore, Browsable(false)]
    public int TriangleCount => Indices.Length == 0 ? 0 : Convert.FromBase64String(Indices).Length / 12;

    protected override void Build(MeshBuilder mb)
    {
        if (Vertices.Length == 0 || Indices.Length == 0) return;
        var vb = Convert.FromBase64String(Vertices);
        var ib = Convert.FromBase64String(Indices);
        var vf = new float[vb.Length / 4];
        var ix = new int[ib.Length / 4];
        Buffer.BlockCopy(vb, 0, vf, 0, vf.Length * 4);
        Buffer.BlockCopy(ib, 0, ix, 0, ix.Length * 4);
        int nv = vf.Length / 6;
        Point3D P(int k) => new(vf[k * 6], vf[k * 6 + 1], vf[k * 6 + 2]);
        for (int i = 0; i + 2 < ix.Length; i += 3)
        {
            int ia = ix[i], ib2 = ix[i + 1], ic = ix[i + 2];
            if ((uint)ia >= nv || (uint)ib2 >= nv || (uint)ic >= nv) continue;
            Point3D a = P(ia), b = P(ib2), c = P(ic);
            var face = Vector3D.CrossProduct(b - a, c - a);
            if (face.LengthSquared < 1e-18) continue;
            face.Normalize();
            Vector3D N(int k)
            {
                var n = new Vector3D(vf[k * 6 + 3], vf[k * 6 + 4], vf[k * 6 + 5]);
                return n.LengthSquared < 1e-12 ? face : n;
            }
            mb.Tri(mb.V(a, N(ia)), mb.V(b, N(ib2)), mb.V(c, N(ic)));
        }
    }

    /// <summary>Мрежа от изпъкнали многоъгълници (резултат от CSG), преместена така,
    /// че минималният ъгъл е в началото, а позицията е в X/Y/Z.</summary>
    public static MeshSolid FromPolygons(List<Csg.Poly> polys)
    {
        double mx = double.MaxValue, my = double.MaxValue, mz = double.MaxValue;
        foreach (var p in polys)
            foreach (var v in p.V) { mx = Math.Min(mx, v.P.X); my = Math.Min(my, v.P.Y); mz = Math.Min(mz, v.P.Z); }
        if (polys.Count == 0) mx = my = mz = 0;
        mx = Math.Round(mx, 4); my = Math.Round(my, 4); mz = Math.Round(mz, 4);

        var verts = new List<float>();
        var idx = new List<int>();
        var lookup = new Dictionary<(float, float, float, float, float, float), int>();
        int Add(Csg.Vtx v)
        {
            var n = v.N;
            if (n.LengthSquared > 1e-18) n.Normalize();
            var key = ((float)(v.P.X - mx), (float)(v.P.Y - my), (float)(v.P.Z - mz),
                       (float)Math.Round(n.X, 3), (float)Math.Round(n.Y, 3), (float)Math.Round(n.Z, 3));
            if (lookup.TryGetValue(key, out int id)) return id;
            id = verts.Count / 6;
            verts.AddRange(new[] { key.Item1, key.Item2, key.Item3, key.Item4, key.Item5, key.Item6 });
            lookup[key] = id;
            return id;
        }
        foreach (var p in polys)
            for (int i = 1; i + 1 < p.V.Count; i++)
            {
                idx.Add(Add(p.V[0])); idx.Add(Add(p.V[i])); idx.Add(Add(p.V[i + 1]));
            }

        var vb = new byte[verts.Count * 4];
        Buffer.BlockCopy(verts.ToArray(), 0, vb, 0, vb.Length);
        var ib = new byte[idx.Count * 4];
        Buffer.BlockCopy(idx.ToArray(), 0, ib, 0, ib.Length);
        return new MeshSolid { X = mx, Y = my, Z = mz, Vertices = Convert.ToBase64String(vb), Indices = Convert.ToBase64String(ib) };
    }
}

/// <summary>
/// Кеш на мрежите по геометричен ключ (LRU): избор, местене, отмяна и повторно
/// изрисуване не изграждат наново мрежата на непроменените тела. Безопасен за нишки.
/// </summary>
public static class MeshCache
{
    const int Capacity = 512;
    static readonly object gate = new();
    static readonly Dictionary<string, LinkedListNode<(string Key, Mesh Mesh)>> map = new();
    static readonly LinkedList<(string Key, Mesh Mesh)> lru = new();

    /// <summary>Брой изграждания (за тестовете на бързината).</summary>
    public static int Misses { get; private set; }

    public static Mesh Get(string key, Func<Mesh> build)
    {
        lock (gate)
        {
            if (map.TryGetValue(key, out var node))
            {
                lru.Remove(node);
                lru.AddFirst(node);
                return node.Value.Mesh;
            }
        }
        var mesh = build();
        lock (gate)
        {
            Misses++;
            if (map.TryGetValue(key, out var node)) return node.Value.Mesh;
            map[key] = lru.AddFirst((key, mesh));
            while (map.Count > Capacity)
            {
                map.Remove(lru.Last!.Value.Key);
                lru.RemoveLast();
            }
        }
        return mesh;
    }

    public static void Clear() { lock (gate) { map.Clear(); lru.Clear(); } }
}

/// <summary>Триъгълна мрежа (без WPF): върхове, нормали и индекси по три.</summary>
public sealed class Mesh
{
    public List<Point3D> Positions { get; } = new();
    public List<Vector3D> Normals { get; } = new();
    public List<int> TriangleIndices { get; } = new();
    public int TriangleCount => TriangleIndices.Count / 3;
}

/// <summary>Завъртане около оста Z (градуси, обратно на часовника) и преместване.</summary>
/// <summary>Положението на тяло: завъртане около X, Y, Z (градуси), после преместване.</summary>
public readonly struct Placement3D
{
    public readonly double RotX, RotY, RotZ;
    public readonly Vector3D Offset;
    public readonly Frame3D Frame;

    public Placement3D(double rotZ, Vector3D offset) : this(0, 0, rotZ, offset) { }

    public Placement3D(double rotX, double rotY, double rotZ, Vector3D offset)
    {
        RotX = rotX; RotY = rotY; RotZ = rotZ; Offset = offset;
        Frame = Frame3D.FromEuler(offset.X, offset.Y, offset.Z, rotX, rotY, rotZ);
    }

    public bool Tilted => Math.Abs(RotX) > 1e-12 || Math.Abs(RotY) > 1e-12;
    public Point3D Transform(Point3D p) => Frame.Transform(p);
    /// <summary>Посока (нормала): само завъртане.</summary>
    public Vector3D Transform(Vector3D v) => Frame.Rotate(v);
    public string Key() => string.Join(",", new[] { RotX, RotY, RotZ, Offset.X, Offset.Y, Offset.Z }.Select(v => v.ToString("R", Geo.Inv)));
}

public class MeshBuilder
{
    readonly List<Point3D> P = new();
    readonly List<Vector3D> N = new();
    readonly List<int> I = new();

    public int V(Point3D p, Vector3D n) { P.Add(p); N.Add(n); return P.Count - 1; }

    /// <summary>Добавя триъгълник, като сам обръща реда спрямо нормалите (лицето навън).</summary>
    public void Tri(int a, int b, int c)
    {
        var g = Vector3D.CrossProduct(P[b] - P[a], P[c] - P[a]);
        if (g.LengthSquared < 1e-18) return;
        var avg = N[a] + N[b] + N[c];
        if (Vector3D.DotProduct(g, avg) < 0) { I.Add(a); I.Add(c); I.Add(b); }
        else { I.Add(a); I.Add(b); I.Add(c); }
    }

    public void FlatTri(Point3D a, Point3D b, Point3D c, Vector3D n) => Tri(V(a, n), V(b, n), V(c, n));

    public void Quad(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D n)
    {
        int i0 = V(a, n), i1 = V(b, n), i2 = V(c, n), i3 = V(d, n);
        Tri(i0, i1, i2);
        Tri(i0, i2, i3);
    }

    public void Box(Point3D mn, Point3D mx)
    {
        Point3D p(double x, double y, double z) => new(x, y, z);
        double x0 = mn.X, y0 = mn.Y, z0 = mn.Z, x1 = mx.X, y1 = mx.Y, z1 = mx.Z;
        Quad(p(x0, y0, z0), p(x1, y0, z0), p(x1, y0, z1), p(x0, y0, z1), new(0, -1, 0));
        Quad(p(x0, y1, z0), p(x1, y1, z0), p(x1, y1, z1), p(x0, y1, z1), new(0, 1, 0));
        Quad(p(x0, y0, z0), p(x0, y1, z0), p(x0, y1, z1), p(x0, y0, z1), new(-1, 0, 0));
        Quad(p(x1, y0, z0), p(x1, y1, z0), p(x1, y1, z1), p(x1, y0, z1), new(1, 0, 0));
        Quad(p(x0, y0, z0), p(x1, y0, z0), p(x1, y1, z0), p(x0, y1, z0), new(0, 0, -1));
        Quad(p(x0, y0, z1), p(x1, y0, z1), p(x1, y1, z1), p(x0, y1, z1), new(0, 0, 1));
    }

    public void Frustum(double r1, double r2, double h, int seg)
    {
        double slope = (r1 - r2) / h;
        for (int i = 0; i < seg; i++)
        {
            double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
            var n0 = new Vector3D(Math.Cos(a0), Math.Sin(a0), slope); n0.Normalize();
            var n1 = new Vector3D(Math.Cos(a1), Math.Sin(a1), slope); n1.Normalize();
            var b0 = new Point3D(r1 * Math.Cos(a0), r1 * Math.Sin(a0), 0);
            var b1 = new Point3D(r1 * Math.Cos(a1), r1 * Math.Sin(a1), 0);
            var t0 = new Point3D(r2 * Math.Cos(a0), r2 * Math.Sin(a0), h);
            var t1 = new Point3D(r2 * Math.Cos(a1), r2 * Math.Sin(a1), h);
            int i0 = V(b0, n0), i1 = V(b1, n1), i2 = V(t1, n1), i3 = V(t0, n0);
            Tri(i0, i1, i2);
            Tri(i0, i2, i3);
            if (r1 > 0) FlatTri(new Point3D(0, 0, 0), b0, b1, new Vector3D(0, 0, -1));
            if (r2 > 0) FlatTri(new Point3D(0, 0, h), t0, t1, new Vector3D(0, 0, 1));
        }
    }

    public void Sphere(double r, int lat, int lon)
    {
        int Vt(int i, int j)
        {
            double th = Math.PI * i / lat, ph = 2 * Math.PI * j / lon;
            var n = new Vector3D(Math.Sin(th) * Math.Cos(ph), Math.Sin(th) * Math.Sin(ph), Math.Cos(th));
            return V(new Point3D(n.X * r, n.Y * r, n.Z * r), n);
        }
        var idx = new int[lat + 1, lon + 1];
        for (int i = 0; i <= lat; i++)
            for (int j = 0; j <= lon; j++) idx[i, j] = Vt(i, j);
        for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                Tri(idx[i, j], idx[i + 1, j], idx[i + 1, j + 1]);
                Tri(idx[i, j], idx[i + 1, j + 1], idx[i, j + 1]);
            }
    }

    public Mesh ToMesh()
    {
        var m = new Mesh();
        m.Positions.AddRange(P);
        m.Normals.AddRange(N);
        m.TriangleIndices.AddRange(I);
        return m;
    }
}

/// <summary>Триангулация на многоъгълник с отвори (ear clipping + мостове към отворите).</summary>
public static class Triangulator
{
    const double Eps = 1e-10;

    public static List<Point[]> Triangulate(List<Point> outer, List<List<Point>>? holes)
    {
        var poly = Clean(outer);
        if (poly.Count < 3) return new();
        if (Geo.SignedArea(poly) < 0) poly.Reverse();
        if (holes != null)
        {
            var hs = holes.Select(Clean).Where(h => h.Count >= 3).Select(h =>
            {
                if (Geo.SignedArea(h) > 0) h.Reverse();
                return h;
            }).OrderByDescending(h => h.Max(p => p.X)).ToList();
            var maxX = hs.Select(h => h.Max(p => p.X)).ToArray();
            for (int i = 0; i < hs.Count; i++)
            {
                // мостът е изцяло вдясно от най-десния връх на отвора: пресичат го само следващите отвори,
                // които стигат до същото X (подредени са по най-десен връх)
                int j = i + 1;
                while (j < hs.Count && maxX[j] >= maxX[i] - 1e-9) j++;
                poly = Bridge(poly, hs[i], hs.GetRange(i + 1, j - i - 1));
            }
        }
        return EarClip(poly);
    }

    static List<Point> Clean(List<Point> src)
    {
        var l = new List<Point>();
        foreach (var p in src)
            if (l.Count == 0 || Geo.Dist(l[^1], p) > 1e-9) l.Add(p);
        if (l.Count > 1 && Geo.Dist(l[0], l[^1]) <= 1e-9) l.RemoveAt(l.Count - 1);
        return l;
    }

    static double Cross(Point a, Point b, Point c) => (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);

    static bool InTri(Point p, Point a, Point b, Point c)
    {
        double d1 = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
        double d2 = (c.X - b.X) * (p.Y - b.Y) - (c.Y - b.Y) * (p.X - b.X);
        double d3 = (a.X - c.X) * (p.Y - c.Y) - (a.Y - c.Y) * (p.X - c.X);
        bool neg = d1 < -Eps || d2 < -Eps || d3 < -Eps;
        bool pos = d1 > Eps || d2 > Eps || d3 > Eps;
        return !(neg && pos);
    }

    static bool Same(Point a, Point b) => Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9;

    static double Cr(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;

    static bool SegCross(Point p1, Point p2, Point q1, Point q2)
    {
        double d1 = Cr(p2 - p1, q1 - p1), d2 = Cr(p2 - p1, q2 - p1);
        double d3 = Cr(q2 - q1, p1 - q1), d4 = Cr(q2 - q1, p2 - q1);
        if (((d1 > Eps && d2 < -Eps) || (d1 < -Eps && d2 > Eps)) &&
            ((d3 > Eps && d4 < -Eps) || (d3 < -Eps && d4 > Eps))) return true;
        // колинеарно припокриване
        bool On(Point a, Point b, Point c, double d) => Math.Abs(d) <= Eps &&
            Math.Min(a.X, b.X) - Eps <= c.X && c.X <= Math.Max(a.X, b.X) + Eps &&
            Math.Min(a.Y, b.Y) - Eps <= c.Y && c.Y <= Math.Max(a.Y, b.Y) + Eps;
        return On(p1, p2, q1, d1) && !Same(q1, p1) && !Same(q1, p2)
            || On(p1, p2, q2, d2) && !Same(q2, p1) && !Same(q2, p2);
    }

    /// <summary>Посоката P→M е ли във вътрешния ъгъл на върха P (CCW контур)?</summary>
    static bool LocallyInside(Point A, Point P, Point B, Point M)
    {
        var d = M - P;
        bool convex = Cr(P - A, B - P) >= 0;
        double c1 = Cr(B - P, d), c2 = Cr(d, A - P);
        return convex ? c1 > Eps && c2 > Eps : c1 > Eps || c2 > Eps;
    }

    const int BridgeTries = 48;

    /// <summary>Пресича ли отсечката M–P ребро на контура (с бърз отсев по кутия)?</summary>
    static bool Blocks(Point M, Point P, List<Point> loop)
    {
        double x0 = Math.Min(M.X, P.X) - Eps, x1 = Math.Max(M.X, P.X) + Eps;
        double y0 = Math.Min(M.Y, P.Y) - Eps, y1 = Math.Max(M.Y, P.Y) + Eps;
        int c = loop.Count;
        for (int k = 0; k < c; k++)
        {
            Point a = loop[k], b = loop[(k + 1) % c];
            if (Math.Max(a.X, b.X) < x0 || Math.Min(a.X, b.X) > x1 || Math.Max(a.Y, b.Y) < y0 || Math.Min(a.Y, b.Y) > y1) continue;
            if (SegCross(M, P, a, b)) return true;
        }
        return false;
    }

    static List<Point> Bridge(List<Point> poly, List<Point> hole, List<List<Point>> pending)
    {
        int mi = 0;
        for (int i = 1; i < hole.Count; i++) if (hole[i].X > hole[mi].X) mi = i;
        var M = hole[mi];
        int n = poly.Count;
        // първи кандидат: по-десният край на ребото, което лъч от M надясно удря най-напред
        int ray = -1;
        double bx = double.MaxValue;
        for (int k = 0; k < n; k++)
        {
            Point a = poly[k], b = poly[(k + 1) % n];
            if ((a.Y > M.Y) == (b.Y > M.Y)) continue;
            double x = a.X + (M.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
            if (x < M.X - Eps || x >= bx) continue;
            bx = x;
            ray = a.X >= b.X ? k : (k + 1) % n;
        }
        // после най-близките върхове; ограничено, за да не става квадратично при застъпени контури
        var order = new List<int>(BridgeTries + 1);
        if (ray >= 0) order.Add(ray);
        order.AddRange(Enumerable.Range(0, n).Where(j => j != ray && poly[j].X >= M.X - Eps)
            .OrderBy(j => (poly[j] - M).LengthSquared).Take(BridgeTries));
        int pi = -1;
        foreach (int j in order)
        {
            var P = poly[j];
            if (!LocallyInside(poly[(j - 1 + n) % n], P, poly[(j + 1) % n], M)) continue;
            if (Blocks(M, P, poly) || Blocks(M, P, hole) || pending.Any(h => Blocks(M, P, h))) continue;
            pi = j;
            break;
        }
        if (pi < 0) return poly; // не е намерен мост (отворът е извън контура)

        var res = new List<Point>(n + hole.Count + 2);
        for (int i = 0; i <= pi; i++) res.Add(poly[i]);
        for (int k = 0; k <= hole.Count; k++) res.Add(hole[(mi + k) % hole.Count]);
        res.Add(poly[pi]);
        for (int i = pi + 1; i < n; i++) res.Add(poly[i]);
        return res;
    }

    /// <summary>
    /// Изрязване на уши по свързан списък: след всяко ухо продължава от съседа (не от началото), а проверката
    /// „има ли връх в ухото“ гледа само върховете в клетките на решетка около него. Така плоча с хиляди
    /// отвори (десетки хиляди върха) се триангулира за части от секундата, а не за часове.
    /// </summary>
    static List<Point[]> EarClip(List<Point> pts)
    {
        int n = pts.Count;
        var res = new List<Point[]>(Math.Max(0, n - 2));
        if (n < 3) return res;
        var prev = new int[n]; var next = new int[n]; var alive = new bool[n];
        for (int i = 0; i < n; i++) { prev[i] = (i - 1 + n) % n; next[i] = (i + 1) % n; alive[i] = true; }

        // решетка: ~2 върха на клетка
        double minX = pts.Min(p => p.X), minY = pts.Min(p => p.Y);
        double w = Math.Max(pts.Max(p => p.X) - minX, 1e-9), h = Math.Max(pts.Max(p => p.Y) - minY, 1e-9);
        int side = Math.Clamp((int)Math.Sqrt(n / 2.0), 1, 1024);
        double cs = Math.Max(w, h) / side;
        int gx = Math.Max(1, (int)(w / cs) + 1), gy = Math.Max(1, (int)(h / cs) + 1);
        var cells = new List<int>?[gx * gy];
        int Cx(double x) => Math.Clamp((int)((x - minX) / cs), 0, gx - 1);
        int Cy(double y) => Math.Clamp((int)((y - minY) / cs), 0, gy - 1);
        for (int i = 0; i < n; i++)
            (cells[Cy(pts[i].Y) * gx + Cx(pts[i].X)] ??= new List<int>()).Add(i);

        bool IsEar(int ip, int ic, int inx)
        {
            Point a = pts[ip], b = pts[ic], c = pts[inx];
            if (Cross(a, b, c) <= Eps) return false;
            int x0 = Cx(Math.Min(a.X, Math.Min(b.X, c.X)) - 1e-9), x1 = Cx(Math.Max(a.X, Math.Max(b.X, c.X)) + 1e-9);
            int y0 = Cy(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 1e-9), y1 = Cy(Math.Max(a.Y, Math.Max(b.Y, c.Y)) + 1e-9);
            for (int cy = y0; cy <= y1; cy++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    var cell = cells[cy * gx + cx];
                    if (cell == null) continue;
                    foreach (int j in cell)
                    {
                        if (!alive[j] || j == ip || j == ic || j == inx) continue;
                        var p = pts[j];
                        if (Same(p, a) || Same(p, b) || Same(p, c)) continue;
                        if (InTri(p, a, b, c)) return false;
                    }
                }
            return true;
        }

        void Unlink(int i)
        {
            alive[i] = false;
            next[prev[i]] = next[i];
            prev[next[i]] = prev[i];
        }

        int left = n, ear = 0, miss = 0;
        while (left > 3)
        {
            int ip = prev[ear], inx = next[ear];
            if (IsEar(ip, ear, inx))
            {
                res.Add(new[] { pts[ip], pts[ear], pts[inx] });
                Unlink(ear); left--;
                ear = inx; miss = 0;
                continue;
            }
            ear = inx;
            if (++miss < left) continue;

            // цял кръг без ухо (изроден контур): махаме колинеарен връх, иначе текущия
            int rm = ear;
            for (int k = 0, i = ear; k < left; k++, i = next[i])
                if (Math.Abs(Cross(pts[prev[i]], pts[i], pts[next[i]])) <= Eps) { rm = i; break; }
            ear = next[rm];
            Unlink(rm); left--;
            miss = 0;
        }
        if (left == 3) res.Add(new[] { pts[prev[ear]], pts[ear], pts[next[ear]] });
        return res;
    }
}
