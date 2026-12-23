using System;
using System.Globalization;
using System.Reflection;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;

namespace OcrCad.HostBridge
{
    /// <summary>Reads back actual ink extents of written entities (region-local UCS AABB) and applies fit corrections.</summary>
    public sealed class HostExtentsProbe : IExtentsProbe
    {
        private readonly IHostQuirks _quirks;
        private readonly ILog _log;

        public HostExtentsProbe(IHostQuirks quirks, ILog log)
        {
            _quirks = quirks;
            _log = log ?? NullLog.Instance;
        }

        public ExtentsBox Measure(EntityRef entity, RegionContext region)
        {
            var box = new ExtentsBox();
            if (entity == null || region == null) return box;
            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null) return box;
            AcDb.Database db = doc.Database;

            try
            {
                if (!_quirks.HasReliableExtentsBeforeRegen) _quirks.OnBeforeExtentsRead(doc);

                AcGe.Matrix3d inverse = doc.Editor.CurrentUserCoordinateSystem.Inverse();
                using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
                {
                    AcDb.ObjectId id;
                    if (!TryGetId(db, entity.Handle, out id))
                    {
                        tr.Commit();
                        return box;
                    }

                    AcDb.Entity ent = tr.GetObject(id, AcDb.OpenMode.ForRead) as AcDb.Entity;
                    if (ent == null)
                    {
                        tr.Commit();
                        return box;
                    }

                    var ext = ent.GeometricExtents;
                    double minU = double.MaxValue, minV = double.MaxValue;
                    double maxU = double.MinValue, maxV = double.MinValue;
                    for (int ix = 0; ix < 2; ix++)
                    {
                        for (int iy = 0; iy < 2; iy++)
                        {
                            for (int iz = 0; iz < 2; iz++)
                            {
                                var corner = new AcGe.Point3d(
                                    ix == 0 ? ext.MinPoint.X : ext.MaxPoint.X,
                                    iy == 0 ? ext.MinPoint.Y : ext.MaxPoint.Y,
                                    iz == 0 ? ext.MinPoint.Z : ext.MaxPoint.Z);
                                AcGe.Point3d u = corner.TransformBy(inverse);
                                double lu = u.X - region.UcsMin.X;
                                double lv = u.Y - region.UcsMin.Y;
                                if (lu < minU) minU = lu;
                                if (lu > maxU) maxU = lu;
                                if (lv < minV) minV = lv;
                                if (lv > maxV) maxV = lv;
                            }
                        }
                    }

                    box.Valid = true;
                    box.MinU = minU;
                    box.MinV = minV;
                    box.MaxU = maxU;
                    box.MaxV = maxV;
                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Measure extents failed for " + entity.Handle + ": " + ex.Message);
            }

            return box;
        }

        public void Adjust(EntityRef entity, FitAdjustment adjustment)
        {
            if (entity == null || adjustment == null) return;
            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null) return;
            AcDb.Database db = doc.Database;

            try
            {
                using (doc.LockDocument())
                using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
                {
                    AcDb.ObjectId id;
                    if (!TryGetId(db, entity.Handle, out id))
                    {
                        tr.Commit();
                        return;
                    }

                    AcDb.Entity ent = tr.GetObject(id, AcDb.OpenMode.ForWrite) as AcDb.Entity;
                    if (ent is AcDb.DBText text)
                    {
                        if (adjustment.Height.HasValue) text.Height = adjustment.Height.Value;
                        if (adjustment.WidthFactor.HasValue) text.WidthFactor = adjustment.WidthFactor.Value;
                    }
                    else if (ent is AcDb.MText mtext)
                    {
                        if (adjustment.Height.HasValue) mtext.TextHeight = adjustment.Height.Value;
                        if (adjustment.Width.HasValue) mtext.Width = adjustment.Width.Value;
                        if (adjustment.WidthFactor.HasValue)
                        {
                            // WidthFactor on MText is version dependent; set it only when the host exposes it.
                            PropertyInfo prop = typeof(AcDb.MText).GetProperty("WidthFactor", BindingFlags.Public | BindingFlags.Instance);
                            if (prop != null && prop.CanWrite) prop.SetValue(mtext, adjustment.WidthFactor.Value, null);
                        }
                    }

                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Adjust failed for " + entity.Handle + ": " + ex.Message);
            }
        }

        private static bool TryGetId(AcDb.Database db, string handleHex, out AcDb.ObjectId id)
        {
            id = AcDb.ObjectId.Null;
            long value;
            if (!long.TryParse(handleHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) return false;
            try
            {
                id = db.GetObjectId(false, new AcDb.Handle(value), 0);
                return !id.IsNull;
            }
            catch
            {
                return false;
            }
        }
    }
}
