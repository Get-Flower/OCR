using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OcrCad.Worker.Imaging;
using OcrCad.Worker.Ocr;
using SkiaSharp;
using Xunit;

namespace OcrCad.Worker.Tests
{
    public class OcrEngineTests
    {
        private static SKBitmap RenderText(string text, int width, int height, float textSize, string fontFamily)
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bitmap = new SKBitmap(info);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
            using (var font = new SKFont(SKTypeface.FromFamilyName(fontFamily), textSize))
            {
                canvas.Clear(SKColors.White);
                canvas.DrawText(text, 30, height * 0.68f, SKTextAlign.Left, font, paint);
                canvas.Flush();
            }

            return bitmap;
        }

        [Fact]
        public void RapidOcrEngine_RecognizesRenderedLatinText()
        {
            using (var engine = new RapidOcrEngine())
            using (SKBitmap bitmap = RenderText("HELLO 123", 700, 160, 84, "Arial"))
            {
                OcrEngineResult result;
                try
                {
                    result = engine.Recognize(bitmap);
                }
                catch (Exception ex)
                {
                    Assert.Fail("RapidOCR failed to initialize or run: " + ex);
                    return;
                }

                string joined = string.Join(" ", result.Boxes.Select(b => b.Text));
                string diag = "models=" + engine.ResolvedModels + " base=" + AppContext.BaseDirectory
                    + " files=" + string.Join(",", Directory.GetFiles(engine.ModelDirectory));
                Assert.True(result.Boxes.Count > 0, "no boxes returned; " + diag);
                Assert.True(joined.ToUpperInvariant().Contains("HELLO"), "got [" + joined + "] " + diag);
                Assert.Contains("123", joined);
                Assert.StartsWith("rapidocr", result.Engine);
            }
        }

        [Fact]
        public void RapidOcrEngine_RecognizesRenderedChineseText()
        {
            string simsun = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts", "simsun.ttc");
            if (!File.Exists(simsun)) Assert.Fail("SimSun font not found: " + simsun);

            using (var engine = new RapidOcrEngine())
            using (SKBitmap bitmap = RenderChinese("中文测试", 700, 180, 92))
            {
                OcrEngineResult result = engine.Recognize(bitmap);
                string joined = string.Join(" ", result.Boxes.Select(b => b.Text));
                Assert.True(result.Boxes.Count > 0, "no boxes returned");
                Assert.Contains("中", joined);
                Assert.Contains("文", joined);
                Assert.Contains("测", joined);
            }
        }

        private static SKBitmap RenderChinese(string text, int width, int height, float textSize)
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bitmap = new SKBitmap(info);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
            {
                SKTypeface typeface = SKTypeface.FromFamilyName("SimSun");
                if (typeface == null) typeface = SKTypeface.FromFamilyName("Microsoft YaHei");
                using (var font = new SKFont(typeface, textSize))
                {
                    canvas.Clear(SKColors.White);
                    canvas.DrawText(text, 30, height * 0.7f, SKTextAlign.Left, font, paint);
                    canvas.Flush();
                }
            }

            return bitmap;
        }

        [Fact]
        public void RapidOcrEngine_DetectorBox_IsTightenedToStrokeInk()
        {
            using (SKBitmap bitmap = RenderText("To upstream 87L", 1000, 200, 90, "Arial"))
            {
                double inkMinX = double.MaxValue, inkMinY = double.MaxValue, inkMaxX = double.MinValue, inkMaxY = double.MinValue;
                for (int y = 0; y < bitmap.Height; y++)
                {
                    for (int x = 0; x < bitmap.Width; x++)
                    {
                        if (bitmap.GetPixel(x, y).Red >= 128) continue;
                        if (x < inkMinX) inkMinX = x;
                        if (x > inkMaxX) inkMaxX = x;
                        if (y < inkMinY) inkMinY = y;
                        if (y > inkMaxY) inkMaxY = y;
                    }
                }

                double inkW = inkMaxX - inkMinX;
                double inkH = inkMaxY - inkMinY;

                using (PreprocessResult prep = Preprocessor.Run(bitmap, 60))
                using (var engine = new RapidOcrEngine())
                {
                    OcrEngineResult result = engine.Recognize(prep.OcrBitmap);
                    Assert.Single(result.Boxes);
                    OcrDetectedBox box = result.Boxes[0];

                    double[] raw = prep.Transform.InverseQuad(box.QuadXy);
                    double rawH = BoundsHeight(raw);
                    var components = PixelMask.FromBitmap(prep.OcrBitmap).FindComponents();
                    double[] tight = prep.Transform.InverseQuad(InkBoxRefiner.Tighten(box.QuadXy, components, Preprocessor.StrokeHardeningRadius(60)));
                    double tightW = BoundsWidth(tight);
                    double tightH = BoundsHeight(tight);

                    Assert.True(rawH / inkH > 1.3, "detector box should be inflated before tightening: rawH=" + rawH + " inkH=" + inkH);
                    Assert.InRange(tightW / inkW, 0.9, 1.15);
                    Assert.InRange(tightH / inkH, 0.9, 1.15);
                }
            }
        }

        private static double BoundsWidth(double[] quad)
        {
            double min = Math.Min(Math.Min(quad[0], quad[2]), Math.Min(quad[4], quad[6]));
            double max = Math.Max(Math.Max(quad[0], quad[2]), Math.Max(quad[4], quad[6]));
            return max - min;
        }

        private static double BoundsHeight(double[] quad)
        {
            double min = Math.Min(Math.Min(quad[1], quad[3]), Math.Min(quad[5], quad[7]));
            double max = Math.Max(Math.Max(quad[1], quad[3]), Math.Max(quad[5], quad[7]));
            return max - min;
        }

        [Fact]
        public void OpenArrowheadBetweenWords_IsRemovedBeforeRecognition()
        {
            using (var bitmap = new SKBitmap(new SKImageInfo(1400, 320, SKColorType.Bgra8888, SKAlphaType.Opaque)))
            {
                using (var canvas = new SKCanvas(bitmap))
                using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 78))
                {
                    canvas.Clear(SKColors.White);
                    canvas.DrawText("IEC61850 protocol", 40, 120, SKTextAlign.Left, font, paint);
                    float protocolEnd = 40 + font.MeasureText("IEC61850 protocol");
                    float gapX = 40 + font.MeasureText("IEC61850 protocol ") + 20;
                    canvas.DrawText("communication", gapX, 120, SKTextAlign.Left, font, paint);
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = 5;
                    float cx = (protocolEnd + gapX) * 0.5f;
                    var tri = new SKPath();
                    tri.MoveTo(cx, 70);
                    tri.LineTo(cx - 26, 135);
                    tri.LineTo(cx + 26, 135);
                    tri.Close();
                    canvas.DrawPath(tri, paint);
                    canvas.DrawLine(cx, 135, cx, 315, paint);
                }

                using (PreprocessResult prep = Preprocessor.Run(bitmap, 60))
                using (var engine = new RapidOcrEngine())
                {
                    OcrEngineResult result = engine.Recognize(prep.OcrBitmap);
                    string joined = string.Join(" ", result.Boxes.Select(b => b.Text));
                    Assert.Equal("IEC61850 protocol communication", joined);
                }
            }
        }

        [Fact]
        public void Rotated90Degrees_InverseQuadPreservesVerticalReadingEdge()
        {
            using (var bitmap = new SKBitmap(new SKImageInfo(520, 520, SKColorType.Bgra8888, SKAlphaType.Opaque)))
            {
                using (var canvas = new SKCanvas(bitmap))
                using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 80))
                {
                    canvas.Clear(SKColors.White);
                    canvas.Translate(260, 260);
                    canvas.RotateDegrees(90);
                    canvas.DrawText("HELLO", -150, 30, SKTextAlign.Left, font, paint);
                    canvas.Flush();
                }

                using (PreprocessResult prep = Preprocessor.Run(bitmap, 60))
                {
                    Assert.Equal(90, prep.AxisRotation);
                    using (var engine = new RapidOcrEngine())
                    {
                        OcrEngineResult result = engine.Recognize(prep.OcrBitmap);
                        OcrDetectedBox hello = null;
                        foreach (OcrDetectedBox box in result.Boxes)
                        {
                            if (box.Text != null && box.Text.ToUpperInvariant().Contains("HELLO")) hello = box;
                        }

                        Assert.True(hello != null, "rotated OCR did not return HELLO");
                        double[] original = prep.Transform.InverseQuad(hello.QuadXy);
                        double dx = original[2] - original[0];
                        double dy = original[3] - original[1];
                        double along = Math.Sqrt(dx * dx + dy * dy);
                        double ax = original[6] - original[0];
                        double ay = original[7] - original[1];
                        double across = Math.Sqrt(ax * ax + ay * ay);
                        Assert.True(Math.Abs(dy) > Math.Abs(dx), "reading edge must be vertical: dx=" + dx + " dy=" + dy);
                        Assert.True(along > across, "edge 0->1 must stay the long reading edge");
                    }
                }
            }
        }

        [Fact]
        public void TesseractEngine_ParsesLineLevelTsv()
        {
            const string tsv = "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n"
                + "5\t1\t1\t1\t1\t1\t10\t20\t40\t30\t96.5\tHELLO\n"
                + "5\t1\t1\t1\t1\t2\t60\t20\t50\t30\t91.0\t123\n"
                + "5\t1\t1\t1\t2\t1\t10\t80\t30\t30\t88.0\tAB\n";

            OcrEngineResult result = TesseractEngine.ParseTsv(tsv);

            Assert.Equal(2, result.Boxes.Count);
            Assert.Equal("HELLO 123", result.Boxes[0].Text);
            Assert.Equal(10.0, result.Boxes[0].QuadXy[0], 6);
            Assert.Equal(110.0, result.Boxes[0].QuadXy[4], 6);
            Assert.InRange(result.Boxes[0].Score, 0.9, 1.0);
            Assert.Equal("AB", result.Boxes[1].Text);
        }

        [Fact]
        public void TesseractEngine_SanitizesLanguageArgument()
        {
            Assert.Equal("chi_sim+eng", TesseractEngine.SanitizeLanguage(null));
            Assert.Equal("chi_sim", TesseractEngine.SanitizeLanguage("chi_sim+eng; calc.exe"));
            Assert.Equal("eng", TesseractEngine.SanitizeLanguage("eng"));
            Assert.Equal("chi_sim+eng", TesseractEngine.SanitizeLanguage("***"));
        }

        [Fact]
        public void SkewedRender_IsDeskewedAndQuadsMapBackToOriginalPixels()
        {
            using (var bitmap = new SKBitmap(new SKImageInfo(900, 420, SKColorType.Bgra8888, SKAlphaType.Opaque)))
            {
                using (var canvas = new SKCanvas(bitmap))
                using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 80))
                {
                    canvas.Clear(SKColors.White);
                    canvas.Translate(450, 210);
                    canvas.RotateDegrees(8);
                    canvas.DrawText("HELLO 123", -220, 28, SKTextAlign.Left, font, paint);
                }

                using (PreprocessResult prep = Preprocessor.Run(bitmap, 60))
                {
                    Assert.Equal(0, prep.AxisRotation);
                    Assert.InRange(prep.DeskewDeg, 6.0, 10.0);

                    using (var engine = new RapidOcrEngine())
                    {
                        OcrEngineResult result = engine.Recognize(prep.OcrBitmap);
                        string joined = string.Join(" ", result.Boxes.Select(b => b.Text));

                        // Every returned box must map back inside the original bitmap bounds.
                        foreach (OcrDetectedBox box in result.Boxes)
                        {
                            double[] original = prep.Transform.InverseQuad(box.QuadXy);
                            for (int p = 0; p < 4; p++)
                            {
                                Assert.InRange(original[p * 2], 0, 900);
                                Assert.InRange(original[p * 2 + 1], 0, 420);
                            }
                        }

                        Assert.True(result.Boxes.Count > 0, "deskewed OCR returned no boxes");
                        Assert.True(joined.ToUpperInvariant().Contains("HELLO"), "got [" + joined + "]");
                    }
                }
            }
        }
    }
}
