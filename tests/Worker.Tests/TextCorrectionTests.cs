using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using OcrCad.Worker.Correction;
using OcrCad.Worker.Ocr;
using Xunit;

namespace OcrCad.Worker.Tests
{
    public class TextCorrectionTests
    {
        private static string VocabPath
        {
            get { return Path.Combine(System.AppContext.BaseDirectory, "models", "corrector", "vocab.txt"); }
        }

        [Fact]
        public void Tokenizer_MapsSingleCjkTokensToSourceIndices()
        {
            var tokenizer = new BertWordPieceTokenizer(VocabPath);
            List<BertToken> tokens = tokenizer.Encode("轴承Φ50 M10");
            Assert.True(tokens.Count >= 5);
            Assert.Equal(0, tokens[0].CharIndex);
            Assert.Equal(1, tokens[1].CharIndex);
            Assert.True(tokenizer.IsCorrectableToken(tokens[0].Id));
            Assert.True(tokenizer.IsCorrectableToken(tokens[1].Id));
            for (int i = 2; i < tokens.Count; i++)
            {
                Assert.True(tokens[i].CharIndex < 0);
            }
        }

        [Fact]
        public void Corrector_FixesChineseTypo_AndProtectsTechnicalText()
        {
            using (var corrector = new MacBertCscCorrector())
            {
                CorrectionResult fixedResult = corrector.Correct("今天新情很好");
                Assert.Equal("今天心情很好", fixedResult.Corrected);
                Assert.Single(fixedResult.Edits);
                Assert.Equal("新", fixedResult.Edits[0].Original);
                Assert.Equal("心", fixedResult.Edits[0].Replacement);

                Assert.Equal("Φ25", corrector.Correct("Φ25").Corrected);
                Assert.Equal("M10×1.5", corrector.Correct("M10×1.5").Corrected);
                Assert.Equal("Q235钢板", corrector.Correct("Q235钢板").Corrected);
                Assert.Equal("未注公差按GB/T1804-m", corrector.Correct("未注公差按GB/T1804-m").Corrected);
                Assert.Equal("Ra3.2", corrector.Correct("Ra3.2").Corrected);
            }
        }

        [Fact]
        public void Service_CorrectsBoxesInPlace_AndSummarizes()
        {
            var boxes = new List<OcrDetectedBox>
            {
                new OcrDetectedBox { Text = "今天新情很好" },
                new OcrDetectedBox { Text = "Φ25" },
                new OcrDetectedBox { Text = "今天新情很好" }
            };
            TextCorrectionSummary summary = TextCorrectionService.CorrectBoxes(boxes);
            Assert.Equal("今天心情很好", boxes[0].Text);
            Assert.Equal("Φ25", boxes[1].Text);
            Assert.Equal("今天心情很好", boxes[2].Text);
            Assert.Equal(2, summary.CorrectedBlocks);
            Assert.Equal(2, summary.EditedCharacters);
        }

        [Fact]
        public void RenderRequest_ParsesCorrectionOptions()
        {
            const string json = "{\"region\":{\"width\":100,\"height\":10},"
                + "\"scene\":{\"strokes\":[],\"fills\":[],\"occluders\":[],\"warnings\":[]},"
                + "\"options\":{\"engine\":\"rapidocr\",\"textCorrection\":false,\"textCorrectionThreshold\":0.6}}";
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                var request = Session.ParseRenderRequest(doc.RootElement);
                Assert.False(request.Options.TextCorrection);
                Assert.Equal(0.6, request.Options.TextCorrectionThreshold, 6);
            }

            const string defaults = "{\"region\":{\"width\":100,\"height\":10},"
                + "\"scene\":{\"strokes\":[],\"fills\":[],\"occluders\":[],\"warnings\":[]},"
                + "\"options\":{\"engine\":\"rapidocr\"}}";
            using (JsonDocument doc = JsonDocument.Parse(defaults))
            {
                var request = Session.ParseRenderRequest(doc.RootElement);
                Assert.True(request.Options.TextCorrection);
                Assert.Equal(0.7, request.Options.TextCorrectionThreshold, 6);
            }
        }
    }
}
