using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OcrCad.Worker.Imaging
{
    /// <summary>Affine rotation between the rendered bitmap and the deskewed OCR bitmap.</summary>
    public sealed class RotationTransform
    {
        public int OriginalWidth { get; set; }
        public int OriginalHeight { get; set; }
        public int OutputWidth { get; set; }
        public int OutputHeight { get; set; }
        public double AngleDeg { get; set; }

        public double[] Forward(double x, double y)
        {
            double rad = AngleDeg * Math.PI / 180.0;
            double c = Math.Cos(rad), s = Math.Sin(rad);
            double cx0 = OriginalWidth * 0.5, cy0 = OriginalHeight * 0.5;
            double cx1 = OutputWidth * 0.5, cy1 = OutputHeight * 0.5;
            double dx = x - cx0, dy = y - cy0;
            return new[] { cx1 + dx * c - dy * s, cy1 + dx * s + dy * c };
        }

        public double[] Inverse(double x, double y)
        {
            double rad = -AngleDeg * Math.PI / 180.0;
            double c = Math.Cos(rad), s = Math.Sin(rad);
            double cx0 = OriginalWidth * 0.5, cy0 = OriginalHeight * 0.5;
            double cx1 = OutputWidth * 0.5, cy1 = OutputHeight * 0.5;
            double dx = x - cx1, dy = y - cy1;
            return new[] { cx0 + dx * c - dy * s, cy0 + dx * s + dy * c };
        }

        public double[] InverseQuad(double[] quadXy)
        {
            var result = new double[8];
            for (int i = 0; i < 4; i++)
            {
                double[] p = Inverse(quadXy[i * 2], quadXy[i * 2 + 1]);
                result[i * 2] = p[0];
                result[i * 2 + 1] = p[1];
            }

            return result;
        }
    }

    public sealed class PreprocessOptions
    {
        public bool RemoveLongLines { get; set; } = true;
        public bool RemoveArrowheads { get; set; } = true;
        public bool HardeningDilation { get; set; } = true;
        public bool OrientationDeskew { get; set; } = true;
        public int MinLongRunPx { get; set; } = 0;
    }

    public sealed class PreprocessResult : IDisposable
    {
        public SKBitmap OcrBitmap { get; set; }
        public RotationTransform Transform { get; set; }
        public int AxisRotation { get; set; }
        public double DeskewDeg { get; set; }
        public int RemovedArrowheads { get; set; }
        public int RemovedSpecks { get; set; }
        public int RemovedLinePixels { get; set; }
        public List<string> Warnings { get; } = new List<string>();

        public void Dispose()
        {
            if (OcrBitmap != null)
            {
                OcrBitmap.Dispose();
                OcrBitmap = null;
            }
        }
    }

    /// <summary>
    /// Preprocessing chain of Section 6.3: binarize -> long-line removal -> arrowhead suppression ->
    /// noise filter -> stroke hardening -> orientation scoring -> rotation for OCR.
    /// </summary>
    public static class Preprocessor
    {
        public static PreprocessResult Run(SKBitmap rendered, double glyphMedianPx, PreprocessOptions options = null)
        {
            PreprocessOptions opts = options ?? new PreprocessOptions();
            var result = new PreprocessResult();
            if (rendered == null)
            {
                result.OcrBitmap = null;
                result.Transform = new RotationTransform();
                return result;
            }

            PixelMask mask = PixelMask.FromBitmap(rendered);
            int minRun = opts.MinLongRunPx > 0
                ? opts.MinLongRunPx
                : Math.Max(64, (int)Math.Round(Math.Max(24.0, glyphMedianPx * 2.5)));

            PixelMask lines = null;
            if (opts.RemoveLongLines)
            {
                int before = mask.CountInk();
                lines = mask.RemoveLongRuns(minRun);
                // Diagonal/curved leader and dimension lines are not horizontal or vertical runs;
                // drop components that are much longer than a glyph and only a stroke thick.
                double maxThickness = Math.Max(10.0, Math.Max(8.0, glyphMedianPx) * 0.2);
                mask.RemoveComponents(delegate(PixelMask.Component c)
                {
                    int maxDim = Math.Max(c.Width, c.Height);
                    if (maxDim < minRun) return false;
                    return (double)c.Area / maxDim <= maxThickness;
                }, lines);
                result.RemovedLinePixels = before - mask.CountInk();
            }

            if (opts.RemoveArrowheads)
            {
                PixelMask lineMask = lines ?? new PixelMask(mask.Width, mask.Height);
                double glyph = Math.Max(8.0, glyphMedianPx);
                result.RemovedArrowheads = mask.RemoveComponents(delegate(PixelMask.Component c)
                {
                    if (c.Area < 16 || c.Area > 8.0 * glyph * glyph) return false;
                    int maxDim = Math.Max(c.Width, c.Height);
                    int minDim = Math.Min(c.Width, c.Height);
                    if (minDim <= 0 || maxDim < 1.1 * minDim || maxDim > 3.0 * minDim) return false;
                    if (!mask.AnyNear(c.MinX, c.MinY, c.MaxX, c.MaxY, lineMask, 2)) return false;
                    if (c.FillRatio >= 0.45) return true;
                    // Open arrowheads are three strokes around a triangular hole; glyphs near a line
                    // fail the triangular ramp test. A removed leader line can cut a stroke-width
                    // slit into the outline, so close gaps up to ~8 px before testing the hole.
                    if (maxDim > 2.0 * glyph) return false;
                    return mask.IsTriangularOutline(c, 4);
                });
            }

            result.RemovedSpecks = mask.RemoveComponents(delegate(PixelMask.Component c)
            {
                if (c.Area <= 4) return true;
                int maxDim = Math.Max(c.Width, c.Height);
                int minDim = Math.Min(c.Width, c.Height);
                return c.Area < 24 && minDim > 0 && maxDim > 6 * minDim;
            });

            if (opts.HardeningDilation)
            {
                mask = mask.Dilate(StrokeHardeningRadius(glyphMedianPx));
            }

            double rotationDeg = 0.0;
            if (opts.OrientationDeskew)
            {
                OrientationScore score = OrientationAnalyzer.Analyze(mask);
                result.AxisRotation = score.AxisRotation;
                result.DeskewDeg = score.DeskewDeg;
                if (Math.Abs(score.DeskewDeg) >= 0.25 || score.AxisRotation != 0)
                {
                    rotationDeg = -(score.AxisRotation + score.DeskewDeg);
                }
            }

            SKBitmap binary = mask.ToBitmap();
            if (Math.Abs(rotationDeg) < 0.01)
            {
                result.OcrBitmap = binary;
                result.Transform = new RotationTransform
                {
                    OriginalWidth = binary.Width,
                    OriginalHeight = binary.Height,
                    OutputWidth = binary.Width,
                    OutputHeight = binary.Height,
                    AngleDeg = 0
                };
                return result;
            }

            RotationTransform transform = BuildTransform(binary.Width, binary.Height, rotationDeg);
            SKBitmap rotated = RotateBitmap(binary, transform);
            binary.Dispose();
            result.OcrBitmap = rotated;
            result.Transform = transform;
            return result;
        }

        /// <summary>
        /// Dilation radius for stroke hardening. Single-line CAD vector fonts (SHX) render as hairlines
        /// whose stroke/glyph ratio is far below filled fonts (below 1% at large sizes), which PP-OCR
        /// detection and recognition fail on. Padding widens strokes toward a ~5% glyph-height weight.
        /// Small glyphs keep radius 1 (existing behaviour); large glyphs grow the radius up to 12 px.
        /// </summary>
        public static int StrokeHardeningRadius(double glyphMedianPx)
        {
            double glyph = Math.Max(8.0, glyphMedianPx);
            int radius = (int)Math.Round((glyph * 0.05 - 3.0) / 2.0, MidpointRounding.AwayFromZero);
            if (radius < 1) return 1;
            if (radius > 12) return 12;
            return radius;
        }

        public static RotationTransform BuildTransform(int width, int height, double angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double c = Math.Abs(Math.Cos(rad)), s = Math.Abs(Math.Sin(rad));
            int outW = Math.Max(1, (int)Math.Ceiling(width * c + height * s));
            int outH = Math.Max(1, (int)Math.Ceiling(width * s + height * c));
            return new RotationTransform
            {
                OriginalWidth = width,
                OriginalHeight = height,
                OutputWidth = outW,
                OutputHeight = outH,
                AngleDeg = angleDeg
            };
        }

        public static SKBitmap RotateBitmap(SKBitmap source, RotationTransform transform)
        {
            var info = new SKImageInfo(transform.OutputWidth, transform.OutputHeight, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var target = new SKBitmap(info);
            using (var canvas = new SKCanvas(target))
            {
                canvas.Clear(SKColors.White);
                canvas.Translate((float)(transform.OutputWidth * 0.5), (float)(transform.OutputHeight * 0.5));
                canvas.RotateDegrees((float)transform.AngleDeg);
                canvas.Translate((float)(-transform.OriginalWidth * 0.5), (float)(-transform.OriginalHeight * 0.5));
                canvas.DrawBitmap(source, 0, 0);
                canvas.Flush();
            }

            return target;
        }
    }
}
