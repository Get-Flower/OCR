using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;

namespace OcrCad.Core.Scene
{
    /// <summary>Polyline stroke in region-local UCS coordinates.</summary>
    public sealed class Stroke
    {
        public Stroke(IList<Pt2> points, bool closed)
        {
            Points = new List<Pt2>(points ?? Array.Empty<Pt2>());
            Closed = closed;
        }

        public List<Pt2> Points { get; private set; }
        public bool Closed { get; set; }
    }

    /// <summary>Filled region (HATCH/SOLID) as one or more closed loops in region-local UCS coordinates.</summary>
    public sealed class Fill
    {
        public List<List<Pt2>> Loops { get; } = new List<List<Pt2>>();
    }

    public sealed class SceneStats
    {
        public int StrokeCount;
        public int FillCount;
        public int OccluderCount;
        public int WarningCount;
        public int PointCount;
    }

    /// <summary>
    /// Host-neutral, serializable drawing content of the selected region (region-local UCS 2D).
    /// This is the only payload the adapter hands to the sidecar for rasterization.
    /// </summary>
    public sealed class Scene
    {
        public List<Stroke> Strokes { get; } = new List<Stroke>();
        public List<Fill> Fills { get; } = new List<Fill>();
        public List<Rect2> Occluders { get; } = new List<Rect2>();
        public List<string> Warnings { get; } = new List<string>();

        public void AddStroke(IList<Pt2> points, bool closed = false)
        {
            if (points == null || points.Count < 2) return;
            Strokes.Add(new Stroke(points, closed));
        }

        public void AddFill(Fill fill)
        {
            if (fill != null && fill.Loops.Count > 0) Fills.Add(fill);
        }

        public void AddOccluder(Rect2 rect)
        {
            if (!rect.IsEmpty) Occluders.Add(rect);
        }

        public void AddWarning(string warning)
        {
            if (!string.IsNullOrEmpty(warning)) Warnings.Add(warning);
        }

        public SceneStats Stats()
        {
            var stats = new SceneStats
            {
                StrokeCount = Strokes.Count,
                FillCount = Fills.Count,
                OccluderCount = Occluders.Count,
                WarningCount = Warnings.Count
            };

            for (int i = 0; i < Strokes.Count; i++) stats.PointCount += Strokes[i].Points.Count;
            return stats;
        }

        /// <summary>Serializes to the sidecar protocol shape: strokes / fills / occluders / warnings.</summary>
        public Dictionary<string, object> ToJson()
        {
            var strokes = new List<object>(Strokes.Count);
            for (int i = 0; i < Strokes.Count; i++)
            {
                Stroke s = Strokes[i];
                strokes.Add(new Dictionary<string, object>
                {
                    { "pts", Flatten(s.Points) },
                    { "closed", s.Closed }
                });
            }

            var fills = new List<object>(Fills.Count);
            for (int i = 0; i < Fills.Count; i++)
            {
                var loops = new List<object>(Fills[i].Loops.Count);
                for (int l = 0; l < Fills[i].Loops.Count; l++) loops.Add(Flatten(Fills[i].Loops[l]));
                fills.Add(new Dictionary<string, object> { { "loops", loops } });
            }

            var occluders = new List<object>(Occluders.Count);
            for (int i = 0; i < Occluders.Count; i++)
            {
                Rect2 r = Occluders[i];
                occluders.Add(new Dictionary<string, object>
                {
                    { "x", r.MinX },
                    { "y", r.MinY },
                    { "w", r.Width },
                    { "h", r.Height }
                });
            }

            return new Dictionary<string, object>
            {
                { "strokes", strokes },
                { "fills", fills },
                { "occluders", occluders },
                { "warnings", new List<object>(Warnings.ToArray()) }
            };
        }

        private static List<object> Flatten(IList<Pt2> points)
        {
            var flat = new List<object>(points.Count * 2);
            for (int i = 0; i < points.Count; i++)
            {
                flat.Add(points[i].X);
                flat.Add(points[i].Y);
            }

            return flat;
        }
    }
}
