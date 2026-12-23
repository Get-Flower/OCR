using System;
using System.Collections.Generic;
using System.Globalization;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;

namespace OcrCad.HostBridge
{
    /// <summary>Creates per-line DBText / MText entities in a single transaction. Used by OCRTEXT write-back (M2).</summary>
    public sealed class HostTextEmitter : ITextEmitter
    {
        private readonly IHostQuirks _quirks;
        private readonly IStyleServices _styles;
        private readonly ILog _log;

        public HostTextEmitter(IHostQuirks quirks, IStyleServices styles, ILog log)
        {
            _quirks = quirks;
            _styles = styles;
            _log = log ?? NullLog.Instance;
        }

        public IReadOnlyList<EntityRef> Emit(IReadOnlyList<TextSpec> specs, EmitOptions options)
        {
            var created = new List<EntityRef>();
            if (specs == null || specs.Count == 0) return created;
            if (options == null || options.Region == null) throw new ArgumentException("EmitOptions.Region is required.", "options");

            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null) throw new InvalidOperationException("No active document.");
            AcDb.Database db = doc.Database;

            _styles.EnsureLayer(options.Layer, 7);
            _styles.EnsureTextStyle(options.TextStyle, string.IsNullOrEmpty(options.TextStylePreset) ? "ttf-simsun" : options.TextStylePreset);

            AcGe.Matrix3d ucs = AcGe.Matrix3d.Identity;
            try
            {
                ucs = doc.Editor.CurrentUserCoordinateSystem;
            }
            catch
            {
                // fall back to WCS
            }

            using (doc.LockDocument())
            using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
            {
                var styleTable = (AcDb.TextStyleTable)tr.GetObject(db.TextStyleTableId, AcDb.OpenMode.ForRead);
                if (!styleTable.Has(options.TextStyle))
                {
                    throw new InvalidOperationException("Text style not available: " + options.TextStyle);
                }

                AcDb.ObjectId styleId = styleTable[options.TextStyle];
                var space = (AcDb.BlockTableRecord)tr.GetObject(db.CurrentSpaceId, AcDb.OpenMode.ForWrite);

                for (int i = 0; i < specs.Count; i++)
                {
                    TextSpec spec = specs[i];
                    if (spec == null || string.IsNullOrEmpty(spec.Text)) continue;

                    AcGe.Point3d location = MapLocalToWcs(options.Region, spec.CenterUcs, ucs);
                    double rotation = spec.AngleRad + options.UcsRotationRad;
                    AcDb.Entity entity;

                    if (spec.UseMText)
                    {
                        var mtext = new AcDb.MText
                        {
                            Contents = EscapeMTextPreservingStacks(spec.Text),
                            TextHeight = spec.InitialHeight <= 0 ? 1.0 : spec.InitialHeight,
                            Width = spec.InkWidth <= 0 ? 0.0 : spec.InkWidth,
                            Location = location,
                            Rotation = rotation,
                            Attachment = AcDb.AttachmentPoint.MiddleCenter,
                            Layer = options.Layer,
                            TextStyleId = styleId
                        };
                        entity = mtext;
                    }
                    else
                    {
                        var text = new AcDb.DBText
                        {
                            TextString = spec.Text,
                            Height = spec.InitialHeight <= 0 ? 1.0 : spec.InitialHeight,
                            WidthFactor = spec.InitialWidthFactor <= 0 ? 1.0 : spec.InitialWidthFactor,
                            Rotation = rotation,
                            Layer = options.Layer,
                            TextStyleId = styleId,
                            HorizontalMode = AcDb.TextHorizontalMode.TextCenter,
                            VerticalMode = AcDb.TextVerticalMode.TextVerticalMid,
                            AlignmentPoint = location
                        };
                        entity = text;
                    }

                    space.AppendEntity(entity);
                    tr.AddNewlyCreatedDBObject(entity, true);
                    created.Add(new EntityRef(SafeHandle(entity)));
                }

                tr.Commit();
            }

            _log.Info("Emit created " + created.Count.ToString(CultureInfo.InvariantCulture) + " entities on layer " + options.Layer);
            return created;
        }

        /// <summary>Escapes MText control characters (backslash, braces) while keeping generated \S...; stacks intact.</summary>
        public static string EscapeMTextPreservingStacks(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new System.Text.StringBuilder(text.Length + 8);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length && text[i + 1] == 'S')
                {
                    int end = text.IndexOf(';', i + 2);
                    if (end > i)
                    {
                        sb.Append(text, i, end - i + 1);
                        i = end + 1;
                        continue;
                    }
                }

                if (c == '\\' && i + 1 < text.Length && (text[i + 1] == '\\' || text[i + 1] == '{' || text[i + 1] == '}'))
                {
                    sb.Append(c);
                    sb.Append(text[i + 1]);
                    i += 2;
                    continue;
                }

                if (c == '\\') sb.Append("\\\\");
                else if (c == '{') sb.Append("\\{");
                else if (c == '}') sb.Append("\\}");
                else sb.Append(c);
                i++;
            }

            return sb.ToString();
        }

        private static AcGe.Point3d MapLocalToWcs(RegionContext region, Pt2 localUcs, AcGe.Matrix3d ucs)
        {
            var ucsPoint = new AcGe.Point3d(localUcs.X + region.UcsMin.X, localUcs.Y + region.UcsMin.Y, 0.0);
            return ucsPoint.TransformBy(ucs);
        }

        private static string SafeHandle(AcDb.DBObject obj)
        {
            try
            {
                return obj.Handle.ToString();
            }
            catch
            {
                return "?";
            }
        }
    }
}
