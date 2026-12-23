using System;
using System.Reflection;
using OcrCad.Core.Ports;

namespace OcrCad.Host.ZwCad
{
    public static class HostInfo
    {
        public const string HostId = "ZWCAD";

        // NativeRibbon: ZwSoft.Windows Ribbon API (ZdWindows.dll).
        // ReliableExtents / TextStyleVertical stay off until the M1 smoke checklist confirms them on ZWCAD 2026.
        public const HostCapabilities Capabilities =
            HostCapabilities.NativeRibbon |
            HostCapabilities.MText |
            HostCapabilities.MTextWidthFactor |
            HostCapabilities.UnlockDocument |
            HostCapabilities.ModelAndPaperSpace;

        public static string AdapterVersion
        {
            get
            {
                Version v = typeof(HostInfo).Assembly.GetName().Version;
                return v == null ? "0.0.0" : v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static string VersionString
        {
            get
            {
                try
                {
                    PropertyInfo prop = typeof(AcApp).GetProperty("Version", BindingFlags.Public | BindingFlags.Static);
                    if (prop != null)
                    {
                        object value = prop.GetValue(null, null);
                        if (value != null) return value.ToString();
                    }
                }
                catch
                {
                    // fall through
                }

                return "unknown";
            }
        }
    }
}
