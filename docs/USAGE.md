# OcrCad 使用说明

适用版本：v0.6（ZWCAD 2026 zh-CN / Windows x64；Worker 自包含，无需另装 .NET）。

## 1. 安装与加载

发布目录由 `scripts\pack.ps1` 生成，保持如下结构（`Worker` 与宿主 DLL 目录同级或上一级可被自动找到）：

```
<安装目录>\
├─ ZwCad2026\
│  ├─ OcrCad.Host.ZwCad.dll
│  └─ OcrCad.Core.dll
└─ Worker\
   ├─ OcrCad.Worker.exe
   ├─ models\v5\*.onnx 与词典
   └─ ...（自包含运行时与识别/纠错模型，约 320 MB）
```

步骤：

1. 将整个 `deploy` 文件夹复制到本机固定位置（例如 `C:\OcrCad\`），不要拆散 `ZwCad2026` 与 `Worker` 的相对位置。
2. 启动 ZWCAD 2026，打开一张图纸。
3. 命令行执行 `NETLOAD`，选择 `...\ZwCad2026\OcrCad.Host.ZwCad.dll`。
4. 加载成功后出现 **OCR** Ribbon 页签（按钮：识别文字 / 设置 / 清理源图元 / 信息，均带图标）。
   - 重复 `NETLOAD` 不会产生重复页签；若页签未出现，执行 `OCRTEXT_RIBBON` 重建。
   - Worker 默认按 `adapter目录\Worker`、`..\Worker`、`..\..\Worker` 查找；也可在 `settings.json` 设置 `workerPath`，或设置环境变量 `OCRCAD_WORKER` 指向 `OcrCad.Worker.exe`。

## 2. 典型流程（先核对，再清理）

1. 点击 Ribbon **识别文字**，或命令行输入 `OCRTEXT`。
2. 按提示依次指定框选矩形两个对角点（`请指定 OCR 区域第一个角点:` / `请指定对角点:`）。
   - 矩形在当前 UCS 下记录；识别范围与写回范围就是该矩形。
3. 等待处理，命令行会以中文依次显示 `区域`、`场景`、`识别进程`、`渲染`、`识别`、`版面`、`写入`、`拟合` 信息。
4. 弹出 **OCR 预览** 窗口（`showPreview=true` 时）：
   - 不再显示右侧文字列表：识别结果以红字直接绘制在各识别框的对应位置，字号随识别框高度缩放（默认不再偏大）。
   - 绿框正常、橙框「需确认」、灰框不写回；蓝色虚线框为「未写回」的原始检测。
   - 单击文字选中，双击原位编辑文本，右键菜单可切换「写回此文字」；竖排块可在右键菜单切换为横排（`Row`）；悬停提示显示序号、角色标签（如「尺寸标注」）、排版类型与置信分。
   - 识别阶段默认启用文字纠错（内置开源 pycorrector MacBERT4CSC 模型，离线运行）：只替换中文错别字，不修改数字、英文字母大小写与符号。
   - 点击 **确认并写入** 按编辑结果写回；点击 **取消** 或关闭窗口则不写入。
5. 写回：在图层 `OCR_TEXT`、文字样式 `OCR_STYLE` 上创建逐行 `DBText`/`MText`（直立竖排默认逐字 `DBText`），颜色随层。
   - 写回文字按识别框原位 1:1 尺寸生成（不随框选矩形拉伸），FitSolver 逐行读取实测外接框并校正字高与宽度因子，命令行报告拟合轮数、`与识别框偏差 U/V` 与校验方式 `readback` / `analytic`。
   - 写回阶段不删除任何源图元；命令行会提示可在核对后执行 `OCRTEXT_CLEAN`。
6. 核对文字后执行 `OCRTEXT_CLEAN`：
   - 仅处理当前图纸最近一次写回清单（`%APPDATA%\OcrCad\sessions\ZwCad2026\last_write.json`）中记录的源句柄。
   - 删除前逐个校验：句柄存在、图层未锁定、指纹（类别+外接框）未变化；不匹配的跳过并在命令行列出原因。
   - 整个删除在一个事务内完成，可用 `U` 撤销。
7. 需要整体重来时，对写回操作执行 `U` 即可撤销本次创建的实体。

## 3. 命令一览

命令名在所有宿主上一致（大小写不敏感）：

| 命令 | 说明 |
|---|---|
| `OCRTEXT` | 框选区域 → 渲染/OCR/版面/标注归一化 → 预览（可选）→ ExactFit 写回并记录清单 |
| `OCRTEXT_SETTINGS` | 若 `settings.json` 不存在则写出默认配置，并打印当前生效值与文件路径 |
| `OCRTEXT_CLEAN` | 校验并删除最近一次清单中的源图元（跳过已修改/被锁定的） |
| `OCRTEXT_INFO` | 打印适配器/宿主版本、能力、Worker 路径与 ping、设置/日志路径、Ribbon 状态 |
| `OCRTEXT_RIBBON` | 重建 OCR Ribbon 页签 |

## 4. 设置文件 `%APPDATA%\OcrCad\settings.json`

首次执行 `OCRTEXT_SETTINGS` 会生成默认文件；修改后**下一次** `OCRTEXT` 生效。

```json
{
  "engine": "rapidocr",
  "lang": "ch",
  "targetLongSidePx": 3000,
  "layer": "OCR_TEXT",
  "textStyle": "OCR_STYLE",
  "textStylePreset": "ttf-simsun",
  "showPreview": true,
  "confidenceThreshold": 0.35,
  "workerPath": "",
  "verticalMode": "perChar",
  "textCorrection": true,
  "textCorrectionThreshold": 0.7,
  "debugText": false,
  "previewOwnerHook": 1,
  "fontCalibration": { "inkHeightRatio": 0.85 },
  "symbolMap": {}
}
```

| 字段 | 默认 | 说明 |
|---|---|---|
| `engine` | `rapidocr` | `rapidocr` 默认；`tesseract` 改用本机 Tesseract CLI；`none` 仅渲染不识别（调试） |
| `lang` | `ch` | 识别语言；RapidOCR 使用随包中文中英模型；Tesseract 回退时传入语言（缺省 `chi_sim+eng`） |
| `targetLongSidePx` | 3000 | 渲染目标长边像素（Worker 限制 500–6000）；极长区域自动分块（30% 重叠） |
| `layer` / `textStyle` | `OCR_TEXT` / `OCR_STYLE` | 写回图层与文字样式，不存在时自动创建 |
| `textStylePreset` | `ttf-simsun` | `ttf-simsun`（宋体 TrueType）；`shx-gb`（`gbenor.shx` + `gbcbig.shx`） |
| `showPreview` | true | false 时无界面直接写回（自动化/批处理） |
| `confidenceThreshold` | 0.35 | 低于此分数标记 `needsConfirm` |
| `workerPath` | 空 | 指定 `OcrCad.Worker.exe` 路径；空则自动查找 |
| `verticalMode` | `perChar` | 直立竖排写回方式；`mtextVertical` 为可选单实体竖排（需宿主支持标志） |
| `textCorrection` | true | true 时用内置开源中文纠错模型（pycorrector MacBERT4CSC ONNX）纠正识别文本；仅替换中文单字，不改数字/字母大小写/符号 |
| `textCorrectionThreshold` | 0.7 | 纠错置信度阈值（0–1）；越大越保守、越少改动 |
| `debugText` | false | true 时把 OCR 文本写入日志（默认日志只记录数量/耗时） |
| `previewOwnerHook` | 1 | 1 让预览窗归属 CAD 主窗并随之最小化；0 关闭归属（调试用） |
| `fontCalibration.inkHeightRatio` | 0.85 | 文字实际墨迹高度/文字高度比例；可按 `OCR_STYLE` 实测微调 |
| `symbolMap` | `{}` | 追加符号替换，如 `{ "φ": "Φ", "%%c": "Φ" }` |

## 5. 日志与清单

- 日志：`%APPDATA%\OcrCad\logs\ocrcad-yyyyMMdd.log`（数量、耗时、偏差与跳过原因；`debugText=true` 才含文本）。
- 写回清单：`%APPDATA%\OcrCad\sessions\ZwCad2026\last_write.json`，记录 `dwgPath`、区域、`written`、`source`、`sourceFingerprints`、`blocks`。
- 预览窗测试模式（仅自动化用）：环境变量 `OCRCAD_PREVIEW_AUTOCLOSE_MS` 让预览自动关闭，`OCRCAD_PREVIEW_AUTO_CANCEL=1` 模拟取消。

## 6. 常见问题

| 现象 | 处理 |
|---|---|
| `Sidecar unavailable` / `worker not found` | 确认 `deploy\Worker\OcrCad.Worker.exe` 与 `ZwCad2026` 相对位置正确，或设置 `workerPath`/`OCRCAD_WORKER` |
| `OCR: 0 items` | 区域过小/过空；查看 `Render` 尺寸、`lowDensity` 与 `ocr failed` 警告；确认 `Worker\models\v5` 下模型文件完整 |
| 预览窗不弹出 | `showPreview` 是否为 true；查看命令行 `Preview unavailable` 警告（此时会跳过预览继续写回） |
| `Fit deviation exceeds tolerance` | 字体度量与校准差异较大；检查 `fontCalibration.inkHeightRatio`，或检查文字样式字体；仍可用 `U` 撤销 |
| `OCRTEXT_CLEAN` 跳过句柄 | 句柄被修改或指纹不可核实时按安全策略跳过；跳过原因在命令行与日志列出 |
| ZWCAD 2026 无 Ribbon | 执行 `OCRTEXT_RIBBON`，或直接用命令行 `OCRTEXT`（不依赖 Ribbon） |
| 中文显示 `?` | 确认 `OCR_STYLE` 使用宋体 TrueType（`ttf-simsun`）或 SHX 预设 `shx-gb` |
| 需要 Tesseract 回退 | 安装 Tesseract 5（chi_sim）并加入 PATH，或设置 `OCRCAD_TESSERACT` 指向 `tesseract.exe`；默认 RapidOCR 缺失时会自动尝试 |

## 7. 开发者验证（无需 CAD）

```powershell
# 构建 + Core/Worker 测试 + FakeHost 冒烟
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1

# 发布自包含 Worker 到 deploy\Worker（含模型）并校验
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\pack.ps1

# 单独运行一致性/部署校验（Python 3）
python tools\check_commands.py
python tools\verify_deploy.py --deploy deploy

# 无 CAD 端到端（真实 Worker）
tests\FakeHost\bin\Release\net8.0\OcrCad.FakeHost.exe --worker deploy\Worker\OcrCad.Worker.exe
```

当前已验证：`Core.Tests` 70 项、`Worker.Tests` 41 项全部通过，FakeHost 在源码 Worker 与 `deploy\Worker` 自包含发布版上均 PASS。

## 8. 已知限制

- 未在 ZWCAD 2026 图形界面会话中做 `NETLOAD`/Ribbon/真实图纸冒烟；`ReliableExtents` 与 `TextStyleVertical` 能力标志保持关闭，需实机确认后再启用。
- 尚无 20 组真实 PDF→DWG 样本，88%/80% 准确率指标未实测；仅完成合成渲染中英文与 8° 倾斜样张识别验证。
- `OCRTEXT_CLEAN` 只处理当前图纸最近一次清单，没有历史会话交互选择。
- 识别过程不流式发送 `progress` 帧；取消通过命名事件在分块之间生效。
- 近 45° 且横纵缩放比例不同的文字块采用近似尺寸求解；等比缩放精确。
- 极端长宽比区域分块合成时，块偏移取整可能带来不超过 0.5 像素的坐标误差。
