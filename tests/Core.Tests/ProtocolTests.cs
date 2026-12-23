using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using OcrCad.Core.Json;
using OcrCad.Core.Sidecar;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class ProtocolTests
    {
        [Fact]
        public void MiniJson_RoundTripsNestedPayload()
        {
            var payload = new Dictionary<string, object>
            {
                { "id", 7 },
                { "ok", true },
                { "name", "Φ25 \"quoted\"\nline" },
                { "scale", 0.125 },
                { "items", new List<object> { 1.0, "two", false, null } }
            };

            string json = MiniJson.Serialize(payload);
            var parsed = MiniJson.Parse(json) as Dictionary<string, object>;

            Assert.NotNull(parsed);
            Assert.Equal(7, parsed.GetInt("id"));
            Assert.True(parsed.GetBool("ok"));
            Assert.Equal("Φ25 \"quoted\"\nline", parsed.GetString("name"));
            Assert.Equal(0.125, parsed.GetDouble("scale"), 9);
            Assert.Equal(4, parsed.GetArray("items").Count);
        }

        [Fact]
        public void MiniJson_RejectsMalformedInput()
        {
            Assert.Throws<FormatException>(() => MiniJson.Parse("{\"a\": }"));
            Assert.Throws<FormatException>(() => MiniJson.Parse("[1, 2"));
            Assert.Throws<FormatException>(() => MiniJson.Parse("{} trailing"));
        }

        [Fact]
        public void Frames_RoundTripHeaderAndPayload()
        {
            using (var stream = new MemoryStream())
            {
                byte[] payload = new byte[] { 1, 2, 3, 4, 5 };
                Frames.Write(stream, "{\"id\":1,\"ok\":true}", payload);
                Frames.Write(stream, "{\"id\":2,\"ok\":false}", null);
                stream.Position = 0;

                string header;
                byte[] readPayload;

                Assert.True(Frames.TryRead(stream, out header, out readPayload));
                Assert.Equal("{\"id\":1,\"ok\":true}", header);
                Assert.Equal(payload, readPayload);

                Assert.True(Frames.TryRead(stream, out header, out readPayload));
                Assert.Equal("{\"id\":2,\"ok\":false}", header);
                Assert.Empty(readPayload);

                Assert.False(Frames.TryRead(stream, out header, out readPayload));
            }
        }

        [Fact]
        public void Frames_TruncatedPayload_Throws()
        {
            byte[] header = Encoding.UTF8.GetBytes("{}");
            using (var stream = new MemoryStream())
            {
                byte[] prefix = new byte[8];
                Buffer.BlockCopy(BitConverter.GetBytes(header.Length + 10), 0, prefix, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(header.Length), 0, prefix, 4, 4);
                stream.Write(prefix, 0, 8);
                stream.Write(header, 0, header.Length);
                stream.Position = 0;

                string h;
                byte[] p;
                Assert.Throws<EndOfStreamException>(() => Frames.TryRead(stream, out h, out p));
            }
        }

        [Fact]
        public void WorkerResponse_ParsesErrorFrame()
        {
            WorkerResponse response = WorkerResponse.FromFrame("{\"id\":1,\"ok\":false,\"error\":\"not_implemented\",\"message\":\"later\"}", null);
            Assert.False(response.Ok);
            Assert.Equal("not_implemented", response.Error);
            Assert.Equal("later", response.Message);
        }

        [Fact]
        public void RenderOcrRequest_MatchesFrozenProtocolShape()
        {
            var region = new OcrCad.Core.Interaction.RegionContext
            {
                WidthUcs = 120.0,
                HeightUcs = 30.0,
                UcsMin = new OcrCad.Core.Geometry.Pt2(0, 0)
            };
            var scene = new OcrCad.Core.Scene.Scene();
            scene.AddStroke(new[] { new OcrCad.Core.Geometry.Pt2(0, 0), new OcrCad.Core.Geometry.Pt2(1, 0) });
            var settings = new OcrCad.Core.Diagnostics.Settings { TargetLongSidePx = 2400, Engine = "rapidocr", Lang = "ch" };

            Dictionary<string, object> request = WorkerProtocol.BuildRenderOcrRequest(region, scene, settings);
            string json = MiniJson.Serialize(request);
            var roundTripped = MiniJson.Parse(json) as Dictionary<string, object>;

            Assert.NotNull(roundTripped);
            Assert.Equal("render_ocr", roundTripped.GetString("cmd"));
            Assert.Equal(120.0, roundTripped.GetMap("region").GetDouble("width"), 9);
            Assert.Equal(30.0, roundTripped.GetMap("region").GetDouble("height"), 9);
            Assert.Single(roundTripped.GetMap("scene").GetArray("strokes"));
            var options = roundTripped.GetMap("options");
            Assert.Equal(2400, options.GetInt("targetLongSidePx"));
            Assert.Equal("rapidocr", options.GetString("engine"));
            Assert.Equal("ch", options.GetString("lang"));
            Assert.Equal("auto", options.GetString("tiles"));
            Assert.True(options.GetBool("deskew"));
            Assert.True(options.GetBool("textCorrection"));
            Assert.Equal(0.7, options.GetDouble("textCorrectionThreshold"), 6);
        }

        [Fact]
        public void RenderOcrResponse_ParsesImageMetricsAndPayload()
        {
            const string header = "{\"id\":7,\"ok\":true,\"result\":{"
                + "\"image\":{\"pxW\":3000,\"pxH\":750,\"unitsPerPixel\":0.04},"
                + "\"items\":[],"
                + "\"metrics\":{\"glyphMedianPx\":44.5,\"axisRotation\":90,\"rerenderCount\":1,\"lowDensity\":true,\"warnings\":[\"lowDensity\"]}}}";
            byte[] png = new byte[] { 137, 80, 78, 71 };

            RenderOutcome outcome = WorkerProtocol.ParseRenderOcr(WorkerResponse.FromFrame(header, png));

            Assert.True(outcome.Ok);
            Assert.Equal(3000, outcome.Image.PxW);
            Assert.Equal(750, outcome.Image.PxH);
            Assert.Equal(0.04, outcome.Image.UnitsPerPixel, 9);
            Assert.Equal(44.5, outcome.Metrics.GlyphMedianPx, 6);
            Assert.Equal(90, outcome.Metrics.AxisRotation);
            Assert.Equal(1, outcome.Metrics.RerenderCount);
            Assert.True(outcome.Metrics.LowDensity);
            Assert.Equal(new[] { "lowDensity" }, outcome.Metrics.Warnings);
            Assert.Equal(png, outcome.Png);
        }

        [Fact]
        public void RenderOcrResponse_ParsesItemsAndMapsToUcs()
        {
            const string header = "{\"id\":2,\"ok\":true,\"result\":{"
                + "\"image\":{\"pxW\":3000,\"pxH\":750,\"unitsPerPixel\":0.04},"
                + "\"items\":[{\"quad\":[[250,300],[850,300],[850,550],[250,550]],\"text\":\"Φ25\",\"score\":0.95}],"
                + "\"metrics\":{\"glyphMedianPx\":44,\"axisRotation\":0,\"rerenderCount\":0,\"lowDensity\":false,\"warnings\":[]}}}";
            RenderOutcome outcome = WorkerProtocol.ParseRenderOcr(WorkerResponse.FromFrame(header, new byte[] { 1 }));

            Assert.True(outcome.Ok);
            Assert.Single(outcome.Items);
            Assert.Equal("Φ25", outcome.Items[0].Text);
            Assert.Equal(0.95, outcome.Items[0].Score, 6);
            var ucs = outcome.MapItemsToUcs();
            Assert.Single(ucs);
            Assert.Equal(10.0, ucs[0].Quad[0].X, 6);
            Assert.Equal(18.0, ucs[0].Quad[0].Y, 6);
            Assert.Equal(34.0, ucs[0].Quad[2].X, 6);
            Assert.Equal(8.0, ucs[0].Quad[2].Y, 6);
        }

        [Fact]
        public void PreviewProtocol_RoundTripsBlocksAndEdits()
        {
            var block = new OcrCad.Core.Layout.TextBlock
            {
                Kind = OcrCad.Core.Layout.TextBlockKind.Row,
                Text = "Φ25",
                Score = 0.9,
                Role = OcrCad.Core.Layout.TextRole.Dimension,
                NeedsConfirm = true,
                BoundsUcs = new OcrCad.Core.Geometry.OrientedRect(new OcrCad.Core.Geometry.Pt2(20, 10), 24, 10, 0)
            };
            var settings = new OcrCad.Core.Diagnostics.Settings { VerticalMode = "perChar" };
            var image = new RenderImageInfo { PxW = 3000, PxH = 750, UnitsPerPixel = 0.04 };
            Dictionary<string, object> request = WorkerProtocol.BuildPreviewRequest(new[] { block }, settings, 1234, image);
            string json = MiniJson.Serialize(request);
            var parsed = MiniJson.Parse(json) as Dictionary<string, object>;

            Assert.Equal("preview", parsed.GetString("cmd"));
            Assert.Equal(1234, parsed.GetInt("ownerHwnd"));
            Assert.Equal(3000, parsed.GetMap("image").GetInt("pxW"));
            Assert.Equal(1.0, parsed.GetMap("options").GetDouble("previewOwnerHook"), 6);
            var blocks = parsed.GetArray("blocks");
            Assert.Single(blocks);
            var b = blocks[0] as Dictionary<string, object>;
            Assert.Equal("Φ25", b.GetString("text"));
            Assert.Equal("Dimension", b.GetString("role"));
            Assert.True(b.GetBool("needsConfirm"));

            const string response = "{\"id\":3,\"ok\":true,\"result\":{\"accepted\":true,"
                + "\"blocks\":[{\"index\":0,\"text\":\"EDITED\",\"include\":false,\"kind\":\"UprightColumn\"}],"
                + "\"options\":{\"autoClosed\":false}}}";
            PreviewOutcome outcome = WorkerProtocol.ParsePreview(WorkerResponse.FromFrame(response, null));
            Assert.True(outcome.Ok);
            Assert.True(outcome.Accepted);
            Assert.Single(outcome.Edits);
            Assert.Equal(0, outcome.Edits[0].Index);
            Assert.Equal("EDITED", outcome.Edits[0].Text);
            Assert.False(outcome.Edits[0].Include);
            Assert.Equal("UprightColumn", outcome.Edits[0].Kind);
        }

        [Fact]
        public void RenderOcrResponse_PropagatesWorkerError()
        {
            WorkerResponse response = WorkerResponse.FromFrame("{\"id\":1,\"ok\":false,\"error\":\"invalid_request\",\"message\":\"bad region\"}", null);
            RenderOutcome outcome = WorkerProtocol.ParseRenderOcr(response);

            Assert.False(outcome.Ok);
            Assert.Equal("invalid_request", outcome.Error);
            Assert.Equal("bad region", outcome.Message);
        }

        [Fact]
        public void Scene_SerializesToProtocolShape()
        {
            var scene = new OcrCad.Core.Scene.Scene();
            scene.AddStroke(new[] { new OcrCad.Core.Geometry.Pt2(0, 0), new OcrCad.Core.Geometry.Pt2(1, 0) });
            scene.AddOccluder(new OcrCad.Core.Geometry.Rect2(2, 3, 4, 5));
            scene.AddWarning("Hatch skipped");

            Dictionary<string, object> map = scene.ToJson();
            Assert.Single(map.GetArray("strokes"));
            Assert.Single(map.GetArray("occluders"));
            Assert.Single(map.GetArray("warnings"));
            var occluder = map.GetArray("occluders")[0] as Dictionary<string, object>;
            Assert.NotNull(occluder);
            Assert.Equal(4, occluder.Count);
            Assert.Equal(2.0, occluder.GetDouble("x"));
            Assert.Equal(3.0, occluder.GetDouble("y"));
            Assert.Equal(2.0, occluder.GetDouble("w"));
            Assert.Equal(2.0, occluder.GetDouble("h"));
        }
    }
}
