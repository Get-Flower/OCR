using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using OcrCad.Core.Geometry;
using OcrCad.Core.Layout;

namespace OcrCad.Core.Annotation
{
    public sealed class AnnotationOptions
    {
        public SymbolMap Symbols { get; set; } = new SymbolMap();
        public bool AllowMText { get; set; } = true;
        public bool MergeTolerances { get; set; } = true;
        public double ConfidenceThreshold { get; set; } = 0.35;
        public double DimensionScoreThreshold { get; set; } = 0.8;
        public Dictionary<string, string> AnnotationDictionary { get; set; }
    }

    /// <summary>
    /// Pure normalization chain: symbol map -> role classification -> numeric context corrections
    /// -> stacked tolerance merge -> dimension numeric sanity.
    /// </summary>
    public static class AnnotationNormalizer
    {
        private static readonly Regex NumericToken = new Regex(@"[-+]?[0-9]+(?:\.[0-9]+)?", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex StackPattern = new Regex(@"\\S[^;]*;", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static List<TextBlock> Normalize(IList<TextBlock> blocks, AnnotationOptions options = null)
        {
            AnnotationOptions opts = options ?? new AnnotationOptions();
            var list = new List<TextBlock>();
            if (blocks == null) return list;
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i] != null && !blocks[i].Excluded) list.Add(blocks[i]);
            }

            for (int i = 0; i < list.Count; i++)
            {
                TextBlock block = list[i];
                block.Text = (block.Text ?? "").Trim();
                block.Text = opts.Symbols.Apply(block.Text);
                block.Role = RoleClassifier.Classify(block.Text);

                if (block.Score < opts.DimensionScoreThreshold
                    && (block.Role == TextRole.Dimension || LooksNumericConfusable(block.Text)))
                {
                    string corrected = ApplyNumericContext(block.Text);
                    if (!string.Equals(corrected, block.Text, StringComparison.Ordinal))
                    {
                        block.Text = corrected;
                        block.Role = RoleClassifier.Classify(corrected);
                    }
                }
            }

            if (opts.MergeTolerances)
            {
                MergeToleranceStacks(list, opts);
            }

            for (int i = 0; i < list.Count; i++)
            {
                TextBlock block = list[i];
                if (block.Excluded) continue;
                if (block.Score < opts.ConfidenceThreshold) block.NeedsConfirm = true;
                if (block.Role == TextRole.Dimension)
                {
                    CheckNumericSanity(block, opts);
                }
            }

            list.RemoveAll(delegate(TextBlock b) { return b.Excluded; });
            return list;
        }

        /// <summary>True when the text looks like a dimension token that ApplyNumericContext would change.</summary>
        public static bool LooksNumericConfusable(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length < 2 || !RoleClassifier.ContainsDigit(value)) return false;
            if (!Regex.IsMatch(value, @"^[Φφ□MR±+\-0-9\.×x°OlI\|SBZ HhKkGgFfNnPpSs]+$")) return false;
            return !string.Equals(ApplyNumericContext(value), value, StringComparison.Ordinal);
        }

        /// <summary>
        /// Common OCR confusions fixed only inside numeric runs (directly after a digit or after a
        /// decimal point that follows a digit). Leading prefixes (SR50, B1) and trailing suffix letters
        /// (10I steel section, 30S, 12B, 2Z) are never rewritten: non-O letters are rewritten only when
        /// more digits follow inside the same numeric run.
        /// </summary>
        public static string ApplyNumericContext(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (!ShouldRewriteConfusable(text, i))
                {
                    sb.Append(c);
                    continue;
                }

                switch (c)
                {
                    case 'O':
                    case 'o':
                        sb.Append('0');
                        break;
                    case 'l':
                    case 'I':
                    case '|':
                        sb.Append('1');
                        break;
                    case 'S':
                        sb.Append('5');
                        break;
                    case 'B':
                        sb.Append('8');
                        break;
                    case 'Z':
                        sb.Append('2');
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }

            return sb.ToString();
        }

        private static bool IsConfusableLetter(char c)
        {
            return c == 'O' || c == 'o' || c == 'l' || c == 'I' || c == '|'
                || c == 'S' || c == 'B' || c == 'Z';
        }

        private static bool InNumericRun(string text, int index)
        {
            if (index <= 0) return false;
            char previous = text[index - 1];
            if (previous >= '0' && previous <= '9') return true;
            return previous == '.' && index >= 2 && text[index - 2] >= '0' && text[index - 2] <= '9';
        }

        private static bool ShouldRewriteConfusable(string text, int index)
        {
            char c = text[index];
            if (!IsConfusableLetter(c) || !InNumericRun(text, index)) return false;
            if (c == 'O' || c == 'o') return true;
            return FollowedByDigit(text, index);
        }

        private static bool FollowedByDigit(string text, int index)
        {
            if (index + 1 < text.Length && text[index + 1] >= '0' && text[index + 1] <= '9') return true;
            return index + 2 < text.Length
                && text[index + 1] == '.'
                && text[index + 2] >= '0'
                && text[index + 2] <= '9';
        }

        private static void MergeToleranceStacks(List<TextBlock> blocks, AnnotationOptions options)
        {
            if (!options.AllowMText) return;

            bool changed = true;
            int guard = 0;
            while (changed && guard < 8)
            {
                changed = false;
                guard++;
                for (int i = 0; i < blocks.Count; i++)
                {
                    TextBlock main = blocks[i];
                    if (main.Excluded || main.Role != TextRole.Dimension) continue;
                    if (StackPattern.IsMatch(main.Text)) continue;
                    if (main.Text.IndexOfAny(new[] { '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' }) < 0) continue;

                    Rect2 mainBox = main.BoundsUcs.Aabb();
                    if (mainBox.Height <= 0 || mainBox.Width <= 0) continue;

                    var candidates = new List<TextBlock>();
                    for (int j = 0; j < blocks.Count; j++)
                    {
                        if (j == i) continue;
                        TextBlock other = blocks[j];
                        if (other.Excluded) continue;
                        string text = other.Text.Trim();
                        if (text.Length < 2 || text.Length > 8) continue;
                        if (!RoleClassifier.IsToleranceToken(text)) continue;
                        Rect2 box = other.BoundsUcs.Aabb();
                        if (box.Height > 0.6 * mainBox.Height) continue;
                        double dx = box.Center.X - mainBox.MaxX;
                        if (dx < -0.4 * mainBox.Height || dx > 2.0 * mainBox.Height) continue;
                        double above = box.Center.Y - mainBox.Center.Y;
                        if (above < -0.7 * mainBox.Height || above > 1.1 * mainBox.Height) continue;
                        candidates.Add(other);
                    }

                    if (candidates.Count < 2) continue;
                    candidates.Sort(delegate(TextBlock a, TextBlock b)
                    {
                        return b.BoundsUcs.Center.Y.CompareTo(a.BoundsUcs.Center.Y);
                    });

                    TextBlock upper = candidates[0];
                    TextBlock lower = candidates[1];
                    if (upper.BoundsUcs.Center.Y - lower.BoundsUcs.Center.Y < 0.15 * mainBox.Height) continue;
                    if (Math.Abs(upper.BoundsUcs.Center.X - lower.BoundsUcs.Center.X) > 0.6 * mainBox.Height) continue;

                    string upperText = NormalizeToleranceToken(upper.Text);
                    string lowerText = NormalizeToleranceToken(lower.Text);
                    main.Text = main.Text + "\\S" + upperText + "^" + lowerText + ";";
                    main.UseMText = true;
                    main.EmitAsStack = true;

                    Rect2 merged = mainBox.Union(upper.BoundsUcs.Aabb()).Union(lower.BoundsUcs.Aabb());
                    main.BoundsUcs = new OrientedRect(merged.Center, merged.Width, merged.Height, main.AngleRad);
                    upper.Excluded = true;
                    lower.Excluded = true;
                    changed = true;
                    break;
                }
            }
        }

        private static string NormalizeToleranceToken(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length > 0 && value[0] != '+' && value[0] != '-' && value[0] != '±')
            {
                value = "+" + value;
            }

            if (value.StartsWith("±", StringComparison.Ordinal))
            {
                value = "+" + value.Substring(1);
            }

            return value;
        }

        private static void CheckNumericSanity(TextBlock block, AnnotationOptions options)
        {
            string value = block.Text ?? "";
            value = StackPattern.Replace(value, "");
            value = value.Replace("Φ", " ").Replace("φ", " ").Replace("±", " ");
            bool parsed = NumericToken.IsMatch(value);
            if (!parsed)
            {
                block.NeedsConfirm = true;
                return;
            }

            if (block.Score < options.DimensionScoreThreshold) block.NeedsConfirm = true;
        }
    }
}
