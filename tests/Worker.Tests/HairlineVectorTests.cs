using System;
using System.Collections.Generic;
using System.Linq;
using OcrCad.Worker.Imaging;
using OcrCad.Worker.Ocr;
using SkiaSharp;
using Xunit;

namespace OcrCad.Worker.Tests
{
    public class HairlineVectorTests
    {
        private static readonly Dictionary<char, int[]> Glyphs = new Dictionary<char, int[]>
        {
            { 'H', new[] { 0,0,0,6, 4,0,4,6, 0,3,4,3 } },
            { 'E', new[] { 4,0,0,0, 0,0,0,6, 0,6,4,6, 0,3,3,3 } },
            { 'L', new[] { 0,0,0,6, 0,6,4,6 } },
            { 'O', new[] { 1,0,3,0, 3,0,4,1, 4,1,4,5, 4,5,3,6, 3,6,1,6, 1,6,0,5, 0,5,0,1, 0,1,1,0 } },
            { '1', new[] { 1,1,2,0, 2,0,2,6, 1,6,3,6 } },
            { '2', new[] { 0,1,1,0, 1,0,3,0, 3,0,4,1, 4,1,4,2, 4,2,0,6, 0,6,4,6 } },
            { '3', new[] { 0,0,4,0, 4,0,4,6, 4,6,0,6, 1,3,4,3 } },
        };

        private static SKBitmap Draw(string text, float unit, int pad)
        {
            int width = pad * 2 + (int)(text.Length * 5 * unit) + pad;
            int height = (int)(8 * unit) + pad * 2;
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bitmap = new SKBitmap(info);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = false, StrokeCap = SKStrokeCap.Round })
            {
                canvas.Clear(SKColors.White);
                int pen = pad;
                foreach (char ch in text)
                {
                    if (Glyphs.TryGetValue(ch, out int[] segs))
                    {
                        for (int i = 0; i + 3 < segs.Length; i += 4)
                        {
                            canvas.DrawLine(pen + segs[i] * unit, pad + unit + segs[i + 1] * unit,
                                pen + segs[i + 2] * unit, pad + unit + segs[i + 3] * unit, paint);
                        }
                    }
                    pen += (int)(5 * unit);
                }
                canvas.Flush();
            }
            return bitmap;
        }

        [Fact]
        public void Preprocessor_HairlineVectorText_RecognizedAfterAdaptiveHardening()
        {
            using (SKBitmap bitmap = Draw("HELLO 123", 30, 40))
            using (var engine = new RapidOcrEngine())
            {
                double median = Binarizer.MedianComponentHeight(bitmap.Width, bitmap.Height, Gray(bitmap));
                Assert.InRange(median, 150, 210);

                using (PreprocessResult prep = Preprocessor.Run(bitmap, median))
                {
                    OcrEngineResult result = engine.Recognize(prep.OcrBitmap);
                    string text = string.Join(" ", result.Boxes.Select(b => b.Text));
                    Assert.Contains("HELLO", text);
                    Assert.Contains("123", text);
                }
            }
        }

        private static byte[] Gray(SKBitmap bitmap)
        {
            byte[] bytes = bitmap.Bytes;
            var gray = new byte[bitmap.Width * bitmap.Height];
            for (int i = 0, p = 0; i < gray.Length; i++, p += 4) gray[i] = bytes[p];
            return gray;
        }
    }
}
