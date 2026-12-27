using System;
using System.IO;
using System.Reflection;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OcrCad.HostBridge;

namespace OcrCad.Host.ZwCad
{
    /// <summary>
    /// Native ZWCAD 2026 Ribbon panel built with ZwSoft.Windows (ZdWindows.dll).
    /// Creation is lazy and idempotent: the tab is looked up by Id/Title before creating, so repeated
    /// NETLOAD never duplicates the OCR tab. Buttons are bound through ICommand.CommandHandler, which
    /// is the binding model exposed by ZWCAD RibbonCommandItem.
    /// </summary>
    public sealed class ZwRibbonAdapter
    {
        private const string TabTitle = "OCR";
        private const string TabId = "OcrCad.Tab";
        private const string PanelTitle = "OCR 文字";

        public bool IsReady { get; private set; }
        public string Status { get; private set; }

        public ZwRibbonAdapter()
        {
            Status = "not built";
        }

        public bool EnsureRibbon(HostContext ctx)
        {
            try
            {
                AcUi.RibbonControl ribbon = AcUi.ComponentManager.Ribbon;
                if (ribbon == null)
                {
                    Status = "ribbon not initialized";
                    return false;
                }

                AcUi.RibbonTab tab = FindTab(ribbon.Tabs);
                if (tab == null)
                {
                    tab = new AcUi.RibbonTab();
                    TrySetProperty(tab, "Title", TabTitle);
                    TrySetProperty(tab, "Id", TabId);
                    ribbon.Tabs.Add(tab);
                    TryActivate(ribbon, tab);
                    BuildPanel(tab);
                    IsReady = true;
                    Status = "ok (created)";
                    return true;
                }

                if (tab.Panels == null || tab.Panels.Count == 0)
                {
                    BuildPanel(tab);
                    IsReady = true;
                    Status = "ok (panel rebuilt)";
                    return true;
                }

                IsReady = true;
                Status = "ok (existing)";
                return true;
            }
            catch (Exception ex)
            {
                Status = "failed: " + ex.Message;
                if (ctx != null && ctx.Log != null) ctx.Log.Error("Ribbon creation failed", ex);
                return false;
            }
        }

        /// <summary>OCRTEXT_RIBBON escape hatch: drops the existing OCR tab and builds it again from scratch.</summary>
        public bool RebuildRibbon(HostContext ctx)
        {
            try
            {
                AcUi.RibbonControl ribbon = AcUi.ComponentManager.Ribbon;
                if (ribbon == null)
                {
                    Status = "ribbon not initialized";
                    return false;
                }

                RemoveOwnTabs(ribbon.Tabs);
                if (FindTab(ribbon.Tabs) != null)
                {
                    // Removal was rejected by the host: never report a rebuild that did not happen.
                    Status = "failed: existing tab could not be removed";
                    if (ctx != null && ctx.Log != null) ctx.Log.Error("Ribbon rebuild failed: existing OCR tab could not be removed");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Status = "failed: " + ex.Message;
                if (ctx != null && ctx.Log != null) ctx.Log.Error("Ribbon rebuild failed", ex);
                return false;
            }

            return EnsureRibbon(ctx);
        }

        private static void RemoveOwnTabs(AcUi.RibbonTabCollection tabs)
        {
            if (tabs == null) return;
            for (int i = tabs.Count - 1; i >= 0; i--)
            {
                AcUi.RibbonTab tab = tabs[i];
                if (tab == null) continue;
                if (!string.Equals(TabId, TryGetString(tab, "Id"), StringComparison.Ordinal)
                    && !string.Equals(TabTitle, tab.Title, StringComparison.Ordinal)) continue;
                try { tabs.Remove(tab); }
                catch { }
            }
        }

        private static AcUi.RibbonTab FindTab(AcUi.RibbonTabCollection tabs)
        {
            if (tabs == null) return null;
            foreach (AcUi.RibbonTab tab in tabs)
            {
                if (tab == null) continue;
                if (string.Equals(TabId, TryGetString(tab, "Id"), StringComparison.Ordinal) ||
                    string.Equals(TabTitle, tab.Title, StringComparison.Ordinal))
                {
                    return tab;
                }
            }

            return null;
        }

        private static void BuildPanel(AcUi.RibbonTab tab)
        {
            var source = new AcUi.RibbonPanelSource();
            source.Title = PanelTitle;
            TrySetProperty(source, "Id", "OcrCad.Panel");

            var panel = new AcUi.RibbonPanel();
            panel.Source = source;
            tab.Panels.Add(panel);

            source.Items.Add(MakeButton("OcrCad_Recognize", "识别文字", "框选区域并识别矢量线划文字 (OCRTEXT)",
                AcUi.RibbonItemSize.Large, "ocr_text", Commands.RunOcrTextSafe));
            source.Items.Add(MakeButton("OcrCad_Settings", "设置", "打开 OCR 设置窗口",
                AcUi.RibbonItemSize.Standard, "settings", Commands.RunSettingsSafe));
            source.Items.Add(MakeButton("OcrCad_Clean", "清理源图元", "查看并清理上次识别记录的源图元",
                AcUi.RibbonItemSize.Standard, "clean_source", Commands.RunCleanDialogSafe));
        }

        private static AcUi.RibbonButton MakeButton(string id, string text, string description,
            AcUi.RibbonItemSize size, string iconName, Action action)
        {
            var button = new AcUi.RibbonButton();
            button.Id = id;
            button.Name = id;
            button.Text = text;
            button.Description = description;
            button.ShowText = true;
            button.ShowImage = true;
            button.Size = size;
            ImageSource small = LoadIcon(iconName + "16.png");
            ImageSource large = LoadIcon(iconName + "32.png");
            if (small != null) button.Image = small;
            if (large != null) button.LargeImage = large;
            button.CommandHandler = new OcrCommandHandler(action);
            return button;
        }

        /// <summary>Loads an embedded PNG icon from the adapter assembly as a frozen WPF ImageSource.</summary>
        private static ImageSource LoadIcon(string fileName)
        {
            try
            {
                Assembly assembly = typeof(ZwRibbonAdapter).Assembly;
                string suffix = "." + fileName;
                string[] names = assembly.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (!names[i].EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                    using (Stream stream = assembly.GetManifestResourceStream(names[i]))
                    {
                        if (stream == null) continue;
                        BitmapFrame frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        frame.Freeze();
                        return frame;
                    }
                }
            }
            catch
            {
                // missing icon leaves the button text-only; ribbon creation must not fail
            }

            return null;
        }

        private static void TryActivate(AcUi.RibbonControl ribbon, AcUi.RibbonTab tab)
        {
            try
            {
                ribbon.ActiveTab = tab;
            }
            catch
            {
                // activation is optional and depends on host UI state
            }
        }

        private static string TryGetString(object target, string name)
        {
            try
            {
                PropertyInfo prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                return prop == null ? null : prop.GetValue(target, null) as string;
            }
            catch
            {
                return null;
            }
        }

        private static void TrySetProperty(object target, string name, object value)
        {
            try
            {
                PropertyInfo prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.CanWrite) prop.SetValue(target, value, null);
            }
            catch
            {
                // optional member
            }
        }

        private sealed class OcrCommandHandler : ICommand
        {
            private readonly Action _execute;

            public OcrCommandHandler(Action execute)
            {
                _execute = execute;
            }

            public event EventHandler CanExecuteChanged
            {
                add { }
                remove { }
            }

            public bool CanExecute(object parameter)
            {
                return true;
            }

            public void Execute(object parameter)
            {
                Action action = _execute;
                if (action != null) action();
            }
        }
    }
}
