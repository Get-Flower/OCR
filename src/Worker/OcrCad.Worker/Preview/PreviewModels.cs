using System.Collections.Generic;

namespace OcrCad.Worker.Preview
{
    public sealed class PreviewBlock
    {
        public int Index { get; set; }
        public string Text { get; set; } = "";
        public double Score { get; set; }
        public string Kind { get; set; } = "Row";
        public string Role { get; set; } = "General";
        public bool NeedsConfirm { get; set; }
        public bool Include { get; set; } = true;
        public double MinU { get; set; }
        public double MinV { get; set; }
        public double MaxU { get; set; }
        public double MaxV { get; set; }
    }

    /// <summary>Raw OCR detection quad in render pixel coordinates (not merged into a writable block).</summary>
    public sealed class PreviewDetection
    {
        public double[] QuadXy { get; set; } = new double[8];
        public string Text { get; set; } = "";
        public double Score { get; set; }
    }

    public sealed class PreviewRequestData
    {
        public List<PreviewBlock> Blocks { get; } = new List<PreviewBlock>();
        public List<PreviewDetection> Detections { get; } = new List<PreviewDetection>();
        public string Title { get; set; } = "OCR 预览 - OcrCad";
        public long OwnerHwnd { get; set; }
        public int PxW { get; set; }
        public int PxH { get; set; }
        public double UnitsPerPixel { get; set; }
        public double PreviewOwnerHook { get; set; } = 1.0;
    }

    public sealed class PreviewResult
    {
        public bool Accepted { get; set; }
        public bool AutoClosed { get; set; }
        public List<PreviewBlock> Blocks { get; } = new List<PreviewBlock>();
    }
}
