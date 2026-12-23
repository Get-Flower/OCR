using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Json;
using OcrCad.Core.Sidecar;
using OcrCad.Worker.Render;
using SkiaSharp;
using Xunit;

namespace OcrCad.Worker.Tests
{
    public class RenderTests
    {
        private const int WhiteThreshold = 128;

        [Fact]
        public void RasterLayout_LongSideMappingAndRoundTrip()
        {
            RasterLayout layout = RasterLayout.Create(120.0, 30.0, 3000);

            Assert.Equal(3000, layout.Width);
            Assert.Equal(750, layout.Height);
            Assert.Equal(0.04, layout.UnitsPerPixel, 12);

            double[] samples = { 0, 0.04, 17.3, 60.0, 119.96 };
            foreach (double u in samples)
            {
                double px = layout.ToPx(u);
                Assert.Equal(u, layout.PixelToU(px), 9);
                Assert.Equal(u, layout.PixelToU(Math.Round(px)), 0.021);
            }

            Assert.Equal(0.0, layout.PixelToV(750), 12);
            Assert.Equal(30.0, layout.PixelToV(0), 12);
            Assert.Equal(29.96, layout.PixelToV(1), 12);
            Assert.Equal(750.0, layout.ToPy(0.0), 12);
            Assert.Equal(0.0, layout.ToPy(30.0), 12);
        }

        [Fact]
        public void RasterLayout_CoversNonDivisibleRegionWithSquarePixels()
        {
            RasterLayout layout = RasterLayout.Create(100.0, 33.3, 1500);

            Assert.Equal(1500, layout.Width);
            Assert.InRange(layout.Height, 495, 505);
            Assert.True(layout.UcsWidth >= 100.0 - 1e-9);
            Assert.True(layout.UcsHeight >= 33.3 - 1e-9);
            Assert.True(layout.UcsWidth - 100.0 <= layout.UnitsPerPixel + 1e-9);
            Assert.True(layout.UcsHeight - 33.3 <= layout.UnitsPerPixel + 1e-9);
        }

        [Fact]
        public void RasterLayout_Respects24MegapixelCap()
        {
            RasterLayout layout = RasterLayout.Create(10000, 10000, 6000);

            Assert.True((long)layout.Width * layout.Height <= RasterLayout.MaxPixels);
            Assert.Equal(layout.Width, layout.Height);
            Assert.True(layout.Width >= 4000);
        }

        [Fact]
        public void Render_EdgesSitOnPickedRectangle_PixelExact()
        {
            var request = MakeBorderRequest(120.0, 30.0, 3000);
            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                SKBitmap bitmap = frame.Bitmap;
                Assert.Equal(3000, bitmap.Width);
                Assert.Equal(750, bitmap.Height);

                Assert.True(ColumnHasInk(bitmap, 0), "left edge column must contain ink");
                Assert.True(ColumnHasInk(bitmap, bitmap.Width - 1), "right edge column must contain ink");
                Assert.True(RowHasInk(bitmap, 0), "top edge row must contain ink");
                Assert.True(RowHasInk(bitmap, bitmap.Height - 1), "bottom edge row must contain ink");
                Assert.False(IsInk(bitmap, bitmap.Width / 2, bitmap.Height / 2), "interior must stay white");
            }
        }

        [Fact]
        public void Render_EdgesSitOnRectangle_NonDivisibleRegion()
        {
            var request = MakeBorderRequest(100.0, 33.3, 1500);
            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                SKBitmap bitmap = frame.Bitmap;
                RasterLayout layout = frame.Layout;
                Assert.True(Math.Abs(layout.UcsWidth - 100.0) < 0.2);
                Assert.True(Math.Abs(layout.UcsHeight - 33.3) < 0.2);

                Assert.True(ColumnHasInk(bitmap, 0), "left edge column must contain ink");
                Assert.True(ColumnHasInk(bitmap, bitmap.Width - 1), "right edge column must contain ink");
                Assert.True(RowHasInk(bitmap, 0), "top edge row must contain ink");
                Assert.True(RowHasInk(bitmap, bitmap.Height - 1), "bottom edge row must contain ink");
            }
        }

        [Fact]
        public void Render_HatchFillWithHole_UsesEvenOdd()
        {
            var scene = new SceneData();
            var fill = new SceneFill();
            fill.Loops.Add(new double[] { 10, 5, 30, 5, 30, 25, 10, 25 });
            fill.Loops.Add(new double[] { 16, 11, 24, 11, 24, 19, 16, 19 });
            scene.Fills.Add(fill);

            var request = new RenderRequestData { WidthUcs = 120, HeightUcs = 30, Scene = scene };
            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                RasterLayout layout = frame.Layout;
                Assert.True(IsInkNear(frame.Bitmap, layout, 12.0, 15.0, 2), "ring area must be black");
                Assert.False(IsInkNear(frame.Bitmap, layout, 20.0, 15.0, 2), "hole must be white");
                Assert.False(IsInkNear(frame.Bitmap, layout, 5.0, 15.0, 2), "background must be white");
            }
        }

        [Fact]
        public void Render_OccluderHidesContent()
        {
            var scene = new SceneData();
            scene.Strokes.Add(new SceneStroke { Points = new double[] { 10, 15, 50, 15 } });
            scene.Occluders.Add(new SceneOccluder { X = 20, Y = 10, Width = 10, Height = 10 });

            var request = new RenderRequestData { WidthUcs = 120, HeightUcs = 30, Scene = scene };
            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                RasterLayout layout = frame.Layout;
                Assert.True(IsInkNear(frame.Bitmap, layout, 15.0, 15.0, 2), "visible stroke left of occluder");
                Assert.False(IsInkNear(frame.Bitmap, layout, 25.0, 15.0, 2), "stroke under occluder must be white");
                Assert.True(IsInkNear(frame.Bitmap, layout, 45.0, 15.0, 2), "visible stroke right of occluder");
            }
        }

        [Fact]
        public void Render_EmptyScene_IsWhite()
        {
            var request = new RenderRequestData { WidthUcs = 120, HeightUcs = 30, Scene = new SceneData() };
            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                Assert.Equal(0.0, frame.GlyphMedianPx);
                Assert.Equal(0, frame.RerenderCount);
                Assert.False(frame.LowDensity);
                Assert.True(ColumnHasNoInk(frame.Bitmap, 0));
                Assert.True(ColumnHasNoInk(frame.Bitmap, frame.Layout.Width - 1));
                Assert.Equal(3000, frame.Layout.Width);
                Assert.Equal(750, frame.Layout.Height);
            }
        }

        [Fact]
        public void Render_AdaptiveDensity_RerendersSmallGlyphs()
        {
            // 1.2 unit tall boxes: 18 px at 1500 long side, 27 px after one 1.5x re-render.
            var scene = new SceneData();
            scene.Strokes.Add(new SceneStroke { Points = new double[] { 10, 5, 11.2, 5, 11.2, 6.2, 10, 6.2 }, Closed = true });
            scene.Strokes.Add(new SceneStroke { Points = new double[] { 20, 5, 21.2, 5, 21.2, 6.2, 20, 6.2 }, Closed = true });

            var request = new RenderRequestData
            {
                WidthUcs = 100,
                HeightUcs = 20,
                Scene = scene,
                Options = new RenderOptions { TargetLongSidePx = 1500 }
            };

            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                Assert.True(frame.RerenderCount >= 1, "small glyphs must trigger adaptive re-render");
                Assert.False(frame.LowDensity);
                Assert.True(frame.GlyphMedianPx >= SkiaSceneRenderer.MinGlyphPx);
                Assert.True(Math.Max(frame.Layout.Width, frame.Layout.Height) > 1500);
                Assert.Empty(frame.Warnings);
            }
        }

        [Fact]
        public void Render_LowDensity_UpscalesForOcrAndFlags()
        {
            var scene = new SceneData();
            scene.Strokes.Add(new SceneStroke { Points = new double[] { 10, 0.6, 10.12, 0.6, 10.12, 0.72, 10, 0.72 }, Closed = true });
            scene.Strokes.Add(new SceneStroke { Points = new double[] { 20, 0.6, 20.12, 0.6, 20.12, 0.72, 20, 0.72 }, Closed = true });

            var request = new RenderRequestData
            {
                WidthUcs = 100,
                HeightUcs = 2,
                Scene = scene,
                Options = new RenderOptions { TargetLongSidePx = 1500 }
            };

            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                Assert.True(frame.LowDensity);
                Assert.Contains("lowDensity", frame.Warnings);
                Assert.Equal(5, frame.RerenderCount);
                Assert.Equal(18000, frame.Layout.Width);
                Assert.Equal(360, frame.Layout.Height);
                Assert.Equal(100.0 / 9000.0 * 0.5, frame.Layout.UnitsPerPixel, 12);
            }
        }

        [Theory]
        [InlineData("single_line")]
        [InlineData("hatch_filled")]
        [InlineData("nested_block")]
        [InlineData("exploded_dim")]
        public void Render_FixtureMatchesGolden(string fixtureName)
        {
            string fixtureDir = FixturePaths.RenderDir;
            string jsonPath = Path.Combine(fixtureDir, fixtureName + ".json");
            string goldenPath = Path.Combine(fixtureDir, fixtureName + ".golden.png");
            Assert.True(File.Exists(jsonPath), "missing fixture: " + jsonPath);

            RenderRequestData request;
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath)))
            {
                request = Session.ParseRenderRequest(doc.RootElement);
            }

            byte[] actualPng;
            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                actualPng = frame.EncodePng();
                Assert.True(frame.Layout.UcsWidth >= request.WidthUcs - 1e-9);
                Assert.True(frame.Layout.UcsHeight >= request.HeightUcs - 1e-9);
            }

            if (string.Equals(Environment.GetEnvironmentVariable("OCRCAD_UPDATE_GOLDENS"), "1", StringComparison.Ordinal))
            {
                File.WriteAllBytes(goldenPath, actualPng);
                return;
            }

            Assert.True(File.Exists(goldenPath), "missing golden: " + goldenPath + " (run with OCRCAD_UPDATE_GOLDENS=1 to generate)");

            using (SKBitmap expected = SKBitmap.Decode(File.ReadAllBytes(goldenPath)))
            using (SKBitmap actual = SKBitmap.Decode(actualPng))
            {
                Assert.NotNull(expected);
                Assert.NotNull(actual);
                Assert.Equal(expected.Width, actual.Width);
                Assert.Equal(expected.Height, actual.Height);
                Assert.True(expected.Bytes.SequenceEqual(actual.Bytes), "golden mismatch for fixture " + fixtureName);
            }
        }

        [Fact]
        public void Worker_AcceptsCoreProtocolRequestAndReturnsPng()
        {
            var scene = new OcrCad.Core.Scene.Scene();
            scene.AddStroke(new[] { new Pt2(10, 5), new Pt2(10, 25) });
            scene.AddFill(MakeFill(new[] { new Pt2(20, 5), new Pt2(40, 5), new Pt2(40, 25), new Pt2(20, 25) }));
            scene.AddOccluder(new Rect2(50, 8, 70, 22));
            scene.AddWarning("scene note");

            var region = new RegionContext { WidthUcs = 120, HeightUcs = 50, UcsMin = new Pt2(0, 0) };
            Dictionary<string, object> coreRequest = WorkerProtocol.BuildRenderOcrRequest(
                region,
                scene,
                new OcrCad.Core.Diagnostics.Settings { TargetLongSidePx = 3000 });

            string requestJson = MiniJson.Serialize(coreRequest);
            using (JsonDocument doc = JsonDocument.Parse(requestJson))
            {
                byte[] png;
                Dictionary<string, object> result = Session.HandleRenderOcr(doc.RootElement, out png);

                var image = result["image"] as Dictionary<string, object>;
                var metrics = result["metrics"] as Dictionary<string, object>;
                Assert.NotNull(image);
                Assert.NotNull(metrics);
                Assert.Equal(3000, Convert.ToInt32(image["pxW"]));
                Assert.Equal(1250, Convert.ToInt32(image["pxH"]));
                Assert.Equal(0.04, Convert.ToDouble(image["unitsPerPixel"]), 9);
                Assert.Equal(0, Convert.ToInt32(metrics["axisRotation"]));
                var warnings = metrics["warnings"] as List<object>;
                Assert.NotNull(warnings);
                Assert.DoesNotContain("scene note", warnings.Cast<string>());

                using (SKBitmap decoded = SKBitmap.Decode(png))
                {
                    Assert.NotNull(decoded);
                    Assert.Equal(3000, decoded.Width);
                    Assert.Equal(1250, decoded.Height);
                    Assert.True(IsInkNear(decoded, RasterLayout.Create(120, 50, 3000), 30.0, 15.0, 2), "fill from Core JSON must render");
                    Assert.False(IsInkNear(decoded, RasterLayout.Create(120, 50, 3000), 60.0, 15.0, 2), "occluder from Core JSON must clear area");
                }
            }
        }

        [Fact]
        public void Worker_RejectsInvalidRegion()
        {
            using (JsonDocument doc = JsonDocument.Parse("{\"region\":{\"width\":0,\"height\":30},\"scene\":{}}"))
            {
                Assert.Throws<ArgumentException>(() => Session.ParseRenderRequest(doc.RootElement));
            }
        }

        private static OcrCad.Core.Scene.Fill MakeFill(Pt2[] loop)
        {
            var fill = new OcrCad.Core.Scene.Fill();
            fill.Loops.Add(new List<Pt2>(loop));
            return fill;
        }

        private static RenderRequestData MakeBorderRequest(double width, double height, int longSide)
        {
            var scene = new SceneData();
            scene.Strokes.Add(new SceneStroke
            {
                Points = new double[] { 0, 0, width, 0, width, height, 0, height },
                Closed = true
            });
            return new RenderRequestData
            {
                WidthUcs = width,
                HeightUcs = height,
                Scene = scene,
                Options = new RenderOptions { TargetLongSidePx = longSide }
            };
        }

        private static bool IsInk(SKBitmap bitmap, int x, int y)
        {
            if (x < 0 || y < 0 || x >= bitmap.Width || y >= bitmap.Height) return false;
            SKColor color = bitmap.GetPixel(x, y);
            return color.Red < WhiteThreshold && color.Green < WhiteThreshold && color.Blue < WhiteThreshold;
        }

        private static bool IsInkNear(SKBitmap bitmap, RasterLayout layout, double u, double v, int radius)
        {
            int cx = (int)Math.Round(layout.ToCanvasX(u));
            int cy = (int)Math.Round(layout.ToCanvasY(v));
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (IsInk(bitmap, cx + dx, cy + dy)) return true;
                }
            }

            return false;
        }

        private static bool ColumnHasInk(SKBitmap bitmap, int x)
        {
            for (int y = 0; y < bitmap.Height; y++)
            {
                if (IsInk(bitmap, x, y)) return true;
            }

            return false;
        }

        private static bool ColumnHasNoInk(SKBitmap bitmap, int x)
        {
            return !ColumnHasInk(bitmap, x);
        }

        private static bool RowHasInk(SKBitmap bitmap, int y)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (IsInk(bitmap, x, y)) return true;
            }

            return false;
        }
    }

    internal static class FixturePaths
    {
        public static string RenderDir
        {
            get
            {
                string dir = AppContext.BaseDirectory;
                for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
                {
                    string candidate = Path.Combine(dir, "tests", "fixtures", "render");
                    if (Directory.Exists(candidate)) return candidate;
                    DirectoryInfo parent = Directory.GetParent(dir);
                    dir = parent == null ? null : parent.FullName;
                }

                throw new DirectoryNotFoundException("tests/fixtures/render not found above " + AppContext.BaseDirectory);
            }
        }
    }
}
