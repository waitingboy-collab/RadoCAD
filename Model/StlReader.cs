using System.Globalization;
using System.IO;
using System.Text;

namespace RadoCAD.Model;

/// <summary>
/// 0.56: внос на STL (ASCII и binary) като <see cref="MeshSolid"/>. Без WPF — върви и в тестовете под net8.0.
/// Еднаквите върхове се сливат (до 1e-4 мм), нормалите от файла не се ползват (често са грешни или 0):
/// върховете се записват с нормала 0, а <see cref="MeshSolid"/> тогава смята нормалата от всеки триъгълник
/// (плоско осветяване — ръбовете на мрежата остават остри).
/// </summary>
public static class StlReader
{
    /// <summary>Над толкова триъгълника файлът се отказва (паметта и изгледът не биха издържали).</summary>
    public const int MaxTriangles = 2_000_000;
    /// <summary>Стъпка за сливане на върховете, мм.</summary>
    const double MergeTol = 1e-4;

    public static MeshSolid Read(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs);
    }

    public static MeshSolid Read(Stream s)
    {
        byte[] bytes;
        if (s is MemoryStream ms0 && ms0.Position == 0) bytes = ms0.ToArray();
        else
        {
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            bytes = ms.ToArray();
        }
        return Read(bytes);
    }

    public static MeshSolid Read(byte[] bytes)
    {
        if (bytes.Length == 0) throw new InvalidDataException("STL файлът е празен.");
        var acc = new Accumulator();
        if (IsBinary(bytes)) ReadBinary(bytes, acc);
        else if (StartsWithSolid(bytes)) ReadAscii(bytes, acc);
        else if (bytes.Length >= 84) ReadBinary(bytes, acc);   // binary без „solid“, но с грешен размер → ясна грешка оттам
        else throw new InvalidDataException("Файлът не прилича на STL (твърде къс и не започва със „solid“).");
        return acc.ToMesh();
    }

    /// <summary>Binary е, когато 84 + 50·N съвпада точно с дължината (N е uint32 на отместване 80).
    /// Проверява се преди „solid“, защото и някои binary файлове започват така.</summary>
    public static bool IsBinary(byte[] b)
    {
        if (b.Length < 84) return false;
        long n = BitConverter.ToUInt32(b, 80);
        return 84 + 50 * n == b.Length;
    }

    static bool StartsWithSolid(byte[] b)
    {
        int i = 0;
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) i = 3;
        while (i < b.Length && (b[i] == ' ' || b[i] == '\t' || b[i] == '\r' || b[i] == '\n')) i++;
        if (i + 5 > b.Length) return false;
        return Encoding.ASCII.GetString(b, i, 5).Equals("solid", StringComparison.OrdinalIgnoreCase);
    }

    static void ReadBinary(byte[] b, Accumulator acc)
    {
        long n = BitConverter.ToUInt32(b, 80);
        if (n > MaxTriangles) throw TooMany(n);
        if (n == 0) throw new InvalidDataException("STL файлът няма нито един триъгълник.");
        if (84 + 50 * n > b.Length)
            throw new InvalidDataException($"STL файлът е отрязан или повреден: обявени са {n} триъгълника, а данните стигат за {(b.Length - 84) / 50}.");
        for (long t = 0; t < n; t++)
        {
            int o = (int)(84 + 50 * t) + 12;   // 12 байта нормала — не се ползва
            acc.Tri(F(b, o), F(b, o + 4), F(b, o + 8),
                    F(b, o + 12), F(b, o + 16), F(b, o + 20),
                    F(b, o + 24), F(b, o + 28), F(b, o + 32));
        }
    }

    static double F(byte[] b, int o)
    {
        float f = BitConverter.ToSingle(b, o);
        if (!float.IsFinite(f)) throw new InvalidDataException("STL файлът е повреден: съдържа невалидно число (NaN/∞).");
        return f;
    }

    static void ReadAscii(byte[] b, Accumulator acc)
    {
        string text = Encoding.UTF8.GetString(b);
        var c = new double[9];
        int k = 0, line = 1, pos = 0;
        long tris = 0;
        string? Next()
        {
            while (pos < text.Length && char.IsWhiteSpace(text[pos])) { if (text[pos] == '\n') line++; pos++; }
            if (pos >= text.Length) return null;
            int st = pos;
            while (pos < text.Length && !char.IsWhiteSpace(text[pos])) pos++;
            return text.Substring(st, pos - st);
        }
        string? tok;
        while ((tok = Next()) != null)
        {
            if (!tok.Equals("vertex", StringComparison.OrdinalIgnoreCase)) continue;
            for (int j = 0; j < 3; j++)
            {
                string? v = Next();
                if (v == null) throw new InvalidDataException($"STL файлът е отрязан: върхът на ред {line} е непълен.");
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || !double.IsFinite(d))
                    throw new InvalidDataException($"STL файлът е повреден: „{Short(v)}“ на ред {line} не е число.");
                c[k++] = d;
            }
            if (k == 9)
            {
                if (++tris > MaxTriangles) throw TooMany(tris);
                acc.Tri(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8]);
                k = 0;
            }
        }
        if (k != 0) throw new InvalidDataException("STL файлът е отрязан: последният триъгълник е непълен.");
        if (tris == 0) throw new InvalidDataException("STL файлът няма нито един триъгълник.");
    }

    static string Short(string s) => s.Length <= 20 ? s : s[..20] + "…";

    static Exception TooMany(long n) => new InvalidDataException(
        $"STL файлът е твърде голям: {n:N0} триъгълника (най-много {MaxTriangles:N0}). Опростете мрежата в програмата, от която идва.");

    /// <summary>Сбира триъгълниците, слива върховете и изхвърля изродените.</summary>
    sealed class Accumulator
    {
        readonly Dictionary<(long, long, long), int> lookup = new();
        readonly List<double> pts = new();
        readonly List<int> idx = new();

        int V(double x, double y, double z)
        {
            var key = ((long)Math.Round(x / MergeTol), (long)Math.Round(y / MergeTol), (long)Math.Round(z / MergeTol));
            if (lookup.TryGetValue(key, out int id)) return id;
            id = pts.Count / 3;
            pts.Add(x); pts.Add(y); pts.Add(z);
            lookup[key] = id;
            return id;
        }

        public void Tri(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz)
        {
            int a = V(ax, ay, az), b = V(bx, by, bz), c = V(cx, cy, cz);
            if (a == b || b == c || a == c) return;
            // лице ≈ 0 (точките на една права) → пропуска се
            double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            if (Math.Sqrt(nx * nx + ny * ny + nz * nz) * 0.5 < 1e-10) return;
            idx.Add(a); idx.Add(b); idx.Add(c);
        }

        public MeshSolid ToMesh()
        {
            if (idx.Count == 0) throw new InvalidDataException("STL файлът няма нито един триъгълник с ненулево лице.");
            // само използваните върхове (изродените триъгълници може да са оставили „сираци“)
            var remap = new int[pts.Count / 3];
            Array.Fill(remap, -1);
            var used = new List<int>();
            foreach (int i in idx) if (remap[i] < 0) { remap[i] = used.Count; used.Add(i); }
            double mx = double.MaxValue, my = double.MaxValue, mz = double.MaxValue;
            foreach (int i in used) { mx = Math.Min(mx, pts[i * 3]); my = Math.Min(my, pts[i * 3 + 1]); mz = Math.Min(mz, pts[i * 3 + 2]); }
            mx = Math.Round(mx, 4); my = Math.Round(my, 4); mz = Math.Round(mz, 4);
            var vf = new float[used.Count * 6];   // нормала 0 → MeshSolid ползва нормалата на триъгълника
            for (int j = 0; j < used.Count; j++)
            {
                int i = used[j];
                vf[j * 6] = (float)(pts[i * 3] - mx);
                vf[j * 6 + 1] = (float)(pts[i * 3 + 1] - my);
                vf[j * 6 + 2] = (float)(pts[i * 3 + 2] - mz);
            }
            var ix = new int[idx.Count];
            for (int j = 0; j < idx.Count; j++) ix[j] = remap[idx[j]];
            var vb = new byte[vf.Length * 4];
            Buffer.BlockCopy(vf, 0, vb, 0, vb.Length);
            var ib = new byte[ix.Length * 4];
            Buffer.BlockCopy(ix, 0, ib, 0, ib.Length);
            return new MeshSolid
            {
                X = mx, Y = my, Z = mz, Source = MeshSolid.StlSource,
                Vertices = Convert.ToBase64String(vb), Indices = Convert.ToBase64String(ib),
            };
        }
    }

    /// <summary>Брой уникални върхове на мрежата.</summary>
    public static int VertexCount(MeshSolid m) => m.Vertices.Length == 0 ? 0 : Convert.FromBase64String(m.Vertices).Length / 24;

    /// <summary>Габарит на мрежата (в собствените ѝ координати), мм.</summary>
    public static (double X, double Y, double Z) Size(MeshSolid m)
    {
        var vf = Floats(m);
        if (vf.Length < 6) return (0, 0, 0);
        double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
        for (int i = 0; i + 5 < vf.Length; i += 6)
        {
            x0 = Math.Min(x0, vf[i]); x1 = Math.Max(x1, vf[i]);
            y0 = Math.Min(y0, vf[i + 1]); y1 = Math.Max(y1, vf[i + 1]);
            z0 = Math.Min(z0, vf[i + 2]); z1 = Math.Max(z1, vf[i + 2]);
        }
        return (x1 - x0, y1 - y0, z1 - z0);
    }

    /// <summary>Мерните единици са подозрителни (приемаме мм): най-големият размер е под 1 мм или над 10 000 мм.</summary>
    public static bool UnitsSuspicious(MeshSolid m)
    {
        var (x, y, z) = Size(m);
        double big = Math.Max(x, Math.Max(y, z));
        return big < 1 || big > 10_000;
    }

    /// <summary>Мащабира мрежата (напр. ×25,4 за инчове, ×1000 за метри) спрямо началото ѝ; отместването X/Y/Z също.</summary>
    public static void Scale(MeshSolid m, double k)
    {
        var vf = Floats(m);
        for (int i = 0; i + 2 < vf.Length; i += 6) { vf[i] *= (float)k; vf[i + 1] *= (float)k; vf[i + 2] *= (float)k; }
        var vb = new byte[vf.Length * 4];
        Buffer.BlockCopy(vf, 0, vb, 0, vb.Length);
        m.Vertices = Convert.ToBase64String(vb);
        m.X *= k; m.Y *= k; m.Z *= k;
    }

    static float[] Floats(MeshSolid m)
    {
        if (m.Vertices.Length == 0) return Array.Empty<float>();
        var vb = Convert.FromBase64String(m.Vertices);
        var vf = new float[vb.Length / 4];
        Buffer.BlockCopy(vb, 0, vf, 0, vf.Length * 4);
        return vf;
    }
}
