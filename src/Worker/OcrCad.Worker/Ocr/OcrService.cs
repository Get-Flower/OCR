using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OcrCad.Worker.Ocr
{
    /// <summary>Chooses the OCR backend: RapidOCR default, Tesseract CLI as fallback.</summary>
    public sealed class OcrService : IDisposable
    {
        private readonly RapidOcrEngine _rapid = new RapidOcrEngine();
        private readonly TesseractEngine _tesseract = new TesseractEngine();

        public OcrEngineResult Recognize(SKBitmap bitmap, string engine, string lang)
        {
            var warnings = new List<string>();
            bool forceTesseract = string.Equals(engine, "tesseract", StringComparison.OrdinalIgnoreCase);
            if (!forceTesseract)
            {
                try
                {
                    OcrEngineResult result = _rapid.Recognize(bitmap);
                    result.Warnings.AddRange(warnings);
                    return result;
                }
                catch (Exception ex)
                {
                    warnings.Add("RapidOCR 识别失败: " + ex.Message);
                }
            }

            try
            {
                OcrEngineResult fallback = _tesseract.Recognize(bitmap, lang);
                fallback.Warnings.Add("已回退到 Tesseract 引擎");
                fallback.Warnings.AddRange(warnings);
                return fallback;
            }
            catch (Exception ex)
            {
                warnings.Add("Tesseract 识别失败: " + ex.Message);
                throw new InvalidOperationException("No OCR engine available: " + string.Join("; ", warnings), ex);
            }
        }

        public void Dispose()
        {
            _rapid.Dispose();
        }
    }
}
