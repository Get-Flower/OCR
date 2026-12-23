using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OcrCad.Worker.Correction
{
    public sealed class CorrectionEdit
    {
        public int Index { get; set; }
        public string Original { get; set; } = "";
        public string Replacement { get; set; } = "";
        public double Confidence { get; set; }
    }

    public sealed class CorrectionResult
    {
        public string Original { get; set; } = "";
        public string Corrected { get; set; } = "";
        public List<CorrectionEdit> Edits { get; } = new List<CorrectionEdit>();
        public bool Changed { get { return Edits.Count > 0; } }
    }

    /// <summary>
    /// Chinese spelling correction backed by the open-source pycorrector MacBERT4CSC model
    /// (shibing624/macbert4csc-base-chinese, Apache-2.0) exported to ONNX and run with ONNX Runtime.
    /// Only single CJK character substitutions are applied, so digits, Latin letters and symbols stay untouched.
    /// </summary>
    public sealed class MacBertCscCorrector : IDisposable
    {
        public const double DefaultThreshold = 0.7;
        public const string ModelFileName = "macbert4csc_quantized.onnx";
        public const string VocabFileName = "vocab.txt";

        private readonly object _sync = new object();
        private InferenceSession _session;
        private BertWordPieceTokenizer _tokenizer;
        private string[] _inputNames;
        private string _initError;

        public string ModelDirectory
        {
            get { return Path.Combine(AppContext.BaseDirectory, "models", "corrector"); }
        }

        public bool IsReady
        {
            get { lock (_sync) return _session != null; }
        }

        public string LastError { get { return _initError; } }

        public void EnsureInitialized()
        {
            lock (_sync)
            {
                if (_session != null) return;
                try
                {
                    string dir = ModelDirectory;
                    string modelPath = Path.Combine(dir, ModelFileName);
                    string vocabPath = Path.Combine(dir, VocabFileName);
                    if (!File.Exists(modelPath)) throw new FileNotFoundException("Text correction model not found: " + modelPath);
                    if (!File.Exists(vocabPath)) throw new FileNotFoundException("Text correction vocab not found: " + vocabPath);

                    var tokenizer = new BertWordPieceTokenizer(vocabPath);
                    var options = new SessionOptions
                    {
                        GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                        IntraOpNumThreads = Math.Max(1, Math.Min(4, Environment.ProcessorCount)),
                        InterOpNumThreads = 1
                    };
                    var session = new InferenceSession(modelPath, options);
                    _inputNames = ResolveInputNames(session);
                    _tokenizer = tokenizer;
                    _session = session;
                    _initError = null;
                }
                catch (Exception ex)
                {
                    _initError = ex.GetType().Name + ": " + ex.Message;
                    throw new InvalidOperationException("Text correction initialization failed: " + _initError, ex);
                }
            }
        }

        private static string[] ResolveInputNames(InferenceSession session)
        {
            var names = new List<string>(session.InputMetadata.Keys);
            string ids = names.Contains("input_ids") ? "input_ids" : (names.Count > 0 ? names[0] : "input_ids");
            string mask = names.Contains("attention_mask") ? "attention_mask" : (names.Count > 1 ? names[1] : "attention_mask");
            string types = names.Contains("token_type_ids") ? "token_type_ids" : (names.Count > 2 ? names[2] : "token_type_ids");
            return new[] { ids, mask, types };
        }

        public static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (BertWordPieceTokenizer.IsCjk(text[i])) return true;
            }

            return false;
        }

        public CorrectionResult Correct(string text, double threshold = DefaultThreshold)
        {
            string original = text ?? "";
            var result = new CorrectionResult { Original = original, Corrected = original };
            if (!ContainsCjk(original)) return result;

            EnsureInitialized();
            InferenceSession session;
            BertWordPieceTokenizer tokenizer;
            string[] inputNames;
            lock (_sync)
            {
                session = _session;
                tokenizer = _tokenizer;
                inputNames = _inputNames;
            }

            List<BertToken> tokens = tokenizer.Encode(original);
            bool hasCorrectable = false;
            for (int k = 0; k < tokens.Count; k++)
            {
                if (tokens[k].CharIndex >= 0 && tokenizer.IsCorrectableToken(tokens[k].Id))
                {
                    hasCorrectable = true;
                    break;
                }
            }

            if (!hasCorrectable) return result;

            int length = tokens.Count + 2;
            var inputIds = new DenseTensor<long>(new[] { 1, length });
            var attention = new DenseTensor<long>(new[] { 1, length });
            var tokenTypes = new DenseTensor<long>(new[] { 1, length });
            inputIds[0, 0] = tokenizer.ClsId;
            attention[0, 0] = 1;
            for (int k = 0; k < tokens.Count; k++)
            {
                inputIds[0, k + 1] = tokens[k].Id;
                attention[0, k + 1] = 1;
            }

            inputIds[0, length - 1] = tokenizer.SepId;
            attention[0, length - 1] = 1;

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor(inputNames[0], inputIds),
                NamedOnnxValue.CreateFromTensor(inputNames[1], attention),
                NamedOnnxValue.CreateFromTensor(inputNames[2], tokenTypes)
            };

            double minConfidence = Math.Max(0.0, Math.Min(1.0, threshold));
            using (IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = session.Run(inputs))
            {
                Tensor<float> logits = outputs[0].AsTensor<float>();
                int vocabSize = logits.Dimensions[2];
                var edits = new List<CorrectionEdit>();
                for (int k = 0; k < tokens.Count; k++)
                {
                    BertToken token = tokens[k];
                    if (token.CharIndex < 0 || !tokenizer.IsCorrectableToken(token.Id)) continue;
                    if (token.CharIndex >= original.Length) continue;
                    char sourceChar = original[token.CharIndex];
                    if (sourceChar != TokenizerChar(tokenizer, token.Id)) continue;

                    int row = k + 1;
                    int bestId = -1;
                    float best = float.NegativeInfinity;
                    for (int v = 0; v < vocabSize; v++)
                    {
                        float value = logits[0, row, v];
                        if (value > best)
                        {
                            best = value;
                            bestId = v;
                        }
                    }

                    if (bestId < 0 || bestId == token.Id) continue;
                    char replacement;
                    if (!tokenizer.TryGetSingleCjk(bestId, out replacement)) continue;
                    if (replacement == sourceChar) continue;

                    double sum = 0.0;
                    for (int v = 0; v < vocabSize; v++)
                    {
                        sum += Math.Exp(logits[0, row, v] - best);
                    }

                    double confidence = sum > 0 ? 1.0 / sum : 0.0;
                    if (confidence < minConfidence) continue;
                    edits.Add(new CorrectionEdit
                    {
                        Index = token.CharIndex,
                        Original = sourceChar.ToString(),
                        Replacement = replacement.ToString(),
                        Confidence = confidence
                    });
                }

                if (edits.Count == 0) return result;
                char[] chars = original.ToCharArray();
                for (int i = 0; i < edits.Count; i++)
                {
                    chars[edits[i].Index] = edits[i].Replacement[0];
                    result.Edits.Add(edits[i]);
                }

                result.Corrected = new string(chars);
                return result;
            }
        }

        private static char TokenizerChar(BertWordPieceTokenizer tokenizer, int id)
        {
            char value;
            return tokenizer.TryGetSingleCjk(id, out value) ? value : '\0';
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_session != null)
                {
                    _session.Dispose();
                    _session = null;
                }
            }
        }
    }
}
