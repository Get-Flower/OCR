using System;
using System.Globalization;
using OcrCad.Core.Geometry;

namespace OcrCad.Core.Interaction
{
    /// <summary>
    /// Geometry contract of one OCR call. The picked rectangle is axis-aligned in the UCS that was active
    /// at selection time; Core works in region-local UCS 2D where the rectangle is [0, WidthUcs] x [0, HeightUcs].
    /// </summary>
    public sealed class RegionContext
    {
        public const double DegenerateEpsilon = 1e-9;

        public Pt3 WcsCorner1 { get; set; }
        public Pt3 WcsCorner2 { get; set; }

        /// <summary>UCS-to-WCS transform as 16 doubles, AutoCAD Matrix3d row-vector layout.</summary>
        public double[] UcsToWcs { get; set; }

        /// <summary>Min corner of the picked rectangle in absolute UCS coordinates.</summary>
        public Pt2 UcsMin { get; set; }

        public double WidthUcs { get; set; }
        public double HeightUcs { get; set; }
        public string Space { get; set; }
        public double ViewTwist { get; set; }

        public bool IsDegenerate
        {
            get { return WidthUcs < DegenerateEpsilon || HeightUcs < DegenerateEpsilon; }
        }

        public Rect2 LocalRect
        {
            get { return new Rect2(0, 0, WidthUcs, HeightUcs); }
        }

        /// <summary>Rotation of UCS +X relative to WCS +X (radians), derived from the row matrix.</summary>
        public double UcsRotationRad
        {
            get
            {
                if (UcsToWcs == null || UcsToWcs.Length < 2) return 0.0;
                double x = UcsToWcs[0];
                double y = UcsToWcs[1];
                if (Math.Abs(x) < 1e-12 && Math.Abs(y) < 1e-12) return 0.0;
                return Math.Atan2(y, x);
            }
        }

        public string Describe()
        {
            string space = string.IsNullOrEmpty(Space) || string.Equals(Space, "Unknown", StringComparison.OrdinalIgnoreCase)
                ? "未知空间"
                : (string.Equals(Space, "Model", StringComparison.OrdinalIgnoreCase) ? "模型空间" : Space);
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:F3} x {1:F3} ({2})",
                WidthUcs,
                HeightUcs,
                space);
        }
    }
}
