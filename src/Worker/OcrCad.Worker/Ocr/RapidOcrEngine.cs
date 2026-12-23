using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RapidOcrNet;
using SkiaSharp;

namespace OcrCad.Worker.Ocr
{
    /// <summary>
    /// RapidOCR (PP-OCRv5 ONNX) engine: detection + textline orientation + Chinese/English recognition.
    /// Models live in models/v5 next to the worker; the package ships det/cls and we ship the Chinese recognizer.
    /// </summary>
    public sealed class RapidOcrEngine : IDisposable
    {
        private readonly object _sync = new object();
        private RapidOcr _ocr;
        private string _initError;

        public bool IsInitialized
        {
            get { lock (_sync) return _ocr != null; }
        }

        public string LastError { get { return _initError; } }
        public string ResolvedModels { get; private set; } = "";

        public string ModelDirectory
        {
            get { return Path.Combine(AppContext.BaseDirectory, "models", "v5"); }
        }

        public void EnsureInitialized()
        {
            lock (_sync)
            {
                if (_ocr != null) return;
                try
                {
                    string dir = ModelDirectory;
                    if (!Directory.Exists(dir)) throw new FileNotFoundException("OCR model directory not found: " + dir);

                    string det = FindModel(dir, "ch_PP-OCRv5_det", "det");
                    string cls = FindModel(dir, "cls", "cls");
                    string rec = FindModel(dir, "ch_PP-OCRv5_rec_mobile", "ch_PP-OCRv5_rec");
                    string keys = FindKeys(dir, "ppocrv5_dict.txt");

                    int threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount));
                    ResolvedModels = "det=" + Path.GetFileName(det) + "; cls=" + Path.GetFileName(cls)
                        + "; rec=" + Path.GetFileName(rec) + "; keys=" + Path.GetFileName(keys) + "; dir=" + dir;
                    var ocr = new RapidOcr();
                    ocr.InitModels(det, cls, rec, keys, threads);
                    _ocr = ocr;
                    _initError = null;
                }
                catch (Exception ex)
                {
                    _initError = ex.GetType().Name + ": " + ex.Message;
                    throw new InvalidOperationException("RapidOCR initialization failed: " + _initError, ex);
                }
            }
        }

        public OcrEngineResult Recognize(SKBitmap bitmap)
        {
            EnsureInitialized();
            var result = new OcrEngineResult { Engine = "rapidocr" };
            if (bitmap == null) return result;

            OcrResult raw = _ocr.Detect(bitmap, RapidOcrOptions.Default);
            if (raw == null || raw.TextBlocks == null) return result;

            for (int i = 0; i < raw.TextBlocks.Length; i++)
            {
                TextBlock block = raw.TextBlocks[i];
                if (block == null || string.IsNullOrWhiteSpace(block.Text)) continue;
                if (block.BoxPoints == null || block.BoxPoints.Length < 4) continue;

                var xy = new double[8];
                for (int p = 0; p < 4; p++)
                {
                    xy[p * 2] = block.BoxPoints[p].X;
                    xy[p * 2 + 1] = block.BoxPoints[p].Y;
                }

                double score = AverageScore(block);
                result.Boxes.Add(new OcrDetectedBox
                {
                    QuadXy = OcrQuadOrder.Normalize(xy),
                    Text = (block.Text ?? "").Trim(),
                    Score = score
                });
            }

            return result;
        }

        private static double AverageScore(TextBlock block)
        {
            if (block.CharScores != null && block.CharScores.Length > 0)
            {
                double sum = 0;
                for (int i = 0; i < block.CharScores.Length; i++) sum += block.CharScores[i];
                return sum / block.CharScores.Length;
            }

            return block.BoxScore;
        }

        private static string FindModel(string dir, string preferred, string fallbackContains)
        {
            string exact = Path.Combine(dir, preferred + ".onnx");
            if (File.Exists(exact)) return exact;
            string[] files = Directory.GetFiles(dir, "*.onnx");
            string match = files.FirstOrDefault(f => Path.GetFileName(f).IndexOf(fallbackContains, StringComparison.OrdinalIgnoreCase) >= 0);
            if (match != null) return match;
            throw new FileNotFoundException("OCR model not found in " + dir + " (" + preferred + " / " + fallbackContains + ")");
        }

        private static string FindKeys(string dir, string preferred)
        {
            string exact = Path.Combine(dir, preferred);
            if (File.Exists(exact)) return exact;
            string[] files = Directory.GetFiles(dir, "*.txt");
            string match = files.FirstOrDefault(f => Path.GetFileName(f).IndexOf("dict", StringComparison.OrdinalIgnoreCase) >= 0 && Path.GetFileName(f).IndexOf("latin", StringComparison.OrdinalIgnoreCase) < 0);
            if (match != null) return match;
            throw new FileNotFoundException("OCR dictionary not found in " + dir + " (" + preferred + ")");
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_ocr != null)
                {
                    try { _ocr.Dispose(); }
                    catch { }
                    _ocr = null;
                }
            }
        }
    }
}
