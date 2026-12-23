using System;

namespace OcrCad.HostBridge
{
    /// <summary>Host session helpers shared by every adapter. Uses alias names (AcApp/AcSv/AcDb/AcEd/AcGe).</summary>
    public static class HostSession
    {
        public static AcSv.Document ActiveDocumentOrNull()
        {
            try
            {
                return AcApp.DocumentManager.MdiActiveDocument;
            }
            catch
            {
                return null;
            }
        }

        public static string CurrentSpaceName()
        {
            try
            {
                object value = AcApp.GetSystemVariable("CTAB");
                string name = Convert.ToString(value);
                return string.IsNullOrEmpty(name) ? "Unknown" : name;
            }
            catch
            {
                return "Unknown";
            }
        }

        public static double ViewTwist()
        {
            try
            {
                return Convert.ToDouble(AcApp.GetSystemVariable("VIEWTWIST"));
            }
            catch
            {
                return 0.0;
            }
        }

        public static string ActiveDocumentName()
        {
            AcSv.Document doc = ActiveDocumentOrNull();
            if (doc == null) return "(no document)";
            try
            {
                return doc.Name;
            }
            catch
            {
                return "(unknown)";
            }
        }

        /// <summary>
        /// Serializes a Matrix3d to 16 doubles in AutoCAD row-vector layout using transformed basis points.
        /// </summary>
        public static double[] ToRowMatrix(AcGe.Matrix3d matrix)
        {
            AcGe.Point3d origin = new AcGe.Point3d(0, 0, 0).TransformBy(matrix);
            AcGe.Point3d ex = new AcGe.Point3d(1, 0, 0).TransformBy(matrix);
            AcGe.Point3d ey = new AcGe.Point3d(0, 1, 0).TransformBy(matrix);
            AcGe.Point3d ez = new AcGe.Point3d(0, 0, 1).TransformBy(matrix);

            return new[]
            {
                ex.X - origin.X, ex.Y - origin.Y, ex.Z - origin.Z, 0.0,
                ey.X - origin.X, ey.Y - origin.Y, ey.Z - origin.Z, 0.0,
                ez.X - origin.X, ez.Y - origin.Y, ez.Z - origin.Z, 0.0,
                origin.X, origin.Y, origin.Z, 1.0
            };
        }
    }
}
