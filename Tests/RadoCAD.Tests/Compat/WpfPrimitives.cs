// Минимални заместители на геометричните типове от WindowsBase / PresentationCore
// (Point, Vector, Size, Rect, Matrix, Point3D, Vector3D, Size3D, Rect3D).
// Компилират се САМО в тестовете за net8.0 (Linux/без WPF). Поведението следва WPF;
// същите тестове вървят и с истинския WPF (net8.0-windows), което проверява съответствието.
#if !WPF
using System.Globalization;

namespace System.Windows
{
    public struct Point : IEquatable<Point>
    {
        public Point(double x, double y) { X = x; Y = y; }
        public double X { get; set; }
        public double Y { get; set; }

        public void Offset(double dx, double dy) { X += dx; Y += dy; }
        public static Point operator +(Point p, Vector v) => new(p.X + v.X, p.Y + v.Y);
        public static Point operator -(Point p, Vector v) => new(p.X - v.X, p.Y - v.Y);
        public static Vector operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
        public static Point operator *(Point p, Media.Matrix m) => m.Transform(p);
        public static explicit operator Vector(Point p) => new(p.X, p.Y);
        public static bool operator ==(Point a, Point b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(Point a, Point b) => !(a == b);
        public static Point Add(Point p, Vector v) => p + v;
        public static Point Subtract(Point p, Vector v) => p - v;
        public static Vector Subtract(Point a, Point b) => a - b;
        public bool Equals(Point o) => this == o;
        public override bool Equals(object? o) => o is Point p && this == p;
        public override int GetHashCode() => HashCode.Combine(X, Y);
        public override string ToString() => string.Create(CultureInfo.CurrentCulture, $"{X};{Y}");
    }

    public struct Vector : IEquatable<Vector>
    {
        public Vector(double x, double y) { X = x; Y = y; }
        public double X { get; set; }
        public double Y { get; set; }
        public readonly double Length => Math.Sqrt(X * X + Y * Y);
        public readonly double LengthSquared => X * X + Y * Y;

        public void Normalize()
        {
            // като WPF: първо дели на най-голямата компонента (без препълване)
            this /= Math.Max(Math.Abs(X), Math.Abs(Y));
            this /= Length;
        }
        public void Negate() { X = -X; Y = -Y; }

        public static double CrossProduct(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
        public static double Determinant(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
        public static double AngleBetween(Vector a, Vector b)
            => Math.Atan2(a.X * b.Y - b.X * a.Y, a.X * b.X + a.Y * b.Y) * (180 / Math.PI);

        public static Vector operator -(Vector v) => new(-v.X, -v.Y);
        public static Vector operator +(Vector a, Vector b) => new(a.X + b.X, a.Y + b.Y);
        public static Vector operator -(Vector a, Vector b) => new(a.X - b.X, a.Y - b.Y);
        public static Point operator +(Vector v, Point p) => new(p.X + v.X, p.Y + v.Y);
        public static Vector operator *(Vector v, double k) => new(v.X * k, v.Y * k);
        public static Vector operator *(double k, Vector v) => new(v.X * k, v.Y * k);
        public static Vector operator /(Vector v, double k) => v * (1.0 / k);
        public static double operator *(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;
        public static Vector operator *(Vector v, Media.Matrix m) => m.Transform(v);
        public static explicit operator Point(Vector v) => new(v.X, v.Y);
        public static bool operator ==(Vector a, Vector b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(Vector a, Vector b) => !(a == b);
        public bool Equals(Vector o) => this == o;
        public override bool Equals(object? o) => o is Vector v && this == v;
        public override int GetHashCode() => HashCode.Combine(X, Y);
        public override string ToString() => string.Create(CultureInfo.CurrentCulture, $"{X};{Y}");
    }

    public struct Size
    {
        public Size(double w, double h) { Width = w; Height = h; }
        public double Width { get; set; }
        public double Height { get; set; }
        public static Size Empty => new() { Width = double.NegativeInfinity, Height = double.NegativeInfinity };
        public readonly bool IsEmpty => Width < 0;
    }

    public struct Rect : IEquatable<Rect>
    {
        double x, y, w, h;

        public Rect(double x, double y, double width, double height)
        {
            if (width < 0 || height < 0) throw new ArgumentException("Width and Height cannot be negative.");
            this.x = x; this.y = y; w = width; h = height;
        }
        public Rect(Point a, Point b)
        {
            x = Math.Min(a.X, b.X); y = Math.Min(a.Y, b.Y);
            w = Math.Max(Math.Max(a.X, b.X) - x, 0); h = Math.Max(Math.Max(a.Y, b.Y) - y, 0);
        }
        public Rect(Point p, Vector v) : this(p, p + v) { }
        public Rect(Point p, Size s) : this(p.X, p.Y, s.Width, s.Height) { }
        public Rect(Size s) : this(0, 0, s.Width, s.Height) { }

        public static Rect Empty => new() { x = double.PositiveInfinity, y = double.PositiveInfinity, w = double.NegativeInfinity, h = double.NegativeInfinity };
        public readonly bool IsEmpty => w < 0;

        public double X { readonly get => x; set => x = value; }
        public double Y { readonly get => y; set => y = value; }
        public double Width { readonly get => w; set => w = value; }
        public double Height { readonly get => h; set => h = value; }
        public readonly double Left => x;
        public readonly double Top => y;
        public readonly double Right => IsEmpty ? double.NegativeInfinity : x + w;
        public readonly double Bottom => IsEmpty ? double.NegativeInfinity : y + h;
        public readonly Point Location => new(x, y);
        public readonly Size Size => IsEmpty ? Size.Empty : new Size(w, h);
        public readonly Point TopLeft => new(Left, Top);
        public readonly Point TopRight => new(Right, Top);
        public readonly Point BottomLeft => new(Left, Bottom);
        public readonly Point BottomRight => new(Right, Bottom);

        public readonly bool Contains(Point p) => Contains(p.X, p.Y);
        public readonly bool Contains(double px, double py) => !IsEmpty && px >= x && px - w <= x && py >= y && py - h <= y;
        public readonly bool Contains(Rect r) => !IsEmpty && !r.IsEmpty && x <= r.x && y <= r.y && x + w >= r.x + r.w && y + h >= r.y + r.h;
        public readonly bool IntersectsWith(Rect r)
            => !IsEmpty && !r.IsEmpty && r.Left <= Right && r.Right >= Left && r.Top <= Bottom && r.Bottom >= Top;

        public void Intersect(Rect r)
        {
            if (!IntersectsWith(r)) { this = Empty; return; }
            double l = Math.Max(Left, r.Left), t = Math.Max(Top, r.Top);
            w = Math.Max(Math.Min(Right, r.Right) - l, 0);
            h = Math.Max(Math.Min(Bottom, r.Bottom) - t, 0);
            x = l; y = t;
        }
        public static Rect Intersect(Rect a, Rect b) { a.Intersect(b); return a; }

        public void Union(Rect r)
        {
            if (IsEmpty) { this = r; return; }
            if (r.IsEmpty) return;
            double l = Math.Min(Left, r.Left), t = Math.Min(Top, r.Top);
            w = double.IsPositiveInfinity(r.w) || double.IsPositiveInfinity(w) ? double.PositiveInfinity : Math.Max(Math.Max(Right, r.Right) - l, 0);
            h = double.IsPositiveInfinity(r.h) || double.IsPositiveInfinity(h) ? double.PositiveInfinity : Math.Max(Math.Max(Bottom, r.Bottom) - t, 0);
            x = l; y = t;
        }
        public void Union(Point p) => Union(new Rect(p, p));
        public static Rect Union(Rect a, Rect b) { a.Union(b); return a; }
        public static Rect Union(Rect a, Point p) { a.Union(p); return a; }

        public void Offset(double dx, double dy)
        {
            if (IsEmpty) throw new InvalidOperationException("Cannot call this method on the Empty Rect.");
            x += dx; y += dy;
        }
        public void Offset(Vector v) => Offset(v.X, v.Y);

        public void Inflate(double dw, double dh)
        {
            if (IsEmpty) throw new InvalidOperationException("Cannot call this method on the Empty Rect.");
            x -= dw; y -= dh; w += 2 * dw; h += 2 * dh;
            if (!(w >= 0 && h >= 0)) this = Empty;
        }
        public static Rect Inflate(Rect r, double dw, double dh) { r.Inflate(dw, dh); return r; }

        public static bool operator ==(Rect a, Rect b) => a.IsEmpty ? b.IsEmpty : a.x == b.x && a.y == b.y && a.w == b.w && a.h == b.h;
        public static bool operator !=(Rect a, Rect b) => !(a == b);
        public bool Equals(Rect o) => this == o;
        public override bool Equals(object? o) => o is Rect r && this == r;
        public override int GetHashCode() => IsEmpty ? 0 : HashCode.Combine(x, y, w, h);
        public override string ToString() => IsEmpty ? "Empty" : string.Create(CultureInfo.CurrentCulture, $"{x};{y};{w};{h}");
    }
}

namespace System.Windows.Media
{
    /// <summary>Афинна матрица 3×2 като в WPF (вектор-ред: p' = p · M). default(Matrix) е единичната.</summary>
    public struct Matrix : IEquatable<Matrix>
    {
        // m11 и m22 се пазят като отклонение от 1, за да е default(Matrix) единичната (както в WPF).
        double d11, m12, m21, d22, ox, oy;

        public Matrix(double m11, double m12, double m21, double m22, double offsetX, double offsetY)
        { d11 = m11 - 1; this.m12 = m12; this.m21 = m21; d22 = m22 - 1; ox = offsetX; oy = offsetY; }

        public static Matrix Identity => default;

        public double M11 { readonly get => d11 + 1; set => d11 = value - 1; }
        public double M12 { readonly get => m12; set => m12 = value; }
        public double M21 { readonly get => m21; set => m21 = value; }
        public double M22 { readonly get => d22 + 1; set => d22 = value - 1; }
        public double OffsetX { readonly get => ox; set => ox = value; }
        public double OffsetY { readonly get => oy; set => oy = value; }

        public readonly bool IsIdentity => d11 == 0 && m12 == 0 && m21 == 0 && d22 == 0 && ox == 0 && oy == 0;
        public readonly double Determinant => M11 * M22 - M12 * M21;
        public readonly bool HasInverse => Determinant != 0;

        public static Matrix Multiply(Matrix a, Matrix b) => new(
            a.M11 * b.M11 + a.M12 * b.M21, a.M11 * b.M12 + a.M12 * b.M22,
            a.M21 * b.M11 + a.M22 * b.M21, a.M21 * b.M12 + a.M22 * b.M22,
            a.OffsetX * b.M11 + a.OffsetY * b.M21 + b.OffsetX, a.OffsetX * b.M12 + a.OffsetY * b.M22 + b.OffsetY);
        public static Matrix operator *(Matrix a, Matrix b) => Multiply(a, b);

        public void Append(Matrix m) => this = this * m;
        public void Prepend(Matrix m) => this = m * this;

        static Matrix Rotation(double deg, double cx, double cy)
        {
            double r = deg % 360 * (Math.PI / 180), s = Math.Sin(r), c = Math.Cos(r);
            return new Matrix(c, s, -s, c, cx * (1 - c) + cy * s, cy * (1 - c) - cx * s);
        }
        public void Rotate(double deg) => this *= Rotation(deg, 0, 0);
        public void RotatePrepend(double deg) => this = Rotation(deg, 0, 0) * this;
        public void RotateAt(double deg, double cx, double cy) => this *= Rotation(deg, cx, cy);
        public void RotateAtPrepend(double deg, double cx, double cy) => this = Rotation(deg, cx, cy) * this;

        public void Scale(double sx, double sy) => this *= new Matrix(sx, 0, 0, sy, 0, 0);
        public void ScalePrepend(double sx, double sy) => this = new Matrix(sx, 0, 0, sy, 0, 0) * this;
        public void ScaleAt(double sx, double sy, double cx, double cy) => this *= new Matrix(sx, 0, 0, sy, cx - sx * cx, cy - sy * cy);
        public void ScaleAtPrepend(double sx, double sy, double cx, double cy) => this = new Matrix(sx, 0, 0, sy, cx - sx * cx, cy - sy * cy) * this;

        public void Skew(double ax, double ay) => this *= new Matrix(1, Math.Tan(ay * Math.PI / 180), Math.Tan(ax * Math.PI / 180), 1, 0, 0);

        public void Translate(double dx, double dy) { ox += dx; oy += dy; }
        public void TranslatePrepend(double dx, double dy) => this = new Matrix(1, 0, 0, 1, dx, dy) * this;

        public void SetIdentity() => this = default;

        public void Invert()
        {
            double det = Determinant;
            if (det == 0) throw new InvalidOperationException("Transform is not invertible.");
            double a = M11, b = M12, c = M21, d = M22, x = OffsetX, y = OffsetY;
            this = new Matrix(d / det, -b / det, -c / det, a / det, (c * y - d * x) / det, (b * x - a * y) / det);
        }

        public readonly Point Transform(Point p) => new(p.X * M11 + p.Y * M21 + ox, p.X * M12 + p.Y * M22 + oy);
        public readonly Vector Transform(Vector v) => new(v.X * M11 + v.Y * M21, v.X * M12 + v.Y * M22);
        public readonly void Transform(Point[] pts) { for (int i = 0; i < pts.Length; i++) pts[i] = Transform(pts[i]); }
        public readonly void Transform(Vector[] vs) { for (int i = 0; i < vs.Length; i++) vs[i] = Transform(vs[i]); }

        public static bool operator ==(Matrix a, Matrix b)
            => a.M11 == b.M11 && a.M12 == b.M12 && a.M21 == b.M21 && a.M22 == b.M22 && a.OffsetX == b.OffsetX && a.OffsetY == b.OffsetY;
        public static bool operator !=(Matrix a, Matrix b) => !(a == b);
        public bool Equals(Matrix o) => this == o;
        public override bool Equals(object? o) => o is Matrix m && this == m;
        public override int GetHashCode() => HashCode.Combine(M11, M12, M21, M22, OffsetX, OffsetY);
        public override string ToString() => IsIdentity ? "Identity" : string.Create(CultureInfo.CurrentCulture, $"{M11};{M12};{M21};{M22};{OffsetX};{OffsetY}");
    }
}

namespace System.Windows.Media.Media3D
{
    public struct Point3D : IEquatable<Point3D>
    {
        public Point3D(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        public void Offset(double dx, double dy, double dz) { X += dx; Y += dy; Z += dz; }
        public static Point3D operator +(Point3D p, Vector3D v) => new(p.X + v.X, p.Y + v.Y, p.Z + v.Z);
        public static Point3D operator -(Point3D p, Vector3D v) => new(p.X - v.X, p.Y - v.Y, p.Z - v.Z);
        public static Vector3D operator -(Point3D a, Point3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static explicit operator Vector3D(Point3D p) => new(p.X, p.Y, p.Z);
        public static bool operator ==(Point3D a, Point3D b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Point3D a, Point3D b) => !(a == b);
        public bool Equals(Point3D o) => this == o;
        public override bool Equals(object? o) => o is Point3D p && this == p;
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public override string ToString() => string.Create(CultureInfo.CurrentCulture, $"{X};{Y};{Z}");
    }

    public struct Vector3D : IEquatable<Vector3D>
    {
        public Vector3D(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public readonly double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public readonly double LengthSquared => X * X + Y * Y + Z * Z;

        public void Normalize()
        {
            double m = Math.Max(Math.Abs(X), Math.Max(Math.Abs(Y), Math.Abs(Z)));
            this /= m;
            this /= Length;
        }
        public void Negate() { X = -X; Y = -Y; Z = -Z; }

        public static Vector3D CrossProduct(Vector3D a, Vector3D b)
            => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static double DotProduct(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static double AngleBetween(Vector3D a, Vector3D b)
        {
            a.Normalize(); b.Normalize();
            double d = DotProduct(a, b);
            double r = d < 0 ? Math.PI - 2 * Math.Asin((-a - b).Length / 2) : 2 * Math.Asin((a - b).Length / 2);
            return r * (180 / Math.PI);
        }

        public static Vector3D operator -(Vector3D v) => new(-v.X, -v.Y, -v.Z);
        public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point3D operator +(Vector3D v, Point3D p) => new(p.X + v.X, p.Y + v.Y, p.Z + v.Z);
        public static Vector3D operator *(Vector3D v, double k) => new(v.X * k, v.Y * k, v.Z * k);
        public static Vector3D operator *(double k, Vector3D v) => new(v.X * k, v.Y * k, v.Z * k);
        public static Vector3D operator /(Vector3D v, double k) => v * (1.0 / k);
        public static explicit operator Point3D(Vector3D v) => new(v.X, v.Y, v.Z);
        public static bool operator ==(Vector3D a, Vector3D b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Vector3D a, Vector3D b) => !(a == b);
        public bool Equals(Vector3D o) => this == o;
        public override bool Equals(object? o) => o is Vector3D v && this == v;
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public override string ToString() => string.Create(CultureInfo.CurrentCulture, $"{X};{Y};{Z}");
    }

    public struct Size3D
    {
        public Size3D(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public struct Rect3D
    {
        double x, y, z, sx, sy, sz;

        public Rect3D(double x, double y, double z, double sizeX, double sizeY, double sizeZ)
        {
            if (sizeX < 0 || sizeY < 0 || sizeZ < 0) throw new ArgumentException("Size cannot be negative.");
            this.x = x; this.y = y; this.z = z; sx = sizeX; sy = sizeY; sz = sizeZ;
        }
        public Rect3D(Point3D p, Size3D s) : this(p.X, p.Y, p.Z, s.X, s.Y, s.Z) { }

        public static Rect3D Empty => new()
        {
            x = double.PositiveInfinity, y = double.PositiveInfinity, z = double.PositiveInfinity,
            sx = double.NegativeInfinity, sy = double.NegativeInfinity, sz = double.NegativeInfinity,
        };
        public readonly bool IsEmpty => sx < 0;

        public double X { readonly get => x; set => x = value; }
        public double Y { readonly get => y; set => y = value; }
        public double Z { readonly get => z; set => z = value; }
        public double SizeX { readonly get => sx; set => sx = value; }
        public double SizeY { readonly get => sy; set => sy = value; }
        public double SizeZ { readonly get => sz; set => sz = value; }
        public readonly Point3D Location => new(x, y, z);
        public readonly Size3D Size => new(sx, sy, sz);

        public readonly bool Contains(Point3D p)
            => !IsEmpty && p.X >= x && p.X <= x + sx && p.Y >= y && p.Y <= y + sy && p.Z >= z && p.Z <= z + sz;

        public void Union(Rect3D r)
        {
            if (IsEmpty) { this = r; return; }
            if (r.IsEmpty) return;
            double nx = Math.Min(x, r.x), ny = Math.Min(y, r.y), nz = Math.Min(z, r.z);
            sx = Math.Max(x + sx, r.x + r.sx) - nx;
            sy = Math.Max(y + sy, r.y + r.sy) - ny;
            sz = Math.Max(z + sz, r.z + r.sz) - nz;
            x = nx; y = ny; z = nz;
        }
        public void Union(Point3D p) => Union(new Rect3D(p.X, p.Y, p.Z, 0, 0, 0));
        public static Rect3D Union(Rect3D a, Rect3D b) { a.Union(b); return a; }
        public static Rect3D Union(Rect3D a, Point3D p) { a.Union(p); return a; }
    }
}
#endif
