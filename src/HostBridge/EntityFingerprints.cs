using System;
using System.Globalization;

namespace OcrCad.HostBridge
{
    /// <summary>
    /// Stable fingerprint of a source entity (category + geometric extents) used by OCRTEXT_CLEAN
    /// to verify that a recorded handle still refers to the same untouched drawing content.
    /// </summary>
    public static class EntityFingerprints
    {
        public static string Category(AcDb.Entity entity)
        {
            if (entity == null) return "none";
            if (entity is AcDb.DBText || entity is AcDb.MText) return "text";
            if (entity is AcDb.Hatch || entity is AcDb.Solid || entity is AcDb.Trace) return "fill";
            if (entity is AcDb.Line || entity is AcDb.Arc || entity is AcDb.Circle || entity is AcDb.Ellipse
                || entity is AcDb.Spline || entity is AcLwPolyline || entity is AcDb.Polyline2d
                || entity is AcDb.Polyline3d || entity is AcDb.Xline || entity is AcDb.Ray)
            {
                return "curve";
            }

            return "other";
        }

        public static string Of(AcDb.Entity entity)
        {
            string category = Category(entity);
            if (entity == null) return category + ":?";
            try
            {
                var extents = entity.GeometricExtents;
                string hash = string.Format(
                    CultureInfo.InvariantCulture,
                    "F4:{0:F4},{1:F4},{2:F4},{3:F4}",
                    extents.MinPoint.X,
                    extents.MinPoint.Y,
                    extents.MaxPoint.X,
                    extents.MaxPoint.Y);
                return category + ":" + hash;
            }
            catch
            {
                return category + ":?";
            }
        }

        /// <summary>
        /// Only an exact fingerprint match counts as unchanged. Unknown fingerprints (":?") make
        /// OCRTEXT_CLEAN skip the handle instead of risking deletion of possibly edited geometry.
        /// </summary>
        public static bool Matches(string expected, string actual)
        {
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual)) return false;
            return string.Equals(expected, actual, StringComparison.Ordinal);
        }
    }
}
