using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;
using OcrCad.HostBridge;

namespace OcrCad.Host.Template
{
    /// <summary>Minimal quirks implementation for a new host: start with all hooks disabled and fill as needed.</summary>
    public sealed class TemplateQuirks : IHostQuirks
    {
        public string HostId { get { return "Template"; } }
        public string HostVersion { get { return "0.0.1"; } }
        public bool HasReliableExtentsBeforeRegen { get { return false; } }

        public void OnBeforeExtentsRead(AcSv.Document doc)
        {
            // Call doc.Editor.Regen() when the host needs a regen before reading extents.
        }

        public bool TryReadHatchLoops(AcDb.Hatch hatch, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map, double toleranceUnits, List<List<Pt2>> loops)
        {
            return false;
        }

        public bool TryGetSplinePoints(AcDb.Spline spline, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map, double toleranceUnits, List<Pt2> points)
        {
            return false;
        }

        public void GetEllipseParameters(AcDb.Ellipse ellipse, out double start, out double end)
        {
            start = ellipse.StartParam;
            end = ellipse.EndParam;
        }
    }

    /// <summary>Adapter skeleton: replace the placeholder ports with host implementations and register commands.</summary>
    public sealed class TemplateHost : ICadHost
    {
        private readonly TemplateMessenger _messages = new TemplateMessenger();

        public string HostId { get { return "Template"; } }
        public string HostVersion { get { return "0.0.1"; } }
        public HostCapabilities Capabilities { get { return HostCapabilities.MText; } }
        public string AdapterVersion { get { return "0.1.0"; } }
        public string AdapterDirectory { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public IHostDocument ActiveDocument { get { return new TemplateDocument(); } }
        public IUserMessenger Messages { get { return _messages; } }
        public IProgressSink Progress { get { return new TemplateProgress(); } }
        public IRegionPicker RegionPicker { get { throw new NotSupportedException("Implement IRegionPicker for the target host."); } }
        public ISceneSource SceneSource { get { throw new NotSupportedException("Wire HostSceneSource with TemplateQuirks."); } }
        public ITextEmitter TextEmitter { get { throw new NotSupportedException("Wire HostTextEmitter for the target host."); } }
        public IExtentsProbe ExtentsProbe { get { throw new NotSupportedException("Wire HostExtentsProbe for the target host."); } }
        public ISourceEraser SourceEraser { get { throw new NotSupportedException("Wire HostSourceEraser for the target host."); } }
        public IStyleServices StyleServices { get { throw new NotSupportedException("Wire HostStyleServices for the target host."); } }

        private sealed class TemplateDocument : IHostDocument
        {
            public string Name { get { return "Template.dwg"; } }
            public string SpaceName { get { return "Model"; } }
        }

        private sealed class TemplateProgress : IProgressSink
        {
            public void Report(int percent, string message) { }
        }

        private sealed class TemplateMessenger : IUserMessenger
        {
            public void Info(string message) { Console.WriteLine("[OCRTEXT] " + message); }
            public void Warn(string message) { Console.WriteLine("[OCRTEXT] WARN: " + message); }
            public void Error(string message) { Console.WriteLine("[OCRTEXT] ERROR: " + message); }
        }
    }

    /// <summary>Checklist placeholder: five OCRTEXT commands must be registered on the target host.</summary>
    public static class TemplateCommands
    {
        public static readonly string[] CommandNames = { "OCRTEXT", "OCRTEXT_SETTINGS", "OCRTEXT_CLEAN", "OCRTEXT_INFO", "OCRTEXT_RIBBON" };
    }
}
