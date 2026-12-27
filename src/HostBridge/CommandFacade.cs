using System;
using System.Globalization;
using System.Text;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Pipeline;
using OcrCad.Core.Ports;
using OcrCad.Core.Sidecar;

namespace OcrCad.HostBridge
{
    /// <summary>Per-host command runtime assembled once by the adapter bootstrap.</summary>
    public sealed class HostContext
    {
        public ICadHost Host { get; set; }
        public ISidecarClient Sidecar { get; set; }
        public Settings Settings { get; set; }
        public ILog Log { get; set; }
        public OcrPipeline Pipeline { get; set; }
        public Func<bool> EnsureRibbon { get; set; }
        public Func<bool> RebuildRibbon { get; set; }
        public Func<string> RibbonStatus { get; set; }
    }

    /// <summary>Bodies of the five OCRTEXT* commands. Identical across hosts; adapters only supply attribute shells.</summary>
    public static class CommandFacade
    {
        public static void RunOcrText(HostContext ctx)
        {
            if (ctx == null) return;
            try
            {
                ctx.Pipeline.RunOcrText();
            }
            catch (Exception ex)
            {
                Fail(ctx, "OCRTEXT", ex);
            }
        }

        public static void RunSettings(HostContext ctx)
        {
            if (ctx == null) return;
            try
            {
                if (!System.IO.File.Exists(Settings.DefaultSettingsPath))
                {
                    ctx.Settings.Save();
                    ctx.Host.Messages.Info("已创建默认设置文件: " + Settings.DefaultSettingsPath);
                }

                ctx.Host.Messages.Info("设置文件: " + Settings.DefaultSettingsPath);
                ctx.Host.Messages.Info("当前配置: " + OcrCad.Core.Json.MiniJson.Serialize(ctx.Settings.ToMap()));
                ctx.Host.Messages.Info("可直接编辑该 JSON 文件，修改将在下一次 OCRTEXT 时生效。");
            }
            catch (Exception ex)
            {
                Fail(ctx, "OCRTEXT_SETTINGS", ex);
            }
        }

        /// <summary>Persists dialog-edited settings and rebuilds the pipeline so the next OCRTEXT uses them.</summary>
        public static void ApplySettings(HostContext ctx, Settings settings)
        {
            if (ctx == null || settings == null) return;
            settings.Save();
            ctx.Settings = settings;
            ctx.Pipeline = new OcrPipeline(ctx.Host, ctx.Sidecar, settings, ctx.Log);
            if (ctx.Host != null) ctx.Host.Messages.Info("设置已保存，下一次识别立即生效。");
            if (ctx.Log != null) ctx.Log.Info("Settings saved via dialog: " + Settings.DefaultSettingsPath);
        }

        public static void RunClean(HostContext ctx)
        {
            if (ctx == null) return;
            try
            {
                CleanSummary summary = ctx.Pipeline.RunClean();
                if (!summary.ManifestFound)
                {
                    // pipeline already reported the missing manifest
                    return;
                }
            }
            catch (Exception ex)
            {
                Fail(ctx, "OCRTEXT_CLEAN", ex);
            }
        }

        public static void RunRibbon(HostContext ctx)
        {
            if (ctx == null) return;
            try
            {
                bool ok = ctx.RebuildRibbon != null
                    ? ctx.RebuildRibbon()
                    : (ctx.EnsureRibbon != null && ctx.EnsureRibbon());
                if (ok)
                {
                    ctx.Host.Messages.Info("OCR 功能区面板已重建。");
                }
                else
                {
                    string status = ctx.RibbonStatus != null ? ctx.RibbonStatus() : "";
                    ctx.Host.Messages.Warn("OCR 功能区面板未能重建"
                        + (string.IsNullOrEmpty(status) ? "" : "（" + status + "）")
                        + "；请改用命令行 OCRTEXT，或重新 NETLOAD / 重启 ZWCAD 后再执行 OCRTEXT_RIBBON。");
                }
            }
            catch (Exception ex)
            {
                Fail(ctx, "OCRTEXT_RIBBON", ex);
            }
        }

        public static void RunInfo(HostContext ctx)
        {
            if (ctx == null) return;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("OcrCad " + ctx.Host.AdapterVersion + " (M3)");
                sb.AppendLine("宿主: " + ctx.Host.HostId + " " + ctx.Host.HostVersion + " | 能力: " + ctx.Host.Capabilities);
                sb.AppendLine("适配器目录: " + ctx.Host.AdapterDirectory);
                try
                {
                    sb.AppendLine("当前图纸: " + ctx.Host.ActiveDocument.Name + " [" + ctx.Host.ActiveDocument.SpaceName + "]");
                }
                catch (Exception ex)
                {
                    sb.AppendLine("当前图纸: 不可用（" + ex.Message + "）");
                }

                sb.AppendLine("识别进程: " + (ctx.Sidecar.WorkerPath ?? "（未配置）"));
                WorkerStatus status = ctx.Sidecar.EnsureReady(8000);
                sb.AppendLine("识别进程状态: " + status.Describe() + (status.Ok ? "" : " | " + status.Message));
                sb.AppendLine("设置文件: " + Settings.DefaultSettingsPath);
                sb.AppendLine("日志目录: " + Settings.DefaultLogDir);
                sb.AppendLine("功能区: " + (ctx.RibbonStatus != null ? ctx.RibbonStatus() : "不适用"));
                ctx.Host.Messages.Info(sb.ToString().TrimEnd());
            }
            catch (Exception ex)
            {
                Fail(ctx, "OCRTEXT_INFO", ex);
            }
        }

        private static void Fail(HostContext ctx, string command, Exception ex)
        {
            try
            {
                if (ctx.Log != null) ctx.Log.Error(command + " failed", ex);
                if (ctx.Host != null) ctx.Host.Messages.Error(command + " 执行失败: " + ex.Message);
            }
            catch
            {
                // never propagate out of a command boundary
            }
        }
    }
}
