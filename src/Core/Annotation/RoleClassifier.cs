using System;
using System.Text.RegularExpressions;
using OcrCad.Core.Layout;

namespace OcrCad.Core.Annotation
{
    /// <summary>Content-pattern role classifier for v1: General, Dimension, LeaderNote.</summary>
    public static class RoleClassifier
    {
        private static readonly Regex LeaderStart = new Regex(
            @"^(\d+\s*[\.\)、]|[①-⑳]|[A-Za-z]\s*-|注\s*[:：]?|详见|-\s)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DimensionText = new Regex(
            @"^[Φφ□M]?(?:S?R)?[±]?[0-9]+(?:\.[0-9]+)?(?:[×xX][ΦφM]?[0-9]+(?:\.[0-9]+)?)?(?:°)?(?:[A-Za-z]{1,2}[0-9]{1,2})?(?:[+\-±][0-9]+(?:\.[0-9]+)?)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ToleranceText = new Regex(
            @"^[+\-±]?[0-9]+(?:\.[0-9]+)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static TextRole Classify(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length == 0) return TextRole.General;

            if (LeaderStart.IsMatch(value)) return TextRole.LeaderNote;
            string compact = value.Replace(" ", "");
            if (DimensionText.IsMatch(compact)) return TextRole.Dimension;
            if (compact.IndexOf('±') >= 0 && compact.IndexOfAny(new[] { '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' }) >= 0
                && Regex.IsMatch(compact, @"^[+\-±0-9\.×°Φφ□MRHhKkGgFfNnPpSs]{2,}$"))
            {
                return TextRole.Dimension;
            }

            return TextRole.General;
        }

        public static bool IsToleranceToken(string text)
        {
            return ToleranceText.IsMatch((text ?? "").Trim());
        }

        /// <summary>True when the text contains at least one digit (used for numeric sanity checks).</summary>
        public static bool ContainsDigit(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] >= '0' && text[i] <= '9') return true;
            }

            return false;
        }
    }
}
