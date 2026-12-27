using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;

namespace OcrCad.Core.Layout
{
    /// <summary>
    /// Turns OCR items into reading-order text blocks: orientation groups, canonical-frame rows,
    /// vertical detection, gap based spacing, block classification and speck filtering.
    /// </summary>
    public static class LayoutEngine
    {
        public const string AnnotationSymbols = "Φ±°×≤≥□㎡³²";

        public static List<TextBlock> Build(IEnumerable<OcrItem> items, LayoutOptions options = null)
        {
            LayoutOptions opts = options ?? new LayoutOptions();
            opts.DroppedCount = 0;
            var blocks = new List<TextBlock>();
            var working = new List<OcrItem>();
            if (items != null)
            {
                foreach (OcrItem item in items)
                {
                    if (item == null) continue;
                    if (string.IsNullOrWhiteSpace(item.Text)) continue;
                    if (item.Width <= 0 || item.Height <= 0) continue;
                    working.Add(item);
                }
            }

            if (working.Count == 0) return blocks;

            List<TextBlock> upright = VerticalDetector.DetectAndRemove(working, opts);
            List<OrientationGroup> groups = OrientationGrouper.Group(working, opts.AngleToleranceDeg);

            for (int g = 0; g < groups.Count; g++)
            {
                List<TextBlock> groupBlocks = BuildGroupBlocks(groups[g], opts, g);
                blocks.AddRange(groupBlocks);
            }

            upright.Sort(delegate(TextBlock a, TextBlock b)
            {
                return a.BoundsUcs.Center.X.CompareTo(b.BoundsUcs.Center.X);
            });
            for (int i = 0; i < upright.Count; i++)
            {
                upright[i].GroupOrder = groups.Count;
                blocks.Add(upright[i]);
            }

            // Single vertical boxes returned for upright CJK columns must stay upright: recover
            // per-character member boxes so they are written one upright glyph at a time.
            PromoteVerticalCjkColumns(blocks);

            // Second pass: merge blocks that the row/orientation pass kept apart even though they are
            // adjacent or slightly overlapping on the same visual line (e.g. one CAD line split into
            // several OCR boxes with noisy heights or angles).
            MergeAdjacentBlocks(blocks, opts);

            if (opts.DropIsolatedSingleChar)
            {
                FilterIsolatedSingleChars(blocks, opts);
            }

            return blocks;
        }

        private static void PromoteVerticalCjkColumns(List<TextBlock> blocks)
        {
            for (int i = 0; i < blocks.Count; i++)
            {
                TextBlock block = blocks[i];
                if (block == null || block.Excluded || block.Kind != TextBlockKind.RotatedLine) continue;
                if (block.BoundsUcs == null || block.MemberBoxes.Count > 0) continue;
                string text = (block.Text ?? "").Trim();
                if (text.Length < 2 || !IsCjkDominant(text)) continue;
                if (!IsTopToBottom(block.AngleRad)) continue;

                Rect2 aabb = block.BoundsUcs.Aabb();
                if (aabb.Height <= 1.2 * Math.Max(1e-9, aabb.Width)) continue;

                double readingLength = block.BoundsUcs.Width;
                double glyphWidth = block.BoundsUcs.Height;
                if (readingLength <= 1e-9 || glyphWidth <= 1e-9) continue;
                double ux = Math.Cos(block.AngleRad);
                double uy = Math.Sin(block.AngleRad);
                double step = readingLength / text.Length;
                var members = new List<OrientedRect>(text.Length);
                for (int k = 0; k < text.Length; k++)
                {
                    double offset = ((k + 0.5) / text.Length - 0.5) * readingLength;
                    var center = new Pt2(block.BoundsUcs.Center.X + ux * offset, block.BoundsUcs.Center.Y + uy * offset);
                    members.Add(new OrientedRect(center, glyphWidth, step, 0.0));
                }

                Rect2 union = members[0].Aabb();
                for (int k = 1; k < members.Count; k++) union = union.Union(members[k].Aabb());
                block.Kind = TextBlockKind.UprightColumn;
                block.AngleRad = 0.0;
                block.BoundsUcs = new OrientedRect(union.Center, union.Width, union.Height, 0.0);
                block.MemberBoxes.Clear();
                for (int k = 0; k < members.Count; k++) block.MemberBoxes.Add(members[k]);
                block.NeedsConfirm = true;
            }
        }

        private static bool IsTopToBottom(double angleRad)
        {
            double delta = LayoutMath.NormalizeAngle(angleRad + Math.PI * 0.5);
            return Math.Abs(delta) <= 15.0 * Math.PI / 180.0;
        }

        private static bool IsCjkDominant(string text)
        {
            int cjk = 0;
            int other = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (IsCjkChar(c)) cjk++;
                else if (!char.IsWhiteSpace(c)) other++;
            }

            return cjk >= 2 && cjk >= other;
        }

        private static bool IsCjkChar(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF)
                || (c >= 0x3400 && c <= 0x4DBF)
                || (c >= 0xF900 && c <= 0xFAFF);
        }

        /// <summary>
        /// True when the text needs a CJK-capable font: ideographs, CJK punctuation, kana/bopomofo,
        /// CJK compatibility symbols (e.g. ㎡), or full-width forms. Pure Latin, digits and symbols
        /// (Φ ± ° × etc.) return false so they can use an English font.
        /// </summary>
        public static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (IsCjkChar(c)) return true;
                if ((c >= 0x2E80 && c <= 0x303F)
                    || (c >= 0x3040 && c <= 0x33FF)
                    || (c >= 0xFE30 && c <= 0xFE4F)
                    || (c >= 0xFF00 && c <= 0xFFEF))
                {
                    return true;
                }
            }

            return false;
        }

        private static void MergeAdjacentBlocks(List<TextBlock> blocks, LayoutOptions options)
        {
            if (blocks == null || blocks.Count < 2) return;
            int guard = blocks.Count * blocks.Count + 8;
            bool merged = true;
            while (merged && guard-- > 0)
            {
                merged = false;
                for (int i = 0; i < blocks.Count && !merged; i++)
                {
                    if (!CanMergeBlock(blocks[i])) continue;
                    for (int j = i + 1; j < blocks.Count; j++)
                    {
                        if (!CanMergeBlock(blocks[j])) continue;
                        TextBlock combined = TryMergeAdjacent(blocks[i], blocks[j], options);
                        if (combined == null) continue;
                        blocks[i] = combined;
                        blocks.RemoveAt(j);
                        merged = true;
                        break;
                    }
                }
            }
        }

        private static bool CanMergeBlock(TextBlock block)
        {
            return block != null && !block.Excluded && block.BoundsUcs != null
                && (block.Kind == TextBlockKind.Row || block.Kind == TextBlockKind.RotatedLine);
        }

        private static TextBlock TryMergeAdjacent(TextBlock a, TextBlock b, LayoutOptions options)
        {
            double angleTolerance = Math.Max(10.0, options.AngleToleranceDeg * 1.5) * Math.PI / 180.0;
            if (LayoutMath.AngularDistance(a.AngleRad, b.AngleRad) > angleTolerance) return null;

            double wa = Math.Max(1e-6, a.BoundsUcs.Width);
            double wb = Math.Max(1e-6, b.BoundsUcs.Width);
            double sx = Math.Cos(a.AngleRad) * wa + Math.Cos(b.AngleRad) * wb;
            double sy = Math.Sin(a.AngleRad) * wa + Math.Sin(b.AngleRad) * wb;
            double frameAngle = (Math.Abs(sx) < 1e-12 && Math.Abs(sy) < 1e-12)
                ? a.AngleRad
                : LayoutMath.NormalizeAngle(Math.Atan2(sy, sx));

            Rect2 ra = FrameRect(a.BoundsUcs, frameAngle);
            Rect2 rb = FrameRect(b.BoundsUcs, frameAngle);
            double overlapAcross = Math.Min(ra.MaxY, rb.MaxY) - Math.Max(ra.MinY, rb.MinY);
            double minHeight = Math.Min(ra.Height, rb.Height);
            double maxHeight = Math.Max(ra.Height, rb.Height);
            if (minHeight <= 0 || maxHeight <= 0) return null;
            double centerDelta = Math.Abs(ra.Center.Y - rb.Center.Y);
            bool sameLine = (overlapAcross > 0 && overlapAcross >= 0.45 * minHeight)
                || centerDelta <= 0.55 * maxHeight;
            if (!sameLine) return null;

            double overlapAlong = Math.Min(ra.MaxX, rb.MaxX) - Math.Max(ra.MinX, rb.MinX);
            double maxOverlapAlong = 0.35 * Math.Min(ra.Width, rb.Width);
            if (overlapAlong > maxOverlapAlong) return null;
            double gapAlong = -overlapAlong;
            if (gapAlong > 2.0 * maxHeight) return null;

            TextBlock left = ra.Center.X <= rb.Center.X ? a : b;
            TextBlock right = ReferenceEquals(left, a) ? b : a;
            Rect2 rl = ReferenceEquals(left, a) ? ra : rb;
            Rect2 rr = ReferenceEquals(left, a) ? rb : ra;
            string leftText = (left.Text ?? "").Trim();
            string rightText = (right.Text ?? "").Trim();
            string text;
            if (rightText.Length == 0)
            {
                text = leftText;
            }
            else if (leftText.Length == 0)
            {
                text = rightText;
            }
            else
            {
                double gap = rr.MinX - rl.MaxX;
                double charLeft = rl.Width / Math.Max(1, leftText.Length);
                double charRight = rr.Width / Math.Max(1, rightText.Length);
                double charWidth = (charLeft + charRight) * 0.5;
                text = leftText + (gap > 0.6 * charWidth ? " " : "") + rightText;
            }

            double minAlong = Math.Min(ra.MinX, rb.MinX);
            double maxAlong = Math.Max(ra.MaxX, rb.MaxX);
            double minAcross = Math.Min(ra.MinY, rb.MinY);
            double maxAcross = Math.Max(ra.MaxY, rb.MaxY);
            OrientedBox oriented = LayoutMath.FrameBoxToUcs(minAlong, maxAlong, minAcross, maxAcross, frameAngle);

            int charsA = Math.Max(1, (a.Text ?? "").Trim().Length);
            int charsB = Math.Max(1, (b.Text ?? "").Trim().Length);
            double score = (a.Score * charsA + b.Score * charsB) / (charsA + charsB);

            return new TextBlock
            {
                Kind = ClassifyKind(oriented.AngleRad, oriented.Aabb()),
                Text = text.Trim(),
                BoundsUcs = oriented.ToOrientedRect(),
                AngleRad = oriented.AngleRad,
                Score = score,
                NeedsConfirm = score < options.ConfidenceThreshold,
                GroupOrder = Math.Min(a.GroupOrder, b.GroupOrder)
            };
        }

        private static Rect2 FrameRect(OrientedRect rect, double frameAngle)
        {
            Pt2[] corners = rect.Corners();
            var projected = new Pt2[4];
            for (int i = 0; i < 4; i++)
            {
                projected[i] = new Pt2(LayoutMath.ProjectAlong(corners[i], frameAngle), LayoutMath.ProjectAcross(corners[i], frameAngle));
            }

            return Rect2.FromPoints(projected);
        }

        private static TextBlockKind ClassifyKind(double angle, Rect2 aabb)
        {
            double absAngle = Math.Abs(angle);
            bool nearVertical = Math.Abs(absAngle - Math.PI * 0.5) <= 15.0 * Math.PI / 180.0;
            bool tallNarrow = aabb.Height > 2.5 * aabb.Width && Math.Abs(Math.Cos(angle)) < 0.6;
            return nearVertical || tallNarrow ? TextBlockKind.RotatedLine : TextBlockKind.Row;
        }

        private static List<TextBlock> BuildGroupBlocks(OrientationGroup group, LayoutOptions options, int groupOrder)
        {
            double frameAngle = group.AngleRad;
            var entries = new List<RowEntry>(group.Items.Count);
            for (int i = 0; i < group.Items.Count; i++)
            {
                OcrItem item = group.Items[i];
                Rect2 box = LayoutMath.FrameBox(item, frameAngle);
                entries.Add(new RowEntry
                {
                    Item = item,
                    MinAlong = box.MinX,
                    MaxAlong = box.MaxX,
                    MinAcross = box.MinY,
                    MaxAcross = box.MaxY,
                    Height = box.Height
                });
            }

            entries.Sort(delegate(RowEntry a, RowEntry b)
            {
                double ca = (a.MinAcross + a.MaxAcross) * 0.5;
                double cb = (b.MinAcross + b.MaxAcross) * 0.5;
                int byAcross = cb.CompareTo(ca);
                if (byAcross != 0) return byAcross;
                return a.MinAlong.CompareTo(b.MinAlong);
            });

            var rows = new List<RowBucket>();
            for (int i = 0; i < entries.Count; i++)
            {
                RowEntry entry = entries[i];
                RowBucket target = null;
                double bestRatio = 0;
                for (int r = 0; r < rows.Count; r++)
                {
                    RowBucket row = rows[r];
                    double rowHeight = row.MaxAcross - row.MinAcross;
                    double overlap = Math.Min(entry.MaxAcross, row.MaxAcross) - Math.Max(entry.MinAcross, row.MinAcross);
                    double denom = Math.Min(entry.Height, rowHeight);
                    double ratio = (overlap > 0 && denom > 0) ? overlap / denom : 0;
                    double score = ratio >= 0.5 ? ratio : 0;
                    if (score <= 0)
                    {
                        // Short/noisy boxes of one line can sit slightly higher or lower than the row band:
                        // accept them when their vertical centers are close and they do not drift into another line.
                        double centerDelta = Math.Abs((entry.MinAcross + entry.MaxAcross) * 0.5 - (row.MinAcross + row.MaxAcross) * 0.5);
                        double centerLimit = 0.55 * Math.Max(entry.Height, rowHeight);
                        double verticalGap = Math.Max(entry.MinAcross, row.MinAcross) - Math.Min(entry.MaxAcross, row.MaxAcross);
                        if (centerDelta <= centerLimit && verticalGap <= 0.25 * Math.Max(entry.Height, rowHeight))
                        {
                            score = 0.45 + 0.1 * (1.0 - Math.Min(1.0, centerDelta / Math.Max(1e-9, centerLimit)));
                        }
                    }

                    if (score > bestRatio)
                    {
                        bestRatio = score;
                        target = row;
                    }
                }

                if (target == null)
                {
                    target = new RowBucket { MinAcross = entry.MinAcross, MaxAcross = entry.MaxAcross };
                    rows.Add(target);
                }

                target.Entries.Add(entry);
                if (entry.MinAcross < target.MinAcross) target.MinAcross = entry.MinAcross;
                if (entry.MaxAcross > target.MaxAcross) target.MaxAcross = entry.MaxAcross;
            }

            rows.Sort(delegate(RowBucket a, RowBucket b)
            {
                return b.MaxAcross.CompareTo(a.MaxAcross);
            });

            var blocks = new List<TextBlock>();
            for (int r = 0; r < rows.Count; r++)
            {
                List<RowEntry> sorted = rows[r].Entries;
                sorted.Sort(delegate(RowEntry a, RowEntry b)
                {
                    int byAlong = a.MinAlong.CompareTo(b.MinAlong);
                    if (byAlong != 0) return byAlong;
                    return a.MinAcross.CompareTo(b.MinAcross);
                });

                var heights = new List<double>(sorted.Count);
                for (int i = 0; i < sorted.Count; i++) heights.Add(sorted[i].Height);
                double rowHeight = LayoutMath.Median(heights);
                if (rowHeight <= 0) rowHeight = 1;

                var segment = new List<RowEntry>();
                for (int i = 0; i < sorted.Count; i++)
                {
                    RowEntry entry = sorted[i];
                    if (segment.Count > 0)
                    {
                        RowEntry previous = segment[segment.Count - 1];
                        double gap = entry.MinAlong - previous.MaxAlong;
                        if (gap > 2.0 * rowHeight)
                        {
                            blocks.Add(BuildSegmentBlock(segment, frameAngle, options, groupOrder));
                            segment.Clear();
                        }
                    }

                    segment.Add(entry);
                }

                if (segment.Count > 0)
                {
                    blocks.Add(BuildSegmentBlock(segment, frameAngle, options, groupOrder));
                }
            }

            return blocks;
        }

        private static TextBlock BuildSegmentBlock(List<RowEntry> entries, double frameAngle, LayoutOptions options, int groupOrder)
        {
            double minAlong = double.MaxValue, maxAlong = double.MinValue;
            double minAcross = double.MaxValue, maxAcross = double.MinValue;
            var charWidths = new List<double>(entries.Count);
            double scoreWeighted = 0;
            double weightSum = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                RowEntry entry = entries[i];
                if (entry.MinAlong < minAlong) minAlong = entry.MinAlong;
                if (entry.MaxAlong > maxAlong) maxAlong = entry.MaxAlong;
                if (entry.MinAcross < minAcross) minAcross = entry.MinAcross;
                if (entry.MaxAcross > maxAcross) maxAcross = entry.MaxAcross;
                int chars = Math.Max(1, (entry.Item.Text ?? "").Trim().Length);
                charWidths.Add((entry.MaxAlong - entry.MinAlong) / chars);
                int weight = Math.Max(1, chars);
                scoreWeighted += entry.Item.Score * weight;
                weightSum += weight;
            }

            double medianCharWidth = LayoutMath.Median(charWidths);
            if (medianCharWidth <= 0) medianCharWidth = 1;

            string text = "";
            RowEntry previous = null;
            for (int i = 0; i < entries.Count; i++)
            {
                RowEntry entry = entries[i];
                if (previous != null)
                {
                    double gap = entry.MinAlong - previous.MaxAlong;
                    if (gap > 0.6 * medianCharWidth && text.Length > 0 && !text.EndsWith(" ", StringComparison.Ordinal))
                    {
                        text += " ";
                    }
                }

                text += (entry.Item.Text ?? "").Trim();
                previous = entry;
            }

            OrientedBox oriented = LayoutMath.FrameBoxToUcs(minAlong, maxAlong, minAcross, maxAcross, frameAngle);
            double angle = oriented.AngleRad;
            Rect2 aabb = oriented.Aabb();
            TextBlockKind kind = ClassifyKind(angle, aabb);

            double score = weightSum > 0 ? scoreWeighted / weightSum : 0;
            return new TextBlock
            {
                Kind = kind,
                Text = text.Trim(),
                BoundsUcs = oriented.ToOrientedRect(),
                AngleRad = angle,
                Score = score,
                NeedsConfirm = score < options.ConfidenceThreshold,
                GroupOrder = groupOrder
            };
        }

        private static void FilterIsolatedSingleChars(List<TextBlock> blocks, LayoutOptions options)
        {
            var drop = new List<TextBlock>();
            for (int i = 0; i < blocks.Count; i++)
            {
                TextBlock block = blocks[i];
                string text = (block.Text ?? "").Trim();
                if (text.Length != 1) continue;
                char c = text[0];
                if (AnnotationSymbols.IndexOf(c) >= 0) continue;
                if (!IsAlphanumeric(c)) continue;
                if (HasNeighbor(block, blocks)) continue;
                drop.Add(block);
            }

            for (int i = 0; i < drop.Count; i++)
            {
                drop[i].Excluded = true;
                blocks.Remove(drop[i]);
                options.DroppedCount++;
            }
        }

        private static bool HasNeighbor(TextBlock block, List<TextBlock> blocks)
        {
            Rect2 box = block.BoundsUcs.Aabb();
            double reach = Math.Max(box.Height, 1e-9) * 2.5;
            for (int i = 0; i < blocks.Count; i++)
            {
                TextBlock other = blocks[i];
                if (ReferenceEquals(other, block) || other.Excluded) continue;
                Rect2 otherBox = other.BoundsUcs.Aabb();
                if (otherBox.MinX <= box.MaxX + reach && otherBox.MaxX >= box.MinX - reach
                    && otherBox.MinY <= box.MaxY + reach && otherBox.MaxY >= box.MinY - reach)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAlphanumeric(char c)
        {
            return char.IsLetterOrDigit(c);
        }

        private sealed class RowEntry
        {
            public OcrItem Item;
            public double MinAlong;
            public double MaxAlong;
            public double MinAcross;
            public double MaxAcross;
            public double Height;
        }

        private sealed class RowBucket
        {
            public readonly List<RowEntry> Entries = new List<RowEntry>();
            public double MinAcross;
            public double MaxAcross;
        }
    }
}
