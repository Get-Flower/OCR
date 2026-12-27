# OcrCad

CAD 矢量线划文字识别插件（首发 ZWCAD 2026）：框选区域后在独立 Worker 进程中渲染矢量图元，使用 RapidOCR 识别文字，并用内置开源 MacBERT4CSC ONNX 模型纠正中文错别字，恢复横排、旋转行、竖排文本并做标注归一化；预览确认后按识别原位 1:1 尺寸写回可编辑 TEXT/MTEXT，最后可选择清理已记录的源图元。

- 使用说明（中文）：[docs/USAGE.md](docs/USAGE.md)
- 设计文档：[docs/DESIGN.md](docs/DESIGN.md)

快速开始：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\pack.ps1
```

在 ZWCAD 2026 中：`NETLOAD deploy\ZwCad2026\OcrCad.Host.ZwCad.dll`，然后执行 `OCRTEXT`（或使用 OCR Ribbon 页签）。

主要特性：

- 支持中文、英文、数字及工程符号（Φ R ± ° × ≤ ≥ □ M），横排、任意角度旋转、竖排、尺寸/引线标注与炸开的标注块。
- 写回按识别墨迹 1:1 尺寸原位生成，不随框选矩形拉伸；宽度因子有下限（默认 0.75），避免过度压缩字宽与字间距。
- 按识别内容区分字体：含中文用中文样式（默认宋体），纯英文/数字/符号用英文样式（默认 Arial），可在设置中切换 SHX 字体。
- 预览支持左右对比分屏，右侧只绘制识别框，悬停查看识别文本，双击原位编辑；确认后写回并记录写回清单，可两步清理源图元。
- 设置与清理均有中文对话框，无需手改 JSON 或记命令。
