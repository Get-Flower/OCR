using System;
using System.Collections.Generic;
using System.Globalization;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Ports;

namespace OcrCad.HostBridge
{
    /// <summary>Deletes recorded source handles in one undoable transaction. Used by OCRTEXT_CLEAN (M2).</summary>
    public sealed class HostSourceEraser : ISourceEraser
    {
        private readonly IHostQuirks _quirks;
        private readonly ILog _log;

        public HostSourceEraser(IHostQuirks quirks, ILog log)
        {
            _quirks = quirks;
            _log = log ?? NullLog.Instance;
        }

        public EraseReport Erase(IReadOnlyList<EntityRef> handles, EraseOptions options)
        {
            var report = new EraseReport();
            if (handles == null) return report;
            report.Requested = handles.Count;

            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null)
            {
                report.Skipped = handles.Count;
                report.Reasons.Add("No active drawing.");
                return report;
            }

            AcDb.Database db = doc.Database;

            try
            {
                using (doc.LockDocument())
                using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
                {
                    for (int i = 0; i < handles.Count; i++)
                    {
                        EntityRef handleRef = handles[i];
                        if (handleRef == null || string.IsNullOrEmpty(handleRef.Handle))
                        {
                            Skip(report, "?", "empty handle");
                            continue;
                        }

                        long value;
                        AcDb.ObjectId id;
                        if (!long.TryParse(handleRef.Handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
                            || TryGetId(db, value, out id) == false)
                        {
                            Skip(report, handleRef.Handle, "handle not found");
                            continue;
                        }

                        AcDb.Entity ent = tr.GetObject(id, AcDb.OpenMode.ForWrite) as AcDb.Entity;
                        if (ent == null)
                        {
                            Skip(report, handleRef.Handle, "not an entity");
                            continue;
                        }

                        string layer = ent.Layer;
                        var layerRecord = (AcDb.LayerTableRecord)tr.GetObject(ent.LayerId, AcDb.OpenMode.ForRead);
                        if (layerRecord.IsLocked)
                        {
                            Skip(report, handleRef.Handle, "layer locked: " + layer);
                            continue;
                        }

                        if (options != null && options.SkipModified)
                        {
                            string expected = handleRef.Fingerprint;
                            if (string.IsNullOrEmpty(expected))
                            {
                                Skip(report, handleRef.Handle, "no recorded fingerprint");
                                continue;
                            }

                            string actual = EntityFingerprints.Of(ent);
                            if (!EntityFingerprints.Matches(expected, actual))
                            {
                                Skip(report, handleRef.Handle, "entity modified (expected " + expected + ", actual " + actual + ")");
                                continue;
                            }
                        }

                        ent.Erase();
                        report.Deleted++;
                    }

                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Error("Erase failed", ex);
                report.Reasons.Add("Erase failed: " + ex.Message);
            }

            return report;
        }

        private static void Skip(EraseReport report, string handle, string reason)
        {
            report.Skipped++;
            report.SkippedHandles.Add(handle);
            report.Reasons.Add(handle + ": " + reason);
        }

        private static bool TryGetId(AcDb.Database db, long handleValue, out AcDb.ObjectId id)
        {
            id = AcDb.ObjectId.Null;
            try
            {
                id = db.GetObjectId(false, new AcDb.Handle(handleValue), 0);
                return !id.IsNull;
            }
            catch
            {
                return false;
            }
        }
    }
}
