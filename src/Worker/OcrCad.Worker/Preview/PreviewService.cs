using System;
using System.Collections.Generic;
using System.Threading;

namespace OcrCad.Worker.Preview
{
    /// <summary>
    /// Runs the preview window on a dedicated STA thread inside the worker process.
    /// Auto-close mode is enabled for automated tests through OCRCAD_PREVIEW_AUTOCLOSE_MS
    /// (and optional OCRCAD_PREVIEW_AUTO_CANCEL=1).
    /// </summary>
    public static class PreviewService
    {
        public static PreviewResult Show(byte[] png, PreviewRequestData request)
        {
            if (request == null) request = new PreviewRequestData();

            int autoCloseMs = -1;
            string envAuto = Environment.GetEnvironmentVariable("OCRCAD_PREVIEW_AUTOCLOSE_MS");
            int parsed = 0;
            bool autoMode = !string.IsNullOrEmpty(envAuto) && int.TryParse(envAuto, out parsed) && parsed >= 0;
            if (autoMode) autoCloseMs = parsed;
            bool autoAccept = !string.Equals(Environment.GetEnvironmentVariable("OCRCAD_PREVIEW_AUTO_CANCEL"), "1", StringComparison.Ordinal);

            PreviewResult result = null;
            Exception failure = null;
            var thread = new Thread(delegate()
            {
                try
                {
                    var window = new PreviewWindow(png, request, autoMode, autoCloseMs, autoAccept);
                    bool? shown = window.ShowDialog();
                    result = window.Result;
                    if (result == null)
                    {
                        result = new PreviewResult { Accepted = false, AutoClosed = autoMode };
                        for (int i = 0; i < request.Blocks.Count; i++) result.Blocks.Add(request.Blocks[i]);
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            if (!thread.Join(120000))
            {
                throw new TimeoutException("预览窗口在 120 秒内未关闭。");
            }

            if (failure != null) throw new InvalidOperationException("预览窗口异常: " + failure.Message, failure);
            return result ?? new PreviewResult { Accepted = false };
        }
    }
}
