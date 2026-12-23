using System.Collections.Generic;

namespace OcrCad.Worker.Render
{
    /// <summary>Flat scene payload received from Core. Coordinates are region-local UCS units, y-up.</summary>
    public sealed class SceneData
    {
        public List<SceneStroke> Strokes { get; } = new List<SceneStroke>();
        public List<SceneFill> Fills { get; } = new List<SceneFill>();
        public List<SceneOccluder> Occluders { get; } = new List<SceneOccluder>();
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>Polyline stroke; <see cref="Points"/> is a flat x,y sequence.</summary>
    public sealed class SceneStroke
    {
        public double[] Points { get; set; } = new double[0];
        public bool Closed { get; set; }
    }

    /// <summary>Filled region; each loop is a flat closed x,y sequence.</summary>
    public sealed class SceneFill
    {
        public List<double[]> Loops { get; } = new List<double[]>();
    }

    /// <summary>Rectangle that hides drawing content beneath it (existing editable text, wipeouts).</summary>
    public sealed class SceneOccluder
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    /// <summary>Options of a render_ocr call.</summary>
    public sealed class RenderOptions
    {
        public const int MinLongSidePx = 1500;
        public const int MaxLongSidePx = 6000;

        public int TargetLongSidePx { get; set; } = 3000;
        public string Engine { get; set; } = "rapidocr";
        public string Lang { get; set; } = "ch";
        public bool Deskew { get; set; } = true;

        /// <summary>Runs the bundled open-source Chinese spelling corrector on recognized text.</summary>
        public bool TextCorrection { get; set; } = true;
        public double TextCorrectionThreshold { get; set; } = 0.7;

        public int ClampedLongSidePx
        {
            get
            {
                if (TargetLongSidePx < MinLongSidePx) return MinLongSidePx;
                if (TargetLongSidePx > MaxLongSidePx) return MaxLongSidePx;
                return TargetLongSidePx;
            }
        }
    }

    /// <summary>One render_ocr request payload (region size plus scene).</summary>
    public sealed class RenderRequestData
    {
        public double WidthUcs { get; set; }
        public double HeightUcs { get; set; }
        public SceneData Scene { get; set; } = new SceneData();
        public RenderOptions Options { get; set; } = new RenderOptions();
    }
}
