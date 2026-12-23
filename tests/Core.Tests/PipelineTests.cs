using System;
using System.Collections.Generic;
using System.IO;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Json;
using OcrCad.Core.Pipeline;
using OcrCad.Core.Ports;
using SceneModel = OcrCad.Core.Scene.Scene;
using OcrCad.Core.Sidecar;
using OcrCad.Host.Reference;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class PipelineTests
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
                Space = "Model",
                ViewTwist = 0
            };
        }

        private static SceneCapture MakeCapture()
        {
            var scene = new SceneModel();
            scene.AddStroke(new[] { new Pt2(0, 0), new Pt2(10, 0), new Pt2(10, 5) });
            scene.AddStroke(new[] { new Pt2(1, 1), new Pt2(2, 1) });
            scene.AddOccluder(new Rect2(4, 4, 8, 8));
            scene.AddWarning("Hatch not captured (handle 1A)");
            return new SceneCapture(scene, new List<string> { "1A", "1B", "1C" });
        }

        private static OcrPipeline MakePipeline(InMemoryHost host, FakeSidecar sidecar)
        {
            return new OcrPipeline(host, sidecar, new Settings { Layer = "OCR_TEXT", TargetLongSidePx = 3000 }, NullLog.Instance);
        }

        [Fact]
        public void RunOcrText_CapturesSceneAndRendersThroughSidecar()
        {
            var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
            var sidecar = new FakeSidecar { Ready = true };

            RunSummary summary = MakePipeline(host, sidecar).RunOcrText();

            Assert.False(summary.Cancelled);
            Assert.False(summary.Rejected);
            Assert.Equal(2, summary.StrokeCount);
            Assert.Equal(1, summary.OccluderCount);
            Assert.Equal(3, summary.SourceCount);
            Assert.Equal(1, summary.WarningCount);
            Assert.True(summary.WorkerOk);
            Assert.True(summary.RenderOk);
            Assert.Equal("M3", summary.Stage);
            Assert.Equal(0, summary.OcrItemCount);
            Assert.Equal(0, summary.WrittenCount);
            Assert.Equal(3000, summary.RenderPxW);
            Assert.Equal(750, summary.RenderPxH);
            Assert.Equal(0.04, summary.UnitsPerPixel, 9);
            Assert.Equal(44.0, summary.GlyphMedianPx, 6);
            Assert.Equal(1, summary.RerenderCount);
            Assert.Equal(3, summary.RenderPngBytes);
            Assert.StartsWith("OcrCad.Worker 0.1.0-test", summary.WorkerDescription);
            Assert.True(host.Messages.ContainsInfo("区域: 120.000 x 30.000 (模型空间)"));
            Assert.True(host.Messages.ContainsInfo("线划 2 条"));
            Assert.True(host.Messages.ContainsInfo("识别进程: OcrCad.Worker 0.1.0-test"));
            Assert.True(host.Messages.ContainsInfo("渲染: 3000 x 750 像素"));
            Assert.True(host.Messages.ContainsInfo("M3 流程完成"));
            Assert.NotNull(sidecar.LastRequest);
            Assert.Equal("render_ocr", sidecar.LastRequest.GetString("cmd"));
            var options = sidecar.LastRequest.GetMap("options");
            Assert.Equal(3000, options.GetInt("targetLongSidePx"));
        }

        [Fact]
        public void RunOcrText_CancelledPicker_ReturnsCancelled()
        {
            var host = new InMemoryHost { NextRegion = null };
            RunSummary summary = MakePipeline(host, new FakeSidecar()).RunOcrText();

            Assert.True(summary.Cancelled);
            Assert.False(summary.Rejected);
            Assert.True(host.Messages.ContainsInfo("已取消"));
        }

        [Fact]
        public void RunOcrText_DegenerateRegion_IsRejectedBeforeCapture()
        {
            var host = new InMemoryHost { NextRegion = MakeRegion(0, 30), NextCapture = MakeCapture() };
            RunSummary summary = MakePipeline(host, new FakeSidecar()).RunOcrText();

            Assert.True(summary.Rejected);
            Assert.Equal(0, summary.StrokeCount);
            Assert.NotEmpty(host.Messages.Errors);
        }

        [Fact]
        public void RunOcrText_SidecarUnavailable_ReportsWarningAndSkipsRender()
        {
            var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
            var sidecar = new FakeSidecar { Ready = false };

            RunSummary summary = MakePipeline(host, sidecar).RunOcrText();

            Assert.False(summary.WorkerOk);
            Assert.False(summary.RenderOk);
            Assert.False(summary.Cancelled);
            Assert.Equal("worker_not_found", summary.RenderError);
            Assert.Null(sidecar.LastRequest);
            Assert.Contains(host.Messages.Warnings, w => w.Contains("识别进程:"));
            Assert.Contains(host.Messages.Warnings, w => w.Contains("已跳过渲染"));
        }

        [Fact]
        public void RunOcrText_RenderFailure_IsReportedAndDoesNotThrow()
        {
            var host = new InMemoryHost { NextRegion = MakeRegion(120, 30), NextCapture = MakeCapture() };
            var sidecar = new FakeSidecar { Ready = true, RenderOk = false };

            RunSummary summary = MakePipeline(host, sidecar).RunOcrText();

            Assert.True(summary.WorkerOk);
            Assert.False(summary.RenderOk);
            Assert.Equal("render_failed", summary.RenderError);
            Assert.Equal(0, summary.RenderPxW);
            Assert.Contains(host.Messages.Errors, e => e.Contains("渲染失败"));
        }

        [Fact]
        public void WorkerLocator_FindsConfiguredDirectoryAndRelativeAdapterDirectory()
        {
            string root = Path.Combine(Path.GetTempPath(), "ocrcad-test-" + Guid.NewGuid().ToString("N"));
            string workerDir = Path.Combine(root, "Worker");
            Directory.CreateDirectory(workerDir);
            string exe = Path.Combine(workerDir, "OcrCad.Worker.exe");
            File.WriteAllBytes(exe, new byte[] { 0 });

            try
            {
                Assert.Equal(exe, WorkerLocator.Find(workerDir, Path.Combine(root, "adapter")));
                Assert.Equal(exe, WorkerLocator.Find(null, Path.Combine(root, "adapter")));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private sealed class FakeSidecar : ISidecarClient
        {
            public bool Ready { get; set; }
            public bool RenderOk { get; set; } = true;
            public Dictionary<string, object> LastRequest { get; private set; }
            public string WorkerPath { get { return "fake-worker.exe"; } }
            public bool Disposed { get; private set; }

            public WorkerStatus EnsureReady(int timeoutMs)
            {
                return Ready
                    ? new WorkerStatus { Ok = true, Name = "OcrCad.Worker", Version = "0.1.0-test", Runtime = ".NET test", ProcessId = 42 }
                    : new WorkerStatus { Ok = false, Error = "worker_not_found", Message = "fake missing worker" };
            }

            public WorkerStatus Ping(int timeoutMs) { return EnsureReady(timeoutMs); }

            public WorkerResponse Call(Dictionary<string, object> request, int timeoutMs, byte[] payload = null)
            {
                LastRequest = request;
                if (!RenderOk)
                {
                    return WorkerResponse.FromFrame("{\"id\":1,\"ok\":false,\"error\":\"render_failed\",\"message\":\"fake render failure\"}", null);
                }

                const string header = "{\"id\":1,\"ok\":true,\"result\":{"
                    + "\"image\":{\"pxW\":3000,\"pxH\":750,\"unitsPerPixel\":0.04},"
                    + "\"items\":[],"
                    + "\"metrics\":{\"glyphMedianPx\":44,\"axisRotation\":0,\"rerenderCount\":1,\"lowDensity\":false,\"warnings\":[\"scene note\"]}}}";
                return WorkerResponse.FromFrame(header, new byte[] { 1, 2, 3 });
            }

            public void Dispose() { Disposed = true; }
        }
    }
}
