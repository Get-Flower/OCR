using OcrCad.HostBridge;
using OcrCad.Host.ZwCad.Ui;

namespace OcrCad.Host.ZwCad
{
    /// <summary>ZWCAD entry point (IExtensionApplication) and the five command shells.</summary>
    public sealed class ZwCadExtension : AcRi.IExtensionApplication
    {
        public void Initialize()
        {
            HostBootstrap.Initialize();
        }

        public void Terminate()
        {
            HostBootstrap.Terminate();
        }
    }

    public sealed class Commands
    {
        [AcRi.CommandMethod("OCRTEXT")]
        public void OcrText()
        {
            RunOcrTextSafe();
        }

        [AcRi.CommandMethod("OCRTEXT_SETTINGS")]
        public void Settings()
        {
            RunSettingsSafe();
        }

        [AcRi.CommandMethod("OCRTEXT_CLEAN")]
        public void Clean()
        {
            RunCleanSafe();
        }

        [AcRi.CommandMethod("OCRTEXT_INFO")]
        public void Info()
        {
            RunInfoSafe();
        }

        [AcRi.CommandMethod("OCRTEXT_RIBBON")]
        public void Ribbon()
        {
            RunRibbonSafe();
        }

        internal static void RunOcrTextSafe()
        {
            HostBootstrap.EnsureRibbonIfNeeded();
            try { CommandFacade.RunOcrText(HostBootstrap.Current); }
            catch (System.Exception ex) { HostBootstrap.ReportFailure("OCRTEXT", ex); }
        }

        internal static void RunSettingsSafe()
        {
            HostBootstrap.EnsureRibbonIfNeeded();
            try
            {
                HostContext ctx = HostBootstrap.Current;
                if (ctx != null && CommandDialogs.ShowSettings(ctx)) return;
                CommandFacade.RunSettings(ctx);
            }
            catch (System.Exception ex) { HostBootstrap.ReportFailure("OCRTEXT_SETTINGS", ex); }
        }

        /// <summary>
        /// Command-line OCRTEXT_CLEAN runs non-interactively so scripts and batch jobs never block on a dialog.
        /// The ribbon button uses RunCleanDialogSafe, which shows the confirmation window first.
        /// </summary>
        internal static void RunCleanSafe()
        {
            HostBootstrap.EnsureRibbonIfNeeded();
            try { CommandFacade.RunClean(HostBootstrap.Current); }
            catch (System.Exception ex) { HostBootstrap.ReportFailure("OCRTEXT_CLEAN", ex); }
        }

        internal static void RunCleanDialogSafe()
        {
            HostBootstrap.EnsureRibbonIfNeeded();
            try
            {
                HostContext ctx = HostBootstrap.Current;
                if (ctx != null && CommandDialogs.ShowClean(ctx)) return;
                CommandFacade.RunClean(ctx);
            }
            catch (System.Exception ex) { HostBootstrap.ReportFailure("OCRTEXT_CLEAN", ex); }
        }

        internal static void RunInfoSafe()
        {
            HostBootstrap.EnsureRibbonIfNeeded();
            try { CommandFacade.RunInfo(HostBootstrap.Current); }
            catch (System.Exception ex) { HostBootstrap.ReportFailure("OCRTEXT_INFO", ex); }
        }

        internal static void RunRibbonSafe()
        {
            HostBootstrap.EnsureRibbonIfNeeded();
            try { CommandFacade.RunRibbon(HostBootstrap.Current); }
            catch (System.Exception ex) { HostBootstrap.ReportFailure("OCRTEXT_RIBBON", ex); }
        }
    }
}
