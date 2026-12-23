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
