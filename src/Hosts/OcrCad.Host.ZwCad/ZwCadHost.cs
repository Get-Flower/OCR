using System;
using System.IO;
using System.Reflection;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Ports;
using OcrCad.HostBridge;

namespace OcrCad.Host.ZwCad
{
    /// <summary>ZWCAD implementation of the host gateway: wires the shared bridge classes to the Core ports.</summary>
    public sealed class ZwCadHost : ICadHost, IHostWindowInfo
    {
        public ZwCadHost(ILog log)
        {
            log = log ?? NullLog.Instance;
            var quirks = new ZwQuirks();
            Messages = new ZwMessenger();
            Progress = new ZwProgress();
            RegionPicker = new HostRegionPicker(Messages);
            SceneSource = new HostSceneSource(quirks, Messages, log);
            StyleServices = new HostStyleServices(quirks, log);
            TextEmitter = new HostTextEmitter(quirks, StyleServices, log);
            ExtentsProbe = new HostExtentsProbe(quirks, log);
            SourceEraser = new HostSourceEraser(quirks, log);

            string location = null;
            try
            {
                location = Assembly.GetExecutingAssembly().Location;
            }
            catch
            {
                // single-file or dynamic load
            }

            AdapterDirectory = string.IsNullOrEmpty(location) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(location);
        }

        public string HostId { get { return HostInfo.HostId; } }
        public string HostVersion { get { return HostInfo.VersionString; } }
        public HostCapabilities Capabilities { get { return HostInfo.Capabilities; } }
        public string AdapterVersion { get { return HostInfo.AdapterVersion; } }
        public string AdapterDirectory { get; private set; }
        public IHostDocument ActiveDocument { get { return new ZwDocument(); } }
        public IUserMessenger Messages { get; private set; }
        public IProgressSink Progress { get; private set; }
        public IRegionPicker RegionPicker { get; private set; }
        public ISceneSource SceneSource { get; private set; }
        public ITextEmitter TextEmitter { get; private set; }
        public IExtentsProbe ExtentsProbe { get; private set; }
        public ISourceEraser SourceEraser { get; private set; }
        public IStyleServices StyleServices { get; private set; }

        public long MainWindowHandle
        {
            get
            {
                try
                {
                    object mainWindow = AcApp.MainWindow;
                    if (mainWindow != null)
                    {
                        PropertyInfo handleProp = mainWindow.GetType().GetProperty("Handle", BindingFlags.Public | BindingFlags.Instance);
                        if (handleProp != null)
                        {
                            object value = handleProp.GetValue(mainWindow, null);
                            if (value is IntPtr ptr) return ptr.ToInt64();
                            if (value != null) return Convert.ToInt64(value);
                        }
                    }
                }
                catch
                {
                    // fall through to the process main window
                }

                try
                {
                    using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
                    {
                        return process.MainWindowHandle.ToInt64();
                    }
                }
                catch
                {
                    return 0;
                }
            }
        }

        private sealed class ZwDocument : IHostDocument
        {
            public string Name { get { return HostSession.ActiveDocumentName(); } }
            public string SpaceName { get { return HostSession.CurrentSpaceName(); } }
        }

        private sealed class ZwMessenger : IUserMessenger
        {
            public void Info(string message) { Write(message); }
            public void Warn(string message) { Write("WARNING: " + message); }
            public void Error(string message) { Write("ERROR: " + message); }

            private static void Write(string message)
            {
                try
                {
                    AcSv.Document doc = HostSession.ActiveDocumentOrNull();
                    if (doc != null && doc.Editor != null)
                    {
                        doc.Editor.WriteMessage("\n[OCRTEXT] " + (message ?? "") + "\n");
                    }
                }
                catch
                {
                    // command line output is best effort
                }
            }
        }

        private sealed class ZwProgress : IProgressSink
        {
            public void Report(int percent, string message)
            {
                // Progress reporting is wired to the command line echo in M3.
            }
        }
    }
}
