using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OcrCad.Core.Json;

namespace OcrCad.Core.Diagnostics
{
    /// <summary>User settings stored at %APPDATA%\OcrCad\settings.json. Missing keys fall back to defaults.</summary>
    public sealed class Settings
    {
        public string Engine { get; set; } = "rapidocr";
        public string Lang { get; set; } = "ch";
        public int TargetLongSidePx { get; set; } = 3000;
        public string Layer { get; set; } = "OCR_TEXT";
        public string TextStyle { get; set; } = "OCR_STYLE";
        public string TextStylePreset { get; set; } = "ttf-simsun";
        /// <summary>Text style for Latin-only (English/digits/symbols) recognized text.</summary>
        public string TextStyleEn { get; set; } = "OCR_STYLE_EN";
        public string TextStylePresetEn { get; set; } = "ttf-arial";
        public bool ShowPreview { get; set; } = true;
        public double ConfidenceThreshold { get; set; } = 0.35;
        public string WorkerPath { get; set; } = "";
        public string VerticalMode { get; set; } = "perChar";
        public bool TextCorrection { get; set; } = true;
        public double TextCorrectionThreshold { get; set; } = 0.7;
        public bool DebugText { get; set; } = false;
        public double PreviewOwnerHook { get; set; } = 1;
        public double FontInkHeightRatio { get; set; } = 0.85;
        /// <summary>Lower bound of the width factor correction; avoids over-compressing glyph width and spacing.</summary>
        public double MinWidthFactor { get; set; } = 0.75;
        public Dictionary<string, string> SymbolMap { get; set; } = new Dictionary<string, string>();

        public static string AppDataDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OcrCad");
            }
        }

        public static string DefaultSettingsPath { get { return Path.Combine(AppDataDir, "settings.json"); } }
        public static string DefaultLogDir { get { return Path.Combine(AppDataDir, "logs"); } }
        public static string DefaultSessionsDir { get { return Path.Combine(AppDataDir, "sessions"); } }

        public static Settings LoadOrDefault(string path = null)
        {
            Settings settings = new Settings();
            string file = path ?? DefaultSettingsPath;
            try
            {
                if (!File.Exists(file)) return settings;
                Dictionary<string, object> map = MiniJson.Parse(File.ReadAllText(file)) as Dictionary<string, object>;
                if (map == null) return settings;

                settings.Engine = map.GetString("engine", settings.Engine);
                settings.Lang = map.GetString("lang", settings.Lang);
                settings.TargetLongSidePx = map.GetInt("targetLongSidePx", settings.TargetLongSidePx);
                settings.Layer = map.GetString("layer", settings.Layer);
                settings.TextStyle = map.GetString("textStyle", settings.TextStyle);
                settings.TextStylePreset = map.GetString("textStylePreset", settings.TextStylePreset);
                settings.TextStyleEn = map.GetString("textStyleEn", settings.TextStyleEn);
                settings.TextStylePresetEn = map.GetString("textStylePresetEn", settings.TextStylePresetEn);
                if (string.IsNullOrEmpty(settings.TextStyleEn)) settings.TextStyleEn = "OCR_STYLE_EN";
                if (string.IsNullOrEmpty(settings.TextStylePresetEn)) settings.TextStylePresetEn = "ttf-arial";
                settings.ShowPreview = map.GetBool("showPreview", settings.ShowPreview);
                settings.ConfidenceThreshold = map.GetDouble("confidenceThreshold", settings.ConfidenceThreshold);
                settings.WorkerPath = map.GetString("workerPath", settings.WorkerPath);
                settings.VerticalMode = map.GetString("verticalMode", settings.VerticalMode);
                settings.TextCorrection = map.GetBool("textCorrection", settings.TextCorrection);
                settings.TextCorrectionThreshold = map.GetDouble("textCorrectionThreshold", settings.TextCorrectionThreshold);
                if (!(settings.TextCorrectionThreshold >= 0.0 && settings.TextCorrectionThreshold <= 1.0)) settings.TextCorrectionThreshold = 0.7;
                settings.DebugText = map.GetBool("debugText", settings.DebugText);
                settings.PreviewOwnerHook = map.GetDouble("previewOwnerHook", settings.PreviewOwnerHook);
                Dictionary<string, object> calibration = map.GetMap("fontCalibration");
                if (calibration != null) settings.FontInkHeightRatio = calibration.GetDouble("inkHeightRatio", settings.FontInkHeightRatio);
                if (!(settings.FontInkHeightRatio > 0.2 && settings.FontInkHeightRatio < 1.5)) settings.FontInkHeightRatio = 0.85;
                settings.MinWidthFactor = map.GetDouble("minWidthFactor", settings.MinWidthFactor);
                if (!(settings.MinWidthFactor >= 0.3 && settings.MinWidthFactor <= 1.0)) settings.MinWidthFactor = 0.75;
                Dictionary<string, object> symbols = map.GetMap("symbolMap");
                if (symbols != null)
                {
                    foreach (KeyValuePair<string, object> pair in symbols)
                    {
                        if (pair.Key != null && pair.Value != null) settings.SymbolMap[pair.Key] = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
                    }
                }
            }
            catch
            {
                // corrupt settings must not block the plugin; keep defaults
            }

            return settings;
        }

        /// <summary>Writes the current values as JSON (creating %APPDATA%\OcrCad if needed).</summary>
        public void Save(string path = null)
        {
            string file = string.IsNullOrEmpty(path) ? DefaultSettingsPath : path;
            string dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(file, MiniJson.Serialize(ToMap()));
        }

        /// <summary>Returns a deep copy so editors can work on a draft without touching live values.</summary>
        public Settings Clone()
        {
            var copy = new Settings();
            copy.Engine = Engine;
            copy.Lang = Lang;
            copy.TargetLongSidePx = TargetLongSidePx;
            copy.Layer = Layer;
            copy.TextStyle = TextStyle;
            copy.TextStylePreset = TextStylePreset;
            copy.TextStyleEn = TextStyleEn;
            copy.TextStylePresetEn = TextStylePresetEn;
            copy.ShowPreview = ShowPreview;
            copy.ConfidenceThreshold = ConfidenceThreshold;
            copy.WorkerPath = WorkerPath;
            copy.VerticalMode = VerticalMode;
            copy.TextCorrection = TextCorrection;
            copy.TextCorrectionThreshold = TextCorrectionThreshold;
            copy.DebugText = DebugText;
            copy.PreviewOwnerHook = PreviewOwnerHook;
            copy.FontInkHeightRatio = FontInkHeightRatio;
            copy.MinWidthFactor = MinWidthFactor;
            copy.SymbolMap = SymbolMap != null
                ? new Dictionary<string, string>(SymbolMap)
                : new Dictionary<string, string>();
            return copy;
        }

        public Dictionary<string, object> ToMap()
        {
            return new Dictionary<string, object>
            {
                { "engine", Engine },
                { "lang", Lang },
                { "targetLongSidePx", TargetLongSidePx },
                { "layer", Layer },
                { "textStyle", TextStyle },
                { "textStylePreset", TextStylePreset },
                { "textStyleEn", TextStyleEn ?? "" },
                { "textStylePresetEn", TextStylePresetEn ?? "" },
                { "showPreview", ShowPreview },
                { "confidenceThreshold", ConfidenceThreshold },
                { "workerPath", WorkerPath ?? "" },
                { "verticalMode", VerticalMode },
                { "textCorrection", TextCorrection },
                { "textCorrectionThreshold", TextCorrectionThreshold },
                { "debugText", DebugText },
                { "previewOwnerHook", PreviewOwnerHook },
                { "fontCalibration", new Dictionary<string, object> { { "inkHeightRatio", FontInkHeightRatio } } },
                { "minWidthFactor", MinWidthFactor },
                { "symbolMap", ToObjectMap(SymbolMap) }
            };
        }

        private static Dictionary<string, object> ToObjectMap(Dictionary<string, string> source)
        {
            var map = new Dictionary<string, object>();
            if (source == null) return map;
            foreach (KeyValuePair<string, string> pair in source) map[pair.Key] = pair.Value;
            return map;
        }
    }
}
