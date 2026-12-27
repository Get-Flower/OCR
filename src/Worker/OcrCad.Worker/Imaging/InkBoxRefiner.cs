using System;
using System.Collections.Generic;

namespace OcrCad.Worker.Imaging
{
    /// <summary>
    /// Tightens detector quads to the actual stroke ink. PP-OCR detection boxes are expanded by the
    /// unclip step (measured about 1.45-1.8x the ink height for single text lines), so fitting text
    /// to the raw box would make the written text much larger than the original strokes.
    /// </summary>
    public static class InkBoxRefiner
    {
        /// <summary>
        /// Returns the tight ink quad (TL, TR, BR, BL in image coordinates) for an axis-aligned box
        /// in the deskewed OCR bitmap, using the bounding boxes of the ink components whose centers
        /// fall inside the detector box. <paramref name="shrinkPx"/> removes the stroke hardening
        /// dilation added during preprocessing. Skewed boxes, boxes without ink components and
        /// degenerate results keep the original quad unchanged.
        /// </summary>
        public static double[] Tighten(double[] quadXy, List<PixelMask.Component> components, int shrinkPx)
        {
            if (quadXy == null || quadXy.Length < 8 || components == null || components.Count == 0) return quadXy;

            // Refinement assumes the text line is horizontal in the OCR bitmap (the preprocessor
            // rotates axis-aligned text upright). Rotated/skewed boxes keep the detector quad.
            double topDx = quadXy[2] - quadXy[0];
            double topDy = quadXy[3] - quadXy[1];
            double bottomDx = quadXy[4] - quadXy[6];
            double bottomDy = quadXy[5] - quadXy[7];
            if (Math.Abs(topDx) < 1e-6 || Math.Abs(bottomDx) < 1e-6) return quadXy;
            if (Math.Abs(topDy) > 0.12 * Math.Abs(topDx) || Math.Abs(bottomDy) > 0.12 * Math.Abs(bottomDx)) return quadXy;

            double qMinX = MinX(quadXy);
            double qMaxX = MaxX(quadXy);
            double qMinY = MinY(quadXy);
            double qMaxY = MaxY(quadXy);

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            int hits = 0;
            for (int i = 0; i < components.Count; i++)
            {
                PixelMask.Component c = components[i];
                double cx = (c.MinX + c.MaxX) * 0.5;
                double cy = (c.MinY + c.MaxY) * 0.5;
                if (cx < qMinX || cx > qMaxX || cy < qMinY || cy > qMaxY) continue;
                if (c.MinX < minX) minX = c.MinX;
                if (c.MinY < minY) minY = c.MinY;
                if (c.MaxX > maxX) maxX = c.MaxX;
                if (c.MaxY > maxY) maxY = c.MaxY;
                hits++;
            }

            if (hits == 0) return quadXy;

            // Never grow beyond the detector box, then undo the stroke hardening dilation.
            minX = Math.Max(minX, qMinX);
            maxX = Math.Min(maxX, qMaxX);
            minY = Math.Max(minY, qMinY);
            maxY = Math.Min(maxY, qMaxY);
            double shrink = Math.Max(0, shrinkPx);
            minX += shrink;
            minY += shrink;
            maxX -= shrink;
            maxY -= shrink;
            if (maxX - minX < 1.0 || maxY - minY < 1.0) return quadXy;

            return new[]
            {
                minX, minY,
                maxX, minY,
                maxX, maxY,
                minX, maxY
            };
        }

        private static double MinX(double[] quad)
        {
            return Math.Min(Math.Min(quad[0], quad[2]), Math.Min(quad[4], quad[6]));
        }

        private static double MaxX(double[] quad)
        {
            return Math.Max(Math.Max(quad[0], quad[2]), Math.Max(quad[4], quad[6]));
        }

        private static double MinY(double[] quad)
        {
            return Math.Min(Math.Min(quad[1], quad[3]), Math.Min(quad[5], quad[7]));
        }

        private static double MaxY(double[] quad)
        {
            return Math.Max(Math.Max(quad[1], quad[3]), Math.Max(quad[5], quad[7]));
        }
    }
}
