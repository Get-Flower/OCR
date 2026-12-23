using System;
using System.Collections.Generic;
using OcrCad.Worker.Ocr;

namespace OcrCad.Worker.Correction
{
    public sealed class TextCorrectionSummary
    {
        public int Examined { get; set; }
        public int CorrectedBlocks { get; set; }
        public int EditedCharacters { get; set; }
    }

    /// <summary>Applies the shared MacBERT4CSC corrector to OCR text boxes in place.</summary>
    public static class TextCorrectionService
    {
        private static readonly MacBertCscCorrector Shared = new MacBertCscCorrector();

        public static MacBertCscCorrector Corrector { get { return Shared; } }

        public static TextCorrectionSummary CorrectBoxes(IList<OcrDetectedBox> boxes, double threshold = MacBertCscCorrector.DefaultThreshold)
        {
            var summary = new TextCorrectionSummary();
            if (boxes == null || boxes.Count == 0) return summary;

            var cache = new Dictionary<string, CorrectionResult>(StringComparer.Ordinal);
            for (int i = 0; i < boxes.Count; i++)
            {
                OcrDetectedBox box = boxes[i];
                if (box == null) continue;
                string text = box.Text ?? "";
                summary.Examined++;
                if (!MacBertCscCorrector.ContainsCjk(text)) continue;

                CorrectionResult correction;
                if (!cache.TryGetValue(text, out correction))
                {
                    correction = Shared.Correct(text, threshold);
                    cache[text] = correction;
                }

                if (!correction.Changed) continue;
                box.Text = correction.Corrected;
                summary.CorrectedBlocks++;
                summary.EditedCharacters += correction.Edits.Count;
            }

            return summary;
        }
    }
}
