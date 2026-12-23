using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Ports;
using OcrCad.Core.Sidecar;
using OcrCad.Host.Reference;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class HardeningTests
    {
        [Fact]
        public async System.Threading.Tasks.Task WorkerClient_CallTimeout_KillsPipeAndReportsTimeout()
        {
            string pipeName = "OcrCad.Test." + Guid.NewGuid().ToString("N");
            using (var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            {
                var serverTask = System.Threading.Tasks.Task.Run(delegate
                {
                    server.WaitForConnection();
                    string header;
                    byte[] body;
                    Frames.TryRead(server, out header, out body);
                });
                using (var client = new WorkerClient("missing-worker.exe", 300, pipeName))
                {
                    WorkerResponse response = client.Call(new Dictionary<string, object> { { "cmd", "ping" } }, 250);
                    Assert.False(response.Ok);
                    Assert.Equal("timeout", response.Error);
                }

                await serverTask.WaitAsync(TimeSpan.FromSeconds(1));
            }
        }

        [Fact]
        public void Settings_SaveAndReload_PreservesOverrides()
        {
            string temp = Path.Combine(Path.GetTempPath(), "ocrcad-settings-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var settings = new Settings
                {
                    Engine = "tesseract",
                    Lang = "eng",
                    TargetLongSidePx = 2400,
                    Layer = "TEXT_OCR",
                    TextStyle = "STYLE_OCR",
                    TextStylePreset = "shx-gb",
                    ShowPreview = false,
                    ConfidenceThreshold = 0.5,
                    VerticalMode = "mtextVertical",
                    TextCorrection = false,
                    TextCorrectionThreshold = 0.6,
                    DebugText = true,
                    PreviewOwnerHook = 0,
                    FontInkHeightRatio = 0.9
                };
                settings.SymbolMap["φ"] = "Φ";
                settings.Save(temp);

                Settings loaded = Settings.LoadOrDefault(temp);
                Assert.Equal("tesseract", loaded.Engine);
                Assert.Equal("eng", loaded.Lang);
                Assert.Equal(2400, loaded.TargetLongSidePx);
                Assert.Equal("TEXT_OCR", loaded.Layer);
                Assert.Equal("STYLE_OCR", loaded.TextStyle);
                Assert.Equal("shx-gb", loaded.TextStylePreset);
                Assert.False(loaded.ShowPreview);
                Assert.Equal(0.5, loaded.ConfidenceThreshold, 6);
                Assert.Equal("mtextVertical", loaded.VerticalMode);
                Assert.False(loaded.TextCorrection);
                Assert.Equal(0.6, loaded.TextCorrectionThreshold, 6);
                Assert.True(loaded.DebugText);
                Assert.Equal(0, loaded.PreviewOwnerHook);
                Assert.Equal(0.9, loaded.FontInkHeightRatio, 6);
                Assert.Equal("Φ", loaded.SymbolMap["φ"]);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        [Fact]
        public void InMemoryHost_ExposesAllFrozenPorts()
        {
            var host = new InMemoryHost();
            var contract = typeof(ICadHost).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList();
            string[] expected =
            {
                "HostId", "HostVersion", "Capabilities", "AdapterVersion", "AdapterDirectory",
                "ActiveDocument", "Messages", "Progress", "RegionPicker", "SceneSource",
                "TextEmitter", "ExtentsProbe", "SourceEraser", "StyleServices"
            };
            foreach (string name in expected) Assert.Contains(name, contract);

            Assert.NotNull(host.RegionPicker);
            Assert.NotNull(host.SceneSource);
            Assert.NotNull(host.TextEmitter);
            Assert.NotNull(host.ExtentsProbe);
            Assert.NotNull(host.SourceEraser);
            Assert.NotNull(host.StyleServices);
            Assert.NotNull(host.Messages);
            Assert.NotNull(host.Progress);
            Assert.NotNull(host.ActiveDocument);
        }
    }
}
