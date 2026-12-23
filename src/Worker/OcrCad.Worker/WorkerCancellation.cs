using System;
using System.Threading;

namespace OcrCad.Worker
{
    /// <summary>Cross-process cancellation event (named event keyed by the sidecar token).</summary>
    internal static class WorkerCancellation
    {
        private static EventWaitHandle _handle;

        public static void Initialize(string token)
        {
            if (string.IsNullOrEmpty(token)) return;
            try
            {
                _handle = new EventWaitHandle(false, EventResetMode.ManualReset, "OcrCad.Cancel." + token);
            }
            catch
            {
                _handle = null;
            }
        }

        public static void Reset()
        {
            try
            {
                if (_handle != null) _handle.Reset();
            }
            catch
            {
                // best effort
            }
        }

        public static void Set()
        {
            try
            {
                if (_handle != null) _handle.Set();
            }
            catch
            {
                // best effort
            }
        }

        public static bool IsCancelled
        {
            get
            {
                try
                {
                    return _handle != null && _handle.WaitOne(0);
                }
                catch
                {
                    return false;
                }
            }
        }
    }
}
