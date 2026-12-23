using System;

namespace OcrCad.Core.Geometry
{
    /// <summary>Axis-aligned rectangle. An uninitialized value has Min &gt; Max and reports IsEmpty.</summary>
    public struct Rect2
    {
        public double MinX;
        public double MinY;
        public double MaxX;
        public double MaxY;

        public Rect2(double minX, double minY, double maxX, double maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public static Rect2 FromCenterSize(double cx, double cy, double w, double h)
        {
            double hw = w * 0.5;
            double hh = h * 0.5;
            return new Rect2(cx - hw, cy - hh, cx + hw, cy + hh);
        }

        public static Rect2 FromPoints(params Pt2[] points)
        {
            if (points == null || points.Length == 0)
            {
                return new Rect2(0, 0, -1, -1);
            }

            double minX = points[0].X, maxX = points[0].X;
            double minY = points[0].Y, maxY = points[0].Y;
            for (int i = 1; i < points.Length; i++)
            {
                if (points[i].X < minX) minX = points[i].X;
                if (points[i].X > maxX) maxX = points[i].X;
                if (points[i].Y < minY) minY = points[i].Y;
                if (points[i].Y > maxY) maxY = points[i].Y;
            }

            return new Rect2(minX, minY, maxX, maxY);
        }

        public bool IsEmpty { get { return MaxX < MinX || MaxY < MinY; } }
        public double Width { get { return MaxX - MinX; } }
        public double Height { get { return MaxY - MinY; } }
        public Pt2 Center { get { return new Pt2((MinX + MaxX) * 0.5, (MinY + MaxY) * 0.5); } }

        public Rect2 Union(Rect2 other)
        {
            if (IsEmpty) return other;
            if (other.IsEmpty) return this;
            return new Rect2(
                Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY),
                Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));
        }

        public Rect2 Expand(double delta)
        {
            return new Rect2(MinX - delta, MinY - delta, MaxX + delta, MaxY + delta);
        }

        public Rect2 Intersect(Rect2 other)
        {
            double minX = Math.Max(MinX, other.MinX);
            double minY = Math.Max(MinY, other.MinY);
            double maxX = Math.Min(MaxX, other.MaxX);
            double maxY = Math.Min(MaxY, other.MaxY);
            if (maxX < minX || maxY < minY)
            {
                return new Rect2(0, 0, -1, -1);
            }

            return new Rect2(minX, minY, maxX, maxY);
        }

        public bool Intersects(Rect2 other)
        {
            return !(other.MinX > MaxX || other.MaxX < MinX || other.MinY > MaxY || other.MaxY < MinY);
        }

        public bool ContainsPoint(Pt2 p, double eps = 1e-9)
        {
            return p.X >= MinX - eps && p.X <= MaxX + eps && p.Y >= MinY - eps && p.Y <= MaxY + eps;
        }

        public bool ContainsRect(Rect2 other, double eps = 1e-9)
        {
            return other.MinX >= MinX - eps && other.MaxX <= MaxX + eps
                && other.MinY >= MinY - eps && other.MaxY <= MaxY + eps;
        }
    }
}
