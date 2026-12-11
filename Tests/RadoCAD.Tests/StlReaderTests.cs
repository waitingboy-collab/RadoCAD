using System.Globalization;
using System.Text;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.56: внос на STL (ASCII + binary).</summary>
public class StlReaderTests
{
    // куб 10×10×10, 12 триъгълника (навън), с минимален ъгъл в (5, -3, 2)
    static List<double[]> Cube(double s = 10, double ox = 5, double oy = -3, double oz = 2)
    {
        double[] P(int x, int y, int z) => new[] { ox + x * s, oy + y * s, oz + z * s };
        var q = new (int[] a, int[] b, int[] c, int[] d)[]
        {
            (new[]{0,0,0}, new[]{0,1,0}, new[]{1,1,0}, new[]{1,0,0}), // дъно
            (new[]{0,0,1}, new[]{1,0,1}, new[]{1,1,1}, new[]{0,1,1}), // горе
            (new[]{0,0,0}, new[]{1,0,0}, new[]{1,0,1}, new[]{0,0,1}), // отпред
            (new[]{0,1,0}, new[]{0,1,1}, new[]{1,1,1}, new[]{1,1,0}), // отзад
            (new[]{0,0,0}, new[]{0,0,1}, new[]{0,1,1}, new[]{0,1,0}), // ляво
            (new[]{1,0,0}, new[]{1,1,0}, new[]{1,1,1}, new[]{1,0,1}), // дясно
        };
        var tris = new List<double[]>();
        foreach (var (a, b, c, d) in q)
        {
            double[] A = P(a[0], a[1], a[2]), B = P(b[0], b[1], b[2]), C = P(c[0], c[1], c[2]), D = P(d[0], d[1], d[2]);
            tris.Add(A.Concat(B).Concat(C).ToArray());
            tris.Add(A.Concat(C).Concat(D).ToArray());
        }
        return tris;
    }

    static string Ascii(List<double[]> tris, string name = "cube")
    {
        var sb = new StringBuilder($"solid {name}\n");
        foreach (var t in tris)
        {
            sb.Append("  facet normal 0 0 0\n    outer loop\n");
            for (int i = 0; i < 9; i += 3)
                sb.Append("      vertex ").Append(string.Join(" ", t.Skip(i).Take(3).Select(v => v.ToString("R", CultureInfo.InvariantCulture)))).Append('\n');
            sb.Append("    endloop\n  endfacet\n");
        }
        sb.Append($"endsolid {name}\n");
        return sb.ToString();
    }

    static byte[] Binary(List<double[]> tris, string header = "RadoCAD test")
    {
        using var ms = new MemoryStream();
        var h = new byte[80];
        Encoding.ASCII.GetBytes(header, 0, Math.Min(80, header.Length), h, 0);
        ms.Write(h);
        ms.Write(BitConverter.GetBytes((uint)tris.Count));
        foreach (var t in tris)
        {
            for (int i = 0; i < 3; i++) ms.Write(BitConverter.GetBytes(0f));   // нормала — нарочно 0
            foreach (var v in t) ms.Write(BitConverter.GetBytes((float)v));
            ms.Write(new byte[2]);
        }
        return ms.ToArray();
    }

    static MeshSolid ReadText(string s) => StlReader.Read(new MemoryStream(Encoding.ASCII.GetBytes(s)));

    static void AssertCube(MeshSolid m)
    {
        Assert.Equal(12, m.TriangleCount);
        Assert.Equal(8, StlReader.VertexCount(m));
        var (x, y, z) = StlReader.Size(m);
        Assert.Equal(10, x, 6); Assert.Equal(10, y, 6); Assert.Equal(10, z, 6);
        // минималният ъгъл е в началото, отместването — в X/Y/Z
        Assert.Equal(5, m.X, 6); Assert.Equal(-3, m.Y, 6); Assert.Equal(2, m.Z, 6);
        Assert.Equal(MeshSolid.StlSource, m.Source);
        Assert.Equal("Внесено тяло (STL)", m.Kind());
    }

    [Fact]
    public void AsciiCube()
    {
        var m = ReadText(Ascii(Cube()));
        AssertCube(m);
        var mesh = m.BuildMesh();
        Assert.Equal(36, mesh.TriangleIndices.Count);
    }

    [Fact]
    public void BinaryCube() => AssertCube(StlReader.Read(new MemoryStream(Binary(Cube()))));

    [Fact]
    public void BinaryStartingWithSolid()
    {
        var b = Binary(Cube(), "solid cube made by some exporter facet normal vertex");
        Assert.True(StlReader.IsBinary(b));
        AssertCube(StlReader.Read(new MemoryStream(b)));
        Assert.Equal(FileKind.Stl, FileSniffer.Detect(b, "cube.stl"));
    }

    [Fact]
    public void ReadFromPath()
    {
        string p = Path.Combine(Path.GetTempPath(), $"radocad-stl-{Guid.NewGuid():N}.stl");
        try
        {
            File.WriteAllBytes(p, Binary(Cube()));
            AssertCube(StlReader.Read(p));
        }
        finally { File.Delete(p); }
    }

    [Fact]
    public void RoundTripWithExporter()
    {
        var solids = new Solid3D[]
        {
            new BoxSolid { Width = 40, Depth = 25, Height = 12, X = 7, Y = 3, Z = 1 },
            new CylinderSolid { Radius = 8, Height = 30, X = 20, Y = 12, Z = 12, Segments = 48 },
        };
        string p = Path.Combine(Path.GetTempPath(), $"radocad-stl-{Guid.NewGuid():N}.stl");
        try
        {
            StlExporter.Export(solids, p);
            int facets = File.ReadAllLines(p).Count(l => l.TrimStart().StartsWith("facet normal"));
            var m = StlReader.Read(p);
            Assert.Equal(facets, m.TriangleCount);
            // габаритът в света: X 7…47, Y 3…28 (цилиндърът 4…20 е вътре), Z 1…42
            var (x, y, z) = StlReader.Size(m);
            Assert.Equal(40, x, 0.001); Assert.Equal(25, y, 0.001); Assert.Equal(41, z, 0.001);
            Assert.Equal(7, m.X, 0.001); Assert.Equal(3, m.Y, 0.001); Assert.Equal(1, m.Z, 0.001);
        }
        finally { File.Delete(p); }
    }

    [Fact]
    public void BulgarianCultureDoesNotBreakParsing()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("bg-BG");
            Assert.Equal(",", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);
            var m = ReadText(Ascii(Cube(2.5, 0.25, 1.5, -0.75)));
            var (x, y, z) = StlReader.Size(m);
            Assert.Equal(2.5, x, 6); Assert.Equal(2.5, y, 6); Assert.Equal(2.5, z, 6);
            Assert.Equal(0.25, m.X, 6); Assert.Equal(-0.75, m.Z, 6);
            // и с експорта при същата култура
            string p = Path.Combine(Path.GetTempPath(), $"radocad-stl-{Guid.NewGuid():N}.stl");
            try
            {
                StlExporter.Export(new Solid3D[] { new BoxSolid { Width = 12.5, Depth = 7.25, Height = 3.5 } }, p);
                var (bx, by, bz) = StlReader.Size(StlReader.Read(p));
                Assert.Equal(12.5, bx, 0.001); Assert.Equal(7.25, by, 0.001); Assert.Equal(3.5, bz, 0.001);
            }
            finally { File.Delete(p); }
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void EmptyFileThrows()
    {
        var ex = Assert.Throws<InvalidDataException>(() => StlReader.Read(new MemoryStream()));
        Assert.Contains("празен", ex.Message);
        Assert.Throws<InvalidDataException>(() => ReadText("solid empty\nendsolid empty\n"));
    }

    [Fact]
    public void TruncatedBinaryThrows()
    {
        var b = Binary(Cube());
        var cut = b.Take(b.Length - 30).ToArray();
        var ex = Assert.Throws<InvalidDataException>(() => StlReader.Read(new MemoryStream(cut)));
        Assert.Contains("отрязан", ex.Message);
        Assert.Throws<InvalidDataException>(() => StlReader.Read(new MemoryStream(b.Take(40).ToArray())));
    }

    [Fact]
    public void TruncatedAsciiThrows()
    {
        string s = Ascii(Cube());
        int at = s.IndexOf("vertex", s.Length / 2, StringComparison.Ordinal);
        var ex = Assert.Throws<InvalidDataException>(() => ReadText(s[..(at + 12)]));
        Assert.Contains("отрязан", ex.Message);
        var bad = Assert.Throws<InvalidDataException>(() => ReadText(s.Replace("vertex 5 ", "vertex abc ")));
        Assert.Contains("не е число", bad.Message);
    }

    [Fact]
    public void TooManyTrianglesThrows()
    {
        var b = new byte[84 + 50];
        BitConverter.GetBytes((uint)(StlReader.MaxTriangles + 1)).CopyTo(b, 80);
        var ex = Assert.Throws<InvalidDataException>(() => StlReader.Read(new MemoryStream(b)));
        Assert.Contains("твърде голям", ex.Message);
    }

    [Fact]
    public void DegenerateTrianglesAreSkipped()
    {
        var tris = Cube();
        tris.Add(new double[] { 0, 0, 0, 1, 1, 1, 2, 2, 2 });                 // на една права
        tris.Add(new double[] { 3, 3, 3, 3, 3, 3.00001, 4, 4, 4 });           // два върха се сливат
        var m = ReadText(Ascii(tris));
        Assert.Equal(12, m.TriangleCount);
        Assert.Equal(8, StlReader.VertexCount(m));   // върховете само от изродените не остават
    }

    [Fact]
    public void ScaleAndUnits()
    {
        var m = ReadText(Ascii(Cube(0.5, 0, 0, 0)));
        Assert.True(StlReader.UnitsSuspicious(m));
        StlReader.Scale(m, 25.4);
        var (x, _, _) = StlReader.Size(m);
        Assert.Equal(12.7, x, 4);
        Assert.False(StlReader.UnitsSuspicious(m));
        Assert.False(StlReader.UnitsSuspicious(ReadText(Ascii(Cube()))));
        Assert.True(StlReader.UnitsSuspicious(ReadText(Ascii(Cube(20000)))));
    }

    [Fact]
    public void SavedInRcadAndUndo()
    {
        var doc = new CadDocument();
        var m = ReadText(Ascii(Cube()));
        m.Name = "куб";
        var undo = new UndoStack();
        undo.Push(doc);
        doc.Solids.Add(m);
        var back = CadDocument.FromJson(doc.ToJson());
        var r = Assert.IsType<MeshSolid>(Assert.Single(back.Solids));
        Assert.Equal("куб", r.Name);
        Assert.Equal("Внесено тяло (STL)", r.Kind());
        Assert.Equal(12, r.TriangleCount);
        var prev = undo.Undo(doc);
        Assert.NotNull(prev);
        Assert.Empty(prev!.Solids);
    }

    [Fact]
    public void OpenOffersStlImport()
    {
        var r = FileSniffer.TryOpen(Encoding.ASCII.GetBytes(Ascii(Cube())), "куб.stl");
        Assert.False(r.Ok);
        Assert.True(r.OfferStlImport);
        Assert.False(r.OfferDxfImport);
        Assert.DoesNotContain("не го чете", r.Message);
        var b = FileSniffer.TryOpen(Binary(Cube()), "куб.stl");
        Assert.True(b.OfferStlImport);
    }

    [Fact]
    public void CsgMeshStaysMerged() => Assert.Equal("Слято тяло", new MeshSolid().Kind());
}
