using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using OcrCad.Worker.Imaging;
using OcrCad.Worker.Preview;
using OcrCad.Worker.Render;
using SkiaSharp;
using Xunit;

namespace OcrCad.Worker.Tests
{
    public class ImagingFlowTests
    {
        private static SKBitmap DrawLines(int width, int height, Action<SKCanvas, SKPaint> draw)
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bitmap = new SKBitmap(info);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false })
            {
                canvas.Clear(SKColors.White);
                draw(canvas, paint);
                canvas.Flush();
            }

            return bitmap;
        }

        private static int InkInRect(PixelMask mask, int x0, int y0, int x1, int y1)
        {
            int count = 0;
            for (int y = Math.Max(0, y0); y <= Math.Min(mask.Height - 1, y1); y++)
            {
                for (int x = Math.Max(0, x0); x <= Math.Min(mask.Width - 1, x1); x++)
                {
                    if (mask.Ink[y * mask.Width + x]) count++;
                }
            }

            return count;
        }

        [Fact]
        public void InkBoxRefiner_TightensAxisAlignedQuadToInkComponents()
        {
            double[] quad = { 10, 5, 110, 5, 110, 55, 10, 55 };
            var components = new List<PixelMask.Component>
            {
                new PixelMask.Component { MinX = 18, MinY = 20, MaxX = 48, MaxY = 42 },
                new PixelMask.Component { MinX = 60, MinY = 17, MaxX = 98, MaxY = 44 },
                new PixelMask.Component { MinX = 18, MinY = 200, MaxX = 40, MaxY = 220 }
            };

            double[] tight = InkBoxRefiner.Tighten(quad, components, 1);

            Assert.Equal(19, tight[0], 6);
            Assert.Equal(18, tight[1], 6);
            Assert.Equal(97, tight[2], 6);
            Assert.Equal(18, tight[3], 6);
            Assert.Equal(97, tight[4], 6);
            Assert.Equal(43, tight[5], 6);
            Assert.Equal(19, tight[6], 6);
            Assert.Equal(43, tight[7], 6);
        }

        [Fact]
        public void InkBoxRefiner_KeepsRotatedOrEmptyQuads()
        {
            double[] rotated = { 10, 10, 90, 50, 70, 90, -10, 50 };
            var components = new List<PixelMask.Component>
            {
                new PixelMask.Component { MinX = 20, MinY = 30, MaxX = 50, MaxY = 60 }
            };
            Assert.Same(rotated, InkBoxRefiner.Tighten(rotated, components, 1));

            double[] axis = { 0, 0, 100, 0, 100, 40, 0, 40 };
            var outside = new List<PixelMask.Component>
            {
                new PixelMask.Component { MinX = 200, MinY = 200, MaxX = 230, MaxY = 230 }
            };
            Assert.Same(axis, InkBoxRefiner.Tighten(axis, outside, 0));
        }

        [Fact]
        public void Preprocessor_RemovesOpenArrowheadAttachedToVerticalLeader()
        {
            using (SKBitmap bitmap = DrawLines(1400, 320, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 5;
                float cx = 707f;
                var tri = new SKPath();
                tri.MoveTo(cx, 70);
                tri.LineTo(cx - 26, 135);
                tri.LineTo(cx + 26, 135);
                tri.Close();
                canvas.DrawPath(tri, paint);
                canvas.DrawLine(cx, 135, cx, 315, paint);
            }))
            {
                using (PreprocessResult prep = Preprocessor.Run(bitmap, 60))
                {
                    Assert.Equal(1, prep.RemovedArrowheads);
                }
            }
        }

        [Fact]
        public void Preprocessor_RemovesDiagonalLeaderLineWithArrowhead()
        {
            using (SKBitmap bitmap = DrawLines(1400, 320, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 5;
                float cx = 707f;
                var tri = new SKPath();
                tri.MoveTo(cx, 70);
                tri.LineTo(cx - 26, 135);
                tri.LineTo(cx + 26, 135);
                tri.Close();
                canvas.DrawPath(tri, paint);
                canvas.DrawLine(cx, 135, cx - 130, 315, paint);
            }))
            {
                using (PreprocessResult prep = Preprocessor.Run(bitmap, 60))
                {
                    Assert.True(prep.RemovedLinePixels > 0);
                    Assert.Equal(0, PixelMask.FromBitmap(prep.OcrBitmap).CountInk());
                }
            }
        }

        [Fact]
        public void IsTriangularOutline_DistinguishesArrowFromGlyphHoles()
        {
            using (SKBitmap bitmap = DrawLines(400, 200, delegate(SKCanvas canvas, SKPaint paint)
            {
                using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 78))
                {
                    canvas.DrawText("AO", 30, 130, SKTextAlign.Left, font, paint);
                }

                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 5;
                var tri = new SKPath();
                tri.MoveTo(300, 60);
                tri.LineTo(274, 125);
                tri.LineTo(326, 125);
                tri.Close();
                canvas.DrawPath(tri, paint);
            }))
            {
                PixelMask mask = PixelMask.FromBitmap(bitmap);
                int triangles = 0;
                int glyphHoles = 0;
                foreach (PixelMask.Component c in mask.FindComponents())
                {
                    if (c.Area < 200) continue;
                    bool triangular = mask.IsTriangularOutline(c, 4);
                    if (c.MinX >= 270) { Assert.True(triangular, "arrowhead at " + c.MinX + "," + c.MinY); triangles++; }
                    else { Assert.False(triangular, "glyph at " + c.MinX + "," + c.MinY); glyphHoles++; }
                }

                Assert.Equal(1, triangles);
                Assert.True(glyphHoles >= 2);
            }
        }

        [Fact]
        public void Preprocessor_RemovesLongLines_AndKeepsGlyphStrokes()
        {
            using (SKBitmap bitmap = DrawLines(1200, 300, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawRect(SKRect.Create(0, 10, 1200, 3), paint);
                canvas.DrawRect(SKRect.Create(0, 287, 1200, 3), paint);
                canvas.DrawRect(SKRect.Create(10, 0, 3, 300), paint);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 6;
                for (int i = 0; i < 3; i++)
                {
                    canvas.DrawRect(SKRect.Create(500 + i * 80, 110, 50, 70), paint);
                }
            }))
            {
                var options = new PreprocessOptions { HardeningDilation = false, OrientationDeskew = false };
                using (PreprocessResult result = Preprocessor.Run(bitmap, 50, options))
                {
                    Assert.True(result.RemovedLinePixels > 500);
                    PixelMask mask = PixelMask.FromBitmap(result.OcrBitmap);
                    Assert.Equal(0, InkInRect(mask, 0, 9, 1199, 14));
                    Assert.Equal(0, InkInRect(mask, 9, 0, 14, 299));
                    Assert.True(InkInRect(mask, 495, 105, 555, 185) > 50);
                }
            }
        }

        [Fact]
        public void Preprocessor_SuppressesArrowheadAtLineEnd()
        {
            using (SKBitmap bitmap = DrawLines(800, 300, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawRect(SKRect.Create(50, 148, 650, 4), paint);
                var path = new SKPath();
                path.MoveTo(700, 150);
                path.LineTo(620, 118);
                path.LineTo(620, 182);
                path.Close();
                canvas.DrawPath(path, paint);
            }))
            {
                var options = new PreprocessOptions { HardeningDilation = false, OrientationDeskew = false };
                using (PreprocessResult result = Preprocessor.Run(bitmap, 50, options))
                {
                    Assert.True(result.RemovedArrowheads >= 1);
                    PixelMask mask = PixelMask.FromBitmap(result.OcrBitmap);
                    Assert.Equal(0, InkInRect(mask, 640, 130, 690, 170));
                }
            }
        }

        [Fact]
        public void Preprocessor_FiltersSmallSpecks()
        {
            using (SKBitmap bitmap = DrawLines(400, 200, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawRect(SKRect.Create(50, 50, 2, 2), paint);
                canvas.DrawRect(SKRect.Create(200, 100, 60, 60), paint);
            }))
            {
                var options = new PreprocessOptions { HardeningDilation = false, OrientationDeskew = false, RemoveLongLines = false, RemoveArrowheads = false };
                using (PreprocessResult result = Preprocessor.Run(bitmap, 50, options))
                {
                    Assert.True(result.RemovedSpecks >= 1);
                    PixelMask mask = PixelMask.FromBitmap(result.OcrBitmap);
                    Assert.Equal(0, InkInRect(mask, 45, 45, 60, 60));
                    Assert.True(InkInRect(mask, 195, 95, 265, 165) > 3000);
                }
            }
        }

        [Fact]
        public void Preprocessor_AdaptiveHardeningThickensLargeHairlineGlyphs()
        {
            Assert.Equal(1, Preprocessor.StrokeHardeningRadius(60));
            int radius = Preprocessor.StrokeHardeningRadius(300);
            Assert.InRange(radius, 5, 8);

            using (SKBitmap bitmap = DrawLines(600, 420, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawRect(SKRect.Create(298, 50, 2, 320), paint);
            }))
            {
                var options = new PreprocessOptions
                {
                    HardeningDilation = true,
                    OrientationDeskew = false,
                    RemoveLongLines = false,
                    RemoveArrowheads = false
                };
                using (PreprocessResult result = Preprocessor.Run(bitmap, 300, options))
                {
                    PixelMask mask = PixelMask.FromBitmap(result.OcrBitmap);
                    int inkInRow = InkInRect(mask, 250, 200, 350, 200);
                    Assert.True(inkInRow >= 2 + 2 * radius - 1, "hairline stroke must be widened: " + inkInRow);
                }
            }
        }

        [Fact]
        public void OrientationAnalyzer_DetectsHorizontalAndVerticalAxes()
        {
            var horizontal = new PixelMask(400, 200);
            for (int row = 0; row < 6; row++)
            {
                int y = 20 + row * 30;
                for (int x = 40; x < 360; x++)
                {
                    for (int t = 0; t < 4; t++) horizontal.Ink[(y + t) * 400 + x] = true;
                }
            }

            OrientationScore hScore = OrientationAnalyzer.Analyze(horizontal);
            Assert.Equal(0, hScore.AxisRotation);
            Assert.InRange(Math.Abs(hScore.DeskewDeg), 0, 1.0);

            var vertical = new PixelMask(400, 200);
            for (int col = 0; col < 5; col++)
            {
                int x = 40 + col * 60;
                for (int y = 30; y < 170; y++)
                {
                    for (int t = 0; t < 4; t++) vertical.Ink[y * 400 + x + t] = true;
                }
            }

            OrientationScore vScore = OrientationAnalyzer.Analyze(vertical);
            Assert.Equal(90, vScore.AxisRotation);
        }

        [Fact]
        public void OrientationAnalyzer_FindsDeskewAngleForTiltedLines()
        {
            var mask = new PixelMask(500, 300);
            double rad = 8.0 * Math.PI / 180.0;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            for (int line = -2; line <= 2; line++)
            {
                double offset = line * 35.0;
                for (double t = -170; t <= 170; t += 0.5)
                {
                    for (int thick = -2; thick <= 2; thick++)
                    {
                        double x = 250 + t * cos - (offset + thick) * sin;
                        double y = 150 + t * sin + (offset + thick) * cos;
                        int ix = (int)Math.Round(x);
                        int iy = (int)Math.Round(y);
                        if (ix >= 0 && ix < 500 && iy >= 0 && iy < 300) mask.Ink[iy * 500 + ix] = true;
                    }
                }
            }

            OrientationScore score = OrientationAnalyzer.Analyze(mask);
            Assert.Equal(0, score.AxisRotation);
            Assert.InRange(score.DeskewDeg, 6.0, 10.0);
        }

        [Fact]
        public void RotationTransform_RoundTripsPointsAndQuads()
        {
            RotationTransform transform = Preprocessor.BuildTransform(300, 100, -30);
            Assert.True(transform.OutputWidth >= 300 && transform.OutputHeight > 100);
            double[] p = transform.Forward(123.4, 56.7);
            double[] back = transform.Inverse(p[0], p[1]);
            Assert.Equal(123.4, back[0], 6);
            Assert.Equal(56.7, back[1], 6);

            double[] quad = { 10, 20, 100, 20, 100, 60, 10, 60 };
            double[] moved = new double[8];
            for (int i = 0; i < 4; i++)
            {
                double[] q = transform.Forward(quad[i * 2], quad[i * 2 + 1]);
                moved[i * 2] = q[0];
                moved[i * 2 + 1] = q[1];
            }

            double[] restored = transform.InverseQuad(moved);
            for (int i = 0; i < 8; i++) Assert.Equal(quad[i], restored[i], 5);
        }

        [Fact]
        public void Preprocessor_RotatesSkewedBitmapAndMappingRecoversCoordinates()
        {
            using (SKBitmap bitmap = DrawLines(500, 300, delegate(SKCanvas canvas, SKPaint paint)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 4;
                canvas.Translate(250, 150);
                canvas.RotateDegrees(8);
                for (int i = 0; i < 4; i++) canvas.DrawLine(-160, -50 + i * 32, 160, -50 + i * 32, paint);
            }))
            {
                var options = new PreprocessOptions { RemoveLongLines = false, RemoveArrowheads = false, HardeningDilation = false };
                using (PreprocessResult result = Preprocessor.Run(bitmap, 50, options))
                {
                    Assert.Equal(0, result.AxisRotation);
                    Assert.InRange(result.DeskewDeg, 6.0, 10.0);
                    Assert.True(Math.Abs(result.Transform.AngleDeg + result.DeskewDeg) < 0.01);
                    Assert.True(result.OcrBitmap.Width >= bitmap.Width);
                }
            }
        }
    }

    public class TilingAndPreviewTests
    {
        [Fact]
        public void TilePlanner_SplitsExtremeAspectWithThirtyPercentOverlap()
        {
            Assert.False(TilePlanner.NeedsTiling(120, 50));
            Assert.True(TilePlanner.NeedsTiling(100, 10));

            List<TileRect> tiles = TilePlanner.Plan(100, 10);
            Assert.Equal(4, tiles.Count);
            Assert.Equal(0.0, tiles[0].X, 6);
            Assert.Equal(100.0, tiles[3].X + tiles[3].Width, 6);
            for (int i = 0; i < tiles.Count; i++)
            {
                Assert.Equal(10.0, tiles[i].Height, 6);
                if (i > 0)
                {
                    double overlap = tiles[i - 1].X + tiles[i - 1].Width - tiles[i].X;
                    Assert.InRange(overlap / tiles[i].Width, 0.28, 0.32);
                }
            }
        }

        [Fact]
        public void ShiftScene_MovesGeometryByTileOrigin()
        {
            var scene = new SceneData();
            scene.Strokes.Add(new SceneStroke { Points = new double[] { 10, 20, 30, 40 } });
            scene.Occluders.Add(new SceneOccluder { X = 5, Y = 6, Width = 7, Height = 8 });
            SceneData shifted = TilePlanner.ShiftScene(scene, 10, 5);
            Assert.Equal(new double[] { 0, 15, 20, 35 }, shifted.Strokes[0].Points);
            Assert.Equal(-5.0, shifted.Occluders[0].X);
            Assert.Equal(1.0, shifted.Occluders[0].Y);
        }

        [Fact]
        public void RenderOcr_TiledRegion_ReturnsCompositeImageAndMetrics()
        {
            const string requestJson = "{\"region\":{\"width\":100,\"height\":10},"
                + "\"scene\":{\"strokes\":[{\"pts\":[5,5,95,5],\"closed\":false}],\"fills\":[],\"occluders\":[],\"warnings\":[]},"
                + "\"options\":{\"targetLongSidePx\":3000,\"engine\":\"none\",\"lang\":\"ch\",\"deskew\":true}}";
            using (JsonDocument doc = JsonDocument.Parse(requestJson))
            {
                byte[] png;
                Dictionary<string, object> result = Session.HandleRenderOcr(doc.RootElement, out png);
                var image = result["image"] as Dictionary<string, object>;
                var metrics = result["metrics"] as Dictionary<string, object>;
                Assert.NotNull(image);
                Assert.NotNull(metrics);
                Assert.Equal(4, Convert.ToInt32(metrics["tiles"]));
                int pxW = Convert.ToInt32(image["pxW"]);
                int pxH = Convert.ToInt32(image["pxH"]);
                Assert.True(pxW > 4000, "tiled composite should render wider than a single pass: " + pxW);
                Assert.True(pxH > 800);
                using (SKBitmap decoded = SKBitmap.Decode(png))
                {
                    Assert.Equal(pxW, decoded.Width);
                    Assert.Equal(pxH, decoded.Height);
                }
            }
        }

        [Fact]
        public void PreviewService_AutoCloseRoundTrip_ReturnsBlocks()
        {
            using (SKBitmap bitmap = new SKBitmap(new SKImageInfo(400, 200, SKColorType.Bgra8888, SKAlphaType.Opaque)))
            {
                using (var canvas = new SKCanvas(bitmap))
                using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 48))
                {
                    canvas.Clear(SKColors.White);
                    canvas.DrawText("TEST", 30, 120, SKTextAlign.Left, font, paint);
                }

                byte[] png;
                using (SKImage image = SKImage.FromBitmap(bitmap))
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                {
                    png = data.ToArray();
                }

                var request = new PreviewRequestData { Title = "Preview test", PxW = 400, PxH = 200, UnitsPerPixel = 0.04 };
                request.Blocks.Add(new PreviewBlock { Index = 0, Text = "TEST", Score = 0.95, Kind = "Row", Role = "General", Include = true, MinU = 4, MinV = 4, MaxU = 40, MaxV = 20 });
                request.Blocks.Add(new PreviewBlock { Index = 1, Text = "Φ25", Score = 0.60, Kind = "Row", Role = "Dimension", NeedsConfirm = true, Include = true, MinU = 50, MinV = 4, MaxU = 80, MaxV = 20 });

                string oldAuto = Environment.GetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS");
                string oldCancel = Environment.GetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL");
                try
                {
                    Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS", "60");
                    Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL", null);
                    PreviewResult result = PreviewService.Show(png, request);
                    Assert.True(result.Accepted);
                    Assert.True(result.AutoClosed);
                    Assert.Equal(2, result.Blocks.Count);
                    Assert.Equal("TEST", result.Blocks[0].Text);
                    Assert.Equal("Dimension", result.Blocks[1].Role);
                }
                finally
                {
                    Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS", oldAuto);
                    Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL", oldCancel);
                }
            }
        }

        [Fact]
        public void PreviewService_AutoCancel_ReturnsNotAccepted()
        {
            var request = new PreviewRequestData { Title = "Cancel test", PxW = 200, PxH = 100, UnitsPerPixel = 0.04 };
            request.Blocks.Add(new PreviewBlock { Index = 0, Text = "X", Include = true });
            string oldAuto = Environment.GetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS");
            string oldCancel = Environment.GetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL");
            try
            {
                Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS", "40");
                Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL", "1");
                PreviewResult result = PreviewService.Show(new byte[0], request);
                Assert.False(result.Accepted);
                Assert.True(result.AutoClosed);
            }
            finally
            {
                Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS", oldAuto);
                Environment.SetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL", oldCancel);
            }
        }
    }
}
