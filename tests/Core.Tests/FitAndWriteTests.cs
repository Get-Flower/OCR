using System;
using System.Collections.Generic;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Fit;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Layout;
using OcrCad.Core.Ports;
using OcrCad.Host.Reference;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class FitTests
    {
        private static RegionContext MakeRegion(double width, double height)
        {
            return new RegionContext
            {
                WcsCorner1 = new Pt3(0, 0, 0),
                WcsCorner2 = new Pt3(width, height, 0),
                UcsToWcs = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 },
                UcsMin = new Pt2(0, 0),
                WidthUcs = width,
                HeightUcs = height,
                Space = "Model"
            };
        }

        private static TextBlock Block(string text, double cx, double cy, double w, double h, double angleDeg = 0, TextBlockKind kind = TextBlockKind.Row)
        {
            return new TextBlock
            {
                Kind = kind,
                Text = text,
                Score = 0.95,
                AngleRad = angleDeg * Math.PI / 180.0,
                BoundsUcs = new OrientedRect(new Pt2(cx, cy), w, h, angleDeg * Math.PI / 180.0)
            };
        }

        private static List<TextBlock> ThreeLineBlocks()
        {
            return new List<TextBlock>
            {
                Block("AB", 20, 10, 20, 8),
                Block("CD", 50, 12, 16, 8),
                Block("EF", 85, 8, 24, 8)
            };
        }

        private static FitOptions Options()
        {
            return new FitOptions
            {
                Layer = "OCR_TEXT",
                TextStyle = "OCR_STYLE",
                InkHeightRatio = 0.85,
                AllowMText = true
            };
        }

        private static FitReport Execute(InMemoryHost host, RegionContext region, List<TextBlock> blocks, IExtentsProbe overrideProbe = null)
        {
            FitOptions options = Options();
            FitPlan plan = FitPlanner.Plan(blocks, region.WidthUcs, region.HeightUcs, options);
            var solver = new FitSolver(host.TextEmitter, overrideProbe ?? host.ExtentsProbe, NullLog.Instance);
            return solver.Execute(plan, new EmitOptions
            {
                Region = region,
                Layer = "OCR_TEXT",
                TextStyle = "OCR_STYLE",
                UcsRotationRad = region.UcsRotationRad
            }, region, options);
        }

        [Theory]
        [InlineData(87.0, 12.0, 0.85)]
        [InlineData(87.0, 12.0, 0.80)]
        [InlineData(87.0, 12.0, 0.90)]
        [InlineData(174.0, 36.0, 0.85)]
        [InlineData(174.0, 36.0, 0.80)]
        [InlineData(174.0, 36.0, 0.90)]
        [InlineData(43.5, 24.0, 0.85)]
        [InlineData(43.5, 24.0, 0.80)]
        [InlineData(43.5, 24.0, 0.90)]
        public void ExactFit_NineSizeAndScaleCases_UnionMatchesRectangle(double width, double height, double inkRatio)
        {
            var host = new InMemoryHost { SimulatedInkRatio = inkRatio };
            RegionContext region = MakeRegion(width, height);
            List<TextBlock> blocks = ThreeLineBlocks();

            FitReport report = Execute(host, region, blocks);

            Assert.True(report.Planned);
            Assert.True(report.Emitted);
            Assert.Equal(3, report.EntityCount);
            Assert.Equal(3, host.SimulatedEntities.Count);
            Assert.True(report.FitRounds <= 2);
            Assert.True(report.WithinTolerance, "deviation " + report.DeviationU + "/" + report.DeviationV);
            Assert.True(report.DeviationU <= report.ToleranceU);
            Assert.True(report.DeviationV <= report.ToleranceV);
            Assert.Equal("readback", report.Verified);
            // Text keeps the OCR-detected ink union (87 x 12) at its recognized region-local position (10..97, 4..16),
            // regardless of the picked region size.
            Assert.InRange(report.UnionMinU, 10.0 - report.ToleranceU, 10.0 + report.ToleranceU);
            Assert.InRange(report.UnionMaxU, 97.0 - report.ToleranceU, 97.0 + report.ToleranceU);
            Assert.InRange(report.UnionMinV, 4.0 - report.ToleranceV, 4.0 + report.ToleranceV);
            Assert.InRange(report.UnionMaxV, 16.0 - report.ToleranceV, 16.0 + report.ToleranceV);
        }

        [Fact]
        public void LooseSelection_DoesNotInflateText()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.85 };
            RegionContext region = MakeRegion(100, 40);
            FitReport report = Execute(host, region, new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) });

            Assert.Equal(1, report.EntityCount);
            Assert.True(report.WithinTolerance);
            Assert.Equal(30.0, host.SimulatedEntities[0].TargetInkW, 6);
            Assert.Equal(8.0, host.SimulatedEntities[0].TargetInkH, 6);
            // Position stays at the recognized center inside the region, not shifted to the region origin.
            Assert.Equal(40.0, host.EmittedSpecs[0].CenterUcs.X, 6);
            Assert.Equal(10.0, host.EmittedSpecs[0].CenterUcs.Y, 6);
        }

        [Fact]
        public void Solver_AppliesCorrectionRound_WhenInkRatioDiffers()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.72 };
            RegionContext region = MakeRegion(100, 20);
            FitReport report = Execute(host, region, new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) });

            Assert.Equal(1, report.EntityCount);
            Assert.True(report.FitRounds >= 1);
            Assert.True(report.WithinTolerance);
            Assert.Equal("readback", report.Verified);
            double height = host.SimulatedEntities[0].CurrentHeight;
            Assert.True(height > 8.0 / 0.85);
        }

        [Fact]
        public void Rotated45Block_KeepsAngleAndCoversSquareRegion()
        {
            var host = new InMemoryHost();
            double side = (20.0 + 10.0) / Math.Sqrt(2.0);
            RegionContext region = MakeRegion(side, side);
            TextBlock block = Block("AB", 10, 10, 20, 10, 45);
            FitReport report = Execute(host, region, new List<TextBlock> { block });

            Assert.Equal(1, report.EntityCount);
            Assert.True(report.WithinTolerance);
            Assert.Equal(45.0, host.SimulatedEntities[0].Spec.AngleRad * 180.0 / Math.PI, 6);
            Assert.Equal("AB", host.SimulatedEntities[0].Spec.Text);
            Assert.False(host.SimulatedEntities[0].Spec.UseMText);
        }

        [Fact]
        public void UprightColumn_PerCharMode_EmitsOneEntityPerGlyph()
        {
            var host = new InMemoryHost();
            RegionContext region = MakeRegion(8, 18);
            var block = new TextBlock
            {
                Kind = TextBlockKind.UprightColumn,
                Text = "ABC",
                Score = 0.95,
                AngleRad = 0.0,
                BoundsUcs = new OrientedRect(new Pt2(20, 12), 8, 18, 0.0)
            };
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 18), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 12), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 6), 8, 6, 0.0));

            FitReport report = Execute(host, region, new List<TextBlock> { block });

            Assert.Equal(3, report.EntityCount);
            Assert.True(report.WithinTolerance);
            Assert.Equal("A", host.EmittedSpecs[0].Text);
            Assert.Equal("B", host.EmittedSpecs[1].Text);
            Assert.Equal("C", host.EmittedSpecs[2].Text);
            Assert.All(host.EmittedSpecs, s => Assert.False(s.UseMText));
            Assert.All(host.EmittedSpecs, s => Assert.Equal(0.0, s.AngleRad));
            Assert.True(host.EmittedSpecs[0].CenterUcs.Y > host.EmittedSpecs[1].CenterUcs.Y);
            Assert.True(host.EmittedSpecs[1].CenterUcs.Y > host.EmittedSpecs[2].CenterUcs.Y);
        }

        [Fact]
        public void VerticalMText_UsesParagraphBreakMarkers()
        {
            TextBlock block = Block("中文测", 20, 12, 8, 18, 0, TextBlockKind.UprightColumn);
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 18), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 12), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 6), 8, 6, 0.0));

            FitOptions options = Options();
            options.AllowVerticalMText = true;
            options.VerticalMode = "mtextVertical";
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { block }, 20, 20, options);

            Assert.Single(plan.Units);
            Assert.True(plan.Units[0].Spec.UseMText);
            Assert.Equal("中\\P文\\P测", plan.Units[0].Spec.Text);
        }

        [Fact]
        public void VerticalMText_EscapesLiteralBackslashes()
        {
            TextBlock block = Block("A\\B", 20, 12, 8, 18, 0, TextBlockKind.UprightColumn);
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 18), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 12), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 6), 8, 6, 0.0));

            FitOptions options = Options();
            options.AllowVerticalMText = true;
            options.VerticalMode = "mtextVertical";
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { block }, 20, 20, options);

            Assert.Single(plan.Units);
            Assert.True(plan.Units[0].Spec.UseMText);
            Assert.Equal("A\\P\\\\\\PB", plan.Units[0].Spec.Text);
        }

        [Fact]
        public void Planner_AssignsChineseAndEnglishStylesByScript()
        {
            var blocks = new List<TextBlock>
            {
                Block("NOTE 123", 20, 10, 20, 8),
                Block("中文测试", 20, 22, 20, 8),
                Block("Φ25", 20, 34, 10, 8),
                Block("2.5㎡", 20, 46, 16, 8)
            };
            FitPlan plan = FitPlanner.Plan(blocks, 60, 60, Options());

            Assert.Equal(4, plan.Units.Count);
            Assert.Equal("OCR_STYLE_EN", plan.Units[0].Spec.TextStyle);
            Assert.Equal("ttf-arial", plan.Units[0].Spec.TextStylePreset);
            Assert.Equal("OCR_STYLE", plan.Units[1].Spec.TextStyle);
            Assert.Equal("ttf-simsun", plan.Units[1].Spec.TextStylePreset);
            Assert.Equal("OCR_STYLE_EN", plan.Units[2].Spec.TextStyle);
            Assert.Equal("OCR_STYLE", plan.Units[3].Spec.TextStyle);
            Assert.Equal("ttf-simsun", plan.Units[3].Spec.TextStylePreset);
        }

        [Fact]
        public void Planner_UsesConfiguredEnglishAndChineseStyles()
        {
            FitOptions options = Options();
            options.TextStyle = "ZH_STYLE";
            options.TextStylePreset = "shx-gb";
            options.TextStyleEn = "EN_STYLE";
            options.TextStylePresetEn = "shx-simplex";
            FitPlan plan = FitPlanner.Plan(new List<TextBlock>
            {
                Block("ABC", 20, 10, 20, 8),
                Block("中文", 20, 22, 20, 8)
            }, 60, 60, options);

            Assert.Equal("EN_STYLE", plan.Units[0].Spec.TextStyle);
            Assert.Equal("shx-simplex", plan.Units[0].Spec.TextStylePreset);
            Assert.Equal("ZH_STYLE", plan.Units[1].Spec.TextStyle);
            Assert.Equal("shx-gb", plan.Units[1].Spec.TextStylePreset);
        }

        [Fact]
        public void UprightColumn_MixedScripts_AssignStylesPerGlyph()
        {
            TextBlock block = Block("中A", 20, 12, 8, 12, 0, TextBlockKind.UprightColumn);
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 15), 8, 6, 0.0));
            block.MemberBoxes.Add(new OrientedRect(new Pt2(20, 9), 8, 6, 0.0));
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { block }, 20, 20, Options());

            Assert.Equal(2, plan.Units.Count);
            Assert.Equal("中", plan.Units[0].Spec.Text);
            Assert.Equal("OCR_STYLE", plan.Units[0].Spec.TextStyle);
            Assert.Equal("A", plan.Units[1].Spec.Text);
            Assert.Equal("OCR_STYLE_EN", plan.Units[1].Spec.TextStyle);
        }

        [Fact]
        public void HorizontalTextWithLiteralParagraphMarker_StaysPlainText()
        {
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { Block("C:\\Program", 30, 8, 40, 10) }, 60, 16, Options());

            Assert.Single(plan.Units);
            Assert.False(plan.Units[0].Spec.UseMText);
            Assert.Equal("C:\\Program", plan.Units[0].Spec.Text);
        }

        [Fact]
        public void HorizontalMText_EscapesLiteralParagraphMarkerAndKeepsStack()
        {
            TextBlock block = Block("Φ25\\S+0.02^-0.01; C:\\Path", 30, 8, 40, 10);
            block.UseMText = true;
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { block }, 60, 16, Options());

            Assert.Single(plan.Units);
            Assert.True(plan.Units[0].Spec.UseMText);
            Assert.Equal("Φ25\\S+0.02^-0.01; C:\\\\Path", plan.Units[0].Spec.Text);
        }

        [Fact]
        public void StackedToleranceBlock_UsesMText()
        {
            var host = new InMemoryHost();
            RegionContext region = MakeRegion(60, 16);
            TextBlock block = Block("Φ25\\S+0.02^-0.01;", 30, 8, 40, 10);
            block.UseMText = true;
            block.EmitAsStack = true;

            FitReport report = Execute(host, region, new List<TextBlock> { block });

            Assert.Equal(1, report.EntityCount);
            Assert.True(host.EmittedSpecs[0].UseMText);
            Assert.Contains("\\S+0.02^-0.01;", host.EmittedSpecs[0].Text);
            Assert.True(report.WithinTolerance);
        }

        [Fact]
        public void Solver_DoesNotOverCompressWidthFactor_WhenFontIsWiderThanInkBox()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.85, SimulatedWidthRatio = 2.0 };
            RegionContext region = MakeRegion(100, 20);
            FitReport report = Execute(host, region, new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) });

            Assert.Equal(1, report.EntityCount);
            Assert.True(report.WidthLimited);
            Assert.False(report.WithinTolerance);
            Assert.Equal("readback", report.Verified);
            Assert.Equal(1, report.FitRounds);
            Assert.Equal(0.75, host.SimulatedEntities[0].CurrentWidthFactor, 6);
            Assert.True(report.DeviationV <= report.ToleranceV);
            Assert.True(report.DeviationU > report.ToleranceU);
            Assert.Contains(report.Notes, n => n.Contains("Width factor clamped"));
        }

        [Fact]
        public void Solver_MinWidthFactorOne_KeepsNaturalWidth()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.85, SimulatedWidthRatio = 2.0 };
            RegionContext region = MakeRegion(100, 20);
            FitOptions options = Options();
            options.MinWidthFactor = 1.0;
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) }, region.WidthUcs, region.HeightUcs, options);
            var solver = new FitSolver(host.TextEmitter, host.ExtentsProbe, NullLog.Instance);
            FitReport report = solver.Execute(plan, new EmitOptions
            {
                Region = region,
                Layer = "OCR_TEXT",
                TextStyle = "OCR_STYLE",
                UcsRotationRad = region.UcsRotationRad
            }, region, options);

            Assert.True(report.WidthLimited);
            Assert.Equal(1.0, host.SimulatedEntities[0].CurrentWidthFactor, 6);
            Assert.True(report.DeviationV <= report.ToleranceV);
        }

        [Fact]
        public void Solver_UsesBatchSweepsAndAdjustments_WhenProbeSupportsThem()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.72 };
            RegionContext region = MakeRegion(100, 20);
            var probe = new BatchExtentsProbe(host.ExtentsProbe);
            FitReport report = Execute(host, region, new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) }, probe);

            Assert.True(report.WithinTolerance);
            Assert.Equal("readback", report.Verified);
            Assert.True(probe.SweepCalls >= 2);
            Assert.Equal(probe.SweepCalls, probe.EndSweepCalls);
            Assert.True(probe.AdjustManyCalls >= 1);
            Assert.Equal(0, probe.SingleAdjustCalls);
        }

        private sealed class BatchExtentsProbe : IExtentsProbe, IExtentsProbeBatch
        {
            private readonly IExtentsProbe _inner;

            public BatchExtentsProbe(IExtentsProbe inner) { _inner = inner; }
            public int SweepCalls { get; private set; }
            public int EndSweepCalls { get; private set; }
            public int AdjustManyCalls { get; private set; }
            public int SingleAdjustCalls { get; private set; }

            public void BeginSweep(RegionContext region) { SweepCalls++; }
            public void EndSweep() { EndSweepCalls++; }

            public ExtentsBox Measure(EntityRef entity, RegionContext region)
            {
                return _inner.Measure(entity, region);
            }

            public void Adjust(EntityRef entity, FitAdjustment adjustment)
            {
                SingleAdjustCalls++;
                _inner.Adjust(entity, adjustment);
            }

            public bool RejectAdjustments { get; set; }

            public IReadOnlyList<bool> AdjustMany(IReadOnlyList<EntityRef> entities, IReadOnlyList<FitAdjustment> adjustments)
            {
                AdjustManyCalls++;
                var results = new List<bool>();
                for (int i = 0; i < entities.Count && i < adjustments.Count; i++)
                {
                    if (RejectAdjustments)
                    {
                        results.Add(false);
                        continue;
                    }

                    _inner.Adjust(entities[i], adjustments[i]);
                    results.Add(true);
                }
                return results;
            }
        }

        [Fact]
        public void Solver_ReadbackLostAfterAdjustment_KeepsLastMeasuredDeviationInsteadOfAnalyticZero()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.60 };
            RegionContext region = MakeRegion(100, 20);
            var probe = new LosesReadbackAfterAdjustProbe(host.ExtentsProbe);

            FitReport report = Execute(host, region, new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) }, probe);

            Assert.True(report.FitRounds >= 1);
            Assert.Equal("readback", report.Verified);
            Assert.False(report.WithinTolerance);
            Assert.True(report.DeviationV > report.ToleranceV);
            Assert.Contains(report.Notes, n => n.Contains("last successful measurement"));
        }

        [Fact]
        public void Solver_RejectedBatchAdjustments_DoNotUpdateBaselineAndReportRealDeviation()
        {
            var host = new InMemoryHost { SimulatedInkRatio = 0.60 };
            RegionContext region = MakeRegion(100, 20);
            var probe = new BatchExtentsProbe(host.ExtentsProbe) { RejectAdjustments = true };
            FitOptions options = Options();
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) }, region.WidthUcs, region.HeightUcs, options);
            double initialHeight = plan.Units[0].Spec.InitialHeight;

            var solver = new FitSolver(host.TextEmitter, probe, NullLog.Instance);
            FitReport report = solver.Execute(plan, new EmitOptions { Region = region, Layer = "OCR_TEXT", TextStyle = "OCR_STYLE" }, region, options);

            Assert.Equal(initialHeight, plan.Units[0].Spec.InitialHeight, 9);
            Assert.Equal("readback", report.Verified);
            Assert.False(report.WithinTolerance);
            Assert.True(report.DeviationV > report.ToleranceV);
            Assert.True(probe.SingleAdjustCalls == 0);
            Assert.Contains(report.Notes, n => n.Contains("No fit adjustments were applied"));
        }

        private sealed class LosesReadbackAfterAdjustProbe : IExtentsProbe
        {
            private readonly IExtentsProbe _inner;
            private bool _adjusted;

            public LosesReadbackAfterAdjustProbe(IExtentsProbe inner) { _inner = inner; }

            public ExtentsBox Measure(EntityRef entity, RegionContext region)
            {
                return _adjusted ? new ExtentsBox { Valid = false } : _inner.Measure(entity, region);
            }

            public void Adjust(EntityRef entity, FitAdjustment adjustment)
            {
                _inner.Adjust(entity, adjustment);
                _adjusted = true;
            }
        }

        [Fact]
        public void Solver_AnalyticFallback_WhenExtentsProbeUnavailable()
        {
            var host = new InMemoryHost();
            RegionContext region = MakeRegion(100, 20);
            FitReport report = Execute(host, region, new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) }, new InvalidProbe());

            Assert.True(report.Emitted);
            Assert.Equal("analytic", report.Verified);
            Assert.True(report.WithinTolerance);
            Assert.True(report.FitRounds == 0);
            Assert.NotEmpty(report.Notes);
        }

        [Fact]
        public void Solver_EmitterFailure_PropagatesAndWritesNothing()
        {
            RegionContext region = MakeRegion(100, 20);
            FitPlan plan = FitPlanner.Plan(new List<TextBlock> { Block("NOTE", 40, 10, 30, 8) }, 100, 20, Options());
            var solver = new FitSolver(new ThrowingEmitter(), new InvalidProbe(), NullLog.Instance);
            Assert.Throws<InvalidOperationException>(() => solver.Execute(plan, new EmitOptions { Region = region, Layer = "OCR_TEXT", TextStyle = "OCR_STYLE" }, region, Options()));
        }

        private sealed class InvalidProbe : IExtentsProbe
        {
            public ExtentsBox Measure(EntityRef entity, RegionContext region)
            {
                return new ExtentsBox { Valid = false };
            }

            public void Adjust(EntityRef entity, FitAdjustment adjustment) { }
        }

        private sealed class ThrowingEmitter : ITextEmitter
        {
            public IReadOnlyList<EntityRef> Emit(IReadOnlyList<TextSpec> specs, EmitOptions options)
            {
                throw new InvalidOperationException("simulated transaction failure");
            }
        }
    }
}
