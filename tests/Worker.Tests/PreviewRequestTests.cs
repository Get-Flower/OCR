using System.Text.Json;
using OcrCad.Worker.Preview;
using Xunit;

namespace OcrCad.Worker.Tests
{
    public class PreviewRequestTests
    {
        [Fact]
        public void ParsePreviewRequest_ReadsBlockBoundsAndImageInfo()
        {
            const string json = "{\"cmd\":\"preview\","
                + "\"blocks\":[{\"index\":0,\"text\":\"ABC\",\"score\":0.9,\"kind\":\"Row\",\"role\":\"General\","
                + "\"needsConfirm\":false,\"include\":true,\"bounds\":[12.5,3.5,42.5,11.5]}],"
                + "\"detections\":[],"
                + "\"image\":{\"pxW\":1000,\"pxH\":400,\"unitsPerPixel\":0.05},"
                + "\"options\":{\"title\":\"t\",\"previewOwnerHook\":0}}";
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                PreviewRequestData data = Session.ParsePreviewRequest(doc.RootElement);

                Assert.Single(data.Blocks);
                PreviewBlock block = data.Blocks[0];
                Assert.Equal("ABC", block.Text);
                Assert.Equal(12.5, block.MinU, 6);
                Assert.Equal(3.5, block.MinV, 6);
                Assert.Equal(42.5, block.MaxU, 6);
                Assert.Equal(11.5, block.MaxV, 6);
                Assert.Equal(1000, data.PxW);
                Assert.Equal(400, data.PxH);
                Assert.Equal(0.05, data.UnitsPerPixel, 6);
                Assert.Equal(0.0, data.PreviewOwnerHook, 6);
            }
        }

        [Fact]
        public void ParsePreviewRequest_NormalizesReversedBounds()
        {
            const string json = "{\"blocks\":[{\"text\":\"X\",\"bounds\":[30,20,10,5]}]}";
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                PreviewRequestData data = Session.ParsePreviewRequest(doc.RootElement);
                PreviewBlock block = data.Blocks[0];
                Assert.Equal(10.0, block.MinU, 6);
                Assert.Equal(5.0, block.MinV, 6);
                Assert.Equal(30.0, block.MaxU, 6);
                Assert.Equal(20.0, block.MaxV, 6);
            }
        }
    }
}
