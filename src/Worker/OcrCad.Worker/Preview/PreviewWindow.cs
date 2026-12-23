using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace OcrCad.Worker.Preview
{
    /// <summary>
    /// Code-only WPF preview: zoomable/pannable bitmap with status frames and red recognized text drawn in place.
    /// Each block's text sits at its OCR position with a box-sized font; click to select, double-click to edit,
    /// right-click for write-back and vertical-kind options. Owned by the CAD window via Win32.
    /// </summary>
    public sealed class PreviewWindow : Window
    {
        private readonly List<PreviewBlock> _blocks = new List<PreviewBlock>();
        private readonly List<bool> _kindSwitchable = new List<bool>();
        private readonly List<PreviewDetection> _detections = new List<PreviewDetection>();
        private readonly Canvas _overlay;
        private readonly Image _image;
        private readonly Grid _stage;
        private readonly ScrollViewer _scroll;
        private readonly TextBlock _zoomLabel;
        private readonly double _pxW;
        private readonly double _pxH;
        private readonly double _upp;
        private readonly bool _autoMode;
        private readonly bool _autoAccept;
        private bool _confirmed;
        private double _zoom = 1.0;
        private int _fitMode = 1; // 0 = free, 1 = fit height, 2 = fit window
        private int _selectedIndex = -1;
        private int _editingIndex = -1;
        private TextBox _editBox;
        private bool _rebuilding;
        private bool _endingEdit;
        private bool _dragging;
        private Point _dragStart;
        private double _dragH0;
        private double _dragV0;

        public PreviewResult Result { get; private set; }

        public PreviewWindow(byte[] png, PreviewRequestData data, bool autoMode, int autoCloseMs, bool autoAccept)
        {
            _autoMode = autoMode;
            _autoAccept = autoAccept;
            ImageSource decoded = DecodeImage(png);
            _pxW = data.PxW > 0 ? data.PxW : PixelWidth(decoded);
            _pxH = data.PxH > 0 ? data.PxH : PixelHeight(decoded);
            _upp = data.UnitsPerPixel;
            if (data.Detections != null) _detections.AddRange(data.Detections);
            if (data.Blocks != null)
            {
                for (int i = 0; i < data.Blocks.Count; i++)
                {
                    PreviewBlock block = data.Blocks[i] ?? new PreviewBlock();
                    _blocks.Add(block);
                    _kindSwitchable.Add(block.Kind == "UprightColumn");
                }
            }

            OwnerHwnd = data.OwnerHwnd;
            OwnerHookEnabled = data.PreviewOwnerHook > 0.5;

            Title = data.Title;
            Width = 1040;
            Height = 720;
            MinWidth = 720;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });

            var imageArea = new Grid { Background = Brushes.White, Margin = new Thickness(6) };
            imageArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            imageArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var bar = new DockPanel { LastChildFill = false };
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tools.Children.Add(MakeToolButton("适应高度", delegate { _fitMode = 1; ApplyFit(); }));
            tools.Children.Add(MakeToolButton("适应窗口", delegate { _fitMode = 2; ApplyFit(); }));
            tools.Children.Add(MakeToolButton("1:1", delegate { SetZoom(1.0); }));
            tools.Children.Add(MakeToolButton("放大", delegate { SetZoom(_zoom * 1.25); }));
            tools.Children.Add(MakeToolButton("缩小", delegate { SetZoom(_zoom / 1.25); }));
            _zoomLabel = new TextBlock
            {
                Text = "100%",
                FontSize = 11,
                Foreground = Brushes.DimGray,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            tools.Children.Add(_zoomLabel);
            DockPanel.SetDock(tools, Dock.Left);
            bar.Children.Add(tools);

            var legend = new TextBlock
            {
                Text = "红字: 识别文字   绿框: 已采纳   橙框: 需确认   灰框: 不写回",
                FontSize = 11,
                Foreground = Brushes.DimGray,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(legend, Dock.Right);
            bar.Children.Add(legend);
            Grid.SetRow(bar, 0);
            imageArea.Children.Add(bar);

            _stage = new Grid
            {
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                ClipToBounds = true
            };
            _image = new Image { Stretch = Stretch.Fill, Source = decoded };
            _overlay = new Canvas { IsHitTestVisible = true };
            _stage.Children.Add(_image);
            _stage.Children.Add(_overlay);
            _stage.MouseLeftButtonDown += OnStageMouseDown;
            _stage.MouseMove += OnStageMouseMove;
            _stage.MouseLeftButtonUp += OnStageMouseUp;
            _stage.LostMouseCapture += delegate { _dragging = false; };

            _scroll = new ScrollViewer
            {
                Content = _stage,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                CanContentScroll = false,
                Background = Brushes.White
            };
            _scroll.SizeChanged += delegate
            {
                if (_fitMode != 0) ApplyFit();
            };
            _scroll.PreviewMouseWheel += OnWheel;
            Grid.SetRow(_scroll, 1);
            imageArea.Children.Add(_scroll);

            Grid.SetRow(imageArea, 0);
            root.Children.Add(imageArea);

            var footer = new Grid { Margin = new Thickness(6) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var panHint = new TextBlock
            {
                Text = "单击选中 · 双击编辑 · 右键选项 · 滚轮缩放/拖动平移",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.DimGray,
                FontSize = 11
            };
            Grid.SetColumn(panHint, 0);
            footer.Children.Add(panHint);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var hint = new TextBlock
            {
                Text = "ExactFit 将已采纳文本块的联合外接框对齐到框选矩形；源图形保持不变。",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0),
                Foreground = Brushes.DimGray
            };
            var cancel = new Button { Content = "取消", Width = 90, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += delegate { Accepted = false; Close(); };
            var confirm = new Button { Content = "确认并写入", Width = 130, Height = 28 };
            confirm.Click += delegate { Accepted = true; Close(); };
            actions.Children.Add(hint);
            actions.Children.Add(cancel);
            actions.Children.Add(confirm);
            Grid.SetColumn(actions, 1);
            footer.Children.Add(actions);
            Grid.SetRow(footer, 1);
            root.Children.Add(footer);

            Content = root;

            LayoutStage();
            SourceInitialized += OnSourceInitialized;
            Loaded += delegate
            {
                if (_fitMode != 0) ApplyFit();
                RedrawOverlay();
                if (_autoMode && autoCloseMs >= 0)
                {
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(20, autoCloseMs)) };
                    timer.Tick += delegate
                    {
                        timer.Stop();
                        Accepted = _autoAccept;
                        if (_autoAccept) SyncBlocksToResult();
                        Close();
                    };
                    timer.Start();
                }
            };
            Closing += delegate
            {
                if (Accepted) SyncBlocksToResult();
            };
        }

        public bool Accepted
        {
            get { return _confirmed; }
            set
            {
                _confirmed = value;
                if (value) SyncBlocksToResult();
            }
        }

        private static Button MakeToolButton(string text, Action click)
        {
            var button = new Button
            {
                Content = text,
                Height = 24,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 4, 0),
                FontSize = 11
            };
            button.Click += delegate { click(); };
            return button;
        }

        private void SetZoom(double zoom)
        {
            if (_editingIndex >= 0) CommitEdit();
            _fitMode = 0;
            _zoom = Math.Max(0.05, Math.Min(8.0, zoom));
            LayoutStage();
        }

        private void ApplyFit()
        {
            if (_pxW <= 0 || _pxH <= 0) return;
            if (_editingIndex >= 0) CommitEdit();
            double viewW = _scroll.ActualWidth;
            double viewH = _scroll.ActualHeight;
            if (viewW <= 10 || viewH <= 10) return;
            double usableW = Math.Max(1, viewW - SystemParameters.VerticalScrollBarWidth);
            double usableH = Math.Max(1, viewH - SystemParameters.HorizontalScrollBarHeight);
            double fitHeight = usableH / _pxH;
            double fitWindow = Math.Min(fitHeight, usableW / _pxW);
            double zoom = _fitMode == 2 ? fitWindow : fitHeight;
            _zoom = Math.Max(0.05, Math.Min(8.0, zoom));
            LayoutStage();
        }

        private void LayoutStage()
        {
            double width = Math.Max(1, _pxW * _zoom);
            double height = Math.Max(1, _pxH * _zoom);
            _stage.Width = width;
            _stage.Height = height;
            _image.Width = width;
            _image.Height = height;
            _overlay.Width = width;
            _overlay.Height = height;
            _stage.HorizontalAlignment = _scroll.ActualWidth > width ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            _stage.VerticalAlignment = _scroll.ActualHeight > height ? VerticalAlignment.Center : VerticalAlignment.Top;
            _zoomLabel.Text = Math.Round(_zoom * 100) + "%";
            RedrawOverlay();
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (_pxW <= 0 || _pxH <= 0) return;
            if (_editingIndex >= 0) CommitEdit();
            Point cursorInStage = e.GetPosition(_stage);
            double imageX = cursorInStage.X / _zoom;
            double imageY = cursorInStage.Y / _zoom;
            double factor = e.Delta > 0 ? 1.25 : 0.8;
            _fitMode = 0;
            _zoom = Math.Max(0.05, Math.Min(8.0, _zoom * factor));
            LayoutStage();

            Point cursorInScroll = e.GetPosition(_scroll);
            double targetH = imageX * _zoom - cursorInScroll.X;
            double targetV = imageY * _zoom - cursorInScroll.Y;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _scroll.ScrollToHorizontalOffset(targetH);
                _scroll.ScrollToVerticalOffset(targetV);
            }), DispatcherPriority.Loaded);
            e.Handled = true;
        }

        private void OnStageMouseDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _dragStart = e.GetPosition(_scroll);
            _dragH0 = _scroll.HorizontalOffset;
            _dragV0 = _scroll.VerticalOffset;
            _stage.CaptureMouse();
            e.Handled = true;
        }

        private void OnStageMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Point current = e.GetPosition(_scroll);
            _scroll.ScrollToHorizontalOffset(_dragH0 - (current.X - _dragStart.X));
            _scroll.ScrollToVerticalOffset(_dragV0 - (current.Y - _dragStart.Y));
        }

        private void OnStageMouseUp(object sender, MouseButtonEventArgs e)
        {
            _dragging = false;
            _stage.ReleaseMouseCapture();
        }

        private static double PixelWidth(ImageSource source)
        {
            var bitmap = source as BitmapSource;
            return bitmap != null ? bitmap.PixelWidth : 0;
        }

        private static double PixelHeight(ImageSource source)
        {
            var bitmap = source as BitmapSource;
            return bitmap != null ? bitmap.PixelHeight : 0;
        }

        private void SyncBlocksToResult()
        {
            if (_editingIndex >= 0 && _editBox != null && _editingIndex < _blocks.Count)
            {
                _blocks[_editingIndex].Text = _editBox.Text ?? "";
            }

            Result = new PreviewResult { Accepted = Accepted, AutoClosed = _autoMode };
            for (int i = 0; i < _blocks.Count; i++) Result.Blocks.Add(_blocks[i]);
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            if (OwnerHwnd == 0) return;
            if (!OwnerHookEnabled)
            {
                // previewOwnerHook=0: detach from the CAD main window (useful when debugging the window).
                return;
            }

            try
            {
                var helper = new WindowInteropHelper(this);
                helper.Owner = new IntPtr(OwnerHwnd);
                if (helper.Owner == new IntPtr(OwnerHwnd)) return;
            }
            catch
            {
                // fall through to topmost fallback
            }

            Topmost = true;
        }

        private long OwnerHwnd { get; set; }
        private bool OwnerHookEnabled { get; set; }

        private static ImageSource DecodeImage(byte[] png)
        {
            if (png == null || png.Length == 0) return null;
            try
            {
                using (var stream = new MemoryStream(png))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch
            {
                return null;
            }
        }

        private void SelectBlock(int index)
        {
            if (index < 0 || index >= _blocks.Count) return;
            if (_editingIndex >= 0 && _editingIndex != index) CommitEdit();
            _selectedIndex = index;
            RedrawOverlay();
        }

        private void BeginEdit(int index)
        {
            if (index < 0 || index >= _blocks.Count) return;
            if (_editingIndex >= 0 && _editingIndex != index) CommitEdit();
            _selectedIndex = index;
            _editingIndex = index;
            RedrawOverlay();
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_editBox != null && _editingIndex == index)
                {
                    _editBox.Focus();
                    _editBox.SelectAll();
                }
            }), DispatcherPriority.Input);
        }

        private void CommitEdit()
        {
            if (_editingIndex < 0 || _editBox == null || _endingEdit) return;
            _endingEdit = true;
            int index = _editingIndex;
            string text = _editBox.Text ?? "";
            _editingIndex = -1;
            _editBox = null;
            _endingEdit = false;
            if (index >= 0 && index < _blocks.Count) _blocks[index].Text = text;
            RedrawOverlay();
        }

        private void CancelEdit()
        {
            if (_editingIndex < 0) return;
            _endingEdit = true;
            _editingIndex = -1;
            _editBox = null;
            _endingEdit = false;
            RedrawOverlay();
        }

        private void OnEditorKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitEdit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelEdit();
                e.Handled = true;
            }
        }

        private void OnEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_endingEdit || _rebuilding) return;
            CommitEdit();
        }

        private static double LabelFontSize(double boxHeightPx)
        {
            double size = boxHeightPx * 0.68;
            if (size < 7.0) size = 7.0;
            if (size > 16.0) size = 16.0;
            return size;
        }

        private string BuildBlockToolTip(int index, PreviewBlock block)
        {
            string tip = (index + 1) + " | " + RoleLabel(block.Role) + " | " + KindLabel(block.Kind)
                + " | " + block.Score.ToString("F2");
            if (block.NeedsConfirm) tip += " | 需确认";
            if (!block.Include) tip += " | 不写回";
            return tip + "\n双击编辑文字 · 右键切换写回/类型";
        }

        private ContextMenu BuildBlockMenu(int index)
        {
            PreviewBlock block = _blocks[index];
            var menu = new ContextMenu();

            var edit = new MenuItem { Header = "编辑文字" };
            edit.Click += delegate { BeginEdit(index); };
            menu.Items.Add(edit);

            var include = new MenuItem { Header = "写回此文字", IsCheckable = true, IsChecked = block.Include };
            include.Click += delegate
            {
                block.Include = include.IsChecked;
                RedrawOverlay();
            };
            menu.Items.Add(include);

            if (index < _kindSwitchable.Count && _kindSwitchable[index])
            {
                menu.Items.Add(new Separator());
                var row = new MenuItem { Header = "横排 (Row)", IsCheckable = true, IsChecked = block.Kind != "UprightColumn" };
                row.Click += delegate
                {
                    block.Kind = "Row";
                    RedrawOverlay();
                };
                menu.Items.Add(row);

                var column = new MenuItem { Header = "竖排 (UprightColumn)", IsCheckable = true, IsChecked = block.Kind == "UprightColumn" };
                column.Click += delegate
                {
                    block.Kind = "UprightColumn";
                    RedrawOverlay();
                };
                menu.Items.Add(column);
            }

            return menu;
        }

        private void RedrawOverlay()
        {
            _rebuilding = true;
            try
            {
                _overlay.Children.Clear();
                _editBox = null;
                if (_pxW <= 0 || _pxH <= 0 || _upp <= 0 || _zoom <= 0) return;

                // Raw OCR detections not covered by any writable block still get a range box on the image.
                for (int d = 0; d < _detections.Count; d++)
                {
                    PreviewDetection detection = _detections[d];
                    if (detection == null || detection.QuadXy == null || detection.QuadXy.Length < 8) continue;
                    double dMinX = double.MaxValue, dMaxX = double.MinValue, dMinY = double.MaxValue, dMaxY = double.MinValue;
                    for (int p = 0; p < 4; p++)
                    {
                        double px = detection.QuadXy[p * 2];
                        double py = detection.QuadXy[p * 2 + 1];
                        if (px < dMinX) dMinX = px;
                        if (px > dMaxX) dMaxX = px;
                        if (py < dMinY) dMinY = py;
                        if (py > dMaxY) dMaxY = py;
                    }
                    if (IsCoveredByBlock((dMinX + dMaxX) * 0.5, (dMinY + dMaxY) * 0.5)) continue;

                    double dLeft = dMinX * _zoom;
                    double dTop = dMinY * _zoom;
                    double dW = Math.Max(2, (dMaxX - dMinX) * _zoom);
                    double dH = Math.Max(2, (dMaxY - dMinY) * _zoom);
                    var detRect = new Rectangle
                    {
                        Width = dW,
                        Height = dH,
                        Stroke = new SolidColorBrush(Colors.DeepSkyBlue),
                        StrokeThickness = 1.4,
                        StrokeDashArray = new DoubleCollection { 3, 2 },
                        Fill = new SolidColorBrush(Color.FromArgb(18, 0, 191, 255))
                    };
                    Canvas.SetLeft(detRect, dLeft);
                    Canvas.SetTop(detRect, dTop);
                    _overlay.Children.Add(detRect);

                    var detTag = new Border
                    {
                        Background = new SolidColorBrush(Colors.DeepSkyBlue),
                        CornerRadius = new CornerRadius(2),
                        Padding = new Thickness(4, 0, 4, 1),
                        Child = new TextBlock
                        {
                            Text = "未写回",
                            Foreground = Brushes.White,
                            FontSize = 9
                        }
                    };
                    Canvas.SetLeft(detTag, Math.Max(0, dLeft));
                    Canvas.SetTop(detTag, Math.Max(0, dTop - 16));
                    _overlay.Children.Add(detTag);
                }

                for (int i = 0; i < _blocks.Count; i++)
                {
                    PreviewBlock block = _blocks[i];
                    double x0 = block.MinU / _upp * _zoom;
                    double x1 = block.MaxU / _upp * _zoom;
                    double y0 = (_pxH - block.MaxV / _upp) * _zoom;
                    double y1 = (_pxH - block.MinV / _upp) * _zoom;
                    double left = Math.Min(x0, x1);
                    double top = Math.Min(y0, y1);
                    double w = Math.Max(2, Math.Abs(x1 - x0));
                    double h = Math.Max(2, Math.Abs(y1 - y0));
                    bool selected = i == _selectedIndex;
                    bool included = block.Include;

                    Color statusColor = block.NeedsConfirm ? Colors.DarkOrange : Colors.SeaGreen;
                    if (!included) statusColor = Colors.Gray;
                    Color frameColor = selected ? Colors.DodgerBlue : statusColor;

                    var rect = new Rectangle
                    {
                        Width = w,
                        Height = h,
                        Stroke = new SolidColorBrush(frameColor),
                        StrokeThickness = selected ? 2.4 : 1.4,
                        StrokeDashArray = block.NeedsConfirm && !selected ? new DoubleCollection { 4, 2 } : null,
                        Fill = new SolidColorBrush(Color.FromArgb((byte)(selected ? 32 : 14), frameColor.R, frameColor.G, frameColor.B))
                    };
                    Canvas.SetLeft(rect, left);
                    Canvas.SetTop(rect, top);
                    Panel.SetZIndex(rect, selected ? 5000 + i : i);
                    int rectIndex = i;
                    rect.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount >= 2) BeginEdit(rectIndex);
                        else SelectBlock(rectIndex);
                        e.Handled = true;
                    };
                    _overlay.Children.Add(rect);

                    double fontSize = LabelFontSize(h);
                    if (i == _editingIndex)
                    {
                        var editor = new TextBox
                        {
                            Text = block.Text ?? "",
                            FontSize = fontSize,
                            Foreground = Brushes.Red,
                            Background = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
                            BorderBrush = Brushes.Red,
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(0),
                            MinWidth = Math.Max(80, w + 8),
                            MaxWidth = Math.Max(160, _stage.Width - Math.Max(0, left))
                        };
                        editor.KeyDown += OnEditorKeyDown;
                        editor.LostKeyboardFocus += OnEditorLostFocus;
                        _editBox = editor;
                        Canvas.SetLeft(editor, Math.Max(0, left));
                        Canvas.SetTop(editor, Math.Max(0, top - 1));
                        Panel.SetZIndex(editor, 20000);
                        _overlay.Children.Add(editor);
                        continue;
                    }

                    string display = string.IsNullOrEmpty(block.Text) ? "（空）" : block.Text;
                    var labelText = new TextBlock
                    {
                        Text = display,
                        Foreground = Brushes.Red,
                        FontSize = fontSize,
                        FontWeight = FontWeights.Normal,
                        TextWrapping = TextWrapping.NoWrap,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(40, _stage.Width - Math.Max(0, left) - 2),
                        IsHitTestVisible = false
                    };
                    var label = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
                        BorderBrush = selected ? new SolidColorBrush(Colors.DodgerBlue) : Brushes.Transparent,
                        BorderThickness = new Thickness(selected ? 1.2 : 0),
                        CornerRadius = new CornerRadius(2),
                        Padding = new Thickness(1, 0, 2, 0),
                        Child = labelText,
                        Opacity = included ? 1.0 : 0.6,
                        Cursor = Cursors.Hand,
                        ToolTip = BuildBlockToolTip(i, block),
                        ContextMenu = BuildBlockMenu(i)
                    };
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double labelH = label.DesiredSize.Height;
                    double labelLeft = Math.Max(0, left);
                    double labelTop = top + Math.Max(0, (h - labelH) * 0.5);
                    Canvas.SetLeft(label, labelLeft);
                    Canvas.SetTop(label, labelTop);
                    Panel.SetZIndex(label, selected ? 10000 + i : 100 + i);
                    int labelIndex = i;
                    label.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount >= 2) BeginEdit(labelIndex);
                        else SelectBlock(labelIndex);
                        e.Handled = true;
                    };
                    _overlay.Children.Add(label);
                }
            }
            finally
            {
                _rebuilding = false;
            }
        }

        private bool IsCoveredByBlock(double px, double py)
        {
            for (int i = 0; i < _blocks.Count; i++)
            {
                PreviewBlock block = _blocks[i];
                double x0 = block.MinU / _upp;
                double x1 = block.MaxU / _upp;
                double y0 = _pxH - block.MaxV / _upp;
                double y1 = _pxH - block.MinV / _upp;
                if (px >= Math.Min(x0, x1) - 2 && px <= Math.Max(x0, x1) + 2
                    && py >= Math.Min(y0, y1) - 2 && py <= Math.Max(y0, y1) + 2)
                {
                    return true;
                }
            }

            return false;
        }

        private static string RoleLabel(string role)
        {
            if (role == "Dimension") return "尺寸标注";
            if (role == "LeaderNote") return "引线注释";
            if (role == "General") return "普通文字";
            return role ?? "";
        }

        private static string KindLabel(string kind)
        {
            if (kind == "Row") return "横排";
            if (kind == "RotatedLine") return "旋转行";
            if (kind == "UprightColumn") return "竖排";
            return kind ?? "";
        }
    }
}
