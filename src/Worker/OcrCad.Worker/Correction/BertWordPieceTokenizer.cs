using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OcrCad.Worker.Correction
{
    /// <summary>One encoded token; CharIndex is set only for a single CJK character token of the source text.</summary>
    public struct BertToken
    {
        public int Id;
        public int CharIndex;
    }

    /// <summary>
    /// Minimal BERT uncased WordPiece tokenizer sufficient for MacBERT4CSC inference:
    /// CJK characters become one token each, Latin/digit runs use greedy WordPiece, punctuation/symbols stay single.
    /// </summary>
    public sealed class BertWordPieceTokenizer
    {
        public const int MaxContentTokens = 126;

        private readonly Dictionary<string, int> _vocab;
        private readonly string[] _idToToken;
        private readonly char[] _singleCjk;

        public int PadId { get; private set; }
        public int UnknownId { get; private set; }
        public int ClsId { get; private set; }
        public int SepId { get; private set; }
        public int VocabSize { get { return _idToToken.Length; } }

        public BertWordPieceTokenizer(string vocabPath)
        {
            if (string.IsNullOrEmpty(vocabPath)) throw new ArgumentNullException("vocabPath");
            string[] lines = File.ReadAllLines(vocabPath, Encoding.UTF8);
            _vocab = new Dictionary<string, int>(lines.Length, StringComparer.Ordinal);
            _idToToken = new string[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                string token = lines[i].TrimEnd('\r', '\n');
                _idToToken[i] = token;
                if (!_vocab.ContainsKey(token)) _vocab[token] = i;
            }

            _singleCjk = new char[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                string token = _idToToken[i];
                _singleCjk[i] = token.Length == 1 && IsCjk(token[0]) ? token[0] : '\0';
            }

            PadId = Lookup("[PAD]");
            UnknownId = Lookup("[UNK]");
            ClsId = Lookup("[CLS]");
            SepId = Lookup("[SEP]");
        }

        private int Lookup(string token)
        {
            int id;
            return _vocab.TryGetValue(token, out id) ? id : 0;
        }

        public bool IsCorrectableToken(int id)
        {
            return id >= 0 && id < _singleCjk.Length && _singleCjk[id] != '\0';
        }

        public bool TryGetSingleCjk(int id, out char value)
        {
            value = '\0';
            if (id < 0 || id >= _singleCjk.Length) return false;
            value = _singleCjk[id];
            return value != '\0';
        }

        /// <summary>Encodes text into content tokens (without [CLS]/[SEP]), truncated to MaxContentTokens.</summary>
        public List<BertToken> Encode(string text)
        {
            var tokens = new List<BertToken>();
            if (string.IsNullOrEmpty(text)) return tokens;

            int i = 0;
            while (i < text.Length && tokens.Count < MaxContentTokens)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    i++;
                    continue;
                }

                if (IsCjk(c))
                {
                    tokens.Add(ResolveToken(c.ToString(), i));
                    i++;
                    continue;
                }

                if (IsAsciiAlnum(c))
                {
                    var word = new StringBuilder();
                    while (i < text.Length && IsAsciiAlnum(text[i]))
                    {
                        word.Append(char.ToLowerInvariant(text[i]));
                        i++;
                    }

                    AddWordPiece(tokens, word.ToString());
                    continue;
                }

                tokens.Add(ResolveToken(c.ToString(), -1));
                i++;
            }

            return tokens;
        }

        private BertToken ResolveToken(string token, int charIndex)
        {
            int id;
            if (!_vocab.TryGetValue(token, out id))
            {
                string lower = token.ToLowerInvariant();
                if (!_vocab.TryGetValue(lower, out id)) id = UnknownId;
            }

            return new BertToken { Id = id, CharIndex = charIndex };
        }

        private void AddWordPiece(List<BertToken> tokens, string word)
        {
            int begin = 0;
            while (begin < word.Length && tokens.Count < MaxContentTokens)
            {
                int end = word.Length;
                int found = -1;
                while (end > begin)
                {
                    string piece = (begin == 0 ? "" : "##") + word.Substring(begin, end - begin);
                    if (_vocab.TryGetValue(piece, out found)) break;
                    end--;
                }

                if (found < 0)
                {
                    tokens.Add(new BertToken { Id = UnknownId, CharIndex = -1 });
                    return;
                }

                tokens.Add(new BertToken { Id = found, CharIndex = -1 });
                begin = end;
            }
        }

        public static bool IsCjk(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF)
                || (c >= 0x3400 && c <= 0x4DBF)
                || (c >= 0xF900 && c <= 0xFAFF);
        }

        private static bool IsAsciiAlnum(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }
    }
}
