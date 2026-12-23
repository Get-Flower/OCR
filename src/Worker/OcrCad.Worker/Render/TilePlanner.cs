using System;
using System.Collections.Generic;

namespace OcrCad.Worker.Render
{
    public sealed class TileRect
    {
        public double X;
        public double Y;
        public double Width;
        public double Height;
    }

    /// <summary>Overlapping tile layout (30% overlap) for regions with aspect ratio above 3:1.</summary>
    public static class TilePlanner
    {
        public const double MaxTileAspect = 3.0;
        public const double OverlapFraction = 0.30;

        public static bool NeedsTiling(double widthUcs, double heightUcs)
        {
            double min = Math.Min(widthUcs, heightUcs);
            double max = Math.Max(widthUcs, heightUcs);
            return min > 0 && max / min > MaxTileAspect;
        }

        public static List<TileRect> Plan(double widthUcs, double heightUcs)
        {
            var tiles = new List<TileRect>();
            bool horizontal = widthUcs >= heightUcs;
            double longLen = horizontal ? widthUcs : heightUcs;
            double shortLen = horizontal ? heightUcs : widthUcs;
            if (shortLen <= 0 || longLen <= 0) return tiles;

            int count = Math.Max(2, (int)Math.Ceiling((longLen / shortLen) / MaxTileAspect));
            double tileLen = longLen / (1.0 + (count - 1) * (1.0 - OverlapFraction));
            double step = tileLen * (1.0 - OverlapFraction);

            for (int i = 0; i < count; i++)
            {
                double start = i * step;
                if (start + tileLen > longLen) start = longLen - tileLen;
                if (start < 0) start = 0;
                tiles.Add(horizontal
                    ? new TileRect { X = start, Y = 0, Width = tileLen, Height = shortLen }
                    : new TileRect { X = 0, Y = start, Width = shortLen, Height = tileLen });
            }

            return tiles;
        }

        public static SceneData ShiftScene(SceneData source, double dx, double dy)
        {
            var shifted = new SceneData();
            if (source == null) return shifted;
            for (int i = 0; i < source.Strokes.Count; i++)
            {
                SceneStroke s = source.Strokes[i];
                var pts = new double[s.Points.Length];
                for (int k = 0; k + 1 < pts.Length; k += 2)
                {
                    pts[k] = s.Points[k] - dx;
                    pts[k + 1] = s.Points[k + 1] - dy;
                }

                shifted.Strokes.Add(new SceneStroke { Points = pts, Closed = s.Closed });
            }

            for (int i = 0; i < source.Fills.Count; i++)
            {
                var fill = new SceneFill();
                foreach (double[] loop in source.Fills[i].Loops)
                {
                    var pts = new double[loop.Length];
                    for (int k = 0; k + 1 < pts.Length; k += 2)
                    {
                        pts[k] = loop[k] - dx;
                        pts[k + 1] = loop[k + 1] - dy;
                    }

                    fill.Loops.Add(pts);
                }

                shifted.Fills.Add(fill);
            }

            for (int i = 0; i < source.Occluders.Count; i++)
            {
                SceneOccluder occ = source.Occluders[i];
                shifted.Occluders.Add(new SceneOccluder { X = occ.X - dx, Y = occ.Y - dy, Width = occ.Width, Height = occ.Height });
            }

            return shifted;
        }
    }
}
