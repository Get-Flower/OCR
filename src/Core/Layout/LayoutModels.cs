using System;
using System.Collections.Generic;
using System.Globalization;
using OcrCad.Core.Geometry;

namespace OcrCad.Core.Layout
{
    public enum TextBlockKind
    {
        Row,
        RotatedLine,
        UprightColumn
    }

    public enum TextRole
    {
        General,
        Dimension,
        LeaderNote
    }

    /// <summary>One OCR detection mapped to region-local UCS coordinates.</summary>
    public sealed class OcrItem
    {
        /// <summary>Quad corners in reading order: top-left, top-right, bottom-right, bottom-left (UCS, y up).</summary>
        public Pt2[] Quad { get; set; } = new Pt2[4];
        public string Text { get; set; } = "";
        public double Score { get; set; }

        public Pt2 Center
        {
            get
            {
                return new Pt2(
                    (Quad[0].X + Quad[1].X + Quad[2].X + Quad[3].X) * 0.25,
                    (Quad[0].Y + Quad[1].Y + Quad[2].Y + Quad[3].Y) * 0.25);
            }
        }

        public double AngleRad
        {
            get { return Math.Atan2(Quad[1].Y - Quad[0].Y, Quad[1].X - Quad[0].X); }
        }

        public double Width
        {
            get
            {
                double top = Quad[0].DistanceTo(Quad[1]);
                double bottom = Quad[3].DistanceTo(Quad[2]);
                return (top + bottom) * 0.5;
            }
        }

        public double Height
        {
            get
            {
                double left = Quad[0].DistanceTo(Quad[3]);
                double right = Quad[1].DistanceTo(Quad[2]);
                return (left + right) * 0.5;
            }
        }

        public Rect2 Aabb
        {
            get { return Rect2.FromPoints(Quad); }
        }

        public double Area
        {
            get
            {
                Rect2 box = Aabb;
                return box.Width * box.Height;
            }
        }

        /// <summary>Maps a pixel-space quad (image coordinates, y down) to region-local UCS.</summary>
        public static OcrItem FromPixelQuad(Pt2[] pxQuad, double score, string text, int pxH, double unitsPerPixel)
        {
            var item = new OcrItem { Text = text ?? "", Score = score };
            for (int i = 0; i < 4; i++)
            {
                Pt2 p = i < pxQuad.Length ? pxQuad[i] : new Pt2();
                item.Quad[i] = new Pt2(p.X * unitsPerPixel, (pxH - p.Y) * unitsPerPixel);
            }

            return item;
        }
    }

    public sealed class OrientedBox
    {
        public OrientedBox(Pt2 center, double width, double height, double angleRad)
        {
            Center = center;
            Width = width;
            Height = height;
            AngleRad = angleRad;
        }

        public Pt2 Center { get; private set; }
        public double Width { get; private set; }
        public double Height { get; private set; }
        public double AngleRad { get; private set; }

        public OrientedRect ToOrientedRect()
        {
            return new OrientedRect(Center, Width, Height, AngleRad);
        }

        public Rect2 Aabb()
        {
            return ToOrientedRect().Aabb();
        }
    }

    /// <summary>Restored text line or column ready for annotation normalization and fit planning.</summary>
    public sealed class TextBlock
    {
        public TextBlockKind Kind { get; set; }
        public string Text { get; set; } = "";
        public OrientedRect BoundsUcs { get; set; }
        public double AngleRad { get; set; }
        public double Score { get; set; }
        public List<OrientedRect> MemberBoxes { get; } = new List<OrientedRect>();
        public TextRole Role { get; set; } = TextRole.General;
        public bool NeedsConfirm { get; set; }
        public bool Excluded { get; set; }
        public bool UseMText { get; set; }
        public bool EmitAsStack { get; set; }
        public int GroupOrder { get; set; }
    }

    public sealed class LayoutOptions
    {
        public const double DefaultConfidenceThreshold = 0.35;
        public const double DefaultAngleToleranceDeg = 10.0;

        public double ConfidenceThreshold { get; set; } = DefaultConfidenceThreshold;
        public double AngleToleranceDeg { get; set; } = DefaultAngleToleranceDeg;
        public bool DropIsolatedSingleChar { get; set; } = true;
        public int DroppedCount { get; set; }
    }

    internal static class LayoutMath
    {
        public static Pt2 Rotate(Pt2 p, double angleRad)
        {
            double c = Math.Cos(angleRad);
            double s = Math.Sin(angleRad);
            return new Pt2(p.X * c - p.Y * s, p.X * s + p.Y * c);
        }

        public static Pt2 RotateAround(Pt2 p, Pt2 center, double angleRad)
        {
            Pt2 d = p - center;
            Pt2 r = Rotate(d, angleRad);
            return new Pt2(center.X + r.X, center.Y + r.Y);
        }

        public static double NormalizeAngle(double radians)
        {
            double a = radians;
            while (a <= -Math.PI) a += Math.PI * 2.0;
            while (a > Math.PI) a -= Math.PI * 2.0;
            return a;
        }

        public static double AngularDistance(double a, double b)
        {
            double d = NormalizeAngle(a - b);
            return Math.Abs(d);
        }

        public static double CircularMean(IList<double> angles, IList<double> weights)
        {
            double sx = 0, sy = 0;
            for (int i = 0; i < angles.Count; i++)
            {
                double w = weights != null && i < weights.Count ? weights[i] : 1.0;
                sx += Math.Cos(angles[i]) * w;
                sy += Math.Sin(angles[i]) * w;
            }

            return NormalizeAngle(Math.Atan2(sy, sx));
        }

        public static double ProjectAlong(Pt2 p, double angleRad)
        {
            return p.X * Math.Cos(angleRad) + p.Y * Math.Sin(angleRad);
        }

        public static double ProjectAcross(Pt2 p, double angleRad)
        {
            return -p.X * Math.Sin(angleRad) + p.Y * Math.Cos(angleRad);
        }

        public static Rect2 FrameBox(OcrItem item, double frameAngle)
        {
            var pts = new Pt2[4];
            for (int i = 0; i < 4; i++)
            {
                pts[i] = new Pt2(ProjectAlong(item.Quad[i], frameAngle), ProjectAcross(item.Quad[i], frameAngle));
            }

            return Rect2.FromPoints(pts);
        }

        public static OrientedBox FrameBoxToUcs(double minAlong, double maxAlong, double minAcross, double maxAcross, double frameAngle)
        {
            double along = (minAlong + maxAlong) * 0.5;
            double across = (minAcross + maxAcross) * 0.5;
            double c = Math.Cos(frameAngle);
            double s = Math.Sin(frameAngle);
            var center = new Pt2(along * c - across * s, along * s + across * c);
            return new OrientedBox(center, maxAlong - minAlong, maxAcross - minAcross, NormalizeAngle(frameAngle));
        }

        public static double Median(List<double> values)
        {
            if (values == null || values.Count == 0) return 0;
            values.Sort();
            int n = values.Count;
            return (n & 1) == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) * 0.5;
        }

        public static double CoefficientOfVariation(List<double> values)
        {
            if (values == null || values.Count < 2) return 0;
            double mean = 0;
            for (int i = 0; i < values.Count; i++) mean += values[i];
            mean /= values.Count;
            if (Math.Abs(mean) < 1e-12) return 0;
            double sum = 0;
            for (int i = 0; i < values.Count; i++)
            {
                double d = values[i] - mean;
                sum += d * d;
            }

            return Math.Sqrt(sum / values.Count) / mean;
        }

        public static string FormatInvariant(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
