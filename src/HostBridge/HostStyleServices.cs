using System;
using System.Reflection;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Ports;

namespace OcrCad.HostBridge
{
    /// <summary>Creates the target layer and text style on demand. Existing records are never overwritten.</summary>
    public sealed class HostStyleServices : IStyleServices
    {
        private readonly IHostQuirks _quirks;
        private readonly ILog _log;

        public HostStyleServices(IHostQuirks quirks, ILog log)
        {
            _quirks = quirks;
            _log = log ?? NullLog.Instance;
        }

        public void EnsureLayer(string layer, int colorIndex)
        {
            if (string.IsNullOrEmpty(layer)) return;
            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null) return;
            AcDb.Database db = doc.Database;

            try
            {
                using (doc.LockDocument())
                using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
                {
                    var table = (AcDb.LayerTable)tr.GetObject(db.LayerTableId, AcDb.OpenMode.ForRead);
                    if (table.Has(layer))
                    {
                        tr.Commit();
                        return;
                    }

                    var tableForWrite = (AcDb.LayerTable)tr.GetObject(db.LayerTableId, AcDb.OpenMode.ForWrite);
                    var record = new AcDb.LayerTableRecord
                    {
                        Name = layer,
                        Color = AcColor.FromColorIndex(AcColorMethod.ByAci, (short)colorIndex)
                    };
                    tableForWrite.Add(record);
                    tr.AddNewlyCreatedDBObject(record, true);
                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Warn("EnsureLayer failed (" + layer + "): " + ex.Message);
            }
        }

        public void EnsureTextStyle(string textStyle, string preset)
        {
            if (string.IsNullOrEmpty(textStyle)) return;
            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null) return;
            AcDb.Database db = doc.Database;

            try
            {
                using (doc.LockDocument())
                using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
                {
                    var table = (AcDb.TextStyleTable)tr.GetObject(db.TextStyleTableId, AcDb.OpenMode.ForRead);
                    if (table.Has(textStyle))
                    {
                        tr.Commit();
                        return;
                    }

                    var tableForWrite = (AcDb.TextStyleTable)tr.GetObject(db.TextStyleTableId, AcDb.OpenMode.ForWrite);
                    var record = new AcDb.TextStyleTableRecord { Name = textStyle };

                    // Presets: ttf-simsun (default, CJK capable), shx-gb (GB SHX pair),
                    // ttf-arial (Latin TrueType) and shx-simplex (Latin SHX).
                    if (string.Equals(preset, "shx-gb", StringComparison.OrdinalIgnoreCase))
                    {
                        var font = new AcFontDescriptor("gbenor.shx", false, false, 0, 0);
                        record.Font = font;
                        PropertyInfo bigFont = typeof(AcDb.TextStyleTableRecord).GetProperty("BigFontFileName", BindingFlags.Public | BindingFlags.Instance);
                        if (bigFont != null && bigFont.CanWrite) bigFont.SetValue(record, "gbcbig.shx", null);
                    }
                    else if (string.Equals(preset, "ttf-arial", StringComparison.OrdinalIgnoreCase))
                    {
                        record.Font = new AcFontDescriptor("Arial", false, false, 0, 34);
                    }
                    else if (string.Equals(preset, "shx-simplex", StringComparison.OrdinalIgnoreCase))
                    {
                        record.Font = new AcFontDescriptor("simplex.shx", false, false, 0, 0);
                    }
                    else
                    {
                        var font = new AcFontDescriptor("SimSun", false, false, 134, 34);
                        record.Font = font;
                    }

                    tableForWrite.Add(record);
                    tr.AddNewlyCreatedDBObject(record, true);
                    tr.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Warn("EnsureTextStyle failed (" + textStyle + "): " + ex.Message);
            }
        }
    }
}
