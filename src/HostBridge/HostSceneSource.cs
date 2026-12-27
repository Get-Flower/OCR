using System;
using System.Collections.Generic;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;
using OcrCad.Core.Scene;

namespace OcrCad.HostBridge
{
    /// <summary>
    /// Reads the drawing content inside the region into a host-neutral Scene (region-local UCS 2D):
    /// lines, lightweight polylines (bulge arcs), arcs, circles, ellipses, recursively expanded blocks,
    /// hatch/spline through IHostQuirks. Text entities become occluders and are never OCR targets.
    /// </summary>
    public sealed class HostSceneSource : ISceneSource
    {
        private const int MaxBlockDepth = 8;
        private const int MaxArcSegments = 512;

        private readonly IHostQuirks _quirks;
        private readonly IUserMessenger _messages;
        private readonly ILog _log;

        public HostSceneSource(IHostQuirks quirks, IUserMessenger messages, ILog log)
        {
            _quirks = quirks;
            _messages = messages;
            _log = log ?? NullLog.Instance;
        }

        public SceneCapture Capture(RegionContext region, SceneOptions options)
        {
            var scene = new Scene();
            var sourceHandles = new List<string>();
            var sourceFingerprints = new List<string>();
            if (region == null) return new SceneCapture(scene, sourceHandles, sourceFingerprints);

            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null)
            {
                scene.AddWarning("No active document.");
                return new SceneCapture(scene, sourceHandles, sourceFingerprints);
            }

            AcDb.Database db = doc.Database;
            AcEd.Editor editor = doc.Editor;

            AcGe.Matrix3d ucs = AcGe.Matrix3d.Identity;
            try
            {
                ucs = editor.CurrentUserCoordinateSystem;
            }
            catch
            {
                // fall back to WCS
            }

            AcGe.Matrix3d inverse = ucs.Inverse();
            double planeZ = region.WcsCorner1.Z;

            Pt2 Map(AcGe.Point3d wcsPoint)
            {
                AcGe.Point3d u = wcsPoint.TransformBy(inverse);
                return new Pt2(u.X - region.UcsMin.X, u.Y - region.UcsMin.Y);
            }

            var ctx = new CaptureContext
            {
                Region = region,
                Options = options ?? new SceneOptions(),
                Scene = scene,
                Map = Map,
                PlaneZ = planeZ,
                InverseUcs = inverse,
                RotatedUcs = HasRotation(inverse),
                WcsBounds = new Rect2(
                    Math.Min(region.WcsCorner1.X, region.WcsCorner2.X),
                    Math.Min(region.WcsCorner1.Y, region.WcsCorner2.Y),
                    Math.Max(region.WcsCorner1.X, region.WcsCorner2.X),
                    Math.Max(region.WcsCorner1.Y, region.WcsCorner2.Y)),
                SourceHandles = sourceHandles,
                SourceFingerprints = sourceFingerprints,
                TargetLayer = (options != null && !string.IsNullOrEmpty(options.TargetLayer)) ? options.TargetLayer : "OCR_TEXT"
            };

            using (AcDb.Transaction tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    var space = (AcDb.BlockTableRecord)tr.GetObject(db.CurrentSpaceId, AcDb.OpenMode.ForRead);
                    foreach (AcDb.ObjectId id in space)
                    {
                        AcDb.Entity entity = tr.GetObject(id, AcDb.OpenMode.ForRead) as AcDb.Entity;
                        if (entity == null) continue;
                        ProcessTopLevel(ctx, tr, entity);
                    }

                    tr.Commit();
                }
                catch (Exception ex)
                {
                    scene.AddWarning("Scene capture failed: " + ex.Message);
                    _log.Error("Scene capture failed", ex);
                }
            }

            return new SceneCapture(scene, sourceHandles, sourceFingerprints);
        }

        private void ProcessTopLevel(CaptureContext ctx, AcDb.Transaction tr, AcDb.Entity entity)
        {
            if (entity is AcDb.Viewport) return;
            if (!IsVisibleInDrawing(tr, entity, false)) return;

            // Infinite lines have no finite extents; clip them directly to the region and never
            // record them as cleanable sources.
            if (entity is AcDb.Xline xline)
            {
                AddInfiniteLine(ctx, xline.BasePoint, xline.UnitDir, AcGe.Matrix3d.Identity, false);
                return;
            }

            if (entity is AcDb.Ray ray)
            {
                AddInfiniteLine(ctx, ray.BasePoint, ray.UnitDir, AcGe.Matrix3d.Identity, true);
                return;
            }

            Rect2 wcsExtents;
            if (!TryGetExtents(entity, out wcsExtents))
            {
                if (IsTextEntity(entity)) return;
                ctx.Scene.AddWarning("Skipped " + entity.GetType().Name + ": extents unavailable");
                return;
            }

            // Cheap WCS prefilter: an entity whose WCS AABB misses the picked region's WCS AABB
            // cannot intersect the region under any UCS.
            if (!ctx.WcsBounds.Intersects(wcsExtents)) return;

            Rect2 localExtents;
            if (!TryGetLocalExtents(ctx, entity, AcGe.Matrix3d.Identity, wcsExtents, out localExtents)) return;

            if (IsTextEntity(entity))
            {
                AddOccluder(ctx, localExtents);
                return;
            }

            // Region membership is tested in the region-local UCS frame using the exact UCS box of
            // the entity, so a rotated UCS neither records out-of-region entities as OCRTEXT_CLEAN
            // targets nor misses in-region entities near the boundary.
            if (!ctx.Region.LocalRect.Intersects(localExtents)) return;

            if (IsSourceCandidate(ctx, tr, entity, localExtents))
            {
                ctx.SourceHandles.Add(SafeHandle(entity));
                ctx.SourceFingerprints.Add(EntityFingerprints.Of(entity));
            }

            ProcessEntity(ctx, tr, entity, AcGe.Matrix3d.Identity, 0);
        }

        private void ProcessEntity(CaptureContext ctx, AcDb.Transaction tr, AcDb.Entity entity, AcGe.Matrix3d xform, int depth, bool addTextOccluders = true)
        {
            if (entity == null) return;

            if (IsTextEntity(entity))
            {
                if (addTextOccluders)
                {
                    Rect2 textExtents;
                    if (TryGetExtents(entity, out textExtents)) AddEntityOccluder(ctx, entity, xform, textExtents);
                }
                return;
            }

            if (entity is AcDb.RasterImage)
            {
                Rect2 imageExtents;
                if (TryGetExtents(entity, out imageExtents)) AddEntityOccluder(ctx, entity, xform, imageExtents);
                string label = entity is AcDb.Wipeout ? "Wipeout" : "Raster image";
                ctx.Scene.AddWarning(label + " captured as occluder (handle " + SafeHandle(entity) + ")");
                return;
            }

            if (entity is AcDb.Dimension dimension)
            {
                ExpandDimension(ctx, tr, dimension, xform, depth);
                return;
            }

            if (entity is AcDb.MLeader mleader)
            {
                Rect2 mleaderExtents;
                if (TryGetExtents(entity, out mleaderExtents)) AddEntityOccluder(ctx, mleader, xform, mleaderExtents);
                ctx.Scene.AddWarning("MLeader captured as occluder only (handle " + SafeHandle(mleader) + ")");
                return;
            }

            if (entity is AcDb.Leader leader)
            {
                AddLeader(ctx, leader, xform);
                return;
            }

            if (entity is AcDb.Line line)
            {
                ctx.Scene.AddStroke(new[]
                {
                    ctx.Map(line.StartPoint.TransformBy(xform)),
                    ctx.Map(line.EndPoint.TransformBy(xform))
                });
                return;
            }

            if (entity is AcLwPolyline lwp)
            {
                AddLwPolyline(ctx, lwp, xform);
                return;
            }

            if (entity is AcDb.Polyline2d poly2d)
            {
                AddPolyline2d(ctx, tr, poly2d, xform);
                return;
            }

            if (entity is AcDb.Polyline3d poly3d)
            {
                AddPolyline3d(ctx, tr, poly3d, xform);
                return;
            }

            if (entity is AcDb.Arc arc)
            {
                double radius = arc.Radius * TransformScale(xform);
                AddArcOrCircle(ctx, arc.Center.TransformBy(xform), radius, arc.StartAngle, arc.EndAngle, AngleOffset(xform), false);
                return;
            }

            if (entity is AcDb.Circle circle)
            {
                double radius = circle.Radius * TransformScale(xform);
                AddArcOrCircle(ctx, circle.Center.TransformBy(xform), radius, 0.0, Math.PI * 2.0, AngleOffset(xform), true);
                return;
            }

            if (entity is AcDb.Ellipse ellipse)
            {
                AddEllipse(ctx, ellipse, xform);
                return;
            }

            if (entity is AcDb.Solid solid)
            {
                AddSolid(ctx, xform, delegate(int index) { return solid.GetPointAt((short)index); });
                return;
            }

            if (entity is AcDb.Trace trace)
            {
                AddSolid(ctx, xform, delegate(int index) { return trace.GetPointAt((short)index); });
                return;
            }

            if (entity is AcDb.Xline xline)
            {
                AddInfiniteLine(ctx, xline.BasePoint, xline.UnitDir, xform, false);
                return;
            }

            if (entity is AcDb.Ray ray)
            {
                AddInfiniteLine(ctx, ray.BasePoint, ray.UnitDir, xform, true);
                return;
            }

            if (entity is AcDb.BlockReference blockRef)
            {
                ExpandBlock(ctx, tr, blockRef, xform, depth, addTextOccluders);
                return;
            }

            if (entity is AcDb.Hatch hatch)
            {
                var loops = new List<List<Pt2>>();
                bool ok = false;
                try
                {
                    ok = _quirks.TryReadHatchLoops(hatch, xform, ctx.Map, ctx.Options.FlattenToleranceUnits, loops);
                }
                catch (Exception ex)
                {
                    _log.Warn("Hatch read failed: " + ex.Message);
                }

                if (ok && loops.Count > 0)
                {
                    var fill = new Fill();
                    fill.Loops.AddRange(loops);
                    ctx.Scene.AddFill(fill);
                }
                else
                {
                    ctx.Scene.AddWarning("Hatch not captured (handle " + SafeHandle(hatch) + ")");
                }

                return;
            }

            if (entity is AcDb.Spline spline)
            {
                var points = new List<Pt2>();
                bool ok = false;
                try
                {
                    ok = _quirks.TryGetSplinePoints(spline, xform, ctx.Map, ctx.Options.FlattenToleranceUnits, points);
                }
                catch (Exception ex)
                {
                    _log.Warn("Spline read failed: " + ex.Message);
                }

                if (ok && points.Count >= 2)
                {
                    ctx.Scene.AddStroke(points);
                }
                else
                {
                    ctx.Scene.AddWarning("Spline not captured (handle " + SafeHandle(spline) + ")");
                }

                return;
            }

            ctx.Scene.AddWarning("Unsupported entity " + entity.GetType().Name + " (handle " + SafeHandle(entity) + ")");
        }

        private void AddLwPolyline(CaptureContext ctx, AcLwPolyline lwp, AcGe.Matrix3d xform)
        {
            int count = lwp.NumberOfVertices;
            if (count < 2) return;

            bool closed = lwp.Closed;
            double elevation = lwp.Elevation;
            double tol = Math.Max(ctx.Options.FlattenToleranceUnits, 1e-9);
            var points = new List<Pt2>(count * 2);

            Pt2 MapVertex(AcGe.Point2d p)
            {
                return ctx.Map(new AcGe.Point3d(p.X, p.Y, elevation).TransformBy(xform));
            }

            for (int i = 0; i < count; i++)
            {
                AcGe.Point2d p1 = lwp.GetPoint2dAt(i);
                points.Add(MapVertex(p1));

                bool hasNext = closed || i < count - 1;
                if (!hasNext) continue;

                AcGe.Point2d p2 = lwp.GetPoint2dAt((i + 1) % count);
                double bulge = lwp.GetBulgeAt(i);
                if (Math.Abs(bulge) < 1e-9) continue;

                AppendBulgeArc(points, p1, p2, bulge, tol, elevation, xform, ctx.Map);
            }

            ctx.Scene.AddStroke(points, closed);
        }

        private void AddPolyline2d(CaptureContext ctx, AcDb.Transaction tr, AcDb.Polyline2d poly, AcGe.Matrix3d xform)
        {
            var vertices = new List<AcDb.Vertex2d>();
            foreach (object item in poly)
            {
                var vertex = item as AcDb.Vertex2d;
                if (vertex == null && item is AcDb.ObjectId vertexId)
                {
                    vertex = tr.GetObject(vertexId, AcDb.OpenMode.ForRead) as AcDb.Vertex2d;
                }

                if (vertex != null) vertices.Add(vertex);
            }

            if (vertices.Count < 2) return;

            bool closed = poly.Closed;
            double tol = Math.Max(ctx.Options.FlattenToleranceUnits, 1e-9);
            var points = new List<Pt2>(vertices.Count * 2);

            for (int i = 0; i < vertices.Count; i++)
            {
                AcDb.Vertex2d vertex = vertices[i];
                AcGe.Point3d position = vertex.Position;
                points.Add(ctx.Map(position.TransformBy(xform)));

                bool hasNext = closed || i < vertices.Count - 1;
                if (!hasNext) continue;
                if (Math.Abs(vertex.Bulge) < 1e-9) continue;

                AcDb.Vertex2d next = vertices[(i + 1) % vertices.Count];
                AppendBulgeArc(
                    points,
                    new AcGe.Point2d(position.X, position.Y),
                    new AcGe.Point2d(next.Position.X, next.Position.Y),
                    vertex.Bulge,
                    tol,
                    position.Z,
                    xform,
                    ctx.Map);
            }

            ctx.Scene.AddStroke(points, closed);
        }

        private void AddPolyline3d(CaptureContext ctx, AcDb.Transaction tr, AcDb.Polyline3d poly, AcGe.Matrix3d xform)
        {
            var points = new List<Pt2>();
            foreach (object item in poly)
            {
                var vertex = item as AcDb.PolylineVertex3d;
                if (vertex == null && item is AcDb.ObjectId vertexId)
                {
                    vertex = tr.GetObject(vertexId, AcDb.OpenMode.ForRead) as AcDb.PolylineVertex3d;
                }

                if (vertex != null) points.Add(ctx.Map(vertex.Position.TransformBy(xform)));
            }

            if (points.Count >= 2)
            {
                ctx.Scene.AddStroke(points, poly.Closed);
            }
        }

        private void AddSolid(CaptureContext ctx, AcGe.Matrix3d xform, Func<int, AcGe.Point3d> getPoint)
        {
            // DXF/SOLID vertex order is 0, 1, 3, 2 around the perimeter.
            int[] order = { 0, 1, 3, 2 };
            var loop = new List<Pt2>(4);
            for (int i = 0; i < order.Length; i++)
            {
                loop.Add(ctx.Map(getPoint(order[i]).TransformBy(xform)));
            }

            var fill = new Fill();
            fill.Loops.Add(loop);
            ctx.Scene.AddFill(fill);
        }

        private void AddInfiniteLine(CaptureContext ctx, AcGe.Point3d basePoint, AcGe.Vector3d direction, AcGe.Matrix3d xform, bool isRay)
        {
            AcGe.Point3d p0 = new AcGe.Point3d(
                basePoint.X + direction.X,
                basePoint.Y + direction.Y,
                basePoint.Z + direction.Z);
            Pt2 a = ctx.Map(basePoint.TransformBy(xform));
            Pt2 b = ctx.Map(p0.TransformBy(xform));
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12) return;

            double tMin = isRay ? 0.0 : double.NegativeInfinity;
            double tMax = double.PositiveInfinity;
            if (!ClipAxis(a.X, dx, 0.0, ctx.Region.WidthUcs, ref tMin, ref tMax)) return;
            if (!ClipAxis(a.Y, dy, 0.0, ctx.Region.HeightUcs, ref tMin, ref tMax)) return;
            if (!(tMax > tMin)) return;

            var points = new List<Pt2>(2)
            {
                new Pt2(a.X + dx * tMin, a.Y + dy * tMin),
                new Pt2(a.X + dx * tMax, a.Y + dy * tMax)
            };
            ctx.Scene.AddStroke(points);
        }

        private static bool ClipAxis(double origin, double direction, double min, double max, ref double tMin, ref double tMax)
        {
            if (Math.Abs(direction) < 1e-15)
            {
                return origin >= min && origin <= max;
            }

            double t1 = (min - origin) / direction;
            double t2 = (max - origin) / direction;
            if (t1 > t2)
            {
                double swap = t1;
                t1 = t2;
                t2 = swap;
            }

            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            return tMax >= tMin;
        }

        private static void AppendBulgeArc(
            List<Pt2> output,
            AcGe.Point2d p1,
            AcGe.Point2d p2,
            double bulge,
            double tolerance,
            double elevation,
            AcGe.Matrix3d xform,
            Func<AcGe.Point3d, Pt2> map)
        {
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord < 1e-12) return;

            double theta = 4.0 * Math.Atan(bulge);
            double h = (chord * 0.5) / Math.Tan(theta * 0.5);
            double mx = (p1.X + p2.X) * 0.5;
            double my = (p1.Y + p2.Y) * 0.5;
            double cx = mx - (dy / chord) * h;
            double cy = my + (dx / chord) * h;
            double radius = Math.Sqrt((p1.X - cx) * (p1.X - cx) + (p1.Y - cy) * (p1.Y - cy));
            double startAngle = Math.Atan2(p1.Y - cy, p1.X - cx);

            double step = radius > tolerance ? 2.0 * Math.Acos(Clamp(1.0 - tolerance / radius, -1.0, 1.0)) : Math.PI / 8.0;
            if (step < 1e-4) step = 1e-4;
            int segments = ClampInt((int)Math.Ceiling(Math.Abs(theta) / step), 2, MaxArcSegments);

            for (int k = 1; k < segments; k++)
            {
                double angle = startAngle + theta * k / segments;
                var local = new AcGe.Point3d(cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle), elevation);
                output.Add(map(local.TransformBy(xform)));
            }
        }

        private void AddArcOrCircle(CaptureContext ctx, AcGe.Point3d centerWcs, double radius, double startAngle, double endAngle, double angleOffset, bool closed)
        {
            if (radius <= 0) return;
            double sweep = endAngle - startAngle;
            if (closed)
            {
                sweep = Math.PI * 2.0;
            }
            else
            {
                if (sweep <= 1e-9) sweep += Math.PI * 2.0;
            }

            double tol = Math.Max(ctx.Options.FlattenToleranceUnits, 1e-9);
            double step = radius > tol ? 2.0 * Math.Acos(Clamp(1.0 - tol / radius, -1.0, 1.0)) : Math.PI / 8.0;
            if (step < 1e-4) step = 1e-4;
            int segments = ClampInt((int)Math.Ceiling(sweep / step), closed ? 12 : 2, MaxArcSegments);

            var points = new List<Pt2>(segments + 1);
            int last = closed ? segments - 1 : segments;
            for (int k = 0; k <= last; k++)
            {
                double angle = startAngle + angleOffset + sweep * k / segments;
                var world = new AcGe.Point3d(
                    centerWcs.X + radius * Math.Cos(angle),
                    centerWcs.Y + radius * Math.Sin(angle),
                    centerWcs.Z);
                points.Add(ctx.Map(world));
            }

            ctx.Scene.AddStroke(points, closed);
        }

        private void AddEllipse(CaptureContext ctx, AcDb.Ellipse ellipse, AcGe.Matrix3d xform)
        {
            AcGe.Point3d center = ellipse.Center;
            double majorX = ellipse.MajorAxis.X, majorY = ellipse.MajorAxis.Y, majorZ = ellipse.MajorAxis.Z;
            double minorX = ellipse.MinorAxis.X, minorY = ellipse.MinorAxis.Y, minorZ = ellipse.MinorAxis.Z;
            double start, end;
            _quirks.GetEllipseParameters(ellipse, out start, out end);
            double sweep = end - start;
            if (sweep <= 1e-9) sweep += Math.PI * 2.0;
            bool full = Math.Abs(sweep - Math.PI * 2.0) < 1e-6;
            int segments = ClampInt((int)Math.Ceiling(sweep / (Math.PI / 24.0)), 24, 256);

            // ZWCAD MajorAxis / MinorAxis are center-to-axis-endpoint vectors whose lengths already
            // equal MajorRadius / MinorRadius; do not multiply them by the radii again.
            var points = new List<Pt2>(segments + 1);
            int last = full ? segments - 1 : segments;
            for (int k = 0; k <= last; k++)
            {
                double t = start + sweep * k / segments;
                double cos = Math.Cos(t);
                double sin = Math.Sin(t);
                var local = new AcGe.Point3d(
                    center.X + majorX * cos + minorX * sin,
                    center.Y + majorY * cos + minorY * sin,
                    center.Z + majorZ * cos + minorZ * sin);
                points.Add(ctx.Map(local.TransformBy(xform)));
            }

            ctx.Scene.AddStroke(points, full);
        }

        private void ExpandBlock(CaptureContext ctx, AcDb.Transaction tr, AcDb.BlockReference blockRef, AcGe.Matrix3d parentXform, int depth, bool addTextOccluders = true)
        {
            // Attached attributes are displayed editable text and therefore act as occluders.
            try
            {
                if (addTextOccluders)
                foreach (AcDb.ObjectId attributeId in blockRef.AttributeCollection)
                {
                    var attribute = tr.GetObject(attributeId, AcDb.OpenMode.ForRead) as AcDb.AttributeReference;
                    if (attribute == null || attribute.Invisible) continue;
                    if (!IsVisibleInDrawing(tr, attribute, true)) continue;
                    Rect2 attributeExtents;
                    if (TryGetExtents(attribute, out attributeExtents))
                    {
                        AddEntityOccluder(ctx, attribute, parentXform, attributeExtents);
                    }
                }
            }
            catch (Exception ex)
            {
                ctx.Scene.AddWarning("Block attributes unavailable (handle " + SafeHandle(blockRef) + "): " + ex.Message);
            }

            // Row-vector convention: inner block transform first, then the parent transform.
            AcGe.Matrix3d xform = blockRef.BlockTransform * parentXform;
            ExpandBlockRecord(ctx, tr, blockRef.BlockTableRecord, xform, depth, "Block", SafeHandle(blockRef), addTextOccluders);
        }

        private void ExpandDimension(CaptureContext ctx, AcDb.Transaction tr, AcDb.Dimension dimension, AcGe.Matrix3d parentXform, int depth)
        {
            try
            {
                AcDb.ObjectId blockId = dimension.DimBlockId;
                if (blockId.IsNull || !blockId.IsValid)
                {
                    ctx.Scene.AddWarning("Dimension block unavailable (handle " + SafeHandle(dimension) + ")");
                    return;
                }

                // Anonymous dimension block geometry is stored in the dimension's owner space.
                // Dimension text inside *D blocks is never rendered as vector strokes, so do not paint
                // white occluders over its box (that would only erase overlapping strokes beneath it).
                ExpandBlockRecord(ctx, tr, blockId, parentXform, depth, "Dimension", SafeHandle(dimension), false);
            }
            catch (Exception ex)
            {
                ctx.Scene.AddWarning("Dimension geometry unavailable (handle " + SafeHandle(dimension) + "): " + ex.Message);
            }
        }

        private void ExpandBlockRecord(
            CaptureContext ctx,
            AcDb.Transaction tr,
            AcDb.ObjectId blockId,
            AcGe.Matrix3d xform,
            int depth,
            string ownerKind,
            string ownerHandle,
            bool addTextOccluders = true)
        {
            if (depth >= MaxBlockDepth)
            {
                ctx.Scene.AddWarning(ownerKind + " nesting too deep (handle " + ownerHandle + ")");
                return;
            }

            AcDb.BlockTableRecord definition;
            try
            {
                definition = tr.GetObject(blockId, AcDb.OpenMode.ForRead) as AcDb.BlockTableRecord;
            }
            catch (Exception ex)
            {
                ctx.Scene.AddWarning(ownerKind + " definition unavailable (handle " + ownerHandle + "): " + ex.Message);
                return;
            }

            if (definition == null) return;
            if (definition.IsFromExternalReference)
            {
                ctx.Scene.AddWarning("Xref block skipped: " + definition.Name);
                return;
            }

            // Anonymous dimension blocks live in the same coordinate space as their dimension, so
            // their children are already in the owner space; block references use the accumulated
            // transform computed by ExpandBlock.
            foreach (AcDb.ObjectId id in definition)
            {
                AcDb.Entity child = tr.GetObject(id, AcDb.OpenMode.ForRead) as AcDb.Entity;
                if (child == null) continue;
                if (!IsVisibleInDrawing(tr, child, true)) continue;
                ProcessEntity(ctx, tr, child, xform, depth + 1, addTextOccluders);
            }
        }

        private void AddLeader(CaptureContext ctx, AcDb.Leader leader, AcGe.Matrix3d xform)
        {
            try
            {
                double lo = leader.StartParam;
                double hi = leader.EndParam;
                if (!(hi > lo)) return;

                int segments = ClampInt(Math.Max(16, leader.NumVertices * 16), 16, MaxArcSegments);
                var points = new List<Pt2>(segments + 1);
                for (int k = 0; k <= segments; k++)
                {
                    double t = lo + (hi - lo) * k / segments;
                    points.Add(ctx.Map(leader.GetPointAtParameter(t).TransformBy(xform)));
                }

                ctx.Scene.AddStroke(points);
            }
            catch (Exception ex)
            {
                ctx.Scene.AddWarning("Leader not captured (handle " + SafeHandle(leader) + "): " + ex.Message);
            }
        }

        private static bool IsTextEntity(AcDb.Entity entity)
        {
            return entity is AcDb.DBText || entity is AcDb.MText || entity is AcDb.AttributeReference;
        }

        private static bool IsVisibleInDrawing(AcDb.Transaction tr, AcDb.Entity entity, bool insideBlock)
        {
            if (entity == null) return false;
            try
            {
                if (!entity.Visible) return false;
            }
            catch
            {
                // Visible is optional on some proxy entities; layer state still applies.
            }

            try
            {
                string layer = entity.Layer;
                if (insideBlock && string.Equals(layer, "0", StringComparison.Ordinal)) return true;
                var layerRecord = tr.GetObject(entity.LayerId, AcDb.OpenMode.ForRead) as AcDb.LayerTableRecord;
                if (layerRecord == null) return true;
                return !layerRecord.IsOff && !layerRecord.IsFrozen;
            }
            catch
            {
                return true;
            }
        }

        private bool IsSourceCandidate(CaptureContext ctx, AcDb.Transaction tr, AcDb.Entity entity, Rect2 localExtents)
        {
            if (!ctx.Region.LocalRect.ContainsRect(localExtents, 1e-6)) return false;
            if (entity is AcDb.RasterImage || entity is AcDb.Dimension || entity is AcDb.MLeader || entity is AcDb.Leader)
            {
                return false;
            }

            try
            {
                string layer = entity.Layer;
                if (string.Equals(layer, ctx.TargetLayer, StringComparison.OrdinalIgnoreCase)) return false;

                var layerRecord = tr.GetObject(entity.LayerId, AcDb.OpenMode.ForRead) as AcDb.LayerTableRecord;
                if (layerRecord == null) return false;
                if (layerRecord.IsLocked || layerRecord.IsOff || layerRecord.IsFrozen) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetExtents(AcDb.Entity entity, out Rect2 extents)
        {
            extents = new Rect2(0, 0, -1, -1);
            try
            {
                var e = entity.GeometricExtents;
                extents = new Rect2(e.MinPoint.X, e.MinPoint.Y, e.MaxPoint.X, e.MaxPoint.Y);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static Rect2 MapWcsRect(CaptureContext ctx, Rect2 wcsExtents, AcGe.Matrix3d xform)
        {
            var corners = new[]
            {
                new AcGe.Point3d(wcsExtents.MinX, wcsExtents.MinY, ctx.PlaneZ),
                new AcGe.Point3d(wcsExtents.MaxX, wcsExtents.MinY, ctx.PlaneZ),
                new AcGe.Point3d(wcsExtents.MaxX, wcsExtents.MaxY, ctx.PlaneZ),
                new AcGe.Point3d(wcsExtents.MinX, wcsExtents.MaxY, ctx.PlaneZ)
            };
            var mapped = new Pt2[4];
            for (int i = 0; i < 4; i++) mapped[i] = ctx.Map(corners[i].TransformBy(xform));
            return Rect2.FromPoints(mapped);
        }

        private static void AddEntityOccluder(CaptureContext ctx, AcDb.Entity entity, AcGe.Matrix3d xform, Rect2 wcsExtents)
        {
            Rect2 localExtents;
            if (TryGetLocalExtents(ctx, entity, xform, wcsExtents, out localExtents)) AddOccluder(ctx, localExtents);
        }

        /// <summary>
        /// Exact region-local UCS box of an entity (through its block transform chain, if any).
        /// When the UCS or the transform chain is rotated, the box of a transformed copy is used;
        /// mapping the WCS AABB corners would overestimate it and misclassify entities near the
        /// region boundary. Falls back to the WCS box mapping when a transformed copy is unavailable.
        /// </summary>
        private static bool TryGetLocalExtents(CaptureContext ctx, AcDb.Entity entity, AcGe.Matrix3d xform, Rect2 wcsExtents, out Rect2 localExtents)
        {
            if (ctx.RotatedUcs || HasRotation(xform))
            {
                AcDb.Entity copy = null;
                try
                {
                    // Row-vector convention: apply the block transform first, then WCS -> UCS.
                    copy = entity.GetTransformedCopy(xform * ctx.InverseUcs) as AcDb.Entity;
                    if (copy != null)
                    {
                        var extents = copy.GeometricExtents;
                        var box = new Rect2(
                            extents.MinPoint.X - ctx.Region.UcsMin.X,
                            extents.MinPoint.Y - ctx.Region.UcsMin.Y,
                            extents.MaxPoint.X - ctx.Region.UcsMin.X,
                            extents.MaxPoint.Y - ctx.Region.UcsMin.Y);
                        if (!box.IsEmpty)
                        {
                            localExtents = box;
                            return true;
                        }
                    }
                }
                catch
                {
                    // fall back to mapping the WCS box below
                }
                finally
                {
                    if (copy != null)
                    {
                        try { copy.Dispose(); }
                        catch { }
                    }
                }
            }

            localExtents = MapWcsRect(ctx, wcsExtents, xform);
            return true;
        }

        private static bool HasRotation(AcGe.Matrix3d matrix)
        {
            AcGe.Point3d origin = new AcGe.Point3d(0, 0, 0).TransformBy(matrix);
            AcGe.Point3d ex = new AcGe.Point3d(1, 0, 0).TransformBy(matrix);
            double dx = ex.X - origin.X;
            double dy = ex.Y - origin.Y;
            return Math.Abs(dy) > 1e-9 || Math.Abs(dx - 1.0) > 1e-9;
        }

        private static void AddOccluder(CaptureContext ctx, Rect2 localRect)
        {
            Rect2 clipped = localRect.Intersect(ctx.Region.LocalRect);
            ctx.Scene.AddOccluder(clipped);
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

        private static double TransformScale(AcGe.Matrix3d matrix)
        {
            AcGe.Point3d origin = new AcGe.Point3d(0, 0, 0).TransformBy(matrix);
            AcGe.Point3d ex = new AcGe.Point3d(1, 0, 0).TransformBy(matrix);
            double dx = ex.X - origin.X, dy = ex.Y - origin.Y, dz = ex.Z - origin.Z;
            double scale = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return scale > 1e-12 ? scale : 1.0;
        }

        private static double AngleOffset(AcGe.Matrix3d matrix)
        {
            AcGe.Point3d origin = new AcGe.Point3d(0, 0, 0).TransformBy(matrix);
            AcGe.Point3d ex = new AcGe.Point3d(1, 0, 0).TransformBy(matrix);
            double dx = ex.X - origin.X, dy = ex.Y - origin.Y;
            if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12) return 0.0;
            return Math.Atan2(dy, dx);
        }

        private static double Clamp(double value, double lo, double hi)
        {
            return value < lo ? lo : (value > hi ? hi : value);
        }

        private static int ClampInt(int value, int lo, int hi)
        {
            return value < lo ? lo : (value > hi ? hi : value);
        }

        private sealed class CaptureContext
        {
            public RegionContext Region;
            public SceneOptions Options;
            public Scene Scene;
            public Func<AcGe.Point3d, Pt2> Map;
            public double PlaneZ;
            public AcGe.Matrix3d InverseUcs;
            public bool RotatedUcs;
            public Rect2 WcsBounds;
            public List<string> SourceHandles;
            public List<string> SourceFingerprints;
            public string TargetLayer;
        }
    }
}
