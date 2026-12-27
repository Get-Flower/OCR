using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using SceneModel = OcrCad.Core.Scene.Scene;

namespace OcrCad.Core.Ports
{
    [Flags]
    public enum HostCapabilities
    {
        None = 0,
        NativeRibbon = 1,
        CuiPartialMenu = 2,
        MText = 4,
        MTextWidthFactor = 8,
        TextStyleVertical = 16,
        ReliableExtents = 32,
        UnlockDocument = 64,
        ModelAndPaperSpace = 128
    }

    public interface IUserMessenger
    {
        void Info(string message);
        void Warn(string message);
        void Error(string message);
    }

    public interface IProgressSink
    {
        void Report(int percent, string message);
    }

    public interface IHostDocument
    {
        string Name { get; }
        string SpaceName { get; }
    }

    public interface IRegionPicker
    {
        /// <summary>Prompts for two corners. Returns null when the user cancels.</summary>
        RegionContext Pick(PickOptions options);
    }

    public sealed class PickOptions
    {
        public string TargetLayer { get; set; }
    }

    public sealed class SceneOptions
    {
        /// <summary>Curve flattening tolerance in drawing units (target pixel tolerance x units per pixel).</summary>
        public double FlattenToleranceUnits { get; set; } = 0.1;

        public int TargetLongSidePx { get; set; } = 3000;
        public string TargetLayer { get; set; } = "OCR_TEXT";
    }

    public sealed class SceneCapture
    {
        public SceneCapture(SceneModel scene, List<string> sourceHandles, List<string> sourceFingerprints = null)
        {
            Scene = scene ?? new SceneModel();
            SourceHandles = sourceHandles ?? new List<string>();
            SourceFingerprints = sourceFingerprints ?? new List<string>();
        }

        public SceneModel Scene { get; private set; }

        /// <summary>Handles of entities fully inside the region that are recorded as replacement candidates.</summary>
        public List<string> SourceHandles { get; private set; }

        /// <summary>Fingerprints parallel to <see cref="SourceHandles"/>; used to validate OCRTEXT_CLEAN targets.</summary>
        public List<string> SourceFingerprints { get; private set; }
    }

    public interface ISceneSource
    {
        SceneCapture Capture(RegionContext region, SceneOptions options);
    }

    public sealed class EntityRef
    {
        public EntityRef(string handle)
        {
            Handle = handle;
        }

        public EntityRef(string handle, string fingerprint)
        {
            Handle = handle;
            Fingerprint = fingerprint;
        }

        public string Handle { get; private set; }

        /// <summary>Expected fingerprint recorded in the session manifest (null when unknown).</summary>
        public string Fingerprint { get; set; }

        public override string ToString()
        {
            return Handle ?? "";
        }
    }

    /// <summary>Host-neutral description of one text entity to create (all geometry in region-local UCS).</summary>
    public sealed class TextSpec
    {
        public Pt2 CenterUcs { get; set; }
        public double AngleRad { get; set; }
        public double InkWidth { get; set; }
        public double InkHeight { get; set; }
        public double InitialHeight { get; set; }
        public double InitialWidthFactor { get; set; } = 1.0;
        public string Text { get; set; }
        public bool UseMText { get; set; }

        /// <summary>Per-entity text style (e.g. Chinese vs English font); null/empty falls back to EmitOptions.</summary>
        public string TextStyle { get; set; }

        /// <summary>Font preset of <see cref="TextStyle"/>; null/empty falls back to EmitOptions.</summary>
        public string TextStylePreset { get; set; }
    }

    public sealed class EmitOptions
    {
        public RegionContext Region { get; set; }
        public string Layer { get; set; }
        public string TextStyle { get; set; }
        public string TextStylePreset { get; set; } = "ttf-simsun";

        /// <summary>Rotation of the UCS +X axis relative to WCS +X (radians). Entity rotation is WCS-based.</summary>
        public double UcsRotationRad { get; set; }
    }

    public interface ITextEmitter
    {
        /// <summary>Creates all entities in one transaction. Returns handles in the same order as specs.</summary>
        IReadOnlyList<EntityRef> Emit(IReadOnlyList<TextSpec> specs, EmitOptions options);
    }

    public struct ExtentsBox
    {
        public bool Valid;
        public double MinU;
        public double MinV;
        public double MaxU;
        public double MaxV;

        public double Width { get { return MaxU - MinU; } }
        public double Height { get { return MaxV - MinV; } }
        public double CenterU { get { return (MinU + MaxU) * 0.5; } }
        public double CenterV { get { return (MinV + MaxV) * 0.5; } }
    }

    public sealed class FitAdjustment
    {
        public double? Height { get; set; }
        public double? WidthFactor { get; set; }
        public double? Width { get; set; }
    }

    public interface IExtentsProbe
    {
        ExtentsBox Measure(EntityRef entity, RegionContext region);
        void Adjust(EntityRef entity, FitAdjustment adjustment);
    }

    /// <summary>
    /// Optional probe optimization implemented by hosts that can refresh once per measurement sweep
    /// and apply a whole correction round in one document lock / transaction. AdjustMany reports
    /// per-entity success flags in the same order as the input lists.
    /// </summary>
    public interface IExtentsProbeBatch
    {
        void BeginSweep(RegionContext region);
        void EndSweep();
        IReadOnlyList<bool> AdjustMany(IReadOnlyList<EntityRef> entities, IReadOnlyList<FitAdjustment> adjustments);
    }

    public sealed class EraseOptions
    {
        public bool SkipModified { get; set; } = true;
    }

    public sealed class EraseReport
    {
        public int Requested { get; set; }
        public int Deleted { get; set; }
        public int Skipped { get; set; }
        public bool Failed { get; set; }
        public List<string> SkippedHandles { get; } = new List<string>();

        /// <summary>Subset of skipped handles that no longer exist in the drawing (already gone).</summary>
        public List<string> GoneHandles { get; } = new List<string>();
        public List<string> Reasons { get; } = new List<string>();
    }

    public interface ISourceEraser
    {
        EraseReport Erase(IReadOnlyList<EntityRef> handles, EraseOptions options);
    }

    public interface IStyleServices
    {
        void EnsureLayer(string layer, int colorIndex);
        void EnsureTextStyle(string textStyle, string preset);
    }

    /// <summary>Optional host capability: native main window handle used as preview owner.</summary>
    public interface IHostWindowInfo
    {
        long MainWindowHandle { get; }
    }

    /// <summary>Gateway to the hosting CAD. Every CAD-specific operation goes through this surface.</summary>
    public interface ICadHost
    {
        string HostId { get; }
        string HostVersion { get; }
        HostCapabilities Capabilities { get; }
        string AdapterVersion { get; }
        string AdapterDirectory { get; }
        IHostDocument ActiveDocument { get; }
        IUserMessenger Messages { get; }
        IProgressSink Progress { get; }
        IRegionPicker RegionPicker { get; }
        ISceneSource SceneSource { get; }
        ITextEmitter TextEmitter { get; }
        IExtentsProbe ExtentsProbe { get; }
        ISourceEraser SourceEraser { get; }
        IStyleServices StyleServices { get; }
    }
}
