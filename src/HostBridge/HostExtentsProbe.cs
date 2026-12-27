using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;

namespace OcrCad.HostBridge
{
    /// <summary>Reads back actual ink extents of written entities (region-local UCS AABB) and applies fit corrections.</summary>
    public sealed class HostExtentsProbe : IExtentsProbe, IExtentsProbeBatch
    {
        private readonly IHostQuirks _quirks;
        private readonly ILog _log;
        private bool _sweepActive;

        public HostExtentsProbe(IHostQuirks quirks, ILog log)
        {
            _quirks = quirks;
            _log = log ?? NullLog.Instance;
        }

        public void BeginSweep(RegionContext region)
        {
            _sweepActive = true;
            if (_quirks.HasReliableExtentsBeforeRegen) return;
            try
            {
                AcSv.Document doc = HostSession.ActiveDocumentOrNull();
                if (doc != null) _quirks.OnBeforeExtentsRead(doc);
            }
            catch (Exception ex)
            {
                _log.Warn("Regen before extents sweep failed: " + ex.Message);
            }
        }

        public void EndSweep()
        {
            _sweepActive = false;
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
                if (!_quirks.HasReliableExtentsBeforeRegen && !_sweepActive) _quirks.OnBeforeExtentsRead(doc);

                AcGe.Matrix3d inverse = doc.Editor.CurrentUserCoordinateSystem.Inverse();
                bool rotated = HasRotation(inverse);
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

                    AcDb.Entity copy = null;
                    bool measured = false;
                    if (rotated)
                    {
                        try
                        {
                            copy = ent.GetTransformedCopy(inverse) as AcDb.Entity;
                            if (copy != null)
                            {
                                // The copy lives in UCS coordinates; its extents are the true UCS-aligned box.
                                var ucsExtents = copy.GeometricExtents;
                                double minU = ucsExtents.MinPoint.X - region.UcsMin.X;
                                double minV = ucsExtents.MinPoint.Y - region.UcsMin.Y;
                                double maxU = ucsExtents.MaxPoint.X - region.UcsMin.X;
                                double maxV = ucsExtents.MaxPoint.Y - region.UcsMin.Y;
                                box.MinU = minU;
                                box.MinV = minV;
                                box.MaxU = maxU;
                                box.MaxV = maxV;
                                box.Valid = true;
                                measured = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            _log.Warn("Transformed copy extents failed for " + entity.Handle + "; using corner fallback: " + ex.Message);
                        }
                        finally
                        {
                            if (copy != null)
                            {
                                try { copy.Dispose(); }
                                catch { }
                                copy = null;
                            }
                        }
                    }

                    if (!measured)
                    {
                        var ext = ent.GeometricExtents;
                        if (!rotated)
                        {
                            box.MinU = ext.MinPoint.X - region.UcsMin.X;
                            box.MinV = ext.MinPoint.Y - region.UcsMin.Y;
                            box.MaxU = ext.MaxPoint.X - region.UcsMin.X;
                            box.MaxV = ext.MaxPoint.Y - region.UcsMin.Y;
                            box.Valid = true;
                        }
                        else
                        {
                            MeasureByCorners(ext, inverse, region, ref box);
                        }
                    }

                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Measure extents failed for " + entity.Handle + ": " + ex.Message);
            }

            return box;
        }

        private static void MeasureByCorners(AcDb.Extents3d ext, AcGe.Matrix3d inverse, RegionContext region, ref ExtentsBox box)
        {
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
        }

        private static bool HasRotation(AcGe.Matrix3d matrix)
        {
            AcGe.Point3d origin = new AcGe.Point3d(0, 0, 0).TransformBy(matrix);
            AcGe.Point3d ex = new AcGe.Point3d(1, 0, 0).TransformBy(matrix);
            double dx = ex.X - origin.X;
            double dy = ex.Y - origin.Y;
            return Math.Abs(dy) > 1e-9 || Math.Abs(dx - 1.0) > 1e-9;
        }

        public void Adjust(EntityRef entity, FitAdjustment adjustment)
        {
            if (entity == null || adjustment == null) return;
            AdjustMany(new[] { entity }, new[] { adjustment });
        }

        public IReadOnlyList<bool> AdjustMany(IReadOnlyList<EntityRef> entities, IReadOnlyList<FitAdjustment> adjustments)
        {
            int length = entities == null ? 0 : entities.Count;
            bool[] results = new bool[length];
            if (entities == null || adjustments == null || entities.Count == 0) return results;
            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null) return results;
            AcDb.Database db = doc.Database;
            int count = Math.Min(entities.Count, adjustments.Count);

            try
            {
                using (doc.LockDocument())
                using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
                {
                    for (int i = 0; i < count; i++)
                    {
                        EntityRef entity = entities[i];
                        FitAdjustment adjustment = adjustments[i];
                        if (entity == null || adjustment == null) continue;

                        AcDb.ObjectId id;
                        if (!TryGetId(db, entity.Handle, out id)) continue;
                        AcDb.Entity ent = tr.GetObject(id, AcDb.OpenMode.ForWrite) as AcDb.Entity;
                        if (ent == null) continue;
                        try
                        {
                            ApplyAdjustment(ent, adjustment);
                            results[i] = true;
                        }
                        catch (Exception ex)
                        {
                            results[i] = false;
                            _log.Warn("Adjust failed for " + entity.Handle + ": " + ex.Message);
                        }
                    }

                    tr.Commit();
                }
                return results;
            }
            catch (Exception ex)
            {
                // Transaction rolled back: nothing was applied.
                for (int i = 0; i < results.Length; i++) results[i] = false;
                _log.Warn("Adjust batch failed: " + ex.Message);
                return results;
            }
        }

        private static void ApplyAdjustment(AcDb.Entity ent, FitAdjustment adjustment)
        {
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
