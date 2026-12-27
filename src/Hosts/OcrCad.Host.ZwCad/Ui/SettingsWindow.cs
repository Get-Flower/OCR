using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OcrCad.Core.Diagnostics;

namespace OcrCad.Host.ZwCad.Ui
{
    /// <summary>
    /// Modal settings dialog for the options a drafter actually changes. Advanced keys
    /// (engine, lang, workerPath, symbolMap, debug flags, calibration) are preserved untouched in settings.json.
    /// </summary>
    internal sealed class SettingsWindow : Window
    {
        private const string PresetTrueType = "ttf-simsun";
        private const string PresetShx = "shx-gb";
        private const string PresetArial = "ttf-arial";
        private const string PresetShxEn = "shx-simplex";
        private const int ResolutionMin = 1500;
        private const int ResolutionMax = 6000;
        private const double MinWidthFactorMin = 0.3;
        private const double MinWidthFactorMax = 1.0;

        private readonly Settings _original;
        private readonly long _ownerHwnd;

        private TextBox _layerBox;
        private TextBox _styleBox;
        private ComboBox _presetBox;
        private TextBox _styleEnBox;
        private ComboBox _presetEnBox;
        private ComboBox _resolutionBox;
        private CheckBox _previewBox;
        private CheckBox _correctionBox;
        private Slider _correctionSlider;
        private TextBlock _correctionValue;
        private Slider _confidenceSlider;
        private TextBlock _confidenceValue;
        private Slider _minWidthSlider;
        private TextBlock _minWidthValue;
        private TextBlock _errorText;

        public Settings Result { get; private set; }

        /// <summary>Shows the dialog modally. Returns the edited settings on save, or null when cancelled.</summary>
        public static Settings Edit(Settings current, long ownerHwnd)
        {
            var window = new SettingsWindow(current ?? new Settings(), ownerHwnd);
            return window.ShowDialog() == true ? window.Result : null;
        }

        private SettingsWindow(Settings current, long ownerHwnd)
        {
            _original = current;
            _ownerHwnd = ownerHwnd;

            Title = "OCR 设置";
            Width = 520;
            UiKit.ApplyDialogChrome(this);

            var root = new Grid { Margin = new Thickness(18, 14, 18, 14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new TextBlock
            {
                Text = "修改后点击「保存」，下一次「识别文字」立即生效。",
                Foreground = UiKit.HintBrush,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            var content = new StackPanel();
            content.Children.Add(BuildWriteGroup());
            content.Children.Add(BuildRecognizeGroup());
            content.Children.Add(BuildAdvancedGroup());
            Grid.SetRow(content, 1);
            root.Children.Add(content);

            FrameworkElement footer = BuildFooter();
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
            LoadFrom(_original);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            UiKit.AttachOwner(this, _ownerHwnd);
        }

        private GroupBox BuildWriteGroup()
        {
            Grid grid = MakeFormGrid(6);

            _layerBox = MakeTextBox();
            _styleBox = MakeTextBox();
            _presetBox = MakeCombo();
            AddChoice(_presetBox, "宋体（TrueType，推荐）", PresetTrueType);
            AddChoice(_presetBox, "国标 SHX（gbenor + gbcbig）", PresetShx);

            _styleEnBox = MakeTextBox();
            _presetEnBox = MakeCombo();
            AddChoice(_presetEnBox, "Arial（TrueType，推荐）", PresetArial);
            AddChoice(_presetEnBox, "Simplex（SHX）", PresetShxEn);

            AddFormRow(grid, 0, "写回图层", _layerBox);
            AddFormRow(grid, 1, "中文样式", _styleBox);
            AddFormRow(grid, 2, "中文字体", _presetBox);
            AddFormRow(grid, 3, "英文样式", _styleEnBox);
            AddFormRow(grid, 4, "英文字体", _presetEnBox);
            AddHintRow(grid, 5, "含中文的文字用中文样式，纯英文/数字/符号用英文样式；图层与样式不存在时自动创建。");

            return MakeGroup("写回", grid);
        }

        private GroupBox BuildRecognizeGroup()
        {
            Grid grid = MakeFormGrid(4);

            _resolutionBox = MakeCombo();
            AddChoice(_resolutionBox, "1500 像素（快速）", "1500");
            AddChoice(_resolutionBox, "2000 像素", "2000");
            AddChoice(_resolutionBox, "3000 像素（默认）", "3000");
            AddChoice(_resolutionBox, "4000 像素", "4000");
            AddChoice(_resolutionBox, "6000 像素（精细）", "6000");

            _previewBox = MakeCheckBox("识别后先预览，确认后再写入");
            _correctionBox = MakeCheckBox("自动纠正中文错别字（不改数字、字母大小写与符号）");

            AddFormRow(grid, 0, "识别分辨率", _resolutionBox);
            AddCheckRow(grid, 1, _previewBox);
            AddCheckRow(grid, 2, _correctionBox);
            AddHintRow(grid, 3, "分辨率越高越清晰、耗时越长；默认 3000 适合大多数图纸。");

            return MakeGroup("识别", grid);
        }

        private Expander BuildAdvancedGroup()
        {
            Grid grid = MakeFormGrid(6);

            _correctionSlider = MakeSlider();
            _correctionValue = MakeValueText();
            _correctionSlider.ValueChanged += delegate { _correctionValue.Text = FormatValue(_correctionSlider.Value); };
            AddFormRow(grid, 0, "纠错阈值", MakeSliderRow(_correctionSlider, _correctionValue));
            AddHintRow(grid, 1, "阈值越大越保守，默认 0.70。");

            _confidenceSlider = MakeSlider();
            _confidenceValue = MakeValueText();
            _confidenceSlider.ValueChanged += delegate { _confidenceValue.Text = FormatValue(_confidenceSlider.Value); };
            AddFormRow(grid, 2, "低置信标记", MakeSliderRow(_confidenceSlider, _confidenceValue));
            AddHintRow(grid, 3, "置信度低于此值的识别框会以橙框标为「需确认」，默认 0.35。");

            _minWidthSlider = MakeSlider(MinWidthFactorMin, MinWidthFactorMax);
            _minWidthValue = MakeValueText();
            _minWidthSlider.ValueChanged += delegate { _minWidthValue.Text = FormatValue(_minWidthSlider.Value); };
            AddFormRow(grid, 4, "最小宽度因子", MakeSliderRow(_minWidthSlider, _minWidthValue));
            AddHintRow(grid, 5, "字宽压缩下限，越大字宽与字间距越接近自然比例；默认 0.75，1.00 表示不压缩。");

            return new Expander
            {
                Header = "高级选项",
                IsExpanded = false,
                Content = grid,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = UiKit.TextBrush,
                FontSize = 12
            };
        }

        private FrameworkElement BuildFooter()
        {
            var panel = new StackPanel();

            TextBlock pathHint = UiKit.MakeHint("配置文件：" + Settings.DefaultSettingsPath);
            pathHint.Margin = new Thickness(0, 2, 0, 6);
            panel.Children.Add(pathHint);

            _errorText = new TextBlock
            {
                Foreground = UiKit.ErrorBrush,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 6)
            };
            panel.Children.Add(_errorText);

            var buttons = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button reset = UiKit.MakeButton("恢复默认值", 92);
            reset.Click += delegate { LoadFrom(new Settings()); };
            Grid.SetColumn(reset, 0);
            buttons.Children.Add(reset);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button save = UiKit.MakeButton("保存", 80);
            save.IsDefault = true;
            save.Margin = new Thickness(0, 0, 8, 0);
            save.Click += delegate { TrySave(); };
            right.Children.Add(save);

            Button cancel = UiKit.MakeButton("取消", 80);
            cancel.IsCancel = true;
            cancel.Click += delegate { DialogResult = false; };
            right.Children.Add(cancel);

            Grid.SetColumn(right, 2);
            buttons.Children.Add(right);
            panel.Children.Add(buttons);
            return panel;
        }

        private void LoadFrom(Settings settings)
        {
            _layerBox.Text = settings.Layer ?? "";
            _styleBox.Text = settings.TextStyle ?? "";

            EnsureChoice(_presetBox, settings.TextStylePreset);
            SelectChoice(_presetBox, settings.TextStylePreset);

            _styleEnBox.Text = settings.TextStyleEn ?? "";
            EnsureChoice(_presetEnBox, settings.TextStylePresetEn);
            SelectChoice(_presetEnBox, settings.TextStylePresetEn);

            int currentResolution = Math.Max(ResolutionMin, Math.Min(ResolutionMax, settings.TargetLongSidePx));
            string resolution = currentResolution.ToString(CultureInfo.InvariantCulture);
            if (FindChoice(_resolutionBox, resolution) < 0)
            {
                _resolutionBox.Items.Add(new ComboBoxItem { Content = resolution + " 像素（当前）", Tag = resolution });
            }
            SelectChoice(_resolutionBox, resolution);

            _previewBox.IsChecked = settings.ShowPreview;
            _correctionBox.IsChecked = settings.TextCorrection;

            _correctionSlider.Value = SnapThreshold(settings.TextCorrectionThreshold, 0.7);
            _confidenceSlider.Value = SnapThreshold(settings.ConfidenceThreshold, 0.35);
            _correctionValue.Text = FormatValue(_correctionSlider.Value);
            _confidenceValue.Text = FormatValue(_confidenceSlider.Value);
            _minWidthSlider.Value = SnapThreshold(settings.MinWidthFactor, 0.75, MinWidthFactorMin, MinWidthFactorMax);
            _minWidthValue.Text = FormatValue(_minWidthSlider.Value);

            _errorText.Visibility = Visibility.Collapsed;
        }

        private void TrySave()
        {
            string layer = (_layerBox.Text ?? "").Trim();
            if (layer.Length == 0)
            {
                ShowError("写回图层不能为空。");
                _layerBox.Focus();
                return;
            }

            string style = (_styleBox.Text ?? "").Trim();
            if (style.Length == 0)
            {
                ShowError("中文文字样式不能为空。");
                _styleBox.Focus();
                return;
            }

            string styleEn = (_styleEnBox.Text ?? "").Trim();
            if (styleEn.Length == 0)
            {
                ShowError("英文文字样式不能为空。");
                _styleEnBox.Focus();
                return;
            }

            int resolution;
            if (!int.TryParse(SelectedChoice(_resolutionBox), NumberStyles.Integer, CultureInfo.InvariantCulture, out resolution)
                || resolution < ResolutionMin || resolution > ResolutionMax)
            {
                resolution = Math.Max(ResolutionMin, Math.Min(ResolutionMax, _original.TargetLongSidePx));
            }

            Settings result = _original.Clone();
            result.Layer = layer;
            result.TextStyle = style;
            result.TextStylePreset = SelectedChoice(_presetBox);
            result.TextStyleEn = styleEn;
            result.TextStylePresetEn = SelectedChoice(_presetEnBox);
            result.TargetLongSidePx = resolution;
            result.ShowPreview = _previewBox.IsChecked == true;
            result.TextCorrection = _correctionBox.IsChecked == true;
            result.TextCorrectionThreshold = RoundThreshold(_correctionSlider.Value);
            result.ConfidenceThreshold = RoundThreshold(_confidenceSlider.Value);
            result.MinWidthFactor = RoundThreshold(_minWidthSlider.Value);

            Result = result;
            DialogResult = true;
        }

        private void ShowError(string message)
        {
            _errorText.Text = message;
            _errorText.Visibility = Visibility.Visible;
        }

        private static Grid MakeFormGrid(int rowCount)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < rowCount; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            return grid;
        }

        private static void AddFormRow(Grid grid, int row, string label, UIElement control)
        {
            var text = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = UiKit.TextBrush
            };
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            var element = control as FrameworkElement;
            if (element != null) element.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }

        private static void AddCheckRow(Grid grid, int row, CheckBox checkBox)
        {
            Grid.SetRow(checkBox, row);
            Grid.SetColumn(checkBox, 1);
            grid.Children.Add(checkBox);
        }

        private static void AddHintRow(Grid grid, int row, string text)
        {
            TextBlock hint = UiKit.MakeHint(text);
            Grid.SetRow(hint, row);
            Grid.SetColumn(hint, 1);
            grid.Children.Add(hint);
        }

        private static GroupBox MakeGroup(string title, UIElement content)
        {
            return new GroupBox
            {
                Header = title,
                Content = content,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(10, 6, 10, 4),
                Foreground = UiKit.TextBrush,
                Background = Brushes.White
            };
        }

        private static TextBox MakeTextBox()
        {
            return new TextBox
            {
                Height = 26,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 0, 4, 0)
            };
        }

        private static ComboBox MakeCombo()
        {
            return new ComboBox
            {
                Height = 26,
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        private static CheckBox MakeCheckBox(string text)
        {
            return new CheckBox
            {
                Content = text,
                Foreground = UiKit.TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 3)
            };
        }

        private static Slider MakeSlider(double minimum = 0.0, double maximum = 1.0)
        {
            return new Slider
            {
                Minimum = minimum,
                Maximum = maximum,
                TickFrequency = 0.05,
                SmallChange = 0.05,
                LargeChange = 0.1,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 4, 2)
            };
        }

        private static TextBlock MakeValueText()
        {
            return new TextBlock
            {
                Width = 34,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right,
                Foreground = UiKit.TextBrush
            };
        }

        private static DockPanel MakeSliderRow(Slider slider, TextBlock value)
        {
            var panel = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(value, Dock.Right);
            panel.Children.Add(value);
            panel.Children.Add(slider);
            return panel;
        }

        private static void AddChoice(ComboBox box, string label, string value)
        {
            box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }

        private static int FindChoice(ComboBox box, string value)
        {
            for (int i = 0; i < box.Items.Count; i++)
            {
                var item = box.Items[i] as ComboBoxItem;
                if (item == null) continue;
                string tag = Convert.ToString(item.Tag, CultureInfo.InvariantCulture);
                if (string.Equals(tag, value, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }

        private static void EnsureChoice(ComboBox box, string value)
        {
            if (string.IsNullOrEmpty(value) || FindChoice(box, value) >= 0) return;
            box.Items.Add(new ComboBoxItem { Content = value, Tag = value });
        }

        private static void SelectChoice(ComboBox box, string value)
        {
            int index = FindChoice(box, value);
            box.SelectedIndex = index >= 0 ? index : (box.Items.Count > 0 ? 0 : -1);
        }

        private static string SelectedChoice(ComboBox box)
        {
            var item = box.SelectedItem as ComboBoxItem;
            return item == null ? "" : Convert.ToString(item.Tag, CultureInfo.InvariantCulture);
        }

        private static double SnapThreshold(double value, double fallback, double minimum = 0.0, double maximum = 1.0)
        {
            if (double.IsNaN(value) || value < minimum || value > maximum) value = fallback;
            return RoundThreshold(value);
        }

        private static double RoundThreshold(double value)
        {
            return Math.Round(Math.Round(value / 0.05) * 0.05, 2);
        }

        private static string FormatValue(double value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }
}
