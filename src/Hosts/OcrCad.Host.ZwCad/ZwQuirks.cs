using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;
using OcrCad.HostBridge;

namespace OcrCad.Host.ZwCad
{
    /// <summary>
    /// ZWCAD 2026 specific hooks. Hatch loops and spline sampling are verified against the metadata of
    /// ZwDatabaseMgd.dll: Hatch.GetLoopAt / HatchLoop.Polyline|Curves and Curve.GetPointAtParameter.
    /// </summary>
    public sealed class ZwQuirks : IHostQuirks
    {
        private const int MaxCurveSegments = 512;
        private const double DuplicateEpsilon = 1e-9;
        private const int MaxSplineDepth = 10;

        public string HostId { get { return HostInfo.HostId; } }
        public string HostVersion { get { return HostInfo.VersionString; } }

        public bool HasReliableExtentsBeforeRegen { get { return false; } }

        public void OnBeforeExtentsRead(AcSv.Document doc)
        {
            try
            {
                doc.Editor.Regen();
            }
            catch
            {
                // regen is best effort
            }
        }

        public bool TryReadHatchLoops(
            AcDb.Hatch hatch,
            AcGe.Matrix3d xform,
            Func<AcGe.Point3d, Pt2> map,
            double toleranceUnits,
            List<List<Pt2>> loops)
        {
            if (hatch == null || loops == null) return false;

            int loopCount;
            try
            {
                loopCount = hatch.NumberOfLoops;
            }
            catch
            {
                return false;
            }

            if (loopCount <= 0) return false;

            double elevation;
            try
            {
                elevation = hatch.Elevation;
            }
            catch
            {
                elevation = 0.0;
            }

            double tolerance = Math.Max(toleranceUnits, 1e-9);
            bool any = false;
            for (int i = 0; i < loopCount; i++)
            {
                try
                {
                    AcDb.HatchLoop loop = hatch.GetLoopAt(i);
                    if (loop == null) continue;

                    var points = new List<Pt2>();
                    if (loop.IsPolyline)
                    {
                        ReadPolylineLoop(loop.Polyline, elevation, tolerance, xform, map, points);
                    }
                    else
                    {
                        ReadCurveLoop(loop.Curves, elevation, tolerance, xform, map, points);
                    }

                    CleanLoop(points);
                    if (points.Count >= 2)
                    {
                        loops.Add(points);
                        any = true;
                    }
                }
                catch
                {
                    // skip a malformed loop; remaining loops still contribute
                }
            }

            return any;
        }

        public bool TryGetSplinePoints(
            AcDb.Spline spline,
            AcGe.Matrix3d xform,
            Func<AcGe.Point3d, Pt2> map,
            double toleranceUnits,
            List<Pt2> points)
        {
            if (spline == null || points == null) return false;

            double start;
            double end;
            try
            {
                start = spline.StartParam;
                end = spline.EndParam;
            }
            catch
            {
                return false;
            }

            if (!(end > start) || double.IsInfinity(end - start)) return false;

            double tolerance = Math.Max(toleranceUnits, 1e-9);
            try
            {
                Func<double, Pt2> evaluate = delegate(double t)
                {
                    AcGe.Point3d world = spline.GetPointAtParameter(t).TransformBy(xform);
                    return map(world);
                };

                Pt2 first = evaluate(start);
                Pt2 last = evaluate(end);
                points.Add(first);
                int appended = 0;
                SampleSpline(evaluate, start, first, end, last, tolerance, 0, points, ref appended);
                return points.Count >= 2;
            }
            catch
            {
                return false;
            }
        }

        public void GetEllipseParameters(AcDb.Ellipse ellipse, out double start, out double end)
        {
            start = ellipse.StartParam;
            end = ellipse.EndParam;
        }

        private static void ReadPolylineLoop(
            AcDb.BulgeVertexCollection polyline,
            double elevation,
            double tolerance,
            AcGe.Matrix3d xform,
            Func<AcGe.Point3d, Pt2> map,
            List<Pt2> points)
        {
            if (polyline == null) return;
            int count = polyline.Count;
            if (count < 2) return;

            for (int i = 0; i < count; i++)
            {
                AcDb.BulgeVertex vertex = polyline[i];
                if (vertex == null) continue;
                AcGe.Point2d p1 = vertex.Vertex;
                points.Add(ToMappedPoint(p1, elevation, xform, map));

                if (Math.Abs(vertex.Bulge) < 1e-12) continue;
                AcDb.BulgeVertex next = polyline[(i + 1) % count];
                if (next == null) continue;
                AppendBulgeArc(points, p1, next.Vertex, vertex.Bulge, elevation, tolerance, xform, map);
            }
        }

        private static void AppendBulgeArc(
            List<Pt2> output,
            AcGe.Point2d p1,
            AcGe.Point2d p2,
            double bulge,
            double elevation,
            double tolerance,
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
            int segments = ClampInt((int)Math.Ceiling(Math.Abs(theta) / step), 2, MaxCurveSegments);

            for (int k = 1; k < segments; k++)
            {
                double angle = startAngle + theta * k / segments;
                var local = new AcGe.Point3d(cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle), elevation);
                output.Add(map(local.TransformBy(xform)));
            }
        }

        private static void ReadCurveLoop(
            AcGe.Curve2dCollection curves,
            double elevation,
            double tolerance,
            AcGe.Matrix3d xform,
            Func<AcGe.Point3d, Pt2> map,
            List<Pt2> points)
        {
            if (curves == null) return;
            int count = curves.Count;
            for (int i = 0; i < count; i++)
            {
                AcGe.Curve2d curve = curves[i];
                if (curve == null) continue;
                AppendCurveSamples(curve, elevation, tolerance, xform, map, points);
            }
        }

        private static void AppendCurveSamples(
            AcGe.Curve2d curve,
            double elevation,
            double tolerance,
            AcGe.Matrix3d xform,
            Func<AcGe.Point3d, Pt2> map,
            List<Pt2> points)
        {
            if (curve is AcGe.LineSegment2d line)
            {
                points.Add(ToMappedPoint(line.StartPoint, elevation, xform, map));
                points.Add(ToMappedPoint(line.EndPoint, elevation, xform, map));
                return;
            }

            AcGe.Interval range = curve.GetInterval();
            double lo = range.LowerBound;
            double hi = range.UpperBound;
            if (!(hi > lo)) return;

            double span = hi - lo;
            int segments;
            if (curve is AcGe.CircularArc2d arc)
            {
                double radius = arc.Radius;
                double step = radius > tolerance ? 2.0 * Math.Acos(Clamp(1.0 - tolerance / radius, -1.0, 1.0)) : Math.PI / 8.0;
                if (step < 1e-4) step = 1e-4;
                segments = ClampInt((int)Math.Ceiling(span / step), 2, MaxCurveSegments);
            }
            else if (curve is AcGe.EllipticalArc2d ellipseArc)
            {
                double radius = Math.Max(ellipseArc.MajorRadius, ellipseArc.MinorRadius);
                double step = radius > tolerance ? 2.0 * Math.Acos(Clamp(1.0 - tolerance / radius, -1.0, 1.0)) : Math.PI / 8.0;
                if (step < 1e-4) step = 1e-4;
                segments = ClampInt((int)Math.Ceiling(span / step), 2, MaxCurveSegments);
            }
            else
            {
                segments = 64;
            }

            for (int k = 0; k <= segments; k++)
            {
                double param = lo + span * k / segments;
                points.Add(ToMappedPoint(curve.EvaluatePoint(param), elevation, xform, map));
            }
        }

        private static Pt2 ToMappedPoint(AcGe.Point2d p, double elevation, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map)
        {
            return map(new AcGe.Point3d(p.X, p.Y, elevation).TransformBy(xform));
        }

        private static void SampleSpline(
            Func<double, Pt2> evaluate,
            double ta,
            Pt2 pa,
            double tb,
            Pt2 pb,
            double tolerance,
            int depth,
            List<Pt2> output,
            ref int appended)
        {
            const int maxPoints = 4096;
            if (depth >= MaxSplineDepth || appended >= maxPoints)
            {
                output.Add(pb);
                appended++;
                return;
            }

            double tm = (ta + tb) * 0.5;
            Pt2 pm = evaluate(tm);
            double deviation = DistanceToSegment(pm, pa, pb);
            if (deviation <= tolerance)
            {
                output.Add(pb);
                appended++;
                return;
            }

            SampleSpline(evaluate, ta, pa, tm, pm, tolerance, depth + 1, output, ref appended);
            SampleSpline(evaluate, tm, pm, tb, pb, tolerance, depth + 1, output, ref appended);
        }

        private static double DistanceToSegment(Pt2 p, Pt2 a, Pt2 b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            if (len2 < 1e-18) return p.DistanceTo(a);
            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
            if (t < 0) t = 0;
            else if (t > 1) t = 1;
            double qx = a.X + dx * t;
            double qy = a.Y + dy * t;
            double ex = p.X - qx;
            double ey = p.Y - qy;
            return Math.Sqrt(ex * ex + ey * ey);
        }

        private static void CleanLoop(List<Pt2> points)
        {
            for (int i = points.Count - 1; i > 0; i--)
            {
                if (points[i].DistanceTo(points[i - 1]) <= DuplicateEpsilon) points.RemoveAt(i);
            }

            while (points.Count > 1 && points[points.Count - 1].DistanceTo(points[0]) <= DuplicateEpsilon)
            {
                points.RemoveAt(points.Count - 1);
            }
        }

        private static double Clamp(double value, double lo, double hi)
        {
            return value < lo ? lo : (value > hi ? hi : value);
        }

        private static int ClampInt(int value, int lo, int hi)
        {
            return value < lo ? lo : (value > hi ? hi : value);
        }
    }
}
