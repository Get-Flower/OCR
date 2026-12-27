using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace OcrCad.Host.ZwCad.Ui
{
    /// <summary>Shared brushes and small WPF factories for the modal OCR dialogs (code-only, net48).</summary>
    internal static class UiKit
    {
        public static readonly Brush TextBrush = MakeBrush(0x22, 0x22, 0x22);
        public static readonly Brush HintBrush = MakeBrush(0x66, 0x66, 0x66);
        public static readonly Brush ErrorBrush = MakeBrush(0xB0, 0x20, 0x20);
        public static readonly Brush WindowBrush = MakeBrush(0xF2, 0xF2, 0xF2);
        public static readonly Brush PanelBorder = MakeBrush(0xCC, 0xCC, 0xCC);
        public static readonly Brush OkBackground = MakeBrush(0xEA, 0xF5, 0xEA);
        public static readonly Brush OkBorder = MakeBrush(0xB4, 0xD6, 0xB4);
        public static readonly Brush OkForeground = MakeBrush(0x1F, 0x5C, 0x1F);
        public static readonly Brush WarnBackground = MakeBrush(0xFF, 0xF4, 0xE5);
        public static readonly Brush WarnBorder = MakeBrush(0xE8, 0xB9, 0x6A);
        public static readonly Brush WarnForeground = MakeBrush(0x7A, 0x45, 0x00);
        public static readonly Brush NeutralBackground = MakeBrush(0xEC, 0xEC, 0xEC);
        public static readonly Brush NeutralBorder = MakeBrush(0xC8, 0xC8, 0xC8);
        public static readonly Brush NeutralForeground = MakeBrush(0x44, 0x44, 0x44);
        public static readonly Brush ErrorBackground = MakeBrush(0xFD, 0xEC, 0xEC);
        public static readonly Brush ErrorBorder = MakeBrush(0xE4, 0xA6, 0xA6);
        public static readonly Brush ErrorForeground = MakeBrush(0x8A, 0x1F, 0x1F);

        public static Brush MakeBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        /// <summary>Applies the shared modal dialog chrome: fixed width, auto height, centered on screen.</summary>
        public static void ApplyDialogChrome(Window window)
        {
            window.Background = WindowBrush;
            window.FontFamily = new FontFamily("Microsoft YaHei UI");
            window.FontSize = 12;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ResizeMode = ResizeMode.NoResize;
            window.SizeToContent = SizeToContent.Height;
        }

        /// <summary>Makes the dialog owned by the CAD main window so it stays above and minimizes with it.</summary>
        public static void AttachOwner(Window window, long ownerHwnd)
        {
            if (ownerHwnd == 0) return;
            try
            {
                new WindowInteropHelper(window).Owner = new IntPtr(ownerHwnd);
            }
            catch
            {
                // ownership is optional; the dialog still works on its own
            }
        }

        public static TextBlock MakeHint(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = HintBrush,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
        }

        public static Button MakeButton(string text, double minWidth)
        {
            return new Button
            {
                Content = text,
                MinWidth = minWidth,
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Foreground = TextBrush
            };
        }
    }
}
