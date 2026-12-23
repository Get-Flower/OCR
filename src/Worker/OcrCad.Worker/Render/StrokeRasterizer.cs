using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OcrCad.Worker.Render
{
    /// <summary>Draws scene strokes (black) and fills (black, even-odd loops) onto a canvas.</summary>
    public static class StrokeRasterizer
    {
        /// <summary>
        /// Stroke width in pixels: max(3, round(1.2 x densityScale)); densityScale is the ratio of the image
        /// long side to the 3000 px reference. The 3 px floor keeps single-line CAD glyphs visible in the
        /// preview (even when scaled down) and legible to OCR before preprocessing hardening.
        /// </summary>
        public static int StrokeWidthPx(RasterLayout layout)
        {
            int longSide = Math.Max(layout.Width, layout.Height);
            double densityScale = longSide / 3000.0;
            int width = (int)Math.Round(1.2 * densityScale, MidpointRounding.AwayFromZero);
            return width < 3 ? 3 : (width > 8 ? 8 : width);
        }

        public static void DrawStrokes(SKCanvas canvas, SceneData scene, RasterLayout layout)
        {
            if (scene.Strokes.Count == 0) return;

            int strokeWidth = StrokeWidthPx(layout);
            float margin = strokeWidth * 0.5f;
            float maxX = Math.Max(margin, layout.Width - margin);
            float maxY = Math.Max(margin, layout.Height - margin);
            using (var paint = new SKPaint
            {
                Color = SKColors.Black,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = strokeWidth,
                IsAntialias = false,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round
            })
            using (var path = new SKPath())
            {
                for (int i = 0; i < scene.Strokes.Count; i++)
                {
                    SceneStroke stroke = scene.Strokes[i];
                    double[] pts = stroke.Points;
                    if (pts == null || pts.Length < 4) continue;

                    path.Reset();
                    path.MoveTo(Clamp(layout.ToCanvasX(pts[0]), margin, maxX), Clamp(layout.ToCanvasY(pts[1]), margin, maxY));
                    for (int p = 2; p + 1 < pts.Length; p += 2)
                    {
                        path.LineTo(Clamp(layout.ToCanvasX(pts[p]), margin, maxX), Clamp(layout.ToCanvasY(pts[p + 1]), margin, maxY));
                    }

                    if (stroke.Closed) path.Close();
                    canvas.DrawPath(path, paint);
                }
            }
        }

        /// <summary>Keeps stroke centers at least half a stroke width inside the canvas so border ink is not clipped.</summary>
        private static float Clamp(double value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return (float)value;
        }

        public static void DrawFills(SKCanvas canvas, SceneData scene, RasterLayout layout)
        {
            if (scene.Fills.Count == 0) return;

            using (var paint = new SKPaint
            {
                Color = SKColors.Black,
                Style = SKPaintStyle.Fill,
                IsAntialias = false
            })
            using (var path = new SKPath())
            {
                for (int i = 0; i < scene.Fills.Count; i++)
                {
                    SceneFill fill = scene.Fills[i];
                    if (fill == null || fill.Loops.Count == 0) continue;

                    path.Reset();
                    path.FillType = SKPathFillType.EvenOdd;
                    bool hasLoop = false;
                    for (int l = 0; l < fill.Loops.Count; l++)
                    {
                        double[] loop = fill.Loops[l];
                        if (loop == null || loop.Length < 6) continue;

                        path.MoveTo(layout.ToCanvasX(loop[0]), layout.ToCanvasY(loop[1]));
                        for (int p = 2; p + 1 < loop.Length; p += 2)
                        {
                            path.LineTo(layout.ToCanvasX(loop[p]), layout.ToCanvasY(loop[p + 1]));
                        }

                        path.Close();
                        hasLoop = true;
                    }

                    if (hasLoop) canvas.DrawPath(path, paint);
                }
            }
        }
    }

    /// <summary>Paints white occluder rectangles over existing text / wipeout content.</summary>
    public static class OccluderPainter
    {
        public static void Draw(SKCanvas canvas, SceneData scene, RasterLayout layout)
        {
            if (scene.Occluders.Count == 0) return;

            using (var paint = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = false })
            {
                for (int i = 0; i < scene.Occluders.Count; i++)
                {
                    SceneOccluder occ = scene.Occluders[i];
                    if (!(occ.Width > 0) || !(occ.Height > 0)) continue;

                    float left = layout.ToCanvasX(occ.X);
                    float right = layout.ToCanvasX(occ.X + occ.Width);
                    float bottom = layout.ToCanvasY(occ.Y);
                    float top = layout.ToCanvasY(occ.Y + occ.Height);
                    canvas.DrawRect(SKRect.Create(left, top, right - left, bottom - top), paint);
                }
            }
        }
    }
}
