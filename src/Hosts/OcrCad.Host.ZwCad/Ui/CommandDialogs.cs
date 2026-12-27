using System.Threading;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Ports;
using OcrCad.HostBridge;

namespace OcrCad.Host.ZwCad.Ui
{
    /// <summary>
    /// Entry points from ribbon/command shells to the modal dialogs. Returns false when the calling
    /// thread is not STA, so callers can fall back to the command-line behaviour.
    /// </summary>
    internal static class CommandDialogs
    {
        public static bool ShowSettings(HostContext ctx)
        {
            if (ctx == null || !CanShowWindow()) return false;
            Settings updated = SettingsWindow.Edit(ctx.Settings, OwnerHandle(ctx));
            if (updated != null) CommandFacade.ApplySettings(ctx, updated);
            return true;
        }

        public static bool ShowClean(HostContext ctx)
        {
            if (ctx == null || !CanShowWindow()) return false;
            new CleanWindow(ctx, OwnerHandle(ctx)).ShowDialog();
            return true;
        }

        private static bool CanShowWindow()
        {
            return Thread.CurrentThread.GetApartmentState() == ApartmentState.STA;
        }

        private static long OwnerHandle(HostContext ctx)
        {
            var info = ctx.Host as IHostWindowInfo;
            if (info == null) return 0;
            try
            {
                return info.MainWindowHandle;
            }
            catch
            {
                return 0;
            }
        }
    }
}
