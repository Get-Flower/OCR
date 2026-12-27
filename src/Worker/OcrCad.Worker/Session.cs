using System;
using System.Collections.Generic;
using System.Text.Json;
using OcrCad.Worker.Correction;
using OcrCad.Worker.Imaging;
using OcrCad.Worker.Ocr;
using OcrCad.Worker.Preview;
using OcrCad.Worker.Render;
using SkiaSharp;

namespace OcrCad.Worker
{
    /// <summary>Request handlers of the sidecar session (render_ocr and preview).</summary>
    public static class Session
    {
        private static readonly OcrService SharedOcr = new OcrService();

        public static Dictionary<string, object> HandleRenderOcr(JsonElement root, out byte[] png)
        {
            RenderRequestData request = ParseRenderRequest(root);
            WorkerCancellation.Reset();
            if (WorkerCancellation.IsCancelled) throw new OperationCanceledException("cancelled");
            var warnings = new List<string>();
            var boxes = new List<OcrDetectedBox>();
            int axisRotation = 0;
            double deskewDeg = 0;
            int tiles = 1;
            string engine = "none";

            if (TilePlanner.NeedsTiling(request.WidthUcs, request.HeightUcs))
            {
                var tiled = TryTiled(request, warnings);
                if (tiled != null)
                {
                    using (tiled)
                    {
                        png = tiled.Png;
                        tiles = tiled.TileCount;
                        axisRotation = tiled.AxisRotation;
                        deskewDeg = tiled.DeskewDeg;
                        engine = tiled.Engine;
                        boxes.AddRange(tiled.Boxes);
                        ApplyTextCorrection(boxes, request.Options, warnings);
                        var tileWarnings = new List<object>();
                        for (int i = 0; i < warnings.Count; i++) tileWarnings.Add(warnings[i]);
                        return BuildRenderResult(tiled.PxW, tiled.PxH, tiled.UnitsPerPixel, tiled.GlyphMedianPx, 0, false, tiles, axisRotation, deskewDeg, engine, boxes, tileWarnings);
                    }
                }

                warnings.Add("已跳过分块: 合成图将超过 2400 万像素");
            }

            using (RenderedFrame frame = SkiaSceneRenderer.Render(request))
            {
                if (WorkerCancellation.IsCancelled) throw new OperationCanceledException("cancelled");
                png = frame.EncodePng();
                if (ShouldRunOcr(request.Options))
                {
                    try
                    {
                        int rot;
                        double deskew;
                        RecognizeBitmap(frame.Bitmap, frame.GlyphMedianPx, request.Options, 0, 0,
                            boxes, warnings, out rot, out deskew, out engine);
                        axisRotation = rot;
                        deskewDeg = deskew;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add("识别失败: " + ex.Message);
                    }
                }

                ApplyTextCorrection(boxes, request.Options, warnings);
                var warningList = new List<object>();
                for (int i = 0; i < frame.Warnings.Count; i++) warningList.Add(frame.Warnings[i]);
                for (int i = 0; i < warnings.Count; i++) warningList.Add(warnings[i]);

                return BuildRenderResult(frame.Layout.Width, frame.Layout.Height, frame.Layout.UnitsPerPixel,
                    frame.GlyphMedianPx, frame.RerenderCount, frame.LowDensity, tiles, axisRotation, deskewDeg, engine, boxes, warningList);
            }
        }

        private static void ApplyTextCorrection(List<OcrDetectedBox> boxes, RenderOptions options, List<string> warnings)
        {
            if (options == null || !options.TextCorrection || boxes.Count == 0) return;
            try
            {
                TextCorrectionSummary summary = TextCorrectionService.CorrectBoxes(boxes, options.TextCorrectionThreshold);
                if (summary.EditedCharacters > 0)
                {
                    warnings.Add("文字纠错: 已纠正 " + summary.CorrectedBlocks + " 条 / " + summary.EditedCharacters + " 字");
                }
            }
            catch (Exception ex)
            {
                warnings.Add("文字纠错不可用: " + ex.Message);
            }
        }

        private static bool ShouldRunOcr(RenderOptions options)
        {
            if (options == null) return false;
            if (string.IsNullOrEmpty(options.Engine)) return false;
            return !string.Equals(options.Engine, "none", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(options.Engine, "render", StringComparison.OrdinalIgnoreCase);
        }

        private static Dictionary<string, object> BuildRenderResult(
            int pxW, int pxH, double unitsPerPixel, double glyphMedian, int rerenderCount, bool lowDensity,
            int tiles, int axisRotation, double deskewDeg, string engine,
            List<OcrDetectedBox> boxes, List<object> warnings)
        {
            var items = new List<object>();
            for (int i = 0; i < boxes.Count; i++)
            {
                OcrDetectedBox box = boxes[i];
                var quad = new List<object>(4);
                for (int p = 0; p < 4; p++)
                {
                    quad.Add(new List<object> { box.QuadXy[p * 2], box.QuadXy[p * 2 + 1] });
                }

                items.Add(new Dictionary<string, object>
                {
                    { "quad", quad },
                    { "text", box.Text ?? "" },
                    { "score", box.Score }
                });
            }

            return new Dictionary<string, object>
            {
                {
                    "image", new Dictionary<string, object>
                    {
                        { "pxW", pxW },
                        { "pxH", pxH },
                        { "unitsPerPixel", unitsPerPixel }
                    }
                },
                { "items", items },
                {
                    "metrics", new Dictionary<string, object>
                    {
                        { "glyphMedianPx", glyphMedian },
                        { "axisRotation", axisRotation },
                        { "deskewDeg", deskewDeg },
                        { "rerenderCount", rerenderCount },
                        { "lowDensity", lowDensity },
                        { "tiles", tiles },
                        { "engine", engine ?? "none" },
                        { "warnings", warnings }
                    }
                }
            };
        }

        private static void RecognizeBitmap(
            SKBitmap bitmap,
            double glyphMedianPx,
            RenderOptions options,
            int offsetX,
            int offsetY,
            List<OcrDetectedBox> boxes,
            List<string> warnings,
            out int axisRotation,
            out double deskewDeg,
            out string engine)
        {
            axisRotation = 0;
            deskewDeg = 0;
            engine = "none";
            using (PreprocessResult prep = Preprocessor.Run(bitmap, glyphMedianPx))
            {
                OcrEngineResult result = SharedOcr.Recognize(prep.OcrBitmap, options.Engine, options.Lang);
                axisRotation = prep.AxisRotation;
                deskewDeg = prep.DeskewDeg;
                engine = result.Engine;
                for (int i = 0; i < result.Warnings.Count; i++) warnings.Add(result.Warnings[i]);

                // Detector boxes are expanded by the unclip step (typically ~1.5x the ink height), so
                // tighten each box to the actual stroke ink before mapping it back; otherwise the
                // written text comes out much larger than the original strokes.
                List<PixelMask.Component> inkComponents = null;
                int hardeningShrink = 0;
                if (result.Boxes.Count > 0 && prep.OcrBitmap != null)
                {
                    inkComponents = PixelMask.FromBitmap(prep.OcrBitmap).FindComponents();
                    hardeningShrink = Preprocessor.StrokeHardeningRadius(glyphMedianPx);
                }

                int w = bitmap.Width;
                int h = bitmap.Height;
                for (int i = 0; i < result.Boxes.Count; i++)
                {
                    OcrDetectedBox box = result.Boxes[i];
                    double[] quad = inkComponents != null
                        ? InkBoxRefiner.Tighten(box.QuadXy, inkComponents, hardeningShrink)
                        : box.QuadXy;
                    double[] original = prep.Transform.InverseQuad(quad);
                    for (int p = 0; p < 4; p++)
                    {
                        original[p * 2] = Clamp(original[p * 2] + offsetX, 0, offsetX + w);
                        original[p * 2 + 1] = Clamp(original[p * 2 + 1] + offsetY, 0, offsetY + h);
                    }

                    boxes.Add(new OcrDetectedBox
                    {
                        // Preserve the detector's corner order (already normalized in the deskewed /
                        // axis-rotated OCR bitmap): the inverse affine transform carries the reading
                        // direction back, which re-normalizing by geometry would destroy for 90/270
                        // degree lines.
                        QuadXy = original,
                        Text = box.Text,
                        Score = box.Score
                    });
                }
            }
        }

        private sealed class TiledResult : IDisposable
        {
            public int PxW;
            public int PxH;
            public double UnitsPerPixel;
            public int TileCount;
            public int AxisRotation;
            public double DeskewDeg;
            public double GlyphMedianPx;
            public string Engine = "none";
            public byte[] Png;
            public List<OcrDetectedBox> Boxes = new List<OcrDetectedBox>();
            public void Dispose() { }
        }

        private static TiledResult TryTiled(RenderRequestData request, List<string> warnings)
        {
            List<TileRect> plan = TilePlanner.Plan(request.WidthUcs, request.HeightUcs);
            if (plan.Count < 2) return null;

            TileRect first = plan[0];
            RasterLayout tileLayout = RasterLayout.CreateForLongSide(first.Width, first.Height, request.Options.ClampedLongSidePx);
            double upp = tileLayout.UnitsPerPixel;
            int globalW = Math.Max(1, (int)Math.Ceiling(request.WidthUcs / upp - 1e-9));
            int globalH = Math.Max(1, (int)Math.Ceiling(request.HeightUcs / upp - 1e-9));
            if ((long)globalW * globalH > RasterLayout.MaxPixels) return null;

            var result = new TiledResult
            {
                PxW = globalW,
                PxH = globalH,
                UnitsPerPixel = upp,
                TileCount = plan.Count
            };

            var info = new SKImageInfo(globalW, globalH, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var composite = new SKBitmap(info);
            using (var canvas = new SKCanvas(composite))
            {
                canvas.Clear(SKColors.White);
                for (int t = 0; t < plan.Count; t++)
                {
                    if (WorkerCancellation.IsCancelled) throw new OperationCanceledException("cancelled");
                    TileRect tile = plan[t];
                    SceneData shifted = TilePlanner.ShiftScene(request.Scene, tile.X, tile.Y);
                    using (SKBitmap tileBitmap = SkiaSceneRenderer.RenderBitmap(shifted, tileLayout))
                    {
                        int offX = (int)Math.Round(tile.X / upp);
                        int offY = (int)Math.Round(globalH - (tile.Y + tile.Height) / upp);
                        if (offX + tileBitmap.Width > globalW) offX = Math.Max(0, globalW - tileBitmap.Width);
                        if (offY + tileBitmap.Height > globalH) offY = Math.Max(0, globalH - tileBitmap.Height);
                        canvas.DrawBitmap(tileBitmap, offX, offY);
                        double tileGlyph = SkiaSceneRenderer.MeasureGlyphMedian(tileBitmap);
                        if (t == 0) result.GlyphMedianPx = tileGlyph;

                        if (ShouldRunOcr(request.Options))
                        {
                            try
                            {
                                var tileBoxes = new List<OcrDetectedBox>();
                                int rot;
                                double deskew;
                                string engine;
                                double glyph = tileGlyph;
                                RecognizeBitmap(tileBitmap, glyph, request.Options, offX, offY,
                                    tileBoxes, warnings, out rot, out deskew, out engine);
                                if (t == 0)
                                {
                                    result.AxisRotation = rot;
                                    result.DeskewDeg = deskew;
                                    result.Engine = engine;
                                }

                                for (int b = 0; b < tileBoxes.Count; b++) MergeBox(result.Boxes, tileBoxes[b]);
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception ex)
                            {
                                warnings.Add("第 " + t + " 块识别失败: " + ex.Message);
                            }
                        }
                    }
                }

                canvas.Flush();
            }

            using (composite)
            {
                using (SKImage image = SKImage.FromBitmap(composite))
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                {
                    result.Png = data.ToArray();
                }
            }

            warnings.Add("分块: " + plan.Count + " 块");
            return result;
        }

        private static void MergeBox(List<OcrDetectedBox> kept, OcrDetectedBox candidate)
        {
            for (int i = 0; i < kept.Count; i++)
            {
                if (OcrQuadOrder.IoU(kept[i].QuadXy, candidate.QuadXy) > 0.5
                    && OcrQuadOrder.TextSimilar(kept[i].Text, candidate.Text))
                {
                    if (candidate.Score > kept[i].Score) kept[i] = candidate;
                    return;
                }
            }

            kept.Add(candidate);
        }

        public static Dictionary<string, object> HandlePreview(JsonElement root, byte[] payloadPng)
        {
            PreviewRequestData data = ParsePreviewRequest(root);
            PreviewResult preview = PreviewService.Show(payloadPng, data);
            var edited = new List<object>();
            for (int i = 0; i < preview.Blocks.Count; i++)
            {
                PreviewBlock block = preview.Blocks[i];
                edited.Add(new Dictionary<string, object>
                {
                    { "index", block.Index },
                    { "text", block.Text ?? "" },
                    { "include", block.Include },
                    { "kind", block.Kind ?? "Row" }
                });
            }

            return new Dictionary<string, object>
            {
                { "accepted", preview.Accepted },
                { "blocks", edited },
                { "options", new Dictionary<string, object> { { "autoClosed", preview.AutoClosed } } }
            };
        }

        public static PreviewRequestData ParsePreviewRequest(JsonElement root)
        {
            var data = new PreviewRequestData();
            JsonElement blocks;
            if (root.TryGetProperty("blocks", out blocks) && blocks.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in blocks.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var block = new PreviewBlock
                    {
                        Index = PipeServer.GetInt(item, "index", data.Blocks.Count),
                        Text = PipeServer.GetString(item, "text", ""),
                        Kind = PipeServer.GetString(item, "kind", "Row"),
                        Role = PipeServer.GetString(item, "role", "General"),
                        Include = true
                    };
                    JsonElement score;
                    if (item.TryGetProperty("score", out score) && score.ValueKind == JsonValueKind.Number) block.Score = score.GetDouble();
                    JsonElement needs;
                    if (item.TryGetProperty("needsConfirm", out needs) && (needs.ValueKind == JsonValueKind.True || needs.ValueKind == JsonValueKind.False)) block.NeedsConfirm = needs.GetBoolean();
                    JsonElement include;
                    if (item.TryGetProperty("include", out include) && (include.ValueKind == JsonValueKind.True || include.ValueKind == JsonValueKind.False)) block.Include = include.GetBoolean();
                    JsonElement bounds;
                    if (item.TryGetProperty("bounds", out bounds) && bounds.ValueKind == JsonValueKind.Array && bounds.GetArrayLength() >= 4)
                    {
                        double bx0, by0, bx1, by1;
                        if (TryGetArrayNumber(bounds, 0, out bx0) && TryGetArrayNumber(bounds, 1, out by0)
                            && TryGetArrayNumber(bounds, 2, out bx1) && TryGetArrayNumber(bounds, 3, out by1))
                        {
                            block.MinU = Math.Min(bx0, bx1);
                            block.MaxU = Math.Max(bx0, bx1);
                            block.MinV = Math.Min(by0, by1);
                            block.MaxV = Math.Max(by0, by1);
                        }
                    }

                    data.Blocks.Add(block);
                }
            }

            JsonElement detections;
            if (root.TryGetProperty("detections", out detections) && detections.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in detections.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    JsonElement quad;
                    if (!item.TryGetProperty("quad", out quad) || quad.ValueKind != JsonValueKind.Array) continue;
                    var detection = new PreviewDetection { Text = PipeServer.GetString(item, "text", "") };
                    JsonElement score;
                    if (item.TryGetProperty("score", out score) && score.ValueKind == JsonValueKind.Number) detection.Score = score.GetDouble();
                    int count = 0;
                    foreach (JsonElement point in quad.EnumerateArray())
                    {
                        if (point.ValueKind != JsonValueKind.Array || count >= 4) continue;
                        int c = 0;
                        foreach (JsonElement coord in point.EnumerateArray())
                        {
                            if (coord.ValueKind == JsonValueKind.Number && c < 2) detection.QuadXy[count * 2 + c] = coord.GetDouble();
                            c++;
                        }
                        count++;
                    }
                    if (count == 4) data.Detections.Add(detection);
                }
            }

            long ownerHwnd = 0;
            JsonElement owner;
            if (root.TryGetProperty("ownerHwnd", out owner) && owner.ValueKind == JsonValueKind.Number)
            {
                long parsed;
                if (owner.TryGetInt64(out parsed)) ownerHwnd = parsed;
            }

            data.OwnerHwnd = ownerHwnd;
            data.Title = "OCR 预览 - OcrCad";
            JsonElement imageInfo;
            if (root.TryGetProperty("image", out imageInfo) && imageInfo.ValueKind == JsonValueKind.Object)
            {
                data.PxW = PipeServer.GetInt(imageInfo, "pxW", 0);
                data.PxH = PipeServer.GetInt(imageInfo, "pxH", 0);
                JsonElement upp;
                if (imageInfo.TryGetProperty("unitsPerPixel", out upp) && upp.ValueKind == JsonValueKind.Number) data.UnitsPerPixel = upp.GetDouble();
            }

            JsonElement options;
            if (root.TryGetProperty("options", out options) && options.ValueKind == JsonValueKind.Object)
            {
                data.Title = PipeServer.GetString(options, "title", data.Title);
                JsonElement hook;
                if (options.TryGetProperty("previewOwnerHook", out hook) && hook.ValueKind == JsonValueKind.Number)
                {
                    data.PreviewOwnerHook = hook.GetDouble();
                }
            }

            return data;
        }

        private static bool TryGetArrayNumber(JsonElement array, int index, out double value)
        {
            value = 0.0;
            if (index < 0 || index >= array.GetArrayLength()) return false;
            JsonElement element = array[index];
            if (element.ValueKind != JsonValueKind.Number) return false;
            value = element.GetDouble();
            return true;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static RenderRequestData ParseRenderRequest(JsonElement root)
        {
            var request = new RenderRequestData();
            JsonElement region;
            if (!root.TryGetProperty("region", out region) || region.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("render_ocr requires a region object.");
            }

            request.WidthUcs = GetDouble(region, "width", 0);
            request.HeightUcs = GetDouble(region, "height", 0);
            if (!(request.WidthUcs > 0) || !(request.HeightUcs > 0))
            {
                throw new ArgumentException("render_ocr region width and height must be positive.");
            }

            JsonElement scene;
            if (root.TryGetProperty("scene", out scene) && scene.ValueKind == JsonValueKind.Object)
            {
                request.Scene = ParseScene(scene);
            }

            JsonElement options;
            if (root.TryGetProperty("options", out options) && options.ValueKind == JsonValueKind.Object)
            {
                request.Options.TargetLongSidePx = PipeServer.GetInt(options, "targetLongSidePx", request.Options.TargetLongSidePx);
                request.Options.Engine = PipeServer.GetString(options, "engine", request.Options.Engine);
                request.Options.Lang = PipeServer.GetString(options, "lang", request.Options.Lang);
                JsonElement deskew;
                if (options.TryGetProperty("deskew", out deskew) && (deskew.ValueKind == JsonValueKind.True || deskew.ValueKind == JsonValueKind.False))
                {
                    request.Options.Deskew = deskew.GetBoolean();
                }

                JsonElement textCorrection;
                if (options.TryGetProperty("textCorrection", out textCorrection) && (textCorrection.ValueKind == JsonValueKind.True || textCorrection.ValueKind == JsonValueKind.False))
                {
                    request.Options.TextCorrection = textCorrection.GetBoolean();
                }

                JsonElement correctionThreshold;
                if (options.TryGetProperty("textCorrectionThreshold", out correctionThreshold) && correctionThreshold.ValueKind == JsonValueKind.Number)
                {
                    double parsedThreshold = correctionThreshold.GetDouble();
                    if (parsedThreshold >= 0.0 && parsedThreshold <= 1.0) request.Options.TextCorrectionThreshold = parsedThreshold;
                }
            }

            return request;
        }

        private static SceneData ParseScene(JsonElement scene)
        {
            var data = new SceneData();

            JsonElement strokes;
            if (scene.TryGetProperty("strokes", out strokes) && strokes.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in strokes.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var stroke = new SceneStroke();
                    stroke.Points = ReadFlatDoubles(item, "pts");
                    JsonElement closed;
                    if (item.TryGetProperty("closed", out closed) && (closed.ValueKind == JsonValueKind.True || closed.ValueKind == JsonValueKind.False))
                    {
                        stroke.Closed = closed.GetBoolean();
                    }

                    if (stroke.Points.Length >= 4) data.Strokes.Add(stroke);
                }
            }

            JsonElement fills;
            if (scene.TryGetProperty("fills", out fills) && fills.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in fills.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var fill = new SceneFill();
                    JsonElement loops;
                    if (item.TryGetProperty("loops", out loops) && loops.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement loop in loops.EnumerateArray())
                        {
                            if (loop.ValueKind != JsonValueKind.Array) continue;
                            double[] pts = ReadFlatDoubles(loop);
                            if (pts.Length >= 6) fill.Loops.Add(pts);
                        }
                    }

                    if (fill.Loops.Count > 0) data.Fills.Add(fill);
                }
            }

            JsonElement occluders;
            if (scene.TryGetProperty("occluders", out occluders) && occluders.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in occluders.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var occ = new SceneOccluder
                    {
                        X = GetDouble(item, "x", 0),
                        Y = GetDouble(item, "y", 0),
                        Width = GetDouble(item, "w", 0),
                        Height = GetDouble(item, "h", 0)
                    };
                    if (occ.Width > 0 && occ.Height > 0) data.Occluders.Add(occ);
                }
            }

            JsonElement warnings;
            if (scene.TryGetProperty("warnings", out warnings) && warnings.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in warnings.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String) data.Warnings.Add(item.GetString());
                }
            }

            return data;
        }

        private static double[] ReadFlatDoubles(JsonElement obj, string name)
        {
            JsonElement array;
            if (!obj.TryGetProperty(name, out array) || array.ValueKind != JsonValueKind.Array) return new double[0];
            return ReadFlatDoubles(array);
        }

        private static double[] ReadFlatDoubles(JsonElement array)
        {
            var list = new List<double>(array.GetArrayLength());
            foreach (JsonElement value in array.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Number) list.Add(value.GetDouble());
                else return new double[0];
            }

            return list.ToArray();
        }

        private static double GetDouble(JsonElement obj, string name, double fallback)
        {
            JsonElement value;
            if (obj.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number)
            {
                return value.GetDouble();
            }

            return fallback;
        }
    }
}
