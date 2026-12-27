using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;
using OcrCad.Core.Scene;

namespace OcrCad.Host.Reference
{
    /// <summary>
    /// In-memory host used by tests and FakeHost. It proves that the Core ports are sufficient to drive the
    /// whole pipeline without any CAD installed.
    /// </summary>
    public sealed class InMemoryHost : ICadHost
    {
        public InMemoryHost()
        {
            Messages = new RecordingMessenger();
            Progress = new NullProgress();
            RegionPicker = new FixedRegionPicker(this);
            SceneSource = new FixedSceneSource(this);
            StyleServices = new RecordingStyleServices();
            TextEmitter = new RecordingTextEmitter(this);
            ExtentsProbe = new FixedExtentsProbe(this);
            SourceEraser = new SimpleEraser();
        }

        public RegionContext NextRegion { get; set; }
        public SceneCapture NextCapture { get; set; } = new SceneCapture(new Scene(), new List<string>());
        /// <summary>Ratio of actual glyph ink height to text height used by the simulated extents probe.</summary>
        public double SimulatedInkRatio { get; set; } = 0.85;
        /// <summary>Natural text width relative to the target ink width (2.0 simulates a font wider than the OCR box).</summary>
        public double SimulatedWidthRatio { get; set; } = 1.0;
        public RecordingMessenger Messages { get; private set; }
        public List<TextSpec> EmittedSpecs { get; } = new List<TextSpec>();
        public List<SimulatedEntity> SimulatedEntities { get; } = new List<SimulatedEntity>();
        public long MainWindowHandle { get { return 0; } }
        public RecordingStyleServices Styles { get { return (RecordingStyleServices)StyleServices; } }

        public string HostId { get { return "Reference"; } }
        public string HostVersion { get { return "0.1.0"; } }
        public HostCapabilities Capabilities { get { return HostCapabilities.MText; } }
        public string AdapterVersion { get { return "0.1.0"; } }
        public string AdapterDirectory { get { return AppContext.BaseDirectory; } }
        public IHostDocument ActiveDocument { get { return new FixedDocument(); } }
        public IUserMessenger Messenger { get { return Messages; } }
        IUserMessenger ICadHost.Messages { get { return Messages; } }
        public IProgressSink Progress { get; private set; }
        public IRegionPicker RegionPicker { get; private set; }
        public ISceneSource SceneSource { get; private set; }
        public ITextEmitter TextEmitter { get; private set; }
        public IExtentsProbe ExtentsProbe { get; private set; }
        public ISourceEraser SourceEraser { get; private set; }
        public IStyleServices StyleServices { get; private set; }

        private sealed class FixedDocument : IHostDocument
        {
            public string Name { get { return "Reference.dwg"; } }
            public string SpaceName { get { return "Model"; } }
        }

        private sealed class NullProgress : IProgressSink
        {
            public void Report(int percent, string message) { }
        }

        private sealed class FixedRegionPicker : IRegionPicker
        {
            private readonly InMemoryHost _host;
            public FixedRegionPicker(InMemoryHost host) { _host = host; }
            public RegionContext Pick(PickOptions options) { return _host.NextRegion; }
        }

        private sealed class FixedSceneSource : ISceneSource
        {
            private readonly InMemoryHost _host;
            public FixedSceneSource(InMemoryHost host) { _host = host; }
            public SceneCapture Capture(RegionContext region, SceneOptions options) { return _host.NextCapture; }
        }

        private sealed class RecordingTextEmitter : ITextEmitter
        {
            private readonly InMemoryHost _host;

            public RecordingTextEmitter(InMemoryHost host)
            {
                _host = host;
            }

            public IReadOnlyList<EntityRef> Emit(IReadOnlyList<TextSpec> specs, EmitOptions options)
            {
                var created = new List<EntityRef>();
                if (specs == null) return created;
                for (int i = 0; i < specs.Count; i++)
                {
                    TextSpec spec = specs[i];
                    string handle = (0x100 + _host.EmittedSpecs.Count).ToString("X");
                    _host.EmittedSpecs.Add(spec);
                    _host.SimulatedEntities.Add(new SimulatedEntity
                    {
                        Handle = handle,
                        Spec = spec,
                        EmitHeight = spec.InitialHeight,
                        EmitWidthFactor = spec.InitialWidthFactor,
                        CurrentHeight = spec.InitialHeight,
                        CurrentWidthFactor = spec.InitialWidthFactor,
                        TargetInkW = spec.InkWidth,
                        TargetInkH = spec.InkHeight
                    });
                    created.Add(new EntityRef(handle, "text:sim-" + handle));
                }

                return created;
            }
        }

        private sealed class FixedExtentsProbe : IExtentsProbe
        {
            private readonly InMemoryHost _host;

            public FixedExtentsProbe(InMemoryHost host)
            {
                _host = host;
            }

            public ExtentsBox Measure(EntityRef entity, RegionContext region)
            {
                var box = new ExtentsBox { Valid = false };
                SimulatedEntity state = Find(entity);
                if (state == null) return box;

                double inkHeight = state.CurrentHeight * _host.SimulatedInkRatio;
                double inkWidth = state.TargetInkW
                    * _host.SimulatedWidthRatio
                    * (state.CurrentHeight / Safe(state.EmitHeight))
                    * (state.CurrentWidthFactor / Safe(state.EmitWidthFactor));
                if (!(inkWidth > 0) || !(inkHeight > 0)) return box;

                var rect = new OrientedRect(state.Spec.CenterUcs, inkWidth, inkHeight, state.Spec.AngleRad);
                Rect2 aabb = rect.Aabb();
                return new ExtentsBox
                {
                    Valid = true,
                    MinU = aabb.MinX,
                    MinV = aabb.MinY,
                    MaxU = aabb.MaxX,
                    MaxV = aabb.MaxY
                };
            }

            public void Adjust(EntityRef entity, FitAdjustment adjustment)
            {
                SimulatedEntity state = Find(entity);
                if (state == null || adjustment == null) return;
                if (adjustment.Height.HasValue) state.CurrentHeight = adjustment.Height.Value;
                if (adjustment.WidthFactor.HasValue) state.CurrentWidthFactor = adjustment.WidthFactor.Value;
            }

            private SimulatedEntity Find(EntityRef entity)
            {
                if (entity == null) return null;
                for (int i = 0; i < _host.SimulatedEntities.Count; i++)
                {
                    if (string.Equals(_host.SimulatedEntities[i].Handle, entity.Handle, StringComparison.Ordinal)) return _host.SimulatedEntities[i];
                }

                return null;
            }

            private static double Safe(double value)
            {
                return Math.Abs(value) < 1e-12 ? 1.0 : value;
            }
        }

        private sealed class SimpleEraser : ISourceEraser
        {
            public EraseReport Erase(IReadOnlyList<EntityRef> handles, EraseOptions options)
            {
                var report = new EraseReport();
                if (handles == null) return report;
                report.Requested = handles.Count;
                for (int i = 0; i < handles.Count; i++)
                {
                    EntityRef handle = handles[i];
                    string id = handle != null ? handle.Handle : "";
                    string fingerprint = handle != null ? handle.Fingerprint : null;
                    if (string.IsNullOrEmpty(id) || id.StartsWith("missing", StringComparison.OrdinalIgnoreCase))
                    {
                        Skip(report, id, "handle not found", true);
                        continue;
                    }

                    if (fingerprint != null && fingerprint.IndexOf("changed", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Skip(report, id, "fingerprint changed");
                        continue;
                    }

                    report.Deleted++;
                }

                return report;
            }

            private static void Skip(EraseReport report, string handle, string reason, bool gone = false)
            {
                report.Skipped++;
                report.SkippedHandles.Add(handle);
                report.Reasons.Add(handle + ": " + reason);
                if (gone) report.GoneHandles.Add(handle);
            }
        }
    }

    /// <summary>State of one simulated written entity used by the reference host extents probe.</summary>
    public sealed class SimulatedEntity
    {
        public string Handle { get; set; }
        public TextSpec Spec { get; set; }
        public double EmitHeight { get; set; }
        public double EmitWidthFactor { get; set; }
        public double CurrentHeight { get; set; }
        public double CurrentWidthFactor { get; set; }
        public double TargetInkW { get; set; }
        public double TargetInkH { get; set; }
        public bool Erased { get; set; }
    }

    public sealed class RecordingMessenger : IUserMessenger
    {
        public List<string> Infos { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();

        public void Info(string message) { Infos.Add(message ?? ""); }
        public void Warn(string message) { Warnings.Add(message ?? ""); }
        public void Error(string message) { Errors.Add(message ?? ""); }

        public bool ContainsInfo(string fragment)
        {
            for (int i = 0; i < Infos.Count; i++)
            {
                if (Infos[i].IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }
    }

    public sealed class RecordingStyleServices : IStyleServices
    {
        public List<string> Layers { get; } = new List<string>();
        public List<string> Styles { get; } = new List<string>();

        public void EnsureLayer(string layer, int colorIndex) { Layers.Add(layer); }
        public void EnsureTextStyle(string textStyle, string preset) { Styles.Add(textStyle + "|" + preset); }
    }
}
