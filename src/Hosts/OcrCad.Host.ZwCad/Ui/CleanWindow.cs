using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OcrCad.Core.Pipeline;
using OcrCad.HostBridge;

namespace OcrCad.Host.ZwCad.Ui
{
    /// <summary>
    /// Confirmation dialog for OCRTEXT_CLEAN: shows the last write manifest (drawing, time, counts, region),
    /// explains what would be removed and erases the recorded source entities only after explicit confirmation.
    /// </summary>
    internal sealed class CleanWindow : Window
    {
        private enum StatusKind
        {
            Neutral,
            Ok,
            Warn,
            Error
        }

        private readonly HostContext _ctx;
        private readonly long _ownerHwnd;
        private readonly CleanPreview _preview;

        private Border _statusBox;
        private TextBlock _statusText;
        private Button _cleanButton;
        private StackPanel _resultPanel;
        private TextBlock _resultTitle;
        private TextBox _resultDetails;

        public CleanWindow(HostContext ctx, long ownerHwnd)
        {
            _ctx = ctx;
            _ownerHwnd = ownerHwnd;
            _preview = ctx.Pipeline.PeekClean();

            Title = "清理源图元";
            Width = 560;
            UiKit.ApplyDialogChrome(this);

            var root = new Grid { Margin = new Thickness(18, 14, 18, 14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new TextBlock
            {
                Text = "清理最近一次「识别文字」记录的源图元（原始线划、填充等）。\n已写回的文字不受影响；清理后可用 U 命令撤销。",
                Foreground = UiKit.HintBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            Border info = BuildInfoPanel();
            Grid.SetRow(info, 1);
            root.Children.Add(info);

            _statusBox = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 10, 0, 0)
            };
            _statusText = new TextBlock { TextWrapping = TextWrapping.Wrap };
            _statusBox.Child = _statusText;
            Grid.SetRow(_statusBox, 2);
            root.Children.Add(_statusBox);

            _resultPanel = BuildResultPanel();
            Grid.SetRow(_resultPanel, 3);
            root.Children.Add(_resultPanel);

            FrameworkElement buttons = BuildButtons();
            Grid.SetRow(buttons, 4);
            root.Children.Add(buttons);

            Content = root;
            ApplyPreviewState();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            UiKit.AttachOwner(this, _ownerHwnd);
        }

        private Border BuildInfoPanel()
        {
            bool found = _preview.ManifestFound;
            string[] labels = { "清单图纸", "当前图纸", "写回时间", "写回文字", "源图元", "识别区域" };
            string[] values =
            {
                found ? DashIfEmpty(_preview.ManifestDocument) : "—",
                DashIfEmpty(_preview.CurrentDocument),
                found ? FormatLocalTime(_preview.SavedAtUtc) : "—",
                found ? _preview.WrittenCount + " 个" : "—",
                found ? _preview.SourceCount + " 个" : "—",
                found && (_preview.WidthUcs > 0 || _preview.HeightUcs > 0)
                    ? FormatNumber(_preview.WidthUcs) + " × " + FormatNumber(_preview.HeightUcs) + "（图形单位）"
                    : "—"
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < labels.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = labels[i],
                    Foreground = UiKit.HintBrush,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                Grid.SetRow(label, i);
                Grid.SetColumn(label, 0);
                grid.Children.Add(label);

                var value = new TextBlock
                {
                    Text = values[i],
                    Foreground = UiKit.TextBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = values[i],
                    Margin = new Thickness(0, 2, 0, 2)
                };
                Grid.SetRow(value, i);
                Grid.SetColumn(value, 1);
                grid.Children.Add(value);
            }

            return new Border
            {
                Background = Brushes.White,
                BorderBrush = UiKit.PanelBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8),
                Child = grid
            };
        }

        private StackPanel BuildResultPanel()
        {
            var panel = new StackPanel
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 10, 0, 0)
            };

            _resultTitle = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeights.SemiBold
            };
            panel.Children.Add(_resultTitle);

            _resultDetails = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 110,
                Margin = new Thickness(0, 6, 0, 0),
                BorderThickness = new Thickness(1),
                BorderBrush = UiKit.PanelBorder,
                Background = Brushes.White,
                Foreground = UiKit.TextBrush,
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(_resultDetails);
            return panel;
        }

        private FrameworkElement BuildButtons()
        {
            var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _cleanButton = UiKit.MakeButton("清理源图元", 100);
            _cleanButton.IsDefault = true;
            _cleanButton.Margin = new Thickness(0, 0, 8, 0);
            _cleanButton.Click += OnCleanClick;
            right.Children.Add(_cleanButton);

            Button close = UiKit.MakeButton("关闭", 80);
            close.IsCancel = true;
            close.Click += delegate { Close(); };
            right.Children.Add(close);

            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            return grid;
        }

        private void ApplyPreviewState()
        {
            if (!_preview.ManifestFound)
            {
                SetStatus("没有可清理的写回记录。请先点「识别文字」，写回后再回来清理源图元。", StatusKind.Neutral);
                _cleanButton.IsEnabled = false;
                return;
            }

            if (_preview.WrongDocument)
            {
                SetStatus("上次写回属于「" + _preview.ManifestDocument + "」，当前图纸是「" + _preview.CurrentDocument
                    + "」。请先打开对应图纸后再清理。", StatusKind.Warn);
                _cleanButton.IsEnabled = false;
                return;
            }

            if (_preview.SourceCount == 0)
            {
                SetStatus("上次写回没有记录源图元，无需清理。", StatusKind.Neutral);
                _cleanButton.IsEnabled = false;
                return;
            }

            SetStatus("将清理 " + _preview.SourceCount + " 个源图元；已写回的 " + _preview.WrittenCount
                + " 个文字不受影响。", StatusKind.Ok);
            _cleanButton.IsEnabled = true;
        }

        private void OnCleanClick(object sender, RoutedEventArgs e)
        {
            int count = _preview.SourceCount;
            MessageBoxResult answer = MessageBox.Show(this,
                "将删除最近一次记录的 " + count + " 个源图元。\n已写回的文字不受影响，删除后可用 U 撤销。\n\n是否继续？",
                "清理源图元", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;

            CleanSummary summary;
            try
            {
                summary = _ctx.Pipeline.RunClean();
            }
            catch (Exception ex)
            {
                ShowResult("清理失败", ex.Message, StatusKind.Error);
                SetStatus("清理过程中发生错误，请查看下方信息或日志文件。", StatusKind.Error);
                _cleanButton.IsEnabled = false;
                return;
            }

            _cleanButton.IsEnabled = false;
            if (!summary.ManifestFound)
            {
                SetStatus("没有找到写回清单，未删除任何内容。", StatusKind.Neutral);
                return;
            }

            if (summary.WrongDocument)
            {
                SetStatus("当前图纸与写回清单不一致，未删除任何源图元。", StatusKind.Warn);
                ShowResult("已删除 0 个，未删除任何内容。", "", StatusKind.Warn);
                return;
            }

            if (summary.Failed)
            {
                string failureDetail = summary.Reasons.Count > 0
                    ? string.Join("\r\n", summary.Reasons.ToArray())
                    : "";
                ShowResult("清理失败，未删除任何源图元。", failureDetail, StatusKind.Error);
                SetStatus("清理事务失败，删除已回滚。源图元未被删除，清单仍保留。", StatusKind.Error);
                return;
            }

            if (summary.Deleted == 0 && summary.Skipped == 0)
            {
                string detail = summary.Reasons.Count > 0
                    ? "详细信息：\r\n" + string.Join("\r\n", summary.Reasons.ToArray())
                    : "";
                ShowResult("清理未完成，未删除任何源图元。", detail, StatusKind.Error);
                SetStatus("清理失败，请查看下方详细信息或日志文件。", StatusKind.Error);
                return;
            }

            string title = "已删除 " + summary.Deleted + " 个，跳过 " + summary.Skipped + " 个。";
            string reasons = summary.Reasons.Count > 0
                ? "跳过原因：\r\n" + string.Join("\r\n", summary.Reasons.ToArray())
                : "";
            ShowResult(title, reasons, summary.Skipped > 0 ? StatusKind.Warn : StatusKind.Ok);
            if (summary.Skipped > 0)
            {
                SetStatus("清理完成，部分源图元已修改或被锁定而跳过；跳过原因见下方。", StatusKind.Warn);
            }
            else
            {
                SetStatus("清理完成。已写回的文字仍然保留；如需撤销，可执行 U。", StatusKind.Ok);
            }
        }

        private void ShowResult(string title, string details, StatusKind kind)
        {
            _resultPanel.Visibility = Visibility.Visible;
            _resultTitle.Text = title;
            _resultTitle.Foreground = kind == StatusKind.Error
                ? UiKit.ErrorForeground
                : (kind == StatusKind.Warn ? UiKit.WarnForeground : UiKit.OkForeground);

            if (string.IsNullOrEmpty(details))
            {
                _resultDetails.Visibility = Visibility.Collapsed;
            }
            else
            {
                _resultDetails.Text = details;
                _resultDetails.Visibility = Visibility.Visible;
            }
        }

        private void SetStatus(string text, StatusKind kind)
        {
            _statusText.Text = text;
            switch (kind)
            {
                case StatusKind.Ok:
                    _statusBox.Background = UiKit.OkBackground;
                    _statusBox.BorderBrush = UiKit.OkBorder;
                    _statusText.Foreground = UiKit.OkForeground;
                    break;
                case StatusKind.Warn:
                    _statusBox.Background = UiKit.WarnBackground;
                    _statusBox.BorderBrush = UiKit.WarnBorder;
                    _statusText.Foreground = UiKit.WarnForeground;
                    break;
                case StatusKind.Error:
                    _statusBox.Background = UiKit.ErrorBackground;
                    _statusBox.BorderBrush = UiKit.ErrorBorder;
                    _statusText.Foreground = UiKit.ErrorForeground;
                    break;
                default:
                    _statusBox.Background = UiKit.NeutralBackground;
                    _statusBox.BorderBrush = UiKit.NeutralBorder;
                    _statusText.Foreground = UiKit.NeutralForeground;
                    break;
            }
        }

        private static string DashIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? "—" : value;
        }

        private static string FormatLocalTime(string utc)
        {
            if (string.IsNullOrEmpty(utc)) return "—";
            DateTime parsed;
            if (DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
            {
                return parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            }

            return utc;
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
