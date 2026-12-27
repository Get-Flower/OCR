using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;
using OcrCad.Core.Layout;
using OcrCad.Core.Ports;

namespace OcrCad.Core.Fit
{
    public sealed class FitOptions
    {
        public string Layer { get; set; } = "OCR_TEXT";
        /// <summary>Text style for blocks containing CJK characters (Chinese font).</summary>
        public string TextStyle { get; set; } = "OCR_STYLE";
        public string TextStylePreset { get; set; } = "ttf-simsun";
        /// <summary>Text style for Latin-only blocks (English font: letters, digits, symbols).</summary>
        public string TextStyleEn { get; set; } = "OCR_STYLE_EN";
        public string TextStylePresetEn { get; set; } = "ttf-arial";
        public string VerticalMode { get; set; } = "perChar";
        public bool AllowMText { get; set; } = true;
        public bool AllowVerticalMText { get; set; }
        public double InkHeightRatio { get; set; } = 0.85;
        /// <summary>
        /// Lower bound of the width factor correction: text is never squeezed below this ratio to fit
        /// a narrow ink box, so glyph width and character spacing keep a natural proportion. Width
        /// overflow beyond the ink box is accepted when the bound is reached.
        /// </summary>
        public double MinWidthFactor { get; set; } = 0.75;
        public double ToleranceUnitsMin { get; set; } = 0.05;
        public double ToleranceFraction { get; set; } = 0.002;
        public int MaxCorrectionRounds { get; set; } = 2;
    }

    /// <summary>One write candidate with its scaled target ink box in region-local UCS.</summary>
    public sealed class FitUnit
    {
        public TextSpec Spec { get; set; }
        public double TargetInkW { get; set; }
        public double TargetInkH { get; set; }
        public double TargetCenterU { get; set; }
        public double TargetCenterV { get; set; }
        public double TargetAngleRad { get; set; }
        public int BlockIndex { get; set; }
        public int MemberIndex { get; set; }

        public Rect2 TargetAabb()
        {
            var rect = new OrientedRect(new Pt2(TargetCenterU, TargetCenterV), TargetInkW, TargetInkH, TargetAngleRad);
            return rect.Aabb();
        }
    }

    public sealed class FitPlan
    {
        public double RegionWidth { get; set; }
        public double RegionHeight { get; set; }
        public Rect2 BlocksUnion { get; set; }
        public double ScaleU { get; set; } = 1.0;
        public double ScaleV { get; set; } = 1.0;
        public double InkHeightRatio { get; set; } = 0.85;
        public bool AllowMText { get; set; }
        public List<FitUnit> Units { get; } = new List<FitUnit>();
    }

    /// <summary>
    /// ExactFit mapper: keeps each block's OCR-detected ink box at 1:1 and emits one TextSpec per line
    /// (or per member glyph for upright columns); FitSolver then corrects font height/width per unit.
    /// </summary>
    public static class FitPlanner
    {
        public static FitPlan Plan(IList<TextBlock> blocks, double regionWidth, double regionHeight, FitOptions options = null)
        {
            FitOptions opts = options ?? new FitOptions();
            var plan = new FitPlan
            {
                RegionWidth = regionWidth,
                RegionHeight = regionHeight,
                InkHeightRatio = opts.InkHeightRatio,
                AllowMText = opts.AllowMText
            };

            var included = new List<TextBlock>();
            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    TextBlock block = blocks[i];
                    if (block == null || block.Excluded) continue;
                    if (string.IsNullOrEmpty((block.Text ?? "").Trim())) continue;
                    if (block.BoundsUcs == null) continue;
                    included.Add(block);
                }
            }

            if (included.Count == 0) return plan;

            Rect2 union = included[0].BoundsUcs.Aabb();
            for (int i = 1; i < included.Count; i++) union = union.Union(included[i].BoundsUcs.Aabb());
            plan.BlocksUnion = union;

            double uw = union.Width;
            double uh = union.Height;
            if (uw <= 1e-12 || uh <= 1e-12) return plan;

            // Write back at the OCR-detected size: the picked rectangle only defines the capture region.
            // Stretching the blocks union onto the rectangle inflates text whenever the pick is loose.
            double ku = 1.0;
            double kv = 1.0;
            plan.ScaleU = ku;
            plan.ScaleV = kv;

            for (int b = 0; b < included.Count; b++)
            {
                TextBlock block = included[b];
                if (block.Kind == TextBlockKind.UprightColumn && !ShouldUseVerticalMText(block, opts))
                {
                    AddUprightColumnUnits(plan, block, b, union, ku, kv, opts);
                }
                else
                {
                    AddLineUnit(plan, block, b, union, ku, kv, opts);
                }
            }

            return plan;
        }

        private static bool ShouldUseVerticalMText(TextBlock block, FitOptions opts)
        {
            return opts.AllowVerticalMText
                && string.Equals(opts.VerticalMode, "mtextVertical", StringComparison.OrdinalIgnoreCase)
                && block.Kind == TextBlockKind.UprightColumn
                && block.MemberBoxes.Count > 0;
        }

        private static void AddLineUnit(
            FitPlan plan,
            TextBlock block,
            int blockIndex,
            Rect2 union,
            double ku,
            double kv,
            FitOptions opts)
        {
            Rect2 aabb = block.BoundsUcs.Aabb();
            // Keep plan coordinates in the region-local UCS frame: HostTextEmitter adds region.UcsMin
            // and HostExtentsProbe subtracts it again, so subtracting the blocks union origin here
            // would shift every written entity by (-union.MinX, -union.MinY).
            double centerU = aabb.Center.X * ku;
            double centerV = aabb.Center.Y * kv;
            double targetAabbW = Math.Max(1e-9, aabb.Width * ku);
            double targetAabbH = Math.Max(1e-9, aabb.Height * kv);

            // Solve for the oriented size whose rotated AABB equals the scaled AABB at the same angle.
            double targetW;
            double targetH;
            double absCos = Math.Abs(Math.Cos(block.AngleRad));
            double absSin = Math.Abs(Math.Sin(block.AngleRad));
            double det = absCos * absCos - absSin * absSin;
            if (Math.Abs(det) > 0.2)
            {
                double solvedW = (targetAabbW * absCos - targetAabbH * absSin) / det;
                double solvedH = (targetAabbH * absCos - targetAabbW * absSin) / det;
                if (solvedW > 1e-9 && solvedH > 1e-9)
                {
                    targetW = solvedW;
                    targetH = solvedH;
                }
                else
                {
                    targetW = Math.Max(1e-9, block.BoundsUcs.Width * ku);
                    targetH = Math.Max(1e-9, block.BoundsUcs.Height * kv);
                }
            }
            else
            {
                // Near 45 degrees the linear system is singular; exact when ku == kv.
                targetW = Math.Max(1e-9, block.BoundsUcs.Width * ku);
                targetH = Math.Max(1e-9, block.BoundsUcs.Height * kv);
            }

            double targetInkW = targetW;
            double targetInkH = targetH;
            bool forcedMText = block.EmitAsStack || block.UseMText || ContainsMTextOnlyContent(block.Text);
            bool useMText = forcedMText && opts.AllowMText;
            string text = block.Text;
            if (ShouldUseVerticalMText(block, opts))
            {
                text = JoinVerticalCharacters(SplitCharacters(text));
                useMText = true;
            }
            else if (useMText)
            {
                text = EscapeLiteralParagraphMarkers(text);
            }

            bool cjk = LayoutEngine.ContainsCjk(block.Text);
            var spec = new TextSpec
            {
                CenterUcs = new Pt2(centerU, centerV),
                AngleRad = block.AngleRad,
                InkWidth = targetInkW,
                InkHeight = targetInkH,
                InitialHeight = targetInkH / Math.Max(0.05, opts.InkHeightRatio),
                InitialWidthFactor = 1.0,
                Text = text,
                UseMText = useMText,
                TextStyle = ResolveStyle(cjk ? opts.TextStyle : opts.TextStyleEn, opts.TextStyle),
                TextStylePreset = ResolveStyle(cjk ? opts.TextStylePreset : opts.TextStylePresetEn, opts.TextStylePreset)
            };

            plan.Units.Add(new FitUnit
            {
                Spec = spec,
                TargetInkW = targetInkW,
                TargetInkH = targetInkH,
                TargetCenterU = centerU,
                TargetCenterV = centerV,
                TargetAngleRad = block.AngleRad,
                BlockIndex = blockIndex,
                MemberIndex = -1
            });
        }

        private static void AddUprightColumnUnits(
            FitPlan plan,
            TextBlock block,
            int blockIndex,
            Rect2 union,
            double ku,
            double kv,
            FitOptions opts)
        {
            string text = block.Text ?? "";
            var chars = SplitCharacters(text);
            List<OrientedRect> members = block.MemberBoxes;
            if (members == null || members.Count == 0)
            {
                AddLineUnit(plan, block, blockIndex, union, ku, kv, opts);
                return;
            }

            for (int m = 0; m < members.Count; m++)
            {
                OrientedRect member = members[m];
                Rect2 box = member.Aabb();
                double centerU = box.Center.X * ku;
                double centerV = box.Center.Y * kv;
                double targetW = Math.Max(1e-9, box.Width * ku);
                double targetH = Math.Max(1e-9, box.Height * kv);

                string chunk;
                if (chars.Count == members.Count)
                {
                    chunk = chars[m];
                }
                else if (!string.IsNullOrEmpty(text))
                {
                    int start = (int)Math.Floor((double)m * text.Length / members.Count);
                    int end = (int)Math.Floor((double)(m + 1) * text.Length / members.Count);
                    if (end <= start) end = Math.Min(text.Length, start + 1);
                    chunk = text.Substring(start, end - start);
                }
                else
                {
                    chunk = "";
                }

                if (string.IsNullOrEmpty(chunk)) continue;
                bool chunkCjk = LayoutEngine.ContainsCjk(chunk);
                var spec = new TextSpec
                {
                    CenterUcs = new Pt2(centerU, centerV),
                    AngleRad = 0.0,
                    InkWidth = targetW,
                    InkHeight = targetH,
                    InitialHeight = targetH / Math.Max(0.05, opts.InkHeightRatio),
                    InitialWidthFactor = 1.0,
                    Text = chunk,
                    UseMText = opts.AllowMText && chunk.Length > 1,
                    TextStyle = ResolveStyle(chunkCjk ? opts.TextStyle : opts.TextStyleEn, opts.TextStyle),
                    TextStylePreset = ResolveStyle(chunkCjk ? opts.TextStylePreset : opts.TextStylePresetEn, opts.TextStylePreset)
                };

                plan.Units.Add(new FitUnit
                {
                    Spec = spec,
                    TargetInkW = targetW,
                    TargetInkH = targetH,
                    TargetCenterU = centerU,
                    TargetCenterV = centerV,
                    TargetAngleRad = 0.0,
                    BlockIndex = blockIndex,
                    MemberIndex = m
                });
            }
        }

        private static string ResolveStyle(string preferred, string fallback)
        {
            return string.IsNullOrEmpty(preferred) ? fallback : preferred;
        }

        private static List<string> SplitCharacters(string text)
        {
            var chars = new List<string>();
            if (string.IsNullOrEmpty(text)) return chars;
            for (int i = 0; i < text.Length; i++)
            {
                chars.Add(text[i].ToString());
            }

            return chars;
        }

        /// <summary>
        /// Stacks vertical characters as MText paragraphs. Literal backslashes are escaped so they
        /// cannot merge with the generated \P separators into accidental control sequences.
        /// </summary>
        private static string JoinVerticalCharacters(List<string> characters)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < characters.Count; i++)
            {
                if (i > 0) sb.Append("\\P");
                string c = characters[i];
                if (c == "\\") sb.Append("\\\\");
                else sb.Append(c);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Escapes literal \P sequences that OCR may return (for example a path like C:\Program) so
        /// MText shows them as text; generated tolerance stacks (\S...;) stay intact.
        /// </summary>
        private static string EscapeLiteralParagraphMarkers(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("\\P", StringComparison.Ordinal) < 0) return text;
            var sb = new System.Text.StringBuilder(text.Length + 8);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == 'S')
                {
                    int end = text.IndexOf(';', i + 2);
                    if (end > i)
                    {
                        sb.Append(text, i, end - i + 1);
                        i = end + 1;
                        continue;
                    }
                }

                if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == 'P')
                {
                    sb.Append("\\\\P");
                    i += 2;
                    continue;
                }

                sb.Append(text[i]);
                i++;
            }

            return sb.ToString();
        }

        private static bool ContainsMTextOnlyContent(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("\\S", StringComparison.Ordinal) >= 0
                || text.IndexOf('\n') >= 0
                || text.IndexOf('\r') >= 0;
        }
    }
}
