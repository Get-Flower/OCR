using System;
using System.Collections.Generic;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Json;
using OcrCad.Core.Layout;
using SceneModel = OcrCad.Core.Scene.Scene;

namespace OcrCad.Core.Sidecar
{
    /// <summary>Image block of a render_ocr response. Mapping: u = px * UnitsPerPixel, v = (PxH - py) * UnitsPerPixel.</summary>
    public sealed class RenderImageInfo
    {
        public int PxW { get; set; }
        public int PxH { get; set; }
        public double UnitsPerPixel { get; set; }
    }

    /// <summary>Diagnostics block of a render_ocr response.</summary>
    public sealed class RenderMetrics
    {
        public double GlyphMedianPx { get; set; }
        public int AxisRotation { get; set; }
        public int RerenderCount { get; set; }
        public bool LowDensity { get; set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>One OCR detection from render_ocr, in source-image pixel coordinates.</summary>
    public sealed class RenderOcrItem
    {
        public Pt2[] QuadPx { get; set; } = new Pt2[4];
        public string Text { get; set; } = "";
        public double Score { get; set; }
    }

    /// <summary>Parsed render_ocr outcome: header fields plus the PNG payload.</summary>
    /// <summary>One edited block returned by the preview window.</summary>
    public sealed class PreviewBlockEdit
    {
        public int Index { get; set; }
        public string Text { get; set; }
        public bool Include { get; set; } = true;
        public string Kind { get; set; }
    }

    public sealed class PreviewOutcome
    {
        public bool Ok { get; set; }
        public bool Accepted { get; set; }
        public string Error { get; set; }
        public string Message { get; set; }
        public Dictionary<string, object> Options { get; set; }
        public List<PreviewBlockEdit> Edits { get; } = new List<PreviewBlockEdit>();
    }

    public sealed class RenderOutcome
    {
        public bool Ok { get; set; }
        public string Error { get; set; }
        public string Message { get; set; }
        public RenderImageInfo Image { get; set; }
        public RenderMetrics Metrics { get; set; }
        public List<RenderOcrItem> Items { get; } = new List<RenderOcrItem>();
        public byte[] Png { get; set; }

        /// <summary>Maps pixel-space OCR quads to region-local UCS items using the returned image grid.</summary>
        public List<OcrItem> MapItemsToUcs()
        {
            var result = new List<OcrItem>();
            if (Image == null || Image.PxW <= 0 || Image.PxH <= 0 || !(Image.UnitsPerPixel > 0)) return result;
            for (int i = 0; i < Items.Count; i++)
            {
                RenderOcrItem item = Items[i];
                if (item == null || item.QuadPx == null || item.QuadPx.Length < 4) continue;
                OcrItem mapped = OcrItem.FromPixelQuad(item.QuadPx, item.Score, item.Text, Image.PxH, Image.UnitsPerPixel);
                result.Add(mapped);
            }

            return result;
        }
    }

    /// <summary>
    /// Builder/parser for the frozen sidecar JSON protocol (Section 7 of the design).
    /// Worker DTOs are duplicated there and kept aligned by contract tests.
    /// </summary>
    public static class WorkerProtocol
    {
        public const int RenderTimeoutMs = 30000;
        public const int PreviewTimeoutMs = 120000;
        public const string CommandRenderOcr = "render_ocr";
        public const string CommandPreview = "preview";
        public const string CommandPing = "ping";
        public const string CommandInfo = "info";
        public const string CommandShutdown = "shutdown";

        public static Dictionary<string, object> BuildRenderOcrRequest(
            RegionContext region,
            SceneModel scene,
            Settings settings)
        {
            if (region == null) throw new ArgumentNullException("region");

            Settings effective = settings ?? new Settings();
            var options = new Dictionary<string, object>
            {
                { "targetLongSidePx", effective.TargetLongSidePx },
                { "engine", effective.Engine },
                { "lang", effective.Lang },
                { "tiles", "auto" },
                { "deskew", true },
                { "textCorrection", effective.TextCorrection },
                { "textCorrectionThreshold", effective.TextCorrectionThreshold }
            };

            return new Dictionary<string, object>
            {
                { "cmd", CommandRenderOcr },
                {
                    "region", new Dictionary<string, object>
                    {
                        { "width", region.WidthUcs },
                        { "height", region.HeightUcs }
                    }
                },
                { "scene", (scene ?? new SceneModel()).ToJson() },
                { "options", options }
            };
        }

        public static RenderOutcome ParseRenderOcr(WorkerResponse response)
        {
            var outcome = new RenderOutcome();
            if (response == null)
            {
                outcome.Error = "no_response";
                outcome.Message = "识别进程无响应。";
                return outcome;
            }

            outcome.Ok = response.Ok;
            outcome.Error = response.Error;
            outcome.Message = response.Message;
            outcome.Png = response.Payload ?? Array.Empty<byte>();
            if (!response.Ok) return outcome;

            Dictionary<string, object> result = response.Result;
            Dictionary<string, object> image = result.GetMap("image");
            Dictionary<string, object> metrics = result.GetMap("metrics");
            if (image == null)
            {
                outcome.Ok = false;
                outcome.Error = "invalid_response";
                outcome.Message = "render_ocr 响应缺少 image 字段。";
                return outcome;
            }

            outcome.Image = new RenderImageInfo
            {
                PxW = image.GetInt("pxW"),
                PxH = image.GetInt("pxH"),
                UnitsPerPixel = image.GetDouble("unitsPerPixel")
            };

            var parsedMetrics = new RenderMetrics();
            if (metrics != null)
            {
                parsedMetrics.GlyphMedianPx = metrics.GetDouble("glyphMedianPx");
                parsedMetrics.AxisRotation = metrics.GetInt("axisRotation");
                parsedMetrics.RerenderCount = metrics.GetInt("rerenderCount");
                parsedMetrics.LowDensity = metrics.GetBool("lowDensity");
                List<object> warnings = metrics.GetArray("warnings");
                if (warnings != null)
                {
                    for (int i = 0; i < warnings.Count; i++)
                    {
                        if (warnings[i] != null) parsedMetrics.Warnings.Add(Convert.ToString(warnings[i]));
                    }
                }
            }

            outcome.Metrics = parsedMetrics;
            ParseItems(result.GetArray("items"), outcome.Items);
            return outcome;
        }

        private static void ParseItems(List<object> array, List<RenderOcrItem> target)
        {
            if (array == null) return;
            for (int i = 0; i < array.Count; i++)
            {
                var map = array[i] as Dictionary<string, object>;
                if (map == null) continue;
                List<object> quad = map.GetArray("quad");
                if (quad == null || quad.Count < 4) continue;
                var item = new RenderOcrItem
                {
                    Text = map.GetString("text", ""),
                    Score = map.GetDouble("score")
                };
                for (int q = 0; q < 4; q++)
                {
                    var point = quad[q] as List<object>;
                    if (point == null || point.Count < 2) return;
                    item.QuadPx[q] = new Pt2(ToDouble(point[0]), ToDouble(point[1]));
                }

                target.Add(item);
            }
        }

        public static Dictionary<string, object> BuildPreviewRequest(
            IList<OcrCad.Core.Layout.TextBlock> blocks,
            Settings settings,
            long ownerHwnd,
            RenderImageInfo image = null,
            IList<RenderOcrItem> detections = null)
        {
            var blockList = new List<object>();
            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    OcrCad.Core.Layout.TextBlock block = blocks[i];
                    if (block == null) continue;
                    Rect2 bounds = block.BoundsUcs != null ? block.BoundsUcs.Aabb() : new Rect2(0, 0, 0, 0);
                    blockList.Add(new Dictionary<string, object>
                    {
                        { "index", i },
                        { "text", block.Text ?? "" },
                        { "score", block.Score },
                        { "kind", block.Kind.ToString() },
                        { "role", block.Role.ToString() },
                        { "needsConfirm", block.NeedsConfirm },
                        { "include", !block.Excluded },
                        { "bounds", new List<object> { bounds.MinX, bounds.MinY, bounds.MaxX, bounds.MaxY } }
                    });
                }
            }

            var detectionList = new List<object>();
            if (detections != null)
            {
                for (int i = 0; i < detections.Count; i++)
                {
                    RenderOcrItem item = detections[i];
                    if (item == null || item.QuadPx == null || item.QuadPx.Length < 4) continue;
                    var quad = new List<object>(4);
                    for (int p = 0; p < 4; p++) quad.Add(new List<object> { item.QuadPx[p].X, item.QuadPx[p].Y });
                    detectionList.Add(new Dictionary<string, object>
                    {
                        { "quad", quad },
                        { "text", item.Text ?? "" },
                        { "score", item.Score }
                    });
                }
            }

            var request = new Dictionary<string, object>
            {
                { "cmd", CommandPreview },
                { "blocks", blockList },
                { "detections", detectionList },
                { "ownerHwnd", ownerHwnd },
                {
                    "options", new Dictionary<string, object>
                    {
                        { "title", "OCR 预览 - OcrCad" },
                        { "showPreview", settings != null ? settings.ShowPreview : true },
                        { "deskew", true },
                        { "verticalMode", settings != null ? settings.VerticalMode : "perChar" },
                        { "previewOwnerHook", settings != null ? settings.PreviewOwnerHook : 1.0 }
                    }
                }
            };

            if (image != null)
            {
                request["image"] = new Dictionary<string, object>
                {
                    { "pxW", image.PxW },
                    { "pxH", image.PxH },
                    { "unitsPerPixel", image.UnitsPerPixel }
                };
            }

            return request;
        }

        public static PreviewOutcome ParsePreview(WorkerResponse response)
        {
            var outcome = new PreviewOutcome();
            if (response == null)
            {
                outcome.Error = "no_response";
                outcome.Message = "识别进程无响应。";
                return outcome;
            }

            outcome.Ok = response.Ok;
            outcome.Error = response.Error;
            outcome.Message = response.Message;
            if (!response.Ok) return outcome;

            Dictionary<string, object> result = response.Result ?? new Dictionary<string, object>();
            outcome.Accepted = result.GetBool("accepted");
            outcome.Options = result.GetMap("options") ?? new Dictionary<string, object>();
            List<object> blocks = result.GetArray("blocks");
            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    var map = blocks[i] as Dictionary<string, object>;
                    if (map == null) continue;
                    var edit = new PreviewBlockEdit
                    {
                        Index = map.GetInt("index", -1),
                        Text = map.GetString("text", ""),
                        Include = map.GetBool("include", true),
                        Kind = map.GetString("kind", "")
                    };
                    if (edit.Index >= 0) outcome.Edits.Add(edit);
                }
            }

            return outcome;
        }

        private static double ToDouble(object value)
        {
            if (value is double d) return d;
            try { return Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture); }
            catch { return 0; }
        }
    }
}
