using System;
using System.IO;
using System.Reflection;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Pipeline;
using OcrCad.Core.Sidecar;
using OcrCad.HostBridge;

namespace OcrCad.Host.ZwCad
{
    /// <summary>Composition root: builds the ZWCAD host, sidecar client, pipeline and ribbon adapter once per session.</summary>
    public static class HostBootstrap
    {
        private static readonly object Sync = new object();
        private static HostContext _context;
        private static bool _documentEventsHooked;

        public static HostContext Current
        {
            get
            {
                HostContext ctx = _context;
                if (ctx != null) return ctx;
                lock (Sync)
                {
                    if (_context == null) _context = Build();
                    return _context;
                }
            }
        }

        public static void Initialize()
        {
            try
            {
                HostContext ctx = Current;
                if (ctx.Log != null) ctx.Log.Info("Initialize completed: host=" + ctx.Host.HostId + " " + ctx.Host.HostVersion + " adapter=" + ctx.Host.AdapterVersion);
                if ((ctx.Host.Capabilities & Core.Ports.HostCapabilities.NativeRibbon) != 0 && ctx.EnsureRibbon != null)
                {
                    ctx.EnsureRibbon();
                }

                HookDocumentEvents();
            }
            catch (Exception ex)
            {
                ReportFailure("Initialize", ex);
            }
        }

        private static void HookDocumentEvents()
        {
            if (_documentEventsHooked) return;
            try
            {
                AcApp.DocumentManager.DocumentCreated += OnDocumentCreated;
                _documentEventsHooked = true;
            }
            catch
            {
                // command-entry retries still cover hosts that expose no document event
            }
        }

        private static void UnhookDocumentEvents()
        {
            if (!_documentEventsHooked) return;
            try { AcApp.DocumentManager.DocumentCreated -= OnDocumentCreated; }
            catch { }
            _documentEventsHooked = false;
        }

        private static void OnDocumentCreated(object sender, AcSv.DocumentCollectionEventArgs e)
        {
            EnsureRibbonIfNeeded();
        }

        public static void EnsureRibbonIfNeeded()
        {
            try
            {
                HostContext ctx = Current;
                if ((ctx.Host.Capabilities & Core.Ports.HostCapabilities.NativeRibbon) != 0 && ctx.EnsureRibbon != null)
                {
                    ctx.EnsureRibbon();
                }
            }
            catch
            {
                // ribbon is optional; command entry must never fail because of UI state
            }
        }

        public static void Terminate()
        {
            UnhookDocumentEvents();
            lock (Sync)
            {
                try
                {
                    if (_context != null && _context.Sidecar != null) _context.Sidecar.Dispose();
                }
                catch
                {
                    // best effort
                }

                _context = null;
            }
        }

        public static void ReportFailure(string stage, Exception ex)
        {
            try
            {
                HostContext ctx = _context;
                if (ctx != null && ctx.Log != null) ctx.Log.Error(stage + " failed", ex);
            }
            catch
            {
                // ignore logging failures
            }

            try
            {
                AcSv.Document doc = HostSession.ActiveDocumentOrNull();
                if (doc != null && doc.Editor != null) doc.Editor.WriteMessage("\n[OCRTEXT] 错误: " + stage + " 执行失败: " + ex.Message + "\n");
            }
            catch
            {
                // ignore
            }
        }

        private static HostContext Build()
        {
            string adapterDirectory = ResolveAdapterDirectory();
            Settings settings = Settings.LoadOrDefault();

            ILog log = NullLog.Instance;
            try
            {
                string logDir = Settings.DefaultLogDir;
                Directory.CreateDirectory(logDir);
                log = new FileLog(Path.Combine(logDir, "ocrcad-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));
            }
            catch
            {
                // keep NullLog when the log directory cannot be created
            }

            log.Info("Build adapterDir=" + adapterDirectory + " settings=" + Settings.DefaultSettingsPath);

            var host = new ZwCadHost(log);
            string workerPath = WorkerLocator.Find(settings.WorkerPath, adapterDirectory);
            log.Info("Worker exe: " + (workerPath ?? "(not found)"));

            ISidecarClient sidecar = new WorkerClient(workerPath);
            var pipeline = new OcrPipeline(host, sidecar, settings, log);
            var ribbon = new ZwRibbonAdapter();

            var ctx = new HostContext
            {
                Host = host,
                Sidecar = sidecar,
                Settings = settings,
                Log = log,
                Pipeline = pipeline,
                RibbonStatus = delegate { return ribbon.Status; }
            };

            ctx.EnsureRibbon = delegate { return ribbon.EnsureRibbon(ctx); };
            ctx.RebuildRibbon = delegate { return ribbon.RebuildRibbon(ctx); };
            return ctx;
        }

        private static string ResolveAdapterDirectory()
        {
            try
            {
                string location = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(location)) return Path.GetDirectoryName(location);
            }
            catch
            {
                // dynamic load
            }

            return AppDomain.CurrentDomain.BaseDirectory;
        }
    }
}
