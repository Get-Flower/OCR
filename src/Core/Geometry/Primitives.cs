using System;
using System.Globalization;

namespace OcrCad.Core.Geometry
{
    /// <summary>2D point in region-local UCS coordinates (origin at the region's min corner).</summary>
    public struct Pt2 : IEquatable<Pt2>
    {
        public double X;
        public double Y;

        public Pt2(double x, double y)
        {
            X = x;
            Y = y;
        }

        public static Pt2 operator +(Pt2 a, Pt2 b) { return new Pt2(a.X + b.X, a.Y + b.Y); }
        public static Pt2 operator -(Pt2 a, Pt2 b) { return new Pt2(a.X - b.X, a.Y - b.Y); }
        public static Pt2 operator *(Pt2 a, double k) { return new Pt2(a.X * k, a.Y * k); }

        public double Length { get { return Math.Sqrt(X * X + Y * Y); } }

        public double DistanceTo(Pt2 other)
        {
            double dx = X - other.X;
            double dy = Y - other.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public bool Equals(Pt2 other) { return X.Equals(other.X) && Y.Equals(other.Y); }
        public override bool Equals(object obj) { return obj is Pt2 && Equals((Pt2)obj); }

        public override int GetHashCode()
        {
            unchecked { return (X.GetHashCode() * 397) ^ Y.GetHashCode(); }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3})", X, Y);
        }
    }

    /// <summary>3D point used only for WCS data that is recorded verbatim in the region context.</summary>
    public struct Pt3
    {
        public double X;
        public double Y;
        public double Z;

        public Pt3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", X, Y, Z);
        }
    }
}
