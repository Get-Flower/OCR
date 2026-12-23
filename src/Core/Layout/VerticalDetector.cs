using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;

namespace OcrCad.Core.Layout
{
    /// <summary>
    /// Detects upright stacked columns (one or two characters per OCR item, shared x band, regular
    /// vertical step, column height at least two characters). Matching items are removed from the
    /// input list so the row builder does not consume them again.
    /// </summary>
    public static class VerticalDetector
    {
        private const double MaxUprightAngleDeg = 12.0;
        private const double MaxStepCv = 0.25;
        private const double AmbiguousStepCv = 0.15;

        public static List<TextBlock> DetectAndRemove(IList<OcrItem> items, LayoutOptions options)
        {
            var blocks = new List<TextBlock>();
            if (items == null || items.Count == 0) return blocks;

            var candidates = new List<OcrItem>();
            for (int i = 0; i < items.Count; i++)
            {
                OcrItem item = items[i];
                if (item == null || string.IsNullOrWhiteSpace(item.Text)) continue;
                string text = item.Text.Trim();
                double angleDeg = Math.Abs(LayoutMath.NormalizeAngle(item.AngleRad)) * 180.0 / Math.PI;
                if (angleDeg > MaxUprightAngleDeg) continue;
                if (text.Length < 1 || text.Length > 2) continue;
                if (item.Width <= 0 || item.Height <= 0) continue;
                // Stacked-column items are near-square glyph boxes; wide multi-character boxes belong to rows.
                if (item.Width > 1.25 * item.Height) continue;
                candidates.Add(item);
            }

            if (candidates.Count < 2) return blocks;

            var widths = new List<double>(candidates.Count);
            var heights = new List<double>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                widths.Add(candidates[i].Width);
                heights.Add(candidates[i].Height);
            }

            double medianWidth = LayoutMath.Median(widths);
            double medianHeight = LayoutMath.Median(heights);
            if (medianWidth <= 0 || medianHeight <= 0) return blocks;

            candidates.Sort(delegate(OcrItem a, OcrItem b)
            {
                int byX = a.Center.X.CompareTo(b.Center.X);
                if (byX != 0) return byX;
                return b.Center.Y.CompareTo(a.Center.Y);
            });

            var columns = new List<List<OcrItem>>();
            var columnCenters = new List<double>();
            for (int i = 0; i < candidates.Count; i++)
            {
                OcrItem item = candidates[i];
                int target = -1;
                double bestDistance = double.MaxValue;
                for (int c = 0; c < columns.Count; c++)
                {
                    double distance = Math.Abs(item.Center.X - columnCenters[c]);
                    if (distance <= 0.45 * medianWidth && distance < bestDistance)
                    {
                        bestDistance = distance;
                        target = c;
                    }
                }

                if (target < 0)
                {
                    columns.Add(new List<OcrItem> { item });
                    columnCenters.Add(item.Center.X);
                }
                else
                {
                    columns[target].Add(item);
                    double sum = 0;
                    for (int k = 0; k < columns[target].Count; k++) sum += columns[target][k].Center.X;
                    columnCenters[target] = sum / columns[target].Count;
                }
            }

            var used = new HashSet<OcrItem>();
            for (int c = 0; c < columns.Count; c++)
            {
                List<OcrItem> column = columns[c];
                if (column.Count < 2) continue;
                column.Sort(delegate(OcrItem a, OcrItem b) { return b.Center.Y.CompareTo(a.Center.Y); });

                var chain = new List<OcrItem> { column[0] };
                for (int i = 1; i < column.Count; i++)
                {
                    OcrItem previous = chain[chain.Count - 1];
                    OcrItem current = column[i];
                    double gap = previous.Aabb.MinY - current.Aabb.MaxY;
                    double dx = Math.Abs(previous.Center.X - current.Center.X);
                    double dy = previous.Center.Y - current.Center.Y;
                    bool vertical = gap <= 1.2 * medianHeight && gap >= -0.6 * medianHeight && dy > 0.35 * medianHeight;
                    bool aligned = dx <= 0.5 * medianWidth;
                    if (vertical && aligned)
                    {
                        chain.Add(current);
                    }
                    else
                    {
                        TryCreateColumn(chain, medianHeight, options, blocks, used);
                        chain = new List<OcrItem> { current };
                    }
                }

                TryCreateColumn(chain, medianHeight, options, blocks, used);
            }

            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (used.Contains(items[i])) items.RemoveAt(i);
            }

            return blocks;
        }

        private static void TryCreateColumn(
            List<OcrItem> chain,
            double medianHeight,
            LayoutOptions options,
            List<TextBlock> blocks,
            HashSet<OcrItem> used)
        {
            if (chain == null || chain.Count < 2) return;

            var steps = new List<double>(chain.Count - 1);
            for (int i = 0; i < chain.Count - 1; i++)
            {
                double step = chain[i].Center.Y - chain[i + 1].Center.Y;
                if (step <= 0) return;
                steps.Add(step);
            }

            double cv = LayoutMath.CoefficientOfVariation(steps);
            if (cv > MaxStepCv) return;

            Rect2 union = chain[0].Aabb;
            for (int i = 1; i < chain.Count; i++) union = union.Union(chain[i].Aabb);
            if (union.Height < 1.8 * medianHeight) return;

            var block = new TextBlock
            {
                Kind = TextBlockKind.UprightColumn,
                AngleRad = 0.0,
                BoundsUcs = new OrientedRect(union.Center, union.Width, union.Height, 0.0),
                NeedsConfirm = cv > AmbiguousStepCv || chain.Count == 2
            };

            double scoreWeighted = 0;
            double weightSum = 0;
            for (int i = 0; i < chain.Count; i++)
            {
                OcrItem item = chain[i];
                block.Text += item.Text.Trim();
                block.MemberBoxes.Add(new OrientedRect(item.Center, item.Width, item.Height, 0.0));
                int weight = Math.Max(1, item.Text.Trim().Length);
                scoreWeighted += item.Score * weight;
                weightSum += weight;
                used.Add(item);
            }

            block.Score = weightSum > 0 ? scoreWeighted / weightSum : 0;
            if (block.Score < options.ConfidenceThreshold) block.NeedsConfirm = true;
            blocks.Add(block);
        }
    }
}
