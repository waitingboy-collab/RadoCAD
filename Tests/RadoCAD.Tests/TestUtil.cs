using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

static class T
{
    public static bool Near(Point a, Point b, double tol = 1e-6) => (a - b).Length < tol;
    public static bool Eq(double a, double b, double tol = 1e-6) => Math.Abs(a - b) < tol;

    public static void AssertNear(Point expected, Point actual, double tol = 1e-6)
        => Assert.True(Near(expected, actual, tol), $"очаквано ({expected.X}, {expected.Y}), получено ({actual.X}, {actual.Y})");

    public static void AssertEq(double expected, double actual, double tol = 1e-6)
        => Assert.True(Eq(expected, actual, tol), $"очаквано {expected}, получено {actual}");

    /// <summary>Обем на затворена мрежа (теорема на Гаус).</summary>
    public static double Volume(Solid3D s)
    {
        var mesh = s.BuildMesh();
        var tr = s.GetTransform();
        double v = 0;
        var idx = mesh.TriangleIndices;
        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            var a = (Vector3D)tr.Transform(mesh.Positions[idx[i]]);
            var b = (Vector3D)tr.Transform(mesh.Positions[idx[i + 1]]);
            var c = (Vector3D)tr.Transform(mesh.Positions[idx[i + 2]]);
            v += Vector3D.DotProduct(a, Vector3D.CrossProduct(b, c)) / 6;
        }
        return v;
    }

    /// <summary>Временна папка за файловете на един тест.</summary>
    public static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "radocad-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>Коренът на хранилището (папката с RadoCAD.csproj).</summary>
    public static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "RadoCAD.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("RadoCAD.csproj не е намерен");
    }
}
