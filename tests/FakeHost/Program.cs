using System;
using System.Collections.Generic;
using System.IO;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Pipeline;
using OcrCad.Core.Ports;
using OcrCad.Core.Scene;
using OcrCad.Core.Sidecar;
using OcrCad.Host.Reference;

namespace OcrCad.FakeHost
{
    /// <summary>
    /// End-to-end M3 check without CAD: drives the real OcrCad.Core pipeline against the in-memory host
    /// and the real OcrCad.Worker.exe sidecar (render + OCR + layout + ExactFit write-back).
    /// Exit codes: 0 ok, 1 pipeline mismatch, 2 worker missing.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string workerPath = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--worker" && i + 1 < args.Length) workerPath = args[++i];
            }

            if (string.IsNullOrEmpty(workerPath)) workerPath = FindWorker();
            Console.WriteLine("Worker: " + (workerPath ?? "(not found)"));

            if (string.IsNullOrEmpty(workerPath) || !File.Exists(workerPath))
            {
                Console.Error.WriteLine("OcrCad.Worker.exe not found. Pass --worker <path> or run build/scripts/build.ps1 first.");
                return 2;
            }

            var host = new InMemoryHost
            {
                NextRegion = new RegionContext
                {
                    WcsCorner1 = new Pt3(10, 20, 0),
                    WcsCorner2 = new Pt3(130, 50, 0),
                    UcsToWcs = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 10, 20, 0, 1 },
                    UcsMin = new Pt2(10, 20),
                    WidthUcs = 120,
                    HeightUcs = 30,
                    Space = "Model",
                    ViewTwist = 0
                },
                NextCapture = BuildCapture()
            };

            using (var sidecar = new WorkerClient(workerPath))
            {
                var settings = new Settings { ShowPreview = false };
                var pipeline = new OcrPipeline(host, sidecar, settings, NullLog.Instance);
                RunSummary summary = pipeline.RunOcrText();

                Console.WriteLine("--- command line output ---");
                foreach (string line in host.Messages.Infos) Console.WriteLine(line);
                foreach (string line in host.Messages.Warnings) Console.WriteLine("WARN " + line);
                foreach (string line in host.Messages.Errors) Console.WriteLine("ERROR " + line);

                Console.WriteLine("--- summary ---");
                Console.WriteLine("stage=" + summary.Stage + " region=" + (summary.Region != null ? summary.Region.Describe() : "none")
                    + " strokes=" + summary.StrokeCount + " fills=" + summary.FillCount
                    + " occluders=" + summary.OccluderCount + " sources=" + summary.SourceCount
                    + " workerOk=" + summary.WorkerOk + " renderOk=" + summary.RenderOk);
                Console.WriteLine("render=" + summary.RenderPxW + "x" + summary.RenderPxH
                    + " unitsPerPixel=" + summary.UnitsPerPixel.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + " glyphMedianPx=" + summary.GlyphMedianPx.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + " rerenders=" + summary.RerenderCount + " pngBytes=" + summary.RenderPngBytes
                    + (summary.RenderError != null ? " error=" + summary.RenderError : ""));
                Console.WriteLine("ocr=" + summary.OcrItemCount + " blocks=" + summary.LayoutBlockCount
                    + " specs=" + summary.PlannedSpecCount + " written=" + summary.WrittenCount
                    + " fitOk=" + summary.FitOk + " fitRounds=" + summary.FitRounds
                    + " verified=" + (summary.FitVerified ?? "none")
                    + " deviation=" + summary.DeviationU.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + "/" + summary.DeviationV.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

                bool renderGeometry = summary.RenderOk
                    && summary.RenderPxW > 0 && summary.RenderPxH > 0
                    && summary.UnitsPerPixel > 0 && summary.RenderPngBytes > 0
                    && Math.Abs(summary.RenderPxW * summary.UnitsPerPixel - 120.0) < 0.15
                    && Math.Abs(summary.RenderPxH * summary.UnitsPerPixel - 30.0) < 0.15;
                bool writeConsistent = summary.WrittenCount == 0 || (summary.FitOk && !string.IsNullOrEmpty(summary.FitVerified));

                bool ok = !summary.Cancelled && !summary.Rejected
                    && summary.StrokeCount == 5 && summary.FillCount == 1
                    && summary.OccluderCount == 1 && summary.SourceCount == 3
                    && summary.WorkerOk && renderGeometry && writeConsistent && summary.Stage == "M3";

                Console.WriteLine(ok ? "RESULT: PASS" : "RESULT: FAIL");
                return ok ? 0 : 1;
            }
        }

        private static SceneCapture BuildCapture()
        {
            var scene = new Scene();
            // Three rectangular glyph-like strokes, one bulge-style polyline and one tiny tick.
            scene.AddStroke(new[] { new Pt2(2, 2), new Pt2(12, 2), new Pt2(12, 12), new Pt2(2, 12) }, true);
            scene.AddStroke(new[] { new Pt2(16, 2), new Pt2(24, 12) });
            scene.AddStroke(new[] { new Pt2(28, 2), new Pt2(28, 12), new Pt2(38, 12), new Pt2(38, 2) });
            scene.AddStroke(new[] { new Pt2(44, 7), new Pt2(52, 7), new Pt2(60, 7) });
            scene.AddStroke(new[] { new Pt2(64, 2), new Pt2(64, 12) });

            var fill = new Fill();
            fill.Loops.Add(new List<Pt2> { new Pt2(80, 2), new Pt2(90, 2), new Pt2(90, 12), new Pt2(80, 12) });
            scene.AddFill(fill);

            scene.AddOccluder(new Rect2(96, 2, 118, 14));
            scene.AddWarning("Synthetic warning for FakeHost");

            return new SceneCapture(scene, new List<string> { "2A", "2B", "2C" },
                new List<string> { "curve:sim-1", "curve:sim-2", "curve:sim-3" });
        }

        private static string FindWorker()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "build", "deploy", "Worker", "OcrCad.Worker.exe");
                if (File.Exists(candidate)) return candidate;
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent == null ? null : parent.FullName;
            }

            return null;
        }
    }
}
