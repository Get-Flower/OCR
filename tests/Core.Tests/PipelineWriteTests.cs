using System;
using System.Collections.Generic;
using System.IO;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Json;
using OcrCad.Core.Pipeline;
using OcrCad.Core.Ports;
using OcrCad.Core.Sessions;
using OcrCad.Core.Sidecar;
using OcrCad.Host.Reference;
using SceneModel = OcrCad.Core.Scene.Scene;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class PipelineWriteTests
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

        private static SceneCapture MakeCapture()
        {
            var scene = new SceneModel();
            scene.AddStroke(new[] { new Pt2(0, 0), new Pt2(10, 0), new Pt2(10, 5) });
            var fingerprints = new List<string> { "curve:ok", "curve:changed", "curve:test" };
            return new SceneCapture(scene, new List<string> { "2A", "2B", "missing1" }, fingerprints);
        }

        private static Dictionary<string, object> PixelItem(double uMin, double vMin, double uMax, double vMax, string text, double score)
        {
            const double upp = 0.04;
            const int pxH = 750;
            double x1 = uMin / upp;
            double x2 = uMax / upp;
            double yTop = pxH - vMax / upp;
            double yBottom = pxH - vMin / upp;
            return new Dictionary<string, object>
            {
                { "text", text },
                { "score", score },
                {
                    "quad", new List<object>
                    {
                        new List<object> { x1, yTop },
                        new List<object> { x2, yTop },
                        new List<object> { x2, yBottom },
                        new List<object> { x1, yBottom }
                    }
                }
            };
        }

        private static Dictionary<string, object> RenderResult(params Dictionary<string, object>[] items)
        {
            return new Dictionary<string, object>
            {
                { "image", new Dictionary<string, object> { { "pxW", 3000 }, { "pxH", 750 }, { "unitsPerPixel", 0.04 } } },
                { "items", new List<object>(items) },
                {
                    "metrics", new Dictionary<string, object>
                    {
                        { "glyphMedianPx", 60 },
                        { "axisRotation", 0 },
                        { "rerenderCount", 0 },
                        { "lowDensity", false },
                        { "warnings", new List<object>() }
                    }
                }
            };
        }

        private static OcrPipeline MakePipeline(InMemoryHost host, FakeSidecar sidecar, Settings settings)
        {
            return new OcrPipeline(host, sidecar, settings, NullLog.Instance);
        }

        [Fact]
        public void FullPipeline_LayoutFitWriteAndClean_UsesManifestHandles()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var host = new InMemoryHost
                {
                    NextRegion = MakeRegion(120, 30),
                    NextCapture = MakeCapture()
                };
                var sidecar = new FakeSidecar
                {
                    RenderResult = RenderResult(
                        PixelItem(10, 8, 34, 18, "Φ25", 0.96),
                        PixelItem(50, 20, 70, 28, "AB", 0.94))
                };
                var settings = new Settings { ShowPreview = false, TargetLongSidePx = 3000, Layer = "OCR_TEXT" };
                OcrPipeline pipeline = MakePipeline(host, sidecar, settings);

                RunSummary summary = pipeline.RunOcrText();

                Assert.Equal("M3", summary.Stage);
                Assert.True(summary.RenderOk);
                Assert.Equal(2, summary.OcrItemCount);
                Assert.Equal(2, summary.LayoutBlockCount);
                Assert.Equal(2, summary.PlannedSpecCount);
                Assert.Equal(2, summary.WrittenCount);
                Assert.True(summary.FitOk);
                Assert.Equal("readback", summary.FitVerified);
                Assert.Null(summary.WriteError);
                Assert.False(summary.Previewed);
                Assert.Equal(2, host.EmittedSpecs.Count);
                Assert.Contains(host.EmittedSpecs, s => s.Text == "Φ25");
                Assert.Contains(host.EmittedSpecs, s => s.Text == "AB");
                Assert.True(host.Messages.ContainsInfo("版面: 2 个文本块"));
                Assert.True(host.Messages.ContainsInfo("写入: 2 个实体"));
                Assert.True(host.Messages.ContainsInfo("请执行 OCRTEXT_CLEAN"));

                SessionManifest manifest = SessionManifestStore.LoadLast("Reference");
                Assert.NotNull(manifest);
                Assert.Equal("Reference.dwg", manifest.DwgPath);
                Assert.Equal(2, manifest.Written.Count);
                Assert.Equal(3, manifest.Source.Count);
                Assert.Equal("curve:changed", manifest.SourceFingerprints[1]);
                Assert.Equal(2, manifest.Blocks);

                CleanSummary clean = pipeline.RunClean();
                Assert.True(clean.ManifestFound);
                Assert.False(clean.WrongDocument);
                Assert.Equal(3, clean.Requested);
                Assert.Equal(1, clean.Deleted);
                Assert.Equal(2, clean.Skipped);
                Assert.Contains("missing1", clean.SkippedHandles);
                Assert.Equal(2, clean.SkippedHandles.Count);

                SessionManifest remaining = SessionManifestStore.LoadLast("Reference");
                Assert.NotNull(remaining);
                Assert.Single(remaining.Source);
                Assert.Contains("2B", remaining.Source);
                Assert.DoesNotContain("missing1", remaining.Source);
                Assert.Equal("curve:changed", remaining.SourceFingerprints[0]);
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void PreviewEdits_AreAppliedBeforeWrite()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
                var sidecar = new FakeSidecar
                {
                    RenderResult = RenderResult(PixelItem(10, 8, 34, 18, "Φ25", 0.96), PixelItem(50, 20, 70, 28, "AB", 0.94)),
                    PreviewEdits = new List<object>
                    {
                        new Dictionary<string, object> { { "index", 0 }, { "text", "EDITED" }, { "include", true }, { "kind", "Row" } },
                        new Dictionary<string, object> { { "index", 1 }, { "text", "AB" }, { "include", false }, { "kind", "Row" } }
                    }
                };
                var settings = new Settings { ShowPreview = true, TargetLongSidePx = 3000 };
                RunSummary summary = MakePipeline(host, sidecar, settings).RunOcrText();

                Assert.True(sidecar.PreviewCalled);
                Assert.NotNull(sidecar.LastPreviewPayload);
                Assert.True(summary.Previewed);
                Assert.False(summary.PreviewCancelled);
                Assert.Equal(2, summary.PreviewEditedCount);
                Assert.Equal(1, summary.WrittenCount);
                Assert.Single(host.EmittedSpecs);
                Assert.Equal("EDITED", host.EmittedSpecs[0].Text);
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void PreviewCancel_WritesNothing()
        {
            var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
            var sidecar = new FakeSidecar
            {
                RenderResult = RenderResult(PixelItem(10, 8, 34, 18, "Φ25", 0.96)),
                PreviewAccepted = false
            };
            RunSummary summary = MakePipeline(host, sidecar, new Settings { ShowPreview = true }).RunOcrText();

            Assert.True(summary.Previewed);
            Assert.True(summary.PreviewCancelled);
            Assert.Equal(0, summary.WrittenCount);
            Assert.Empty(host.EmittedSpecs);
            Assert.True(host.Messages.ContainsInfo("已在预览中取消"));
        }

        [Fact]
        public void Clean_WrongActiveDocument_DoesNothing()
        {
            var manifest = new SessionManifest
            {
                HostId = "Reference",
                DwgPath = "OtherDrawing.dwg",
                WidthUcs = 10,
                HeightUcs = 10
            };
            manifest.Source.Add("S1");
            manifest.SourceFingerprints.Add("curve:ok");
            SessionManifestStore.SaveLast(manifest);

            try
            {
                var host = new InMemoryHost();
                RunSummary summary = MakePipeline(host, new FakeSidecar(), new Settings()).RunOcrText();
                Assert.True(summary.Cancelled);

                CleanSummary clean = MakePipeline(host, new FakeSidecar(), new Settings()).RunClean();
                Assert.True(clean.ManifestFound);
                Assert.True(clean.WrongDocument);
                Assert.Equal(0, clean.Deleted);
                Assert.Equal(0, clean.Requested);
                Assert.Contains(host.Messages.Warnings, w => w.Contains("上次会话属于 OtherDrawing.dwg"));
            }
            finally
            {
                string path = SessionManifestStore.LastWritePath("Reference");
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void PeekClean_NoManifest_ReportsMissing()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var host = new InMemoryHost();
                CleanPreview preview = MakePipeline(host, new FakeSidecar(), new Settings()).PeekClean();

                Assert.False(preview.ManifestFound);
                Assert.False(preview.WrongDocument);
                Assert.Equal(0, preview.SourceCount);
                Assert.Equal(0, preview.WrittenCount);
                Assert.Equal("Reference.dwg", preview.CurrentDocument);
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void PeekClean_SavedManifest_ReportsCountsAndDocumentMismatch()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var manifest = new SessionManifest
                {
                    HostId = "Reference",
                    DwgPath = "Reference.dwg",
                    WidthUcs = 120,
                    HeightUcs = 30,
                    Blocks = 2
                };
                manifest.Written.Add("W1");
                manifest.Written.Add("W2");
                manifest.Source.Add("S1");
                manifest.Source.Add("S2");
                manifest.Source.Add("S3");
                SessionManifestStore.SaveLast(manifest);

                var host = new InMemoryHost();
                CleanPreview preview = MakePipeline(host, new FakeSidecar(), new Settings()).PeekClean();

                Assert.True(preview.ManifestFound);
                Assert.False(preview.WrongDocument);
                Assert.Equal("Reference.dwg", preview.ManifestDocument);
                Assert.Equal("Reference.dwg", preview.CurrentDocument);
                Assert.Equal(2, preview.WrittenCount);
                Assert.Equal(3, preview.SourceCount);
                Assert.Equal(2, preview.Blocks);
                Assert.Equal(120, preview.WidthUcs, 6);
                Assert.Equal(30, preview.HeightUcs, 6);
                Assert.False(string.IsNullOrEmpty(preview.SavedAtUtc));

                manifest.DwgPath = "OtherDrawing.dwg";
                SessionManifestStore.SaveLast(manifest);
                CleanPreview mismatch = MakePipeline(host, new FakeSidecar(), new Settings()).PeekClean();
                Assert.True(mismatch.WrongDocument);
                Assert.Equal("OtherDrawing.dwg", mismatch.ManifestDocument);
                Assert.Equal("Reference.dwg", mismatch.CurrentDocument);
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void FullPipeline_AssignsChineseAndEnglishStylesFromSettings()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
                var sidecar = new FakeSidecar
                {
                    RenderResult = RenderResult(
                        PixelItem(10, 8, 34, 18, "Φ25", 0.96),
                        PixelItem(50, 22, 80, 30, "中文", 0.96))
                };
                var settings = new Settings
                {
                    ShowPreview = false,
                    TargetLongSidePx = 3000,
                    Layer = "OCR_TEXT",
                    TextStyle = "ZH_STYLE",
                    TextStylePreset = "shx-gb",
                    TextStyleEn = "EN_STYLE",
                    TextStylePresetEn = "ttf-arial"
                };
                RunSummary summary = MakePipeline(host, sidecar, settings).RunOcrText();

                Assert.Equal(2, summary.WrittenCount);
                TextSpec en = host.EmittedSpecs.Find(s => s.Text == "Φ25");
                TextSpec zh = host.EmittedSpecs.Find(s => s.Text == "中文");
                Assert.NotNull(en);
                Assert.NotNull(zh);
                Assert.Equal("EN_STYLE", en.TextStyle);
                Assert.Equal("ttf-arial", en.TextStylePreset);
                Assert.Equal("ZH_STYLE", zh.TextStyle);
                Assert.Equal("shx-gb", zh.TextStylePreset);
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void FullPipeline_WidthLimitedFit_ReportsWidthFactorFloorInsteadOfDeviationWarning()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var host = new InMemoryHost
                {
                    NextRegion = MakeRegion(120, 30),
                    NextCapture = MakeCapture(),
                    SimulatedWidthRatio = 2.0
                };
                var sidecar = new FakeSidecar
                {
                    RenderResult = RenderResult(PixelItem(10, 8, 34, 18, "Φ25", 0.96))
                };
                var settings = new Settings { ShowPreview = false, TargetLongSidePx = 3000, Layer = "OCR_TEXT" };
                RunSummary summary = MakePipeline(host, sidecar, settings).RunOcrText();

                Assert.Equal(1, summary.WrittenCount);
                Assert.True(summary.FitWidthLimited);
                Assert.False(summary.FitOk);
                Assert.Equal(0.75, host.SimulatedEntities[0].CurrentWidthFactor, 6);
                Assert.Contains(host.Messages.Warnings, w => w.Contains("最小宽度因子"));
                Assert.DoesNotContain(host.Messages.Warnings, w => w.Contains("拟合偏差超出容差"));
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void Clean_AllHandlesAlreadyGone_RemovesManifest()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var manifest = new SessionManifest { HostId = "Reference", DwgPath = "Reference.dwg" };
                manifest.Source.Add("missing1");
                manifest.Source.Add("missing2");
                manifest.SourceFingerprints.Add("curve:a");
                manifest.SourceFingerprints.Add("curve:b");
                SessionManifestStore.SaveLast(manifest);

                var host = new InMemoryHost();
                CleanSummary clean = MakePipeline(host, new FakeSidecar(), new Settings()).RunClean();

                Assert.Equal(0, clean.Deleted);
                Assert.Equal(2, clean.Skipped);
                Assert.Null(SessionManifestStore.LoadLast("Reference"));
                Assert.False(File.Exists(manifestPath));
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void Clean_AllDeleted_RemovesManifest()
        {
            string manifestPath = SessionManifestStore.LastWritePath("Reference");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var manifest = new SessionManifest { HostId = "Reference", DwgPath = "Reference.dwg" };
                manifest.Source.Add("S1");
                manifest.SourceFingerprints.Add("curve:ok");
                SessionManifestStore.SaveLast(manifest);

                var host = new InMemoryHost();
                CleanSummary clean = MakePipeline(host, new FakeSidecar(), new Settings()).RunClean();

                Assert.Equal(1, clean.Deleted);
                Assert.Equal(0, clean.Skipped);
                Assert.Null(SessionManifestStore.LoadLast("Reference"));
                Assert.False(File.Exists(manifestPath));
            }
            finally
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
        }

        [Fact]
        public void Clean_EraseFailure_PropagatesFailedAndKeepsManifest()
        {
            const string hostId = "RefCleanFailure";
            string manifestPath = SessionManifestStore.LastWritePath(hostId);
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            try
            {
                var manifest = new SessionManifest { HostId = hostId, DwgPath = "Reference.dwg" };
                manifest.Source.Add("H1");
                manifest.Source.Add("H2");
                manifest.Source.Add("H3");
                manifest.SourceFingerprints.Add("f1");
                manifest.SourceFingerprints.Add("f2");
                manifest.SourceFingerprints.Add("f3");
                SessionManifestStore.SaveLast(manifest);

                var inner = new InMemoryHost();
                var eraser = new StubEraser();
                var host = new EraserOverrideHost(inner, hostId, eraser);
                OcrPipeline pipeline = new OcrPipeline(host, new FakeSidecar(), new Settings(), NullLog.Instance);

                // Even if a custom eraser reports stale skipped counts alongside Failed, RunClean must normalize them.
                eraser.Report = new EraseReport { Requested = 3, Deleted = 0, Skipped = 2, Failed = true };
                eraser.Report.SkippedHandles.Add("H2");
                eraser.Report.Reasons.Add("Erase failed (transaction rolled back): boom");

                CleanSummary failed = pipeline.RunClean();

                Assert.True(failed.ManifestFound);
                Assert.False(failed.WrongDocument);
                Assert.True(failed.Failed);
                Assert.Equal(0, failed.Deleted);
                Assert.Equal(0, failed.Skipped);
                Assert.Empty(failed.SkippedHandles);
                Assert.NotEmpty(inner.Messages.Errors);
                Assert.False(inner.Messages.ContainsInfo("OCRTEXT_CLEAN: 请求"));
                Assert.Equal(3, SessionManifestStore.LoadLast(hostId).Source.Count);

                CleanPreview afterFailure = pipeline.PeekClean();
                Assert.True(afterFailure.ManifestFound);
                Assert.Equal(3, afterFailure.SourceCount);
            }
            finally
            {
                SessionManifestStore.DeleteLast(hostId);
            }
        }

        private sealed class StubEraser : ISourceEraser
        {
            public EraseReport Report { get; set; } = new EraseReport();
            public EraseReport Erase(IReadOnlyList<EntityRef> handles, EraseOptions options) { return Report; }
        }

        private sealed class EraserOverrideHost : ICadHost
        {
            private readonly ICadHost _inner;
            public EraserOverrideHost(ICadHost inner, string hostId, ISourceEraser eraser)
            {
                _inner = inner;
                HostId = hostId;
                SourceEraser = eraser;
            }

            public string HostId { get; }
            public string HostVersion { get { return _inner.HostVersion; } }
            public HostCapabilities Capabilities { get { return _inner.Capabilities; } }
            public string AdapterVersion { get { return _inner.AdapterVersion; } }
            public string AdapterDirectory { get { return _inner.AdapterDirectory; } }
            public IHostDocument ActiveDocument { get { return _inner.ActiveDocument; } }
            public IUserMessenger Messages { get { return _inner.Messages; } }
            public IProgressSink Progress { get { return _inner.Progress; } }
            public IRegionPicker RegionPicker { get { return _inner.RegionPicker; } }
            public ISceneSource SceneSource { get { return _inner.SceneSource; } }
            public ITextEmitter TextEmitter { get { return _inner.TextEmitter; } }
            public IExtentsProbe ExtentsProbe { get { return _inner.ExtentsProbe; } }
            public ISourceEraser SourceEraser { get; }
            public IStyleServices StyleServices { get { return _inner.StyleServices; } }
        }

        [Fact]
        public void NoItems_ReportsNothingWritten()
        {
            var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
            var sidecar = new FakeSidecar { RenderResult = RenderResult() };
            RunSummary summary = MakePipeline(host, sidecar, new Settings { ShowPreview = false }).RunOcrText();

            Assert.Equal("M3", summary.Stage);
            Assert.True(summary.RenderOk);
            Assert.Equal(0, summary.OcrItemCount);
            Assert.Equal(0, summary.WrittenCount);
            Assert.True(host.Messages.ContainsInfo("未识别到文字"));
        }

        private sealed class FakeSidecar : ISidecarClient
        {
            public Dictionary<string, object> RenderResult { get; set; } = new Dictionary<string, object>();
            public bool PreviewAccepted { get; set; } = true;
            public List<object> PreviewEdits { get; set; } = new List<object>();
            public bool PreviewCalled { get; private set; }
            public byte[] LastPreviewPayload { get; private set; }
            public string WorkerPath { get { return "fake-worker.exe"; } }

            public WorkerStatus EnsureReady(int timeoutMs)
            {
                return new WorkerStatus { Ok = true, Name = "OcrCad.Worker", Version = "0.3.0-test", Runtime = ".NET test", ProcessId = 7 };
            }

            public WorkerStatus Ping(int timeoutMs) { return EnsureReady(timeoutMs); }

            public WorkerResponse Call(Dictionary<string, object> request, int timeoutMs, byte[] payload = null)
            {
                string cmd = request != null ? request.GetString("cmd", "") : "";
                if (cmd == "preview")
                {
                    PreviewCalled = true;
                    LastPreviewPayload = payload;
                    var result = new Dictionary<string, object>
                    {
                        { "accepted", PreviewAccepted },
                        { "blocks", PreviewAccepted ? PreviewEdits : new List<object>() },
                        { "options", new Dictionary<string, object>() }
                    };
                    return OkFrame(result, null);
                }

                return OkFrame(RenderResult, new byte[] { 1, 2, 3 });
            }

            public void Dispose() { }

            private static WorkerResponse OkFrame(Dictionary<string, object> result, byte[] payload)
            {
                var header = new Dictionary<string, object> { { "id", 1 }, { "ok", true }, { "result", result } };
                return WorkerResponse.FromFrame(MiniJson.Serialize(header), payload ?? Array.Empty<byte>());
            }
        }
    }
}
