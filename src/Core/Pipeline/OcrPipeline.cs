using System;
using System.Collections.Generic;
using OcrCad.Core.Annotation;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Fit;
using OcrCad.Core.Interaction;
using OcrCad.Core.Layout;
using OcrCad.Core.Ports;
using OcrCad.Core.Scene;
using OcrCad.Core.Sessions;
using OcrCad.Core.Sidecar;

namespace OcrCad.Core.Pipeline
{
    public sealed class RunSummary
    {
        public bool Cancelled { get; set; }
        public bool Rejected { get; set; }
        public RegionContext Region { get; set; }
        public int StrokeCount { get; set; }
        public int FillCount { get; set; }
        public int OccluderCount { get; set; }
        public int SourceCount { get; set; }
        public int WarningCount { get; set; }
        public bool WorkerOk { get; set; }
        public string WorkerDescription { get; set; }
        public bool RenderOk { get; set; }
        public int RenderPxW { get; set; }
        public int RenderPxH { get; set; }
        public double UnitsPerPixel { get; set; }
        public double GlyphMedianPx { get; set; }
        public int RerenderCount { get; set; }
        public bool LowDensity { get; set; }
        public int RenderPngBytes { get; set; }
        public string RenderError { get; set; }
        public int OcrItemCount { get; set; }
        public int LayoutBlockCount { get; set; }
        public int DroppedBlockCount { get; set; }
        public bool Previewed { get; set; }
        public bool PreviewCancelled { get; set; }
        public int PreviewEditedCount { get; set; }
        public int PlannedSpecCount { get; set; }
        public int WrittenCount { get; set; }
        public bool FitOk { get; set; }
        public bool FitWidthLimited { get; set; }
        public int FitRounds { get; set; }
        public double DeviationU { get; set; }
        public double DeviationV { get; set; }
        public string FitVerified { get; set; }
        public string WriteError { get; set; }
        public string Stage { get; set; } = "M3";
    }

    public sealed class CleanSummary
    {
        public bool ManifestFound { get; set; }
        public bool WrongDocument { get; set; }
        public bool Failed { get; set; }
        public int Requested { get; set; }
        public int Deleted { get; set; }
        public int Skipped { get; set; }
        public List<string> SkippedHandles { get; } = new List<string>();
        public List<string> Reasons { get; } = new List<string>();
    }

    /// <summary>Read-only view of the last write manifest for confirmation dialogs before cleaning.</summary>
    public sealed class CleanPreview
    {
        public bool ManifestFound { get; set; }
        public bool WrongDocument { get; set; }
        public string ManifestDocument { get; set; } = "";
        public string CurrentDocument { get; set; } = "";
        public string SavedAtUtc { get; set; } = "";
        public int WrittenCount { get; set; }
        public int SourceCount { get; set; }
        public int Blocks { get; set; }
        public double WidthUcs { get; set; }
        public double HeightUcs { get; set; }
    }

    /// <summary>
    /// OCRTEXT orchestration: pick region -> capture scene -> render/OCR -> layout -> annotation ->
    /// preview -> ExactFit write-back -> manifest. OCRTEXT_CLEAN validates and erases manifest sources.
    /// </summary>
    public sealed class OcrPipeline
    {
        public const string PipelineStage = "M3";
        private const string StageNote = "M3 流程完成（渲染 + 识别 + 版面 + ExactFit 写回）。";
        private const int MinLongSidePx = 1500;
        private const int MaxLongSidePx = 6000;

        private readonly ICadHost _host;
        private readonly ISidecarClient _sidecar;
        private readonly Settings _settings;
        private readonly ILog _log;

        public OcrPipeline(ICadHost host, ISidecarClient sidecar, Settings settings, ILog log)
        {
            _host = host;
            _sidecar = sidecar;
            _settings = settings ?? new Settings();
            _log = log ?? NullLog.Instance;
        }

        public RunSummary RunOcrText()
        {
            var summary = new RunSummary { Stage = PipelineStage };
            int longSide = Math.Max(MinLongSidePx, Math.Min(MaxLongSidePx, _settings.TargetLongSidePx));

            RegionContext region = _host.RegionPicker.Pick(new PickOptions { TargetLayer = _settings.Layer });
            if (region == null)
            {
                summary.Cancelled = true;
                _host.Messages.Info("OCRTEXT 已取消。");
                return summary;
            }

            summary.Region = region;
            if (region.IsDegenerate)
            {
                summary.Rejected = true;
                _host.Messages.Error("OCRTEXT: 框选区域无效（宽度或高度为零）。");
                _log.Warn("OCRTEXT rejected: degenerate region " + region.Describe());
                return summary;
            }

            _host.Messages.Info("区域: " + region.Describe());
            _log.Info("OCRTEXT start host=" + _host.HostId + " region=" + region.Describe());

            double unitsPerPixel = Math.Max(region.WidthUcs, region.HeightUcs) / longSide;
            var sceneOptions = new SceneOptions
            {
                FlattenToleranceUnits = 0.2 * unitsPerPixel,
                TargetLongSidePx = longSide,
                TargetLayer = _settings.Layer
            };

            SceneCapture capture = _host.SceneSource.Capture(region, sceneOptions);
            SceneStats stats = capture.Scene.Stats();

            summary.StrokeCount = stats.StrokeCount;
            summary.FillCount = stats.FillCount;
            summary.OccluderCount = stats.OccluderCount;
            summary.WarningCount = stats.WarningCount;
            summary.SourceCount = capture.SourceHandles.Count;

            _host.Messages.Info(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "场景: 线划 {0} 条, 填充 {1} 个, 遮挡 {2} 个, 源图元 {3} 个, 警告 {4} 条。",
                stats.StrokeCount,
                stats.FillCount,
                stats.OccluderCount,
                capture.SourceHandles.Count,
                stats.WarningCount));

            int sceneWarningsShown = 0;
            for (int i = 0; i < capture.Scene.Warnings.Count; i++)
            {
                _log.Warn("scene warning: " + capture.Scene.Warnings[i]);
                if (sceneWarningsShown < 3)
                {
                    _host.Messages.Warn("场景: " + capture.Scene.Warnings[i]);
                    sceneWarningsShown++;
                }
            }

            if (stats.WarningCount > sceneWarningsShown)
            {
                _host.Messages.Warn("场景: 另有 " + (stats.WarningCount - sceneWarningsShown) + " 条警告已写入日志。");
            }

            WorkerStatus status = _sidecar.EnsureReady(8000);
            summary.WorkerOk = status.Ok;
            summary.WorkerDescription = status.Describe();

            if (!status.Ok)
            {
                _host.Messages.Warn("识别进程: " + status.Describe() + "（" + status.Message + "）");
                summary.RenderError = status.Error ?? "worker_unavailable";
                _host.Messages.Warn("已跳过渲染: 识别进程不可用。");
                _log.Info("OCRTEXT sidecar unavailable: " + status.Message);
                return summary;
            }

            _host.Messages.Info("识别进程: " + status.Describe());
            RenderOutcome outcome = RunRender(region, capture.Scene);
            summary.RenderOk = outcome.Ok;
            if (!outcome.Ok)
            {
                summary.RenderError = outcome.Error ?? "render_failed";
                _host.Messages.Error("渲染失败: " + (outcome.Message ?? summary.RenderError));
                _log.Error("OCRTEXT render failed: " + summary.RenderError + " " + (outcome.Message ?? ""));
                return summary;
            }

            ReportRender(outcome, summary);
            ProcessOcrResult(region, capture, outcome, summary);

            _host.Messages.Info(StageNote);
            _log.Info("OCRTEXT completed stage=" + PipelineStage + " renderOk=" + summary.RenderOk
                + " blocks=" + summary.LayoutBlockCount + " written=" + summary.WrittenCount
                + " fitOk=" + summary.FitOk);
            return summary;
        }

        private void ReportRender(RenderOutcome outcome, RunSummary summary)
        {
            RenderImageInfo image = outcome.Image ?? new RenderImageInfo();
            RenderMetrics metrics = outcome.Metrics ?? new RenderMetrics();
            summary.RenderPxW = image.PxW;
            summary.RenderPxH = image.PxH;
            summary.UnitsPerPixel = image.UnitsPerPixel;
            summary.GlyphMedianPx = metrics.GlyphMedianPx;
            summary.RerenderCount = metrics.RerenderCount;
            summary.LowDensity = metrics.LowDensity;
            summary.RenderPngBytes = outcome.Png != null ? outcome.Png.Length : 0;

            _host.Messages.Info(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "渲染: {0} x {1} 像素, {2:F6} 单位/像素, 字高中位数 {3:F1} 像素, 重渲染 {4} 次。",
                image.PxW,
                image.PxH,
                image.UnitsPerPixel,
                metrics.GlyphMedianPx,
                metrics.RerenderCount));

            if (metrics.LowDensity)
            {
                _host.Messages.Warn("渲染: 密度偏低（已达像素上限），位图已放大后用于识别。");
            }

            int renderWarningsShown = 0;
            for (int i = 0; i < metrics.Warnings.Count; i++)
            {
                string renderWarning = metrics.Warnings[i];
                if (string.IsNullOrEmpty(renderWarning)) continue;
                _log.Warn("render warning: " + renderWarning);
                if (IsRenderOnlyWarning(renderWarning)) continue;
                if (renderWarningsShown < 3)
                {
                    _host.Messages.Warn("渲染: " + renderWarning);
                    renderWarningsShown++;
                }
            }

            _log.Info("OCRTEXT rendered pxW=" + image.PxW + " pxH=" + image.PxH
                + " upp=" + image.UnitsPerPixel.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + " glyphMedian=" + metrics.GlyphMedianPx.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + " rerenders=" + metrics.RerenderCount + " pngBytes=" + summary.RenderPngBytes);
        }

        private void ProcessOcrResult(RegionContext region, SceneCapture capture, RenderOutcome outcome, RunSummary summary)
        {
            List<OcrItem> items = outcome.MapItemsToUcs();
            summary.OcrItemCount = items.Count;
            _host.Messages.Info("识别: " + items.Count + " 项。");

            if (items.Count == 0)
            {
                _host.Messages.Info("区域内未识别到文字，未写入任何内容。");
                return;
            }

            var layoutOptions = new LayoutOptions
            {
                ConfidenceThreshold = _settings.ConfidenceThreshold,
                DropIsolatedSingleChar = true
            };
            List<TextBlock> blocks = LayoutEngine.Build(items, layoutOptions);
            summary.LayoutBlockCount = blocks.Count;
            summary.DroppedBlockCount = layoutOptions.DroppedCount;

            var annotationOptions = new AnnotationOptions
            {
                AllowMText = (_host.Capabilities & HostCapabilities.MText) != 0,
                ConfidenceThreshold = _settings.ConfidenceThreshold
            };
            if (_settings.SymbolMap != null)
            {
                foreach (KeyValuePair<string, string> pair in _settings.SymbolMap)
                {
                    annotationOptions.Symbols.Set(pair.Key, pair.Value);
                }
            }

            blocks = AnnotationNormalizer.Normalize(blocks, annotationOptions);
            _host.Messages.Info("版面: " + blocks.Count + " 个文本块（丢弃噪点 " + layoutOptions.DroppedCount + " 个）。");
            _log.Info("OCRTEXT layout blocks=" + blocks.Count + " dropped=" + layoutOptions.DroppedCount);
            if (_settings.DebugText)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    _log.Info("OCRTEXT block[" + i + "] " + blocks[i].Kind + "/" + blocks[i].Role
                        + " score=" + blocks[i].Score.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + " text=[" + blocks[i].Text + "]");
                }
            }

            if (blocks.Count == 0)
            {
                _host.Messages.Info("版面过滤后没有文本块，未写入任何内容。");
                return;
            }

            if (_settings.ShowPreview && outcome.Png != null && outcome.Png.Length > 0)
            {
                if (!RunPreview(outcome, blocks, summary)) return;
            }

            var fitOptions = new FitOptions
            {
                Layer = _settings.Layer,
                TextStyle = _settings.TextStyle,
                TextStylePreset = _settings.TextStylePreset,
                TextStyleEn = string.IsNullOrEmpty(_settings.TextStyleEn) ? "OCR_STYLE_EN" : _settings.TextStyleEn,
                TextStylePresetEn = string.IsNullOrEmpty(_settings.TextStylePresetEn) ? "ttf-arial" : _settings.TextStylePresetEn,
                VerticalMode = _settings.VerticalMode,
                AllowMText = (_host.Capabilities & HostCapabilities.MText) != 0,
                AllowVerticalMText = (_host.Capabilities & HostCapabilities.TextStyleVertical) != 0,
                InkHeightRatio = _settings.FontInkHeightRatio,
                MinWidthFactor = _settings.MinWidthFactor
            };

            FitPlan plan = FitPlanner.Plan(blocks, region.WidthUcs, region.HeightUcs, fitOptions);
            summary.PlannedSpecCount = plan.Units.Count;
            if (plan.Units.Count == 0)
            {
                _host.Messages.Warn("适配方案为空，未写入任何内容。");
                return;
            }

            var emitOptions = new EmitOptions
            {
                Region = region,
                Layer = _settings.Layer,
                TextStyle = _settings.TextStyle,
                TextStylePreset = _settings.TextStylePreset,
                UcsRotationRad = region.UcsRotationRad
            };

            var solver = new FitSolver(_host.TextEmitter, _host.ExtentsProbe, _log);
            FitReport report;
            try
            {
                report = solver.Execute(plan, emitOptions, region, fitOptions);
            }
            catch (Exception ex)
            {
                summary.WriteError = ex.Message;
                _host.Messages.Error("写入失败，事务已中止: " + ex.Message);
                _log.Error("OCRTEXT write failed", ex);
                return;
            }

            summary.WrittenCount = report.EntityCount;
            summary.FitOk = report.WithinTolerance;
            summary.FitWidthLimited = report.WidthLimited;
            summary.FitRounds = report.FitRounds;
            summary.DeviationU = report.DeviationU;
            summary.DeviationV = report.DeviationV;
            summary.FitVerified = report.Verified;

            _host.Messages.Info(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "写入: {0} 个实体, 拟合轮数 {1}, 与识别框偏差 U {2:F4} / V {3:F4}（{4}）, 容差 {5:F4} / {6:F4}。",
                report.EntityCount,
                report.FitRounds,
                report.DeviationU,
                report.DeviationV,
                report.Verified,
                report.ToleranceU,
                report.ToleranceV));

            if (!report.WithinTolerance)
            {
                if (report.WidthLimited && report.DeviationV <= report.ToleranceV)
                {
                    _host.Messages.Warn(string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "字宽已按最小宽度因子 {0:F2} 保底：部分文字比识别框更宽（避免过度压缩字宽与字间距）；如需更贴合可调低设置 minWidthFactor。",
                        _settings.MinWidthFactor));
                }
                else
                {
                    _host.Messages.Warn("拟合偏差超出容差；请检查实体，必要时用 U 撤销。");
                }
            }

            if (report.Emitted && report.Entities.Count > 0)
            {
                SaveManifest(region, capture, report, blocks.Count);
                _host.Messages.Info("源图元已保留；核对后如需删除已记录的源图元，请执行 OCRTEXT_CLEAN。");
            }
        }

        private bool RunPreview(RenderOutcome outcome, List<TextBlock> blocks, RunSummary summary)
        {
            long ownerHwnd = 0;
            var windowInfo = _host as IHostWindowInfo;
            if (windowInfo != null)
            {
                try { ownerHwnd = windowInfo.MainWindowHandle; }
                catch { ownerHwnd = 0; }
            }

            try
            {
                Dictionary<string, object> request = WorkerProtocol.BuildPreviewRequest(blocks, _settings, ownerHwnd, outcome.Image, outcome.Items);
                WorkerResponse response = _sidecar.Call(request, WorkerProtocol.PreviewTimeoutMs, outcome.Png);
                PreviewOutcome preview = WorkerProtocol.ParsePreview(response);
                if (!preview.Ok)
                {
                    _host.Messages.Warn("预览不可用: " + (preview.Message ?? preview.Error ?? "未知原因") + "；将不预览继续写入。");
                    _log.Warn("Preview failed: " + preview.Error + " " + preview.Message);
                    return true;
                }

                summary.Previewed = true;
                if (!preview.Accepted)
                {
                    summary.PreviewCancelled = true;
                    _host.Messages.Info("已在预览中取消 OCRTEXT，未写入任何内容。");
                    return false;
                }

                int edited = 0;
                for (int i = 0; i < preview.Edits.Count; i++)
                {
                    PreviewBlockEdit edit = preview.Edits[i];
                    if (edit.Index < 0 || edit.Index >= blocks.Count) continue;
                    TextBlock block = blocks[edit.Index];
                    string newText = (edit.Text ?? "").Trim();
                    bool include = edit.Include && newText.Length > 0;
                    bool changed = !string.Equals(block.Text, newText, StringComparison.Ordinal) || block.Excluded == include;
                    if (changed) edited++;

                    block.Text = newText;
                    block.Excluded = !include;
                    TextBlockKind kind;
                    if (!string.IsNullOrEmpty(edit.Kind) && Enum.TryParse(edit.Kind, true, out kind))
                    {
                        block.Kind = kind;
                        if (kind == TextBlockKind.UprightColumn) block.AngleRad = 0.0;
                    }
                }

                summary.PreviewEditedCount = edited;
                blocks.RemoveAll(delegate(TextBlock b) { return b.Excluded || string.IsNullOrWhiteSpace(b.Text); });
                if (edited > 0) _host.Messages.Info("预览: 已修改 " + edited + " 个文本块。");
                return true;
            }
            catch (Exception ex)
            {
                _host.Messages.Warn("预览失败: " + ex.Message + "；将不预览继续写入。");
                _log.Warn("Preview exception: " + ex.Message);
                return true;
            }
        }

        private void SaveManifest(RegionContext region, SceneCapture capture, FitReport report, int blockCount)
        {
            try
            {
                var manifest = new SessionManifest
                {
                    HostId = _host.HostId,
                    DwgPath = SafeDocumentName(),
                    WidthUcs = region.WidthUcs,
                    HeightUcs = region.HeightUcs,
                    RegionMinU = region.UcsMin.X,
                    RegionMinV = region.UcsMin.Y,
                    Blocks = blockCount
                };
                for (int i = 0; i < report.Entities.Count; i++)
                {
                    if (report.Entities[i] != null) manifest.Written.Add(report.Entities[i].Handle ?? "");
                }

                for (int i = 0; i < capture.SourceHandles.Count; i++)
                {
                    manifest.Source.Add(capture.SourceHandles[i] ?? "");
                    manifest.SourceFingerprints.Add(i < capture.SourceFingerprints.Count ? (capture.SourceFingerprints[i] ?? "") : "");
                }

                SessionManifestStore.SaveLast(manifest);
                _log.Info("Manifest saved: written=" + manifest.Written.Count + " source=" + manifest.Source.Count);
            }
            catch (Exception ex)
            {
                _host.Messages.Warn("写回清单保存失败: " + ex.Message);
                _log.Warn("Manifest save failed: " + ex.Message);
            }
        }

        /// <summary>Reads the last write manifest without deleting anything (used by the clean dialog).</summary>
        public CleanPreview PeekClean()
        {
            if (_host == null) return new CleanPreview();
            return BuildCleanPreview(SessionManifestStore.LoadLast(_host.HostId));
        }

        private CleanPreview BuildCleanPreview(SessionManifest manifest)
        {
            var preview = new CleanPreview();
            preview.CurrentDocument = SafeDocumentName();
            if (manifest == null) return preview;

            preview.ManifestFound = true;
            preview.ManifestDocument = manifest.DwgPath ?? "";
            preview.SavedAtUtc = manifest.SavedAtUtc ?? "";
            preview.WrittenCount = manifest.Written.Count;
            preview.SourceCount = manifest.Source.Count;
            preview.Blocks = manifest.Blocks;
            preview.WidthUcs = manifest.WidthUcs;
            preview.HeightUcs = manifest.HeightUcs;
            preview.WrongDocument = !string.IsNullOrEmpty(preview.ManifestDocument)
                && !string.IsNullOrEmpty(preview.CurrentDocument)
                && !string.Equals(preview.ManifestDocument, preview.CurrentDocument, StringComparison.OrdinalIgnoreCase);
            return preview;
        }

        public CleanSummary RunClean()
        {
            var summary = new CleanSummary();
            if (_host == null) return summary;

            SessionManifest manifest = SessionManifestStore.LoadLast(_host.HostId);
            CleanPreview preview = BuildCleanPreview(manifest);
            if (!preview.ManifestFound)
            {
                _host.Messages.Info("OCRTEXT_CLEAN: 当前宿主没有已保存的写回清单。");
                return summary;
            }

            summary.ManifestFound = true;
            if (preview.WrongDocument)
            {
                summary.WrongDocument = true;
                _host.Messages.Warn("OCRTEXT_CLEAN: 上次会话属于 " + preview.ManifestDocument
                    + "，但当前图纸是 " + preview.CurrentDocument + "；未删除任何内容。");
                return summary;
            }

            var handles = new List<EntityRef>();
            for (int i = 0; i < manifest.Source.Count; i++)
            {
                string fingerprint = i < manifest.SourceFingerprints.Count ? manifest.SourceFingerprints[i] : null;
                handles.Add(new EntityRef(manifest.Source[i], fingerprint));
            }

            summary.Requested = handles.Count;
            if (handles.Count == 0)
            {
                _host.Messages.Info("OCRTEXT_CLEAN: 上次会话没有记录任何源图元。");
                return summary;
            }

            EraseReport report = _host.SourceEraser.Erase(handles, new EraseOptions { SkipModified = true });
            summary.Failed = report.Failed;
            summary.Deleted = report.Failed ? 0 : report.Deleted;
            summary.Skipped = report.Failed ? 0 : report.Skipped;
            if (!report.Failed) summary.SkippedHandles.AddRange(report.SkippedHandles);
            summary.Reasons.AddRange(report.Reasons);

            if (summary.Failed)
            {
                _host.Messages.Error("OCRTEXT_CLEAN: 清理事务失败，删除已回滚，未删除任何源图元。");
                for (int i = 0; i < report.Reasons.Count && i < 5; i++) _host.Messages.Error("详情: " + report.Reasons[i]);
                for (int i = 0; i < report.Reasons.Count; i++) _log.Error("OCRTEXT_CLEAN failure: " + report.Reasons[i]);
            }
            else
            {
                _host.Messages.Info("OCRTEXT_CLEAN: 请求 " + report.Requested + " 个, 已删除 " + report.Deleted + " 个, 跳过 " + report.Skipped + " 个。");
                for (int i = 0; i < report.Reasons.Count && i < 5; i++) _host.Messages.Warn("已跳过: " + report.Reasons[i]);
                if (report.Reasons.Count > 5) _host.Messages.Warn("已跳过: 另有 " + (report.Reasons.Count - 5) + " 条原因见日志。");
                for (int i = 0; i < report.Reasons.Count; i++) _log.Warn("OCRTEXT_CLEAN skip: " + report.Reasons[i]);
            }
            UpdateManifestAfterClean(manifest, report);
            return summary;
        }

        /// <summary>
        /// Keeps only source handles that still exist and were skipped (modified or locked) so
        /// reopening the clean dialog shows the remaining work instead of the already processed list;
        /// handles that no longer exist are dropped because they can never be cleaned; removes the
        /// manifest when nothing remains.
        /// </summary>
        private void UpdateManifestAfterClean(SessionManifest manifest, EraseReport report)
        {
            if (manifest == null || report == null) return;
            if (report.Failed) return;
            if (report.Deleted == 0 && report.Skipped == 0) return;
            // A custom eraser that reports skips without per-handle details cannot shrink the manifest safely.
            if (report.Skipped > 0 && report.SkippedHandles.Count == 0) return;

            var skipped = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < report.SkippedHandles.Count; i++)
            {
                if (!string.IsNullOrEmpty(report.SkippedHandles[i])) skipped.Add(report.SkippedHandles[i]);
            }

            var gone = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < report.GoneHandles.Count; i++)
            {
                if (!string.IsNullOrEmpty(report.GoneHandles[i])) gone.Add(report.GoneHandles[i]);
            }

            skipped.ExceptWith(gone);
            if (skipped.Count == 0)
            {
                SessionManifestStore.DeleteLast(manifest.HostId);
                return;
            }

            var remaining = new SessionManifest
            {
                HostId = manifest.HostId,
                DwgPath = manifest.DwgPath,
                WidthUcs = manifest.WidthUcs,
                HeightUcs = manifest.HeightUcs,
                RegionMinU = manifest.RegionMinU,
                RegionMinV = manifest.RegionMinV,
                Blocks = manifest.Blocks
            };
            for (int i = 0; i < manifest.Written.Count; i++) remaining.Written.Add(manifest.Written[i]);
            for (int i = 0; i < manifest.Source.Count; i++)
            {
                string handle = manifest.Source[i];
                if (string.IsNullOrEmpty(handle) || !skipped.Contains(handle)) continue;
                remaining.Source.Add(handle);
                remaining.SourceFingerprints.Add(i < manifest.SourceFingerprints.Count ? manifest.SourceFingerprints[i] : "");
            }

            if (remaining.Source.Count == 0) SessionManifestStore.DeleteLast(manifest.HostId);
            else SessionManifestStore.SaveLast(remaining);
        }

        private string SafeDocumentName()
        {
            try
            {
                IHostDocument doc = _host.ActiveDocument;
                return doc != null ? (doc.Name ?? "") : "";
            }
            catch
            {
                return "";
            }
        }

        private RenderOutcome RunRender(RegionContext region, OcrCad.Core.Scene.Scene scene)
        {
            try
            {
                Dictionary<string, object> request = WorkerProtocol.BuildRenderOcrRequest(region, scene, _settings);
                WorkerResponse response = _sidecar.Call(request, WorkerProtocol.RenderTimeoutMs);
                return WorkerProtocol.ParseRenderOcr(response);
            }
            catch (Exception ex)
            {
                _log.Error("render_ocr call failed", ex);
                return new RenderOutcome { Ok = false, Error = "render_call_failed", Message = ex.Message };
            }
        }

        /// <summary>Internal density marker already reported through its own user-facing warning.</summary>
        private static bool IsRenderOnlyWarning(string warning)
        {
            return string.Equals(warning, "lowDensity", StringComparison.Ordinal);
        }
    }
}
