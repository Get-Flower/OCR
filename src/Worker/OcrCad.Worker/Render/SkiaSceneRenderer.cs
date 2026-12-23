using System;
using System.Collections.Generic;
using OcrCad.Worker.Imaging;
using SkiaSharp;

namespace OcrCad.Worker.Render
{
    /// <summary>Rasterized region together with the metrics of the M1 render stage.</summary>
    public sealed class RenderedFrame : IDisposable
    {
        public SKBitmap Bitmap { get; set; }
        public RasterLayout Layout { get; set; }
        public int RerenderCount { get; set; }
        public double GlyphMedianPx { get; set; }
        public bool LowDensity { get; set; }
        public List<string> Warnings { get; set; }

        public byte[] EncodePng()
        {
            using (SKImage image = SKImage.FromBitmap(Bitmap))
            using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
            {
                return data.ToArray();
            }
        }

        public void Dispose()
        {
            if (Bitmap != null)
            {
                Bitmap.Dispose();
                Bitmap = null;
            }
        }
    }

    /// <summary>
    /// Vector scene to bitmap rasterizer: white background, black strokes/fills, white occluders,
    /// anti-aliasing disabled. Adaptive density re-renders at 1.5x when glyphs are below 22 px.
    /// </summary>
    public static class SkiaSceneRenderer
    {
        public const int MinGlyphPx = 22;
        public const int MaxAdaptiveRerenders = 6;
        /// <summary>Upper bound for adaptive re-render (3x the 3000 px default); keeps memory and CPU bounded.</summary>
        public const int MaxAdaptiveLongSidePx = 9000;

        public static SKBitmap RenderBitmap(SceneData scene, RasterLayout layout)
        {
            var info = new SKImageInfo(layout.Width, layout.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bitmap = new SKBitmap(info);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                if (scene != null)
                {
                    StrokeRasterizer.DrawFills(canvas, scene, layout);
                    StrokeRasterizer.DrawStrokes(canvas, scene, layout);
                    OccluderPainter.Draw(canvas, scene, layout);
                }

                canvas.Flush();
            }

            return bitmap;
        }

        public static RenderedFrame Render(RenderRequestData request)
        {
            if (request == null) throw new ArgumentNullException("request");

            SceneData scene = request.Scene ?? new SceneData();
            var warnings = new List<string>();
            int longSide = request.Options.ClampedLongSidePx;
            RasterLayout layout = RasterLayout.CreateForLongSide(request.WidthUcs, request.HeightUcs, longSide);
            SKBitmap bitmap = RenderBitmap(scene, layout);
            double glyphMedian = MeasureGlyphMedian(bitmap);
            int rerenders = 0;

            while (glyphMedian > 0 && glyphMedian < MinGlyphPx && rerenders < MaxAdaptiveRerenders)
            {
                int currentLongSide = Math.Max(layout.Width, layout.Height);
                if (currentLongSide >= MaxAdaptiveLongSidePx) break;

                int nextLongSide = (int)Math.Round(currentLongSide * 1.5, MidpointRounding.AwayFromZero);
                if (nextLongSide > MaxAdaptiveLongSidePx) nextLongSide = MaxAdaptiveLongSidePx;
                if (nextLongSide <= currentLongSide) break;

                RasterLayout next = RasterLayout.CreateForLongSide(request.WidthUcs, request.HeightUcs, nextLongSide);
                if (next.Width == layout.Width && next.Height == layout.Height) break;

                bitmap.Dispose();
                layout = next;
                bitmap = RenderBitmap(scene, layout);
                rerenders++;
                glyphMedian = MeasureGlyphMedian(bitmap);
            }

            bool lowDensity = false;
            if (glyphMedian > 0 && glyphMedian < MinGlyphPx)
            {
                // Re-render budget reached: 2x bicubic upscale for OCR only and flag the region.
                lowDensity = true;
                if (!warnings.Contains("lowDensity")) warnings.Add("lowDensity");

                long upscaledPixels = (long)layout.Width * 2 * layout.Height * 2;
                if (upscaledPixels <= RasterLayout.MaxPixels)
                {
                    SKBitmap upscaled = Upscale2xCubic(bitmap, layout.Width * 2, layout.Height * 2);
                    bitmap.Dispose();
                    bitmap = upscaled;
                    layout = new RasterLayout(layout.Width * 2, layout.Height * 2, layout.UnitsPerPixel * 0.5);
                    glyphMedian = MeasureGlyphMedian(bitmap);
                }
            }

            return new RenderedFrame
            {
                Bitmap = bitmap,
                Layout = layout,
                RerenderCount = rerenders,
                GlyphMedianPx = glyphMedian,
                LowDensity = lowDensity,
                Warnings = warnings
            };
        }

        /// <summary>Median connected-component height on the rendered bitmap; 0 when the bitmap is empty.</summary>
        public static double MeasureGlyphMedian(SKBitmap bitmap)
        {
            if (bitmap == null) return 0;
            byte[] bytes = bitmap.Bytes;
            int width = bitmap.Width;
            int height = bitmap.Height;
            var gray = new byte[width * height];
            for (int i = 0, p = 0; i < gray.Length; i++, p += 4)
            {
                // Bgra8888 opaque: ink is pure black, background pure white.
                gray[i] = bytes[p];
            }

            return Binarizer.MedianComponentHeight(width, height, gray);
        }

        private static SKBitmap Upscale2xCubic(SKBitmap source, int width, int height)
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            return source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
    }
}
