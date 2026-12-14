namespace Aerodynamics.Core.Model;

/// <summary>Точка в метрах.</summary>
public readonly record struct Point3(double X, double Y, double Z)
{
    public double DistanceTo(Point3 other) => (other - this).Length;

    public static Vector3 operator -(Point3 a, Point3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Point3 operator +(Point3 a, Vector3 v) => new(a.X + v.X, a.Y + v.Y, a.Z + v.Z);
}

/// <summary>Вектор в метрах.</summary>
public readonly record struct Vector3(double X, double Y, double Z)
{
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public double Dot(Vector3 other) => X * other.X + Y * other.Y + Z * other.Z;

    public static Vector3 operator *(Vector3 v, double k) => new(v.X * k, v.Y * k, v.Z * k);

    /// <summary>Угол между векторами в градусах, 0…180; 0, если один из векторов нулевой.</summary>
    public double AngleTo(Vector3 other)
    {
        var lengths = Length * other.Length;
        if (lengths <= 0)
            return 0;
        var cos = Math.Max(-1, Math.Min(1, Dot(other) / lengths));
        return Math.Acos(cos) * 180 / Math.PI;
    }
}
