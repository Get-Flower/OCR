using System;
using System.Collections.Generic;
using System.Linq;
using OcrCad.Core.Annotation;
using OcrCad.Core.Geometry;
using OcrCad.Core.Layout;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class LayoutTests
    {
        private static OcrItem Item(double cx, double cy, double width, double height, double angleDeg, string text, double score = 0.95)
        {
            double angle = angleDeg * Math.PI / 180.0;
            double c = Math.Cos(angle);
            double s = Math.Sin(angle);
            double hw = width * 0.5;
            double hh = height * 0.5;
            var local = new[]
            {
                new Pt2(-hw, hh),
                new Pt2(hw, hh),
                new Pt2(hw, -hh),
                new Pt2(-hw, -hh)
            };
            var quad = new Pt2[4];
            for (int i = 0; i < 4; i++)
            {
                quad[i] = new Pt2(cx + local[i].X * c - local[i].Y * s, cy + local[i].X * s + local[i].Y * c);
            }

            return new OcrItem { Quad = quad, Text = text, Score = score };
        }

        [Fact]
        public void HorizontalRows_AreOrderedTopToBottomWithSpaces()
        {
            var items = new List<OcrItem>
            {
                Item(10, 26, 12, 8, 0, "AB"),
                Item(28, 26, 12, 8, 0, "CD"),
                Item(10, 14, 10, 8, 0, "EF"),
                Item(32, 14, 10, 8, 0, "GH")
            };

            List<TextBlock> blocks = LayoutEngine.Build(items);

            Assert.Equal(2, blocks.Count);
            Assert.All(blocks, b => Assert.Equal(TextBlockKind.Row, b.Kind));
            Assert.Equal("AB CD", blocks[0].Text.Trim());
            Assert.Equal("EF GH", blocks[1].Text.Trim());
            Assert.True(blocks[0].BoundsUcs.Center.Y > blocks[1].BoundsUcs.Center.Y);
            Assert.Equal(0.0, blocks[0].AngleRad, 9);
        }

        [Fact]
        public void LargeHorizontalGap_InsertsSpace()
        {
            var items = new List<OcrItem>
            {
                Item(10, 20, 10, 8, 0, "1"),
                Item(30, 20, 10, 8, 0, "2")
            };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });
            Assert.Single(blocks);
            Assert.Equal("1 2", blocks[0].Text);
        }

        [Fact]
        public void Rotated45DegreeRow_IsGroupedAndKeepsAngle()
        {
            double angle = 45.0;
            double rad = angle * Math.PI / 180.0;
            var items = new List<OcrItem>();
            string[] texts = { "A", "B", "C" };
            for (int i = 0; i < 3; i++)
            {
                double d = i * 12.0;
                double cx = 20 + d * Math.Cos(rad);
                double cy = 20 + d * Math.Sin(rad);
                items.Add(Item(cx, cy, 9, 8, angle, texts[i]));
            }

            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Single(blocks);
            Assert.Equal(45.0, blocks[0].AngleRad * 180.0 / Math.PI, 1);
            Assert.Equal("ABC", blocks[0].Text);
        }

        [Fact]
        public void RotatedVerticalLine_IsDetectedWithReadingDirection()
        {
            var items = new List<OcrItem>
            {
                Item(50, 10, 8, 8, 90, "A"),
                Item(50, 22, 8, 8, 90, "B"),
                Item(50, 34, 8, 8, 90, "C")
            };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Single(blocks);
            Assert.Equal(TextBlockKind.RotatedLine, blocks[0].Kind);
            Assert.Equal(90.0, blocks[0].AngleRad * 180.0 / Math.PI, 1);
            Assert.Equal("ABC", blocks[0].Text);
        }

        [Fact]
        public void UprightStackedColumn_IsDetectedTopToBottom()
        {
            var items = new List<OcrItem>
            {
                Item(20, 28, 8, 8, 0, "A"),
                Item(20.5, 18, 8, 8, 0, "B"),
                Item(19.6, 8, 8, 8, 0, "C")
            };
            List<TextBlock> blocks = LayoutEngine.Build(items);

            Assert.Single(blocks);
            Assert.Equal(TextBlockKind.UprightColumn, blocks[0].Kind);
            Assert.Equal("ABC", blocks[0].Text);
            Assert.Equal(0.0, blocks[0].AngleRad);
            Assert.Equal(3, blocks[0].MemberBoxes.Count);
            Assert.True(blocks[0].BoundsUcs.Height > blocks[0].BoundsUcs.Width);
        }

        [Fact]
        public void MixedRegion_ProducesRowRotatedAndColumnBlocks()
        {
            var items = new List<OcrItem>
            {
                Item(10, 80, 10, 8, 0, "H1"),
                Item(22, 80, 10, 8, 0, "H2"),
                Item(200, 200, 9, 8, 45, "A"),
                Item(209, 209, 9, 8, 45, "B"),
                Item(400, 290, 8, 8, 0, "X"),
                Item(400, 280, 8, 8, 0, "Y")
            };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Equal(3, blocks.Count);
            Assert.Contains(blocks, b => b.Kind == TextBlockKind.Row && b.Text.Contains("H1"));
            Assert.Contains(blocks, b => b.Kind == TextBlockKind.UprightColumn && b.Text == "XY");
            Assert.Contains(blocks, b => Math.Abs(b.AngleRad * 180.0 / Math.PI - 45.0) < 2.0);
        }

        [Fact]
        public void IsolatedSingleCharSpeck_IsDropped_ButSymbolIsKept()
        {
            var speck = new List<OcrItem> { Item(10, 10, 4, 4, 0, "x") };
            List<TextBlock> dropped = LayoutEngine.Build(speck);
            Assert.Empty(dropped);

            var symbol = new List<OcrItem> { Item(10, 10, 6, 6, 0, "Φ") };
            List<TextBlock> kept = LayoutEngine.Build(symbol);
            Assert.Single(kept);

            var option = new LayoutOptions { DropIsolatedSingleChar = false };
            Assert.Single(LayoutEngine.Build(speck, option));
        }

        [Fact]
        public void SameLineFragments_WithDifferentHeightsAndJitter_AreMergedIntoOneBlock()
        {
            // One visual line fragmented by OCR into three boxes: different heights and slight vertical jitter.
            var items = new List<OcrItem>
            {
                Item(10, 20, 8, 5, 0, "1."),
                Item(36, 21, 44, 9, 0, "未注公差按"),
                Item(89, 19.5, 62, 6, 0, "GB/T1804-m")
            };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Single(blocks);
            Assert.Equal(TextBlockKind.Row, blocks[0].Kind);
            Assert.Equal("1.未注公差按GB/T1804-m", blocks[0].Text);
            Assert.Equal(6.0, blocks[0].BoundsUcs.Aabb().MinX, 6);
            Assert.Equal(120.0, blocks[0].BoundsUcs.Aabb().MaxX, 6);
        }

        [Fact]
        public void ContainsCjk_DetectsChineseScriptOnly()
        {
            Assert.True(LayoutEngine.ContainsCjk("中文"));
            Assert.True(LayoutEngine.ContainsCjk("2.5㎡"));
            Assert.True(LayoutEngine.ContainsCjk("，"));
            Assert.False(LayoutEngine.ContainsCjk("Φ25 NOTE"));
            Assert.False(LayoutEngine.ContainsCjk("1x12C X 2.5mm² Cu/PVC/SWA/LSZH"));
            Assert.False(LayoutEngine.ContainsCjk(""));
            Assert.False(LayoutEngine.ContainsCjk(null));
        }

        [Fact]
        public void VerticalRotatedLine_IsDetectedWithTopToBottomDirection()
        {
            var items = new List<OcrItem> { Item(50, 40, 120, 8, -90, "HELLO") };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Single(blocks);
            Assert.Equal(TextBlockKind.RotatedLine, blocks[0].Kind);
            Assert.Equal(-90.0, blocks[0].AngleRad * 180.0 / Math.PI, 1);
            Assert.Equal("HELLO", blocks[0].Text);
        }

        [Fact]
        public void VerticalCjkColumn_IsPromotedToUprightColumn()
        {
            var items = new List<OcrItem> { Item(50, 40, 120, 30, -90, "中文测") };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Single(blocks);
            Assert.Equal(TextBlockKind.UprightColumn, blocks[0].Kind);
            Assert.Equal("中文测", blocks[0].Text);
            Assert.Equal(0.0, blocks[0].AngleRad);
            Assert.Equal(3, blocks[0].MemberBoxes.Count);
            Assert.True(blocks[0].MemberBoxes[0].Center.Y > blocks[0].MemberBoxes[1].Center.Y);
            Assert.True(blocks[0].MemberBoxes[1].Center.Y > blocks[0].MemberBoxes[2].Center.Y);
            Assert.True(blocks[0].NeedsConfirm);
        }

        [Fact]
        public void SameLineFragments_WithNoisyAngles_AreMergedByPostPass()
        {
            var items = new List<OcrItem>
            {
                Item(10, 21, 9, 8, 0, "A"),
                Item(19, 22, 9, 8, 9, "B"),
                Item(28, 23, 9, 8, 18, "C")
            };
            List<TextBlock> blocks = LayoutEngine.Build(items, new LayoutOptions { DropIsolatedSingleChar = false });

            Assert.Single(blocks);
            Assert.Equal("ABC", blocks[0].Text);
        }

        [Fact]
        public void LowScoreBlock_NeedsConfirm()
        {
            var items = new List<OcrItem> { Item(10, 10, 20, 8, 0, "NOTE", 0.2) };
            List<TextBlock> blocks = LayoutEngine.Build(items);
            Assert.Single(blocks);
            Assert.True(blocks[0].NeedsConfirm);
        }
    }

    public class AnnotationTests
    {
        private static TextBlock Block(string text, double score, double cx, double cy, double w, double h, double angle = 0)
        {
            return new TextBlock
            {
                Kind = TextBlockKind.Row,
                Text = text,
                Score = score,
                AngleRad = angle,
                BoundsUcs = new OrientedRect(new Pt2(cx, cy), w, h, angle)
            };
        }

        [Fact]
        public void SymbolMap_NormalizesEngineeringSymbolsAndFullWidth()
        {
            var map = new SymbolMap();
            Assert.Equal("Φ25°±", map.Apply("φ25º±"));
            Assert.Equal("Φ10", map.Apply("%%c10"));
            Assert.Equal("Φ30°", map.Apply("⌀30%%d"));
            Assert.Equal("123ABc", map.Apply("１２３ＡＢｃ"));
            Assert.Equal("m²", map.Apply("m²"));
        }

        [Theory]
        [InlineData("Φ25", TextRole.Dimension)]
        [InlineData("±0.000", TextRole.Dimension)]
        [InlineData("M20×1.5", TextRole.Dimension)]
        [InlineData("R30", TextRole.Dimension)]
        [InlineData("10H7", TextRole.Dimension)]
        [InlineData("1×45°", TextRole.Dimension)]
        [InlineData("SR50", TextRole.Dimension)]
        [InlineData("1. 节点详图", TextRole.LeaderNote)]
        [InlineData("①", TextRole.LeaderNote)]
        [InlineData("A-剖面", TextRole.LeaderNote)]
        [InlineData("详见节点A", TextRole.LeaderNote)]
        [InlineData("基础顶标高", TextRole.General)]
        public void RoleClassifier_DetectsDimensionAndLeaderNotes(string text, TextRole expected)
        {
            Assert.Equal(expected, RoleClassifier.Classify(text));
        }

        [Fact]
        public void Normalizer_CorrectsConfusedDigitsOnlyAtLowScore()
        {
            var low = new List<TextBlock> { Block("Φ2O", 0.5, 50, 10, 20, 10) };
            List<TextBlock> normalized = AnnotationNormalizer.Normalize(low);
            Assert.Single(normalized);
            Assert.Equal("Φ20", normalized[0].Text);
            Assert.Equal(TextRole.Dimension, normalized[0].Role);

            var high = new List<TextBlock> { Block("Φ2O", 0.95, 50, 10, 20, 10) };
            List<TextBlock> highNorm = AnnotationNormalizer.Normalize(high);
            Assert.Equal("Φ2O", highNorm[0].Text);
        }

        [Fact]
        public void Normalizer_DoesNotCorruptDimensionPrefixesOrLabels()
        {
            Assert.Equal("SR50", AnnotationNormalizer.ApplyNumericContext("SR50"));
            Assert.Equal("B1", AnnotationNormalizer.ApplyNumericContext("B1"));
            Assert.Equal("S1", AnnotationNormalizer.ApplyNumericContext("S1"));
            Assert.Equal("Φ20", AnnotationNormalizer.ApplyNumericContext("Φ2O"));
            Assert.Equal("10.5", AnnotationNormalizer.ApplyNumericContext("1O.5"));
            Assert.False(AnnotationNormalizer.LooksNumericConfusable("SR50"));
            Assert.False(AnnotationNormalizer.LooksNumericConfusable("B1"));
            Assert.True(AnnotationNormalizer.LooksNumericConfusable("Φ2O"));

            var lowDimension = new List<TextBlock> { Block("SR50", 0.6, 50, 10, 20, 10) };
            List<TextBlock> normalized = AnnotationNormalizer.Normalize(lowDimension);
            Assert.Equal("SR50", normalized[0].Text);
            Assert.Equal(TextRole.Dimension, normalized[0].Role);

            var lowLabel = new List<TextBlock> { Block("B1", 0.5, 50, 10, 10, 10) };
            Assert.Equal("B1", AnnotationNormalizer.Normalize(lowLabel)[0].Text);
        }

        [Fact]
        public void Normalizer_DoesNotRewriteTrailingSuffixLetters()
        {
            string[] suffixTokens = { "30S", "12S", "12B", "10l", "10I", "2Z", "10|" };
            foreach (string token in suffixTokens)
            {
                Assert.Equal(token, AnnotationNormalizer.ApplyNumericContext(token));
                Assert.False(AnnotationNormalizer.LooksNumericConfusable(token));
            }

            Assert.Equal("112", AnnotationNormalizer.ApplyNumericContext("1I2"));
            Assert.Equal("185", AnnotationNormalizer.ApplyNumericContext("1B5"));
            Assert.Equal("Φ20", AnnotationNormalizer.ApplyNumericContext("Φ2O"));
            Assert.Equal("10.5", AnnotationNormalizer.ApplyNumericContext("1O.5"));

            string[] inputs = { "10I", "30S", "12B", "2Z", "10l", "Φ2O", "1O.5", "1I2" };
            foreach (string input in inputs)
            {
                Assert.Equal(
                    !string.Equals(AnnotationNormalizer.ApplyNumericContext(input), input, StringComparison.Ordinal),
                    AnnotationNormalizer.LooksNumericConfusable(input));
                List<TextBlock> normalized = AnnotationNormalizer.Normalize(new List<TextBlock> { Block(input, 0.3, 50, 10, 20, 10) });
                Assert.Equal(AnnotationNormalizer.ApplyNumericContext(input), normalized[0].Text);
            }
        }

        [Fact]
        public void Normalizer_MergesStackedToleranceWhenMTextAllowed()
        {
            var blocks = new List<TextBlock>
            {
                Block("Φ25", 0.95, 50, 10, 20, 10),
                Block("+0.02", 0.95, 64, 12.5, 8, 3.5),
                Block("-0.01", 0.95, 64, 7.5, 8, 3.5)
            };

            List<TextBlock> merged = AnnotationNormalizer.Normalize(blocks, new AnnotationOptions { AllowMText = true });
            Assert.Single(merged);
            Assert.Contains("\\S+0.02^-0.01;", merged[0].Text);
            Assert.True(merged[0].UseMText);
            Assert.True(merged[0].EmitAsStack);
            Assert.True(merged[0].BoundsUcs.Width > 20);

            var blocks2 = new List<TextBlock>
            {
                Block("Φ25", 0.95, 50, 10, 20, 10),
                Block("+0.02", 0.95, 64, 12.5, 8, 3.5),
                Block("-0.01", 0.95, 64, 7.5, 8, 3.5)
            };
            List<TextBlock> separate = AnnotationNormalizer.Normalize(blocks2, new AnnotationOptions { AllowMText = false });
            Assert.Equal(3, separate.Count);
        }

        [Fact]
        public void Normalizer_DimensionScoreAndParseChecks()
        {
            var low = new List<TextBlock> { Block("Φ25", 0.6, 50, 10, 20, 10) };
            Assert.True(AnnotationNormalizer.Normalize(low)[0].NeedsConfirm);

            var clean = new List<TextBlock> { Block("Φ25", 0.95, 50, 10, 20, 10) };
            Assert.False(AnnotationNormalizer.Normalize(clean)[0].NeedsConfirm);
        }
    }
}
