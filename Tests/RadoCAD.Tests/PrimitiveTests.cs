using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RadoCAD.Tests;

/// <summary>
/// Point/Vector/Rect/Matrix/Point3D. На Windows тестовете вървят с истинския WPF, а на Linux —
/// със заместителите в Compat/; едни и същи очаквания пазят двете реализации еднакви.
/// </summary>
public class PrimitiveTests
{
    [Fact]
    public void Default_matrix_is_identity()
    {
        var m = default(Matrix);
        Assert.True(m.IsIdentity);
        T.AssertNear(new Point(3, 4), m.Transform(new Point(3, 4)));
    }

    [Fact]
    public void Matrix_operations_are_appended_like_wpf()
    {
        var m = Matrix.Identity;
        m.Translate(10, 0);
        m.Rotate(90);            // след преместването
        T.AssertNear(new Point(0, 11), m.Transform(new Point(1, 0)));
        m.Invert();
        T.AssertNear(new Point(1, 0), m.Transform(new Point(0, 11)));
        var s = Matrix.Identity;
        s.ScaleAt(2, 3, 1, 1);
        T.AssertNear(new Point(3, 4), s.Transform(new Point(2, 2)));
        var r = Matrix.Identity;
        r.RotateAt(180, 5, 5);
        T.AssertNear(new Point(10, 10), r.Transform(new Point(0, 0)));
        var v = r.Transform(new Vector(1, 0));   // векторът не се мести
        T.AssertEq(-1, v.X); T.AssertEq(0, v.Y);
    }

    [Fact]
    public void Vector_math()
    {
        var a = new Vector(3, 4);
        T.AssertEq(5, a.Length);
        T.AssertEq(11, a * new Vector(1, 2));                 // скаларно произведение
        T.AssertEq(2, Vector.CrossProduct(new Vector(1, 0), new Vector(0, 2)));
        T.AssertEq(90, Vector.AngleBetween(new Vector(1, 0), new Vector(0, 1)));
        T.AssertEq(-90, Vector.AngleBetween(new Vector(0, 1), new Vector(1, 0)));
        a.Normalize();
        T.AssertEq(0.6, a.X); T.AssertEq(0.8, a.Y);
        T.AssertNear(new Point(4, 6), new Point(1, 2) + new Vector(3, 4));
        Assert.Equal(new Vector(-2, -2), new Point(1, 2) - new Point(3, 4));
    }

    [Fact]
    public void Rect_behaves_like_wpf()
    {
        var r = new Rect(new Point(10, 20), new Point(0, 0));   // нормализира се
        T.AssertEq(0, r.Left); T.AssertEq(0, r.Top); T.AssertEq(10, r.Right); T.AssertEq(20, r.Bottom);
        Assert.True(Rect.Empty.IsEmpty);
        var u = Rect.Union(Rect.Empty, r);
        Assert.Equal(r, u);
        u.Union(new Point(-5, 30));
        T.AssertEq(15, u.Width); T.AssertEq(30, u.Height);
        Assert.True(r.Contains(new Point(10, 20)));
        Assert.True(r.IntersectsWith(new Rect(10, 20, 5, 5)));
        Assert.False(r.IntersectsWith(new Rect(11, 0, 5, 5)));
        var i = Rect.Intersect(r, new Rect(5, 5, 100, 100));
        Assert.Equal(new Rect(5, 5, 5, 15), i);
        Assert.True(Rect.Intersect(r, new Rect(50, 50, 1, 1)).IsEmpty);
        r.Inflate(1, 2);
        Assert.Equal(new Rect(-1, -2, 12, 24), r);
        Assert.Equal(new Point(-1, 22), r.BottomLeft);
    }

    [Fact]
    public void Vectors_3d()
    {
        var c = Vector3D.CrossProduct(new Vector3D(1, 0, 0), new Vector3D(0, 1, 0));
        Assert.Equal(new Vector3D(0, 0, 1), c);
        T.AssertEq(32, Vector3D.DotProduct(new Vector3D(1, 2, 3), new Vector3D(4, 5, 6)));
        var p = new Point3D(1, 2, 3) + new Vector3D(1, 1, 1);
        Assert.Equal(new Point3D(2, 3, 4), p);
        var n = new Vector3D(0, 3, 4); n.Normalize();
        T.AssertEq(1, n.Length);
    }
}
