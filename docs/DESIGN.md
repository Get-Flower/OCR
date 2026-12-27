# CAD Text Restoration (OCR) Plugin — Design Specification

- Status: v0.9.1 (M0–M5 implemented and verified on this machine except live ZWCAD GUI smoke and real-corpus accuracy; ZWCAD-first)
- Scope: 识别 PDF→DWG 转换产生的矢量散线文字，按识别框原位 1:1 尺寸逐行写回可编辑文字实体（不随框选矩形拉伸）；ZWCAD 为主宿主，其余 CAD 保留适配接口
- Workspace: `L:/ocr`
- Naming rule: 所有目录、文件、类型、命令名均为英文；源码注释全英文

## Revision History

| Version | Change |
|---|---|
| v0.1 | Initial single-host (AutoCAD) design; open questions Q1–Q7 |
| v0.2 | Confirmed: vector strokes only; ExactFit; per-line entities; two-step `OCRTEXT_CLEAN`; vertical text and annotation text added; host-agnostic Core + host adapters; rendering and preview moved to a sidecar process |
| v0.3 | ZWCAD 2026 as the only first-release host (probed on this machine: `E:\zwcad\1`, managed APIs are .NET Framework 4.7 → adapter `net48`); other CADs keep interfaces only (`Host.Template` + frozen ports); all remaining defaults fixed to the recommended option (native Ribbon, per-char vertical default, TrueType CJK text style, self-contained worker) |
| v0.4 | M0 skeleton built and verified: metadata dump of ZWCAD 2026 corrected the Ribbon namespace to `ZwSoft.Windows` (ZdWindows.dll) and `ICommand.CommandHandler` binding; ZWCAD-specific names isolated in `HostAliases.cs` / `IHostQuirks`; all source identifiers and UI labels English; `build.ps1` / `pack.ps1` / `probe_host.py` / `verify_deploy.py` added |
| v0.5 | M1 Scene + Render built and verified: Worker SkiaSharp rasterizer (`RasterLayout`/`SkiaSceneRenderer`/`StrokeRasterizer`/`OccluderPainter`) with adaptive density (1.5× re-render below 22 px glyph median, 24 MP and 9000 px guards, 2× bicubic upscale + `lowDensity` flag), `Binarizer` connected-component median, `render_ocr` enabled with PNG payload; Core `WorkerProtocol` request builder/response parser and pipeline render stage/reporting; ZWCAD `ZwQuirks` hatch loops (polyline + curve loops) and adaptive spline sampling; `HostSceneSource` adds heavy polylines, Solid/Trace, Xline/Ray; `Worker.Tests` (16 tests) with golden PNG fixtures; deploy package re-verified with self-contained worker (~100 MB incl. SkiaSharp). Live ZWCAD host smoke (NETLOAD / ribbon / real region) and `ReliableExtents` / `TextStyleVertical` flag confirmation remain pending on a GUI session |
| v0.6 | M2–M5 implemented: Core layout (`OrientationGrouper`, `LayoutEngine` rows/rotated lines/`VerticalDetector` upright columns), annotation chain (`SymbolMap`, `RoleClassifier`, `AnnotationNormalizer` with numeric-context fixes and `\S` tolerance stack merge), ExactFit (`FitPlanner` oriented-AABB solve, `FitSolver` read-back corrections ≤2 rounds / analytic fallback), write-back escaping and manifest (`SessionManifest`, `OCRTEXT_CLEAN` fingerprint validation); Worker preprocessing (`PixelMask`, long-line/arrowhead/noise removal, 1 px hardening, projection-variance orientation + 1° deskew, rotation forward/inverse quad mapping), RapidOCR PP-OCRv5 Chinese+English ONNX engine (`ch_PP-OCRv5_rec_mobile.onnx` + `ppocrv5_dict.txt` shipped under `models/v5`), Tesseract CLI fallback with TSV parser, 10% overlap tiling with IoU/text dedup, WPF preview window (STA, owner HWND, editable blocks, auto-close env for tests); Core preview protocol and pipeline preview edits; `OcrCad.Host.Template` compiling alias sample + `tools/check_commands.py`; worker timeout kills/restarts pipe, cancellation event checked between tiles, `verify_deploy.py` checks OCR models. Tests: Core.Tests 67, Worker.Tests 33 (OCR Latin+CJK, skewed-text deskew with quad inverse mapping, preprocessing, tiling, preview round trip, hardening); `Settings.Save` persists the default file from `OCRTEXT_SETTINGS`, `previewOwnerHook` and `debugText` are wired; usage guide in `docs/USAGE.md`. Known gaps: live ZWCAD 2026 GUI smoke / capability flag confirmation still pending; real PDF→DWG 20-region accuracy corpus unavailable (only synthetic rendered text verified); `OCRTEXT_CLEAN` targets the latest manifest of the active drawing (no interactive session picker); progress frames are not streamed |
| v0.7 | Ribbon simplified to three buttons (`识别文字` / `设置` / `清理源图元`): the Info button and its icons are removed (`OCRTEXT_INFO` stays command-line only); `设置` opens a modal WPF settings dialog (`Ui/SettingsWindow.cs`, common options only, advanced JSON keys preserved) that saves and rebuilds the pipeline immediately (`CommandFacade.ApplySettings`); `清理源图元` opens a modal confirmation dialog (`Ui/CleanWindow.cs`) backed by `OcrPipeline.PeekClean()` showing manifest drawing/time/counts/region plus document-match status, then runs `RunClean` after explicit confirmation and lists deleted/skipped results; non-STA hosts fall back to command-line behaviour; `Settings.Clone`, `CleanPreview` and related tests added |
| v0.8 | Defect-fix release: scene capture fixes (ellipse axes no longer double-scaled, region tests in UCS frame so rotated UCS cannot record out-of-region OCRTEXT_CLEAN handles, hidden/frozen layer filtering, Xline/Ray handled before extents check, block attributes/dimension/leader/raster-image/wipeout/MLeader occluder handling); OCR quad reading direction preserved through inverse rotation and single-box vertical CJK columns promoted to `UprightColumn`; `OCRTEXT_CLEAN` command line runs directly while the ribbon button opens `CleanWindow`, `OCRTEXT_RIBBON` forces a rebuild and `DocumentCreated` retry hooked; numeric-context correction restricted to numeric runs (SR50/B1 etc. preserved), vertical MText uses `\P`, clean keeps only skipped handles in the manifest, extents read-back refreshes once per sweep and batches adjustments in one transaction; docs/preview hint aligned with 1:1 write-back |
| v0.9 | 写回质量与稳定性修复：识别检测框收紧到实际笔画墨迹范围（`InkBoxRefiner`，检测框原高度约 1.4–1.9 倍），写回文字尺寸与原文字一致；FitSolver 宽度因子下限 `minWidthFactor`（默认 0.75，设置窗口可调），不再过度压缩字宽与字间距；按识别内容区分中/英文字体样式（含中文用 `OCR_STYLE` 宋体，纯英文/数字/符号用 `OCR_STYLE_EN` Arial，可配置 `textStyleEn` / `textStylePresetEn` 及 SHX 预设）；旋转 UCS 或旋转块链下场景/遮挡框改用变换副本精确外接框并保留 WCS 预筛；清理清单只保留仍存在的跳过句柄（已不存在句柄移除），无活动图纸时不再误删清单；OCR 文本中的字面 `\P` 在 MText 中转义；`OCRTEXT_RIBBON` 在旧页签无法移除时报失败；测试 Core.Tests 95、Worker.Tests 45 全部通过 |
| v0.9.1 | 修复与预览优化：预处理剔除斜向细长引线/尺寸线与空心三角箭头（引线箭头不再被误识别为多余字符导致写回文字变长）；预览右侧只绘制文字框、不叠加红字，悬停提示显示识别文本，双击编辑框字号固定 13px 不随视口缩放；README 改为中文；测试 Core.Tests 95、Worker.Tests 49 全部通过 |

---

## 1. Confirmed Decisions

| # | Decision | Consequence for design |
|---|---|---|
| D1 | 输入是 **PDF 转 DWG 的矢量散线**（LINE/LWPOLYLINE/ARC/SPLINE/HATCH 构成的文字笔画），不是扫描底图 | 渲染主路径 = "宿主取场景 → Sidecar 矢量光栅化"；底图裁剪/Plot 兜底不列入 v1 |
| D2 | 框选范围即识别范围；**写回文字按识别框原位 1:1 尺寸生成**（不随框选矩形拉伸） | `ExactFit` 为唯一默认实现（`ku = kv = 1`，逐行回读校正字高/宽度因子）；InkFit 仅作内部调试模式 |
| D3 | 写回为**逐行实体** | 每条识别行 → 一个 `DBText`/`MText`；竖排直立字按列分组、默认逐字实体 |
| D4 | **两步清理**：先核对写回结果，再执行 `OCRTEXT_CLEAN` | 写回阶段不删除任何源图元；清理只删会话清单内仍有效的 handle |
| D5 | 需要**竖排文字**与**标注类文字**识别 | 版面层新增方向分组、竖排检测（旋转整行 / 直立列）；新增角色分类与标注归一化链 |
| D6 | 结构优秀、**适配各种 CAD** | 六边形架构：Core 零宿主依赖；`HostBridge` 共享源码 + 每宿主薄适配器；成像/OCR/预览全部移入 Sidecar 进程 |
| D7 | **ZWCAD 为主宿主，首发只做 ZWCAD**；AutoCAD / GstarCAD / BricsCAD 只保留接口 | Core 端口与 `HostBridge` 契约冻结；`OcrCad.Host.ZwCad`（net48）完整实现；提供 `OcrCad.Host.Template` 作为未来适配器骨架，新宿主不改 Core |
| D8 | 其余取最优方案（本文档直接作为定案） | ZWCAD 用原生 .NET Ribbon API；直立竖排默认逐字 DBText；默认文字样式 `OCR_STYLE` = 宋体 TrueType（可切 SHX 预设）；Worker 自包含发布；预览窗随 Worker 常驻 |

No open items remain. Defaults fixed in D8 can be changed through `settings.json` without code changes.

---

## 2. Requirements and Scope

### 2.1 User flow

```
Click Ribbon icon "识别文字" (or type OCRTEXT)
  -> pick corner 1, pick corner 2 (region = recognition range = write-back range)
  -> plugin collects a host-neutral Scene of everything inside the region (selection UCS, 2D)
  -> sidecar: rasterize Scene -> preprocess -> OCR (rows, rotated rows, vertical columns, annotations)
  -> core: orientation groups -> layout -> annotation normalization -> ExactFit plan
  -> sidecar preview window (out-of-process WPF): bitmap + boxes + editable rows -> confirm
  -> single transaction: create per-line TEXT/MTEXT on OCR_TEXT layer -> commit
  -> read back extents -> written union AABB matches the OCR-detected ink union (1:1 at the detected position), <= 2 correction rounds
  -> report deviation; source entities untouched
  -> optional second step: Ribbon "清理源图元" dialog (or OCRTEXT_CLEAN) shows the manifest and removes recorded source handles after confirmation
```

### 2.2 In scope (v1)

- **ZWCAD 2026 zh-CN**（本机实测安装于 `E:\zwcad\1`；托管 API 目标框架为 .NET Framework 4.7 → 适配器 `net48`）。AutoCAD / GstarCAD / BricsCAD 只保留端口与适配模板，不在首发范围。
- Chinese/English/digits, engineering symbols (`Φ R ± ° × ≤ ≥ □ M`), horizontal, arbitrarily rotated, vertical (both kinds), dimension/leader annotations, exploded dimension anonymous blocks.
- ExactFit write-back, per-line entities, preview/edit, two-step cleanup, full undo.

### 2.3 Out of scope (v1)

- Scanned raster underlays, handwriting, mirrored text, table-structure reconstruction, semantic re-association to dimension objects, deletion implied by write-back.

---

## 3. Architecture Overview

Style: **Ports & Adapters (hexagonal) + Sidecar**. Three deployable units; one dependency rule: `Core` has **zero** references to any CAD API, UI framework, or imaging library.

```
┌──────────────────── Host adapter (in-process; ZWCAD first, Template for others) ────────────┐
│ OcrCad.Host.ZwCad (net48, ZWCAD 2026) · OcrCad.Host.Template (AutoCAD/GstarCAD/BricsCAD)    │
│  HostInfo · RibbonAdapter · CommandRegistrar · IHostQuirks                                   │
│  ┌────────────────────── HostBridge (shared source, compiled per host via aliases) ───────┐ │
│  │ HostSession · SceneReader · TextEmitter · ExtentsProbe · SourceEraser · StyleServices  │ │
│  └─────────────────────────────────────────────────────────────────────────────────────────┘ │
│  implements ports: IRegionPicker · ISceneSource · ITextEmitter · IExtentsProbe · ...         │
└───────────────────────────────────────────────┬──────────────────────────────────────────────┘
                                                │ ports (interfaces over pure .NET types)
┌───────────────────────────────────────────────▼──────────────────────────────────────────────┐
│ OcrCad.Core  (netstandard2.0 — host-free, UI-free, imaging-free, unit-testable)              │
│  Pipeline · Geometry (Pt2/Mat2/OrientedRect/Affine2) · Scene model                           │
│  Layout    · OrientationGrouper · RowClusterer · ColumnClusterer · VerticalDetector          │
│  Annotation· RoleClassifier · AnnotationNormalizer · ToleranceParser · SymbolMap             │
│  Fit       · FitPlanner · FitSolver · FontCalibration                                        │
│  Sidecar   · WorkerClient (named pipe) · WorkerLocator · Protocol                            │
│  Diagnostics · Settings · SessionManifest                                                    │
└───────────────────────────────────────────────┬──────────────────────────────────────────────┘
                                                │ named pipe, length-prefixed frames (JSON + PNG)
┌───────────────────────────────────────────────▼──────────────────────────────────────────────┐
│ OcrCad.Worker  (net8.0-windows, out-of-process sidecar: imaging + OCR + preview UI)          │
│  Render (SkiaSharp rasterizer) · Imaging (binarize/morph/deskew/tile)                        │
│  Ocr (RapidOCR default, Tesseract fallback) · Preview (WPF window, STA thread)               │
└──────────────────────────────────────────────────────────────────────────────────────────────┘
```

Why this split is the right structure here:

1. **The hard, error-prone code is pure and testable.** Layout, annotation normalization, fit math and protocol are host-free and run under xUnit plus a `FakeHost` console with no CAD installed.
2. **Imaging never enters the host process.** SkiaSharp / ONNX / WPF live in `OcrCad.Worker` (`net8.0-windows`), so adapters stay pure BCL and compile for `net48`, `net8`, `net10` alike. No `System.Drawing.Common` TFM puzzles, no WPF-on-net48, no STA/MTA mixing with the CAD UI thread.
3. **A new CAD = one thin adapter.** Core, Worker, tests and fixtures stay untouched.
4. **Failure isolation.** OCR crash, model corruption or preview failure never takes down the CAD session; the worker restarts on demand.

### 3.1 Responsibility split

| Concern | Owner | Reason |
|---|---|---|
| Pick region, read entities, create entities, read extents, delete handles | Host adapter | Only the host can touch the database |
| Scene → bitmap rasterization | Worker (SkiaSharp) | Identical output on every CAD; unit-testable from JSON scene; testable without CAD |
| Preprocess, OCR, rotation/deskew hints | Worker | Native/model dependencies isolated |
| Row/column clustering, vertical detection, annotation normalization, fit plan | Core | Deterministic pure logic; golden tests |
| Preview window | Worker (WPF, owner HWND = CAD main window) | No UI dependency inside CAD; identical across hosts |
| Transaction/undo, manifest | Host adapter, orchestrated by Core | Host transaction semantics |

### 3.2 Process & protocol rules

- One worker instance per host process, launched lazily on the first `OCRTEXT`, kept warm; pipe name `OcrCad.Worker.<pid>.<token>` (token passed as argument). One worker serves all CADs on the machine.
- Worker location: `deploy/Worker/OcrCad.Worker.exe` relative to the adapter DLL (`settings.json` `workerPath` overrides).
- Framing: 4-byte little-endian length + UTF-8 JSON header + optional binary payload (PNG). Requests carry `id`; long jobs emit `progress` and accept `cancel`.
- Timeouts: 30 s per OCR call, 300 s idle exit; timeout/disconnect → kill, restart once, then fail with an explicit message.
- Worker publish: `net8.0-windows` self-contained by default (no prerequisites; ~120–160 MB folder), framework-dependent as an option.

---

## 4. Solution Layout

```
L:/ocr/
├─ docs/
│  └─ DESIGN.md
├─ src/
│  ├─ Directory.Build.props            # host SDK dirs, per-TFM refs, artifacts root
│  ├─ Directory.Packages.props         # central package versions
│  ├─ OcrCad.sln
│  ├─ Core/                            # netstandard2.0 (BCL + System.Text.Json only)
│  │  ├─ Geometry/       Pt2.cs, Vec2.cs, Mat2.cs, Affine2.cs, Rect2.cs, OrientedRect.cs, Polygon2.cs
│  │  ├─ Scene/          Scene.cs, ScenePrimitive.cs, Stroke.cs, Fill.cs, Occluder.cs, SceneStats.cs
│  │  ├─ Layout/         OrientationGrouper.cs, RowClusterer.cs, ColumnClusterer.cs,
│  │  │                  VerticalDetector.cs, ReadingOrder.cs, TextBlock.cs, LayoutResult.cs
│  │  ├─ Annotation/     TextRole.cs, RoleClassifier.cs, AnnotationNormalizer.cs,
│  │  │                  ToleranceParser.cs, SymbolMap.cs, NumericSanity.cs
│  │  ├─ Fit/            FitMode.cs, FitTarget.cs, FitPlanner.cs, FitSolver.cs, FontCalibration.cs
│  │  ├─ Pipeline/       OcrPipeline.cs, PipelineOptions.cs, PipelineEvents.cs, WriteReport.cs
│  │  ├─ Ports/          ICadHost.cs, IHostDocument.cs, IRegionPicker.cs, ISceneSource.cs,
│  │  │                  ITextEmitter.cs, IExtentsProbe.cs, ISourceEraser.cs, IStyleServices.cs,
│  │  │                  IProgressSink.cs, IUserMessenger.cs, IHostLogger.cs
│  │  ├─ Sidecar/        WorkerClient.cs, Protocol.cs, WorkerLocator.cs, WorkerProcess.cs, Frames.cs
│  │  └─ Diagnostics/    Settings.cs, SessionManifest.cs, Log.cs, Crc.cs
│  ├─ HostBridge/                      # shared source compiled INTO each host adapter (alias-based)
│  │  ├─ HostSession.cs                # documents, transactions, locking, UCS, space
│  │  ├─ SceneReader.cs                # entity traversal -> Scene (blocks, hatches, splines flattened)
│  │  ├─ TextEmitter.cs                # TextSpec -> DBText/MText + attributes
│  │  ├─ ExtentsProbe.cs               # read back extents per handle
│  │  ├─ SourceEraser.cs               # delete handles with validity checks
│  │  ├─ StyleServices.cs              # layer / text style ensure
│  │  ├─ CommandFacade.cs              # OCRTEXT / OCRTEXT_SETTINGS / OCRTEXT_CLEAN / OCRTEXT_INFO bodies
│  │  └─ HostBootstrap.cs              # composition root per host
│  ├─ Hosts/
│  │  ├─ OcrCad.Host.ZwCad/            # net48 — ONLY first-release host (ZWCAD 2026, E:\zwcad\1)
│  │  │  ├─ HostAliases.cs             # global using AcDb = ZwSoft.ZwCAD.DatabaseServices; ...
│  │  │  ├─ HostInfo.cs                # ZWCAD 2026, zh-CN, capability flags
│  │  │  ├─ ZwQuirks.cs                # IHostQuirks implementation for ZWCAD
│  │  │  ├─ ZwRibbonAdapter.cs         # ZwSoft.Windows ribbon (ComponentManager.Ribbon)
│  │  │  ├─ Commands.cs                # [CommandMethod] shells + IExtensionApplication
│  │  │  ├─ Ui/                        # modal WPF dialogs: SettingsWindow, CleanWindow, CommandDialogs, UiKit
│  │  │  └─ OcrCad.Host.ZwCad.csproj   # HostDirZwCad default E:\zwcad\1
│  │  ├─ OcrCad.Host.Template/         # not built; skeleton + alias sample for future hosts
│  │  └─ OcrCad.Host.Reference/        # netstandard2.0 compile-only adapter for Core contract tests
│  ├─ Worker/
│  │  └─ OcrCad.Worker/                # net8.0-windows (UseWPF for Preview only)
│  │     ├─ Program.cs, PipeServer.cs, Session.cs (protocol parse + render_ocr handler)
│  │     ├─ Render/      RasterLayout.cs, RenderModels.cs, SkiaSceneRenderer.cs, StrokeRasterizer.cs, OccluderPainter (in StrokeRasterizer.cs)
│  │     ├─ Imaging/     Binarizer.cs (threshold + connected components); LineRemover/Morphology/Deskew/Tiler/ArrowFilter in M3
│  │     ├─ Ocr/         IOcrBackend.cs, RapidOcrBackend.cs, TesseractBackend.cs, OcrRouter.cs
│  │     └─ Preview/     PreviewWindow.xaml, PreviewViewModel.cs, OverlayCanvas.cs, OwnerHook.cs
├─ tests/
│  ├─ Core.Tests/                      # net8.0 xUnit — geometry, layout, vertical, annotation, fit math
│  ├─ Worker.Tests/                    # net8.0 xUnit — scene->png golden, OCR fixtures, protocol
│  ├─ FakeHost/                        # net8.0 console host: JSON scene/region in, write-plan JSON out
│  └─ fixtures/                        # scenes, PNGs, expected layouts per category
├─ tools/
│  ├─ probe_host.py                    # registry + TFM scan of installed CADs -> host-matrix.json
│  ├─ check_commands.py                # [CommandMethod] names == ribbon catalog == commands.json
│  └─ verify_deploy.py                 # deploy completeness, TFM vs host, no host DLLs copied
└─ build/
   ├─ scripts/  build.ps1, pack.ps1, publish_worker.ps1
   └─ deploy/   ZwCad2026/, Worker/, menus/
```

Dependency rules (code review + `verify_deploy.py`):

- `Core` → BCL + `System.Text.Json` only.
- `HostBridge` → `Core` + host SDK types via aliases; never referenced as an assembly, only `<Compile Include>`-linked into adapters.
- Host adapters → `Core` + `HostBridge` source + host SDK (`Private=false`).
- `Worker` → no reference to `Core` or any host assembly; protocol DTOs are duplicated and kept aligned by contract tests.
- No adapter references WPF/WinForms/Skia/ONNX.

---

## 5. Host Adaptation Layer

### 5.1 Primary host: ZWCAD 2026 (verified on this machine)

Probed on 2026-12-22: ZWCAD 2026 zh-CN is installed at `E:\zwcad\1\` (registry `HKLM\SOFTWARE\ZWSOFT\ZWCAD\2026\zh-CN`, `Location = E:\zwcad\1\`). Managed assemblies present and their TFM metadata:

| Item | Value |
|---|---|
| Install dir | `E:\zwcad\1\` (default `HostDirZwCad` in `Directory.Build.props`) |
| API namespaces | `ZwSoft.ZwCAD.ApplicationServices` / `.DatabaseServices` / `.EditorInput` / `.Runtime` / `.Geometry` / `.Windows` |
| Managed refs (all `Private=false`, `PlatformTarget=x64`) | `ZwDatabaseMgd.dll`, `ZwDatabaseMgdBrep.dll`, `ZwManaged.dll`, `ZcWindows.dll`, `ZdWindows.dll`, `ZwGeoManaged.dll` |
| Host TFM (probed) | `ZcWindows.dll`, `ZdWindows.dll`, `ZwGeoManaged.dll` → `.NETFramework,Version=v4.7`; `ZWCAD.exe` is a native host loading the CLR via ZRX → **adapter `net48`** |
| Ribbon API | `ZwSoft.Windows` from `ZdWindows.dll` (metadata-verified): `ComponentManager.Ribbon`, `RibbonControl`, `RibbonTab`, `RibbonPanelSource`, `RibbonPanel`, `RibbonButton`, `RibbonItemSize` (`Standard`, `Large`); `RibbonButton.CommandHandler` takes `System.Windows.Input.ICommand`; `ZwSoft.ZwCAD.Windows.RibbonCommandHandler` exists but has only a parameterless ctor. `ZwSoft.ZwCAD.Customization` (ZcCui.dll) is the CUI customization model, not the runtime Ribbon. |
| Adapter project | `OcrCad.Host.ZwCad` (`net48`, x64, references `PresentationCore` / `PresentationFramework` / `WindowsBase`), `Commands.cs` uses `ZwSoft.ZwCAD.Runtime.CommandMethod` and `IExtensionApplication` |
| ZWCAD name differences | `Polyline` (not `LwPolyline`), `ZwSoft.ZwCAD.Colors.Color` / `ColorMethod`, `ZwSoft.ZwCAD.GraphicsInterface.FontDescriptor`, `TextHorizontalMode` / `TextVerticalMode`, `Ellipse.StartParam` / `EndParam` — isolated in `HostAliases.cs` and `ZwQuirks.GetEllipseParameters` |

### 5.2 Future hosts (interface only — not built in the first release)

The Core ports, `HostBridge` alias pattern, capability flags and `OcrCad.Host.Template` stay in place so a new host is additive. Namespaces below are the public, documented API surfaces of those hosts; TFM must be confirmed by `tools/probe_host.py` on a machine that has the host installed.

| Host | API namespaces | Managed refs | TFM (expected) | Status |
|---|---|---|---|---|
| AutoCAD 2021–2024 / 2025–2026 / 2027 | `Autodesk.AutoCAD.*`, `Autodesk.Windows` | acmgd, acdbmgd, accoremgd, AdWindows, AcWindows | `net48` / `net8.0-windows` / `net10.0-windows` | not built; alias sample in Template |
| GstarCAD (2022+) | `GrxCAD.*` | GstarCAD .NET SDK assemblies from install dir | probe decides | not built |
| BricsCAD V24–V27 | `Bricscad.*` (AutoCAD-compatible BRX .NET API) | BRX managed assemblies (BrxMgd family) | `net48` / `net8.0-windows` (probe) | not built |

`tools/probe_host.py` scans registry install paths + host managed DLLs for `TargetFrameworkAttribute` strings; its output (`host-matrix.json`) is checked in and consulted before any new adapter is created.

### 5.3 Bridge pattern (share near-identical APIs, isolate real differences)

ZWCAD, GstarCAD and BricsCAD deliberately mirror the AutoCAD .NET object model (`Document`, `Database`, `Transaction`, `Editor`, `Entity`, `BlockReference`, `Hatch`, `Polyline`, `MText`, `DBText`, ...). Instead of four copies or a fragile reflection layer, `HostBridge` is **one source set compiled per host** using file-level aliases:

```csharp
// HostAliases.cs — OcrCad.Host.ZwCad (generated once, never edited by hand)
global using AcApp = ZwSoft.ZwCAD.ApplicationServices.Application;
global using AcSv  = ZwSoft.ZwCAD.ApplicationServices;
global using AcDb  = ZwSoft.ZwCAD.DatabaseServices;
global using AcEd  = ZwSoft.ZwCAD.EditorInput;
global using AcGe  = ZwSoft.ZwCAD.Geometry;
global using AcRi  = ZwSoft.ZwCAD.Runtime;
```

Bridge source uses only alias names (`AcDb.BlockReference`, `AcEd.PromptCornerOptions`, ...). Genuine differences go behind a capability-gated hook implemented per adapter:

```csharp
public interface IHostQuirks
{
    bool HasReliableExtentsBeforeRegen { get; }
    void OnBeforeExtentsRead(AcSv.Document doc);
    bool TryReadHatchLoops(AcDb.Hatch hatch, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map, double toleranceUnits, List<List<Pt2>> loops);
    bool TryGetSplinePoints(AcDb.Spline spline, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map, double toleranceUnits, List<Pt2> points);
}
```

Bridge is ~700–900 lines total; expected per-host quirks < 80 lines. A host whose API diverges still compiles because only its quirks change; a missing capability degrades (Section 5.4) instead of crashing.

### 5.4 Capability flags and degradation

```csharp
[Flags] public enum HostCapabilities
{
    None = 0, NativeRibbon = 1, CuiPartialMenu = 2, MText = 4, MTextWidthFactor = 8,
    TextStyleVertical = 16, ReliableExtents = 32, UnlockDocument = 64, ModelAndPaperSpace = 128
}
```

ZWCAD 2026 starting capability set: `NativeRibbon | MText | MTextWidthFactor | UnlockDocument | ModelAndPaperSpace`, plus `ReliableExtents` and `TextStyleVertical` after the M1 smoke checklist confirms them on the installed build; flags are data in `HostInfo`, not code paths.

| Capability | Used for | If missing |
|---|---|---|
| `NativeRibbon` / `CuiPartialMenu` | Ribbon panel | fall through: native ribbon → partial CUI menu → command line only |
| `MText` | multi-line / tolerance stacks / special chars | per-segment `DBText` |
| `TextStyleVertical` | upright vertical column as one MText | per-character `DBText` (default anyway) |
| `ReliableExtents` | read-back verification after commit | explicit regen via quirks; if still unreliable → analytic calibration, report `verified=analytic` |
| `UnlockDocument` | safe writes from ribbon callbacks | wrap writes in host lock API |
| `ModelAndPaperSpace` | region in layout space | restrict to model space, message user |

### 5.5 Ribbon strategy

- **ZWCAD (primary, native code-driven Ribbon)**: `ZwSoft.Windows` from `ZdWindows.dll`. `ComponentManager.Ribbon` → create or find `RibbonTab` with stable Id `OcrCad.Tab` → `RibbonPanelSource` / `RibbonPanel` titled "OCR 文字" → `RibbonButton` (Large: `识别文字`; Standard: `设置`, `清理源图元`). Each button's `CommandHandler` is an `ICommand` bound to the shared `Commands.Run*Safe()` dispatch, so the ribbon never duplicates command logic. The Info button is removed; `OCRTEXT_INFO` remains a command-line diagnostic only.
- **Dialogs (ZWCAD, net48 WPF, code-only)**: `Ui/SettingsWindow.cs` edits the common options (write-back layer, Chinese/English text style names and font presets, resolution, preview, correction and thresholds) on a `Settings.Clone()` draft; saving calls `CommandFacade.ApplySettings` which persists `settings.json` and rebuilds `HostContext.Pipeline` so the next OCRTEXT uses the new values. Advanced keys (`engine`, `lang`, `workerPath`, `symbolMap`, debug flags, calibration) stay untouched in JSON. `Ui/CleanWindow.cs` displays `OcrPipeline.PeekClean()` (manifest drawing, time, written/source counts, region, document-match state), requires explicit confirmation before `RunClean`, then lists deleted/skipped results. The ribbon clean button uses `Commands.RunCleanDialogSafe`; the command-line `OCRTEXT_CLEAN` shell calls `Commands.RunCleanSafe` directly without any dialog so scripts and batch jobs never block. Both dialogs are modal, owned by the CAD main window via `IHostWindowInfo.MainWindowHandle`, and fall back to command-line behaviour when the calling thread is not STA (`Ui/CommandDialogs.cs`).
- **Lifecycle safeguards (ZWCAD-specific)**:
  - `EnsureRibbon()` is idempotent — it first scans `ribbon.Tabs` for the `OcrCad.Tab` Id and returns when present, so double NETLOAD / reload never duplicates the tab.
  - Called from `IExtensionApplication.Initialize` inside try/catch; if ZWCAD has not initialized its Ribbon at that moment, it is retried on the `DocumentCreated` event (hooked in `HostBootstrap.Initialize`) and at each command entry until it succeeds.
  - `OCRTEXT_RIBBON` calls `RebuildRibbon()` which removes the existing OCR tab and rebuilds it from scratch; it is listed in `OCRTEXT_INFO` diagnostics. This is the escape hatch when a ZWCAD build creates the ribbon late or the user closed the tab.
  - Ribbon creation failure is logged once and degrades to command-line usage; the five commands stay registered regardless of ribbon state (`HostCapabilities.NativeRibbon` gates only the UI step).
- **Future hosts**: CUI partial menu (`menus/OcrCad.cui`) loaded through the host menu API, then command line; `OcrCad.Host.Template` carries the adapter skeleton and alias sample.
- **Portable command shells**: `CommandFacade` bodies are identical on every host; `Hosts/*/Commands.cs` holds only attribute shells and ZWCAD-only dialog routing:

```csharp
public sealed class Commands
{
    [AcRi.CommandMethod("OCRTEXT")]           public void OcrText()  => RunOcrTextSafe();
    [AcRi.CommandMethod("OCRTEXT_SETTINGS")]  public void Settings() => RunSettingsSafe();      // SettingsWindow, then CommandFacade.RunSettings fallback
    [AcRi.CommandMethod("OCRTEXT_CLEAN")]     public void Clean()    => RunCleanSafe();         // direct CommandFacade.RunClean (batch friendly)
    [AcRi.CommandMethod("OCRTEXT_INFO")]      public void Info()     => RunInfoSafe();          // command-line diagnostics only
    [AcRi.CommandMethod("OCRTEXT_RIBBON")]    public void Ribbon()   => RunRibbonSafe();        // force remove + rebuild
    // Ribbon clean button: Commands.RunCleanDialogSafe() -> CleanWindow, then CommandFacade.RunClean fallback
}
```

`tools/check_commands.py` verifies the five command names exist in every adapter, ZWCAD routes Settings through `CommandDialogs.ShowSettings`, keeps the ribbon clean dialog entry `Commands.RunCleanDialogSafe`, the dialog files exist, and the ribbon carries exactly Recognize/Settings/Clean (no Info button).

### 5.6 Core ports

```csharp
public interface ICadHost
{
    string HostId { get; }                       // "AutoCAD", "ZWCAD", "GstarCAD", "BricsCAD"
    string HostVersion { get; }
    HostCapabilities Capabilities { get; }
    IHostDocument ActiveDocument { get; }
    IUserMessenger Messages { get; }
    IProgressSink Progress { get; }
}

public interface IRegionPicker
{
    RegionContext? PickRegion(PickOptions options);              // null when cancelled
}

public interface ISceneSource
{
    // Everything visible inside the region, already mapped to selection UCS 2D,
    // plus candidate source handles (fully inside, unlocked, non-target layers).
    SceneCapture Capture(RegionContext region, SceneOptions options);
}

public interface ITextEmitter
{
    IReadOnlyList<EntityRef> Emit(IReadOnlyList<TextSpec> specs, EmitOptions options);   // one transaction
}

public interface IExtentsProbe
{
    ExtentsBox Measure(EntityRef entity);                        // UCS-aligned AABB of actual ink
    void Adjust(EntityRef entity, FitAdjustment adjustment);     // height / width factor / width
}

public interface ISourceEraser
{
    EraseReport Erase(IReadOnlyList<EntityRef> handles, EraseOptions options);
}
```

`RegionContext` is host-free: two WCS corners, `UcsToWcs` (4×4 doubles), `WidthUcs`, `HeightUcs`, space id, `ViewTwist`. All pipeline math runs in UCS 2D; WCS is touched only by the adapter at the boundary.

---

## 6. Pipeline Detail

### 6.1 Scene capture (host adapter)

`SceneReader` walks the region in the active space and produces a flat, serializable `Scene` in UCS 2D:

- **Included**: `Line`, `LwPolyline` (bulge→arc), `Polyline` (2D/3D), `Arc`, `Circle`, `Ellipse` (axes used directly; in ZWCAD `MajorAxis`/`MinorAxis` already carry the radii), `Spline`, `Hatch` (loops via quirks or generic edge walk), `Solid`/`Trace`, `Xline`/`Ray` (handled before the extents check and clipped), `BlockReference` recursively expanded with accumulated transform (covers exploded anonymous `*D...` dimension blocks), `Dimension` via its `DimBlockId` anonymous block geometry, `Leader` via curve sampling. `MLeader` is captured as an occluder box with a warning (its leader geometry is not expanded). Entities on off/frozen layers or with `Visible=false` are skipped, including block children (layer `0` inherits the block reference visibility). Region membership and occluder boxes are computed in the region-local UCS frame, never from a WCS AABB, so rotated UCS picks cannot include out-of-region geometry.
- **Text-like entities** (`DBText`, `MText`, `AttributeReference`, including attached block attributes): not OCR targets → emitted as `Occluder` boxes (white fill) so existing editable text is never re-recognized; excluded from source handles.
- `RasterImage`/`Wipeout`: blank occluder with a warning (out of v1 scope); excluded from source handles.
- `ProxyEntity`: skipped with warning. Native `Dimension`/`Leader`/`MLeader`/`RasterImage` are never recorded as cleanable source handles.
- Curve flattening tolerance: `0.2 px` at target resolution; `SceneStatistics` (entity/primitive counts) reported for diagnostics.
- Primitives and occluders clipped to the region rectangle to keep the payload small.
- Source handles: entities **fully inside** the region (local-UCS containment), on unlocked and visible layers, excluding target layer, text entities and native annotation/raster entities. Recorded, never deleted during write-back.

Rasterization in the worker instead of host `Graphics`/plot APIs gives identical output on every CAD, JSON-fixture testability, and removes GDI+/`System.Drawing` from all adapters. `PlotPdfRenderer` is dropped from v1.

### 6.2 Rasterization (worker, SkiaSharp)

- Input: `region {WidthUcs, HeightUcs}` + `Scene`. Output: bitmap `Wp × Hp`, pure white background, pure black strokes (anti-aliasing off), stroke width `max(3, min(8, round(1.2 × densityScale)))`, `densityScale = longSidePx / 3000`, so single-line glyphs stay solid at low density.
- Pixel budget: target long side `L = 3000 px` default (config 1500–6000, clamped in worker). **No padding**, uniform scale: `idealUpp = max(WidthUcs, HeightUcs) / L`; `Wp = ceil(WidthUcs / idealUpp - eps)`, `Hp = ceil(HeightUcs / idealUpp - eps)`, then `UnitsPerPixel = max(WidthUcs / Wp, HeightUcs / Hp)` so the grid always covers the whole region (implemented in `RasterLayout`). Cap 24 MP (scale grid down only when exceeded); aspect > 3:1 → overlapping tiles (30%) rendered separately in M3.
- Stroke centers are clamped to half a stroke width inside the canvas in `StrokeRasterizer`, so strokes lying on the picked rectangle boundary stay visible in the outermost pixel row/column instead of being half-clipped by the Skia rasterizer.
- Adaptive re-render: after binarization (`Binarizer`, threshold 128), median connected-component height `h_glyph` over 8-connected components with area ≥ 2 px; if `h_glyph > 0 && h_glyph < 22 px` → re-render at `1.5×` (long-side guard 9000 px, pixel cap 24 MP). When the budget is reached, flag `lowDensity`, add warning `lowDensity` and apply a 2× bicubic upscale for OCR only if the upscaled grid still fits 24 MP (otherwise the bitmap is returned as-is).
- Exact mapping returned to Core: `u = px × UnitsPerPixel`, `v = (Hp − py) × UnitsPerPixel`; canvas coordinates are `px = u / UnitsPerPixel`, `py = Hp − v / UnitsPerPixel`. Core never needs the bitmap for geometry.

### 6.3 Preprocessing (worker)

| Step | Method | Purpose |
|---|---|---|
| Binarize | fixed threshold (vector render is already black/white) | baseline |
| Long-line removal | morphological opening with long horizontal/vertical kernels + length check; subtract; keep mask; also drops long thin components of any orientation (diagonal/curved leader and dimension lines) | table borders, dimension/extension lines, leaders |
| Arrowhead suppression | small near-isosceles blobs at line ends: filled blobs (fill ratio ≥ 0.45) and open outline triangles whose enclosed hole passes a linear triangular-ramp test (4 px gap closing handles slits cut by removed leader lines); glyph holes (o/e/a/A) are rejected | exploded dimension/leader arrowheads are not glyphs and must not be recognized as spurious characters |
| Stroke hardening | 1–2 px dilation for thin single-line glyphs | raise detector recall on SHX-style strokes |
| Noise filter | connected-component area/aspect | specks |
| Orientation scoring | projection-profile variance over 0°/90°/180°/270°, then fine deskew −15°..+15° in 1° steps on the winning axis | pick reading axis and deskew angle |
| Tiling/dedup | 30% overlap, IoU > 0.5 + text similarity | large / extreme-aspect regions |

### 6.4 OCR (worker)

| Candidate | Notes | Role |
|---|---|---|
| **RapidOCR** (PP-OCR ONNX, det+cls+rec, Chinese+English) | ~20 MB models + ONNX Runtime, offline, x64 | default |
| Tesseract 5 (chi_sim) | fallback when RapidOCR fails to load | fallback |
| Cloud API / PaddleOCRSharp / Windows.Media.Ocr | confidentiality, footprint, or weak on engineering fonts | not used |

- Options: `engine`, `lang`, `deskewAngle`, `axisRotation` (0/90/180/270 from orientation scoring), `tileIndex`. Items: `{quad[4] px, text, score}`; metrics: `{pxW, pxH, glyphMedianPx, axisRotation, rerenderCount, warnings[]}`.
- Quads are preserved as polygons (not axis-aligned), so rotated rows and vertical lines keep true orientation; the detector's corner order normalized in the deskewed/axis-rotated OCR bitmap is carried back through the inverse affine transform without re-normalizing by geometry, so 90°/270° reading directions survive. Reading order is edge 0→1; no aggressive language-model correction.
- Detector boxes are tightened to the actual stroke ink before mapping back: the PP-OCR unclip step makes raw boxes ~1.4–1.9× the ink height, which would inflate written text size and force width-factor compression. `InkBoxRefiner` unions the ink components whose centers fall inside the deskewed detector box and removes the stroke-hardening dilation radius; skewed boxes keep the detector quad.
- `cancel` aborts the tile loop and answers `cancelled`.

### 6.5 Layout restoration (Core)

Input: pixel quads mapped to UCS via `UnitsPerPixel` (y flipped).

1. **Angle groups**: circular clustering of quad long-edge angles, ±10° tolerance → `OrientationGroup(φ, items)`. Handles mixed regions (horizontal rows, 45° aligned annotations, vertical lines) in one pass.
2. **Canonical frame per group**: rotate by `−φ` so text is horizontal; row clustering by normal-axis projection overlap ≥ 50% (or vertical-center proximity for short/noisy boxes), order along axis. Gap > 0.6 × median char width → space; gap > 2 × row height → split rows.
   - *Same-line second pass*: after group blocks are built, blocks whose frames agree within 15° are merged when their vertical centers/bands align and their along-axis gap ≤ 2 × max height (slight overlap ≤ 35% of the narrower box allowed, heavy overlap excluded). This rejoins one visual line that OCR boxes, row bucketing or angle noise split into several blocks.
3. **Vertical detection** (`VerticalDetector`):
   - *Rotated vertical line*: row exists in the group frame and its physical UCS AABB is tall and narrow → `RotatedLine`; reading direction from φ (90° = bottom→top, 270° = top→bottom).
   - *Upright stacked column*: items individually near 0°, 1–2 chars each, common x-band, regular vertical step (CV < 0.25), column height ≥ 2 chars → `UprightColumn`, reading top→bottom.
   - *Single-box CJK columns*: when the worker returns one vertical box (270° top→bottom, CJK-dominant, text length ≥ 2), `PromoteVerticalCjkColumns` splits it into per-character upright member boxes and marks it `UprightColumn` with `NeedsConfirm` so default write-back stays upright per glyph.
   - Ambiguity resolved by score, flagged `needsConfirm`, and overridable per block in the preview.
4. **Reading order**: largest angle group first, then top→bottom, left→right in the group frame; columns left→right.
5. **Block model**:

```csharp
public sealed class TextBlock
{
    public TextBlockKind Kind { get; }        // Row | RotatedLine | UprightColumn
    public string Text { get; }               // joined, spaces restored
    public OrientedRect BoundsUcs { get; }    // union of member quads in UCS
    public double AngleRad { get; }           // UCS entity rotation (0 for UprightColumn)
    public double Score { get; }              // length-weighted mean
    public IReadOnlyList<OrientedRect> MemberBoxes { get; }   // per-char boxes (UprightColumn)
    public TextRole Role { get; }             // General | Dimension | LeaderNote
    public bool NeedsConfirm { get; }
}
```

6. **Filters**: score < 0.35 → `NeedsConfirm`; single-char specks dropped unless part of an annotation pattern (e.g. `Φ` before a number is kept).

### 6.6 Annotation text (Core)

`RoleClassifier` (content patterns in v1):

| Role | Signals | Handling |
|---|---|---|
| `Dimension` | numeric with optional prefix/suffix (`Φ`, `R`, `SR`, `□`, `M`, `×`, `±`, `°`), stacked tolerances, fit codes (`H7`, `g6`), elevations (`±0.000`) | symbol normalization, numeric sanity, tolerance stack merge, stricter digit-confusion correction |
| `LeaderNote` | index markers (`1.`, `①`, `A-`, `-`, `注`, `详见`), stacked rows with aligned left edge and a leader line in the scene | wrapped rows stay separate blocks; keep punctuation |
| `General` | everything else | default normalization |

`AnnotationNormalizer` chain (ordered, pure, unit-tested):

1. `SymbolMap`: `φ ø Φ ⌀ ∅ → Φ` (configurable), `º → °`, `±`, `×`, `≤ ≥`, `□`, `℃`, full-width→half-width digits/letters; `O→0`, `l/I/|→1`, `S→5`, `B→8`, `Z→2` only inside numeric runs (a confusable character directly after a digit or after a decimal point that follows a digit) at low score, so prefixes and labels such as `SR50`, `B1`, `S1`, `Z2` stay intact.
2. `ToleranceParser`: two stacked small lines right of a main numeric line (small Δx/Δy, both heights ≤ 0.6 × main) → merge into the main block, emit MText stack `\S+0.02^-0.01;` (only with `MText` capability; else two `DBText` segments).
3. `DimensionSuffix`: `%%c` → `Φ`; no semantic rewriting beyond symbol/spacing normalization.
4. `NumericSanity`: `Dimension` blocks that parse after symbol stripping are flagged `NeedsConfirm` only when score < 0.8 or parse fails unexpectedly.
5. Unambiguous superscript/subscript unicode (`m²`, `m³`); other stacked indices left to preview editing.

Preview shows role tags and allows editing; edited text goes through the same fit pipeline.

### 6.7 Write-back with ExactFit (Core planner + host emitter)

Contract: the selection rectangle in UCS `[0, Wu] × [0, Hu]` defines capture and reporting only; every block is written at its OCR-detected ink box **1:1** in place (never stretched to the selection rectangle).

1. `FitPlanner`: `ku = kv = 1.0`; per block the center and oriented target ink size come from its `BoundsUcs` (oriented-AABB solve for rotated lines), angle preserved (`0` for upright columns).
2. Per block → `TextSpec`:
   - `Row` / `RotatedLine` → one entity: `DBText` when single-line, plain, no forced stack; otherwise `MText` (`Attachment = MiddleCenter`, `Width = targetInkW`, `Rotation = AngleRad`, `LineSpacingFactor = 1.0`).
   - `UprightColumn` → default one `DBText` per member box (each char bbox fitted to its scaled target); optional single vertical `MText` when `TextStyleVertical` is set and the user enables it. This is the only "per-line → per-glyph" expansion; it is what keeps glyphs upright while still filling the rectangle.
3. `FitSolver`: initial `H0 = targetInkH / 0.85`, `WF0 = 1.0` (CJK ink-height ratio, calibrated per text style, cached in `settings.json`). After commit, read actual ink box `(w, h)` and correct:
   ```
   H'  = H × (targetInkH / h)
   WF' = WF × (targetInkW / w) × (h / targetInkH)
   ```
   `WF'` is clamped to `minWidthFactor` (default 0.75) so glyph width and character spacing are never over-compressed to match a narrow ink box (typical when narrow SHX strokes are rewritten with SimSun); when the floor is reached, horizontal overflow is accepted and the report flags `WidthLimited`. ≤ 2 rounds inside the same command; report `fitRounds`, final deviation, `verified = readback | analytic`.
4. Tolerance: `max(0.05 unit, 0.2% × region dimension)` per axis; read-back measures each written entity in the UCS frame (using a transformed copy when the UCS is rotated) and refreshes geometry once per measurement sweep; acceptance is on the **union AABB of all written entities** vs the union AABB of the detected target ink boxes, not the selection rectangle. A correction round is applied in one document lock/transaction where the host supports batched adjustments.
5. Entities: layer `OCR_TEXT` (auto-created), color ByLayer; **per-script text styles**: blocks whose recognized text contains CJK (ideographs, CJK punctuation, CJK compatibility symbols such as `㎡`, full-width forms) use `OCR_STYLE` (auto-created; **default `宋体 (SimSun)` TrueType**, SHX preset `gbenor.shx + gbcbig.shx` via `textStylePreset`), while Latin-only blocks (English letters, digits, symbols such as `Φ ± ° ×`) use `OCR_STYLE_EN` (auto-created; **default `Arial` TrueType**, `simplex.shx` preset via `textStylePresetEn`); both styles are created on demand and assigned per entity; all in **one transaction**, `doc.LockDocument()` when the host requires it.
6. Escaping: MText `\ { }` escaped, `\S` stack sequences and `\P` vertical paragraph breaks preserved; DBText keeps `%%` sequences; Unicode `Φ ± °` written as-is after style font check. Vertical MText builds its paragraph breaks with `\P`, never raw newline characters.
7. Rollback: emitter failure aborts the transaction (nothing written). `U` undoes the command; correction rounds are grouped into the command's undo step where supported, otherwise the prompt states how many `U` presses guarantee full removal.

### 6.8 Two-step cleanup (`OCRTEXT_CLEAN`)

- Write-back stores a manifest per host: `%APPDATA%\OcrCad\sessions\<HostId>\last_write.json`:
  `{ "dwgPath", "savedAtUtc", "region", "written": [handles], "source": [handles], "sourceFingerprints": [...], "blocks": n }`.
- `OCRTEXT_CLEAN` options: `[最近一次(L) / 选择会话(S) / 全部记录(A)]`, default 最近一次. Each handle is validated before deletion: still exists, same type category as recorded, layer unlocked, fingerprint (type + extents hash) unchanged; mismatches are skipped and listed.
- One transaction, undoable; reports deleted/skipped. Prompt states the pending source count; deletion is never implied by writing. After a clean pass the manifest is rewritten to contain only skipped source handles that still exist in the drawing (modified or locked; so reopening the dialog shows remaining work), while handles that no longer exist are dropped; the manifest is removed entirely when nothing remains; failed/rolled-back erases leave the manifest unchanged.

### 6.9 Preview window (worker-side WPF, out of process)

- Protocol `preview` request: `{ png (binary frame), blocks[], options, ownerHwnd }` → response `{ accepted, blocks[] (edited), options }`.
- Window on an STA thread inside the worker; owner HWND set via Win32 (`SetWindowLongPtr(GWLP_HWNDPARENT)`) so it stays above CAD and minimizes with it; if the hook fails, show topmost temporarily. CAD blocks on the pipe call, not on its own modal loop.
- Contents: bitmap overlay (block frames by confidence; no side list and no red text overlay — the original text in the bitmap stays visible); hover shows the recognized text, index, role tag, kind and score in the tooltip; click selects, double-click opens an in-place editor with a fixed 13 px screen font (independent of viewport zoom), the frame context menu toggles write-back and `UprightColumn`/`Row`; confirm/cancel.
- Headless mode (`showPreview=false`) skips the round trip; tests drive both.

### 6.10 Text correction (worker-side, bundled open-source model)

- Module: pycorrector MacBERT4CSC (`shibing624/macbert4csc-base-chinese`, Apache-2.0), quantized ONNX export shipped in `Worker/models/corrector/` (`macbert4csc_quantized.onnx`, `vocab.txt`, ~104 MB); inference runs in-process with ONNX Runtime (already required by RapidOCR).
- `render_ocr` options: `textCorrection` (default true) and `textCorrectionThreshold` (default 0.7). Correction runs once after OCR boxes are merged, before the response is built; failures downgrade to a warning and never block OCR.
- Guardrail: only single CJK-character substitutions above the confidence threshold are applied; digits, Latin letter case, symbols and layout are never modified, so dimension/technical strings stay intact.

---

## 7. Sidecar Protocol (frozen JSON shape)

```jsonc
// request: render_ocr
{
  "id": 7, "cmd": "render_ocr",
  "region": { "width": 120.0, "height": 30.0 },
  "scene": {
    "strokes":   [ { "pts": [0.0,0.0, 1.2,0.0, ...], "closed": false, "width": 1 } ],
    "fills":     [ { "loops": [ [0.0,0.0, ...] ] } ],
    "occluders": [ { "x": 10, "y": 2, "w": 8, "h": 4 } ],
    "warnings":  [ "ProxyEntity skipped: 2" ]
  },
  "options": { "targetLongSidePx": 3000, "engine": "rapidocr", "lang": "ch", "tiles": "auto", "deskew": true }
}

// response: render_ocr (PNG bitmap travels as the binary frame payload)
{
  "id": 7, "ok": true,
  "result": {
    "image": { "pxW": 3000, "pxH": 750, "unitsPerPixel": 0.04 },
    "items": [],
    "metrics": { "glyphMedianPx": 44, "axisRotation": 0, "rerenderCount": 1, "lowDensity": false, "warnings": [] }
  }
}
```

Implemented commands: `ping`, `info`, `render_ocr` (render + preprocessing + OCR + tiling), `preview` (WPF window round trip), `cancel` (sets the named cancellation event checked between tiles), `shutdown`. `info.capabilities` reports `render/ocr/preview = true`. Request `scene.warnings` are reported by Core's scene stage (not echoed in `metrics.warnings`, which carries render/OCR-specific markers such as `lowDensity`, `tiled:N`, fallback engine notices); extra metrics fields `deskewDeg`, `tiles`, `engine` are additive. Contract tests compare Core `WorkerProtocol` builders against Worker handlers, and preview edits round-trip through `PreviewOutcome`.

---

## 8. Configuration, Logging, Commands

- Settings: `%APPDATA%\OcrCad\settings.json` — `engine`, `lang`, `targetLongSidePx`, `layer`, `textStyle`, `textStylePreset` (`ttf-simsun` default | `shx-gb`), `textStyleEn`, `textStylePresetEn` (`ttf-arial` default | `shx-simplex`), `showPreview`, `confidenceThreshold`, `workerPath`, `symbolMap`, `verticalMode` (`perChar` default | `mtextVertical`), `fontCalibration`, `minWidthFactor` (default 0.75), `previewOwnerHook`. The ZWCAD Settings dialog edits the common subset (`layer`, `textStyle`, `textStylePreset`, `textStyleEn`, `textStylePresetEn`, `targetLongSidePx`, `showPreview`, `textCorrection`, `textCorrectionThreshold`, `confidenceThreshold`, `minWidthFactor`); all fields remain JSON-editable.
- Log: `%APPDATA%\OcrCad\logs\ocrcad-yyyyMMdd.log`; default logs counts/timings/deviations only; full text only when `debugText=true`.
- Commands (identical on every host): `OCRTEXT`, `OCRTEXT_SETTINGS`, `OCRTEXT_CLEAN`, `OCRTEXT_INFO`, `OCRTEXT_RIBBON` (rebuild the ribbon tab; listed by `OCRTEXT_INFO`).
- `OCRTEXT_SETTINGS` opens the ZWCAD settings dialog (falls back to writing/printing the config when no STA UI is available); `OCRTEXT_CLEAN` runs the clean directly from the command line while the ribbon button shows the confirmation dialog first; `OCRTEXT_INFO` prints adapter id/version, host version, probe-detected TFM, capabilities, worker path + ping latency, engine, settings/manifest paths, last manifest summary (command-line only, no ribbon button).
- `Initialize` is fully wrapped in try/catch + log (hosts swallow exceptions).

---

## 9. Test Strategy

| Layer | Tests | Tool |
|---|---|---|
| Geometry / fit math | ExactFit mapping, angle groups, tolerance math | `Core.Tests` xUnit |
| Layout | row clustering, rotated rows, both vertical kinds, mixed-angle region, leader-note wraps | `Core.Tests` + `fixtures/layout` |
| Annotation | symbol map, numeric corrections, tolerance stack, fit codes | `Core.Tests` |
| Scene→bitmap | JSON scene → PNG golden per category (single-line, hatch-filled, nested block, exploded dim) | `Worker.Tests` (16 tests implemented: RasterLayout mapping/round-trip/24 MP cap, rectangle-edge pixel tests, even-odd hatch hole, occluder, adaptive density + lowDensity upscale, 4 golden PNG fixtures under `tests/fixtures/render`, Core↔Worker protocol contract, invalid region) |
| OCR | fixture PNGs with expected texts; score assertions as ranges | `Worker.Tests` (RapidOCR Latin `HELLO 123`, Chinese `中文测试`, 8° skewed deskew + inverse quad bounds; Tesseract TSV parser and language sanitizer) |
| End-to-end without CAD | `FakeHost`: real pipeline + real worker from JSON scene/region → `plan.json` + verification numbers | `tests/FakeHost` |
| Adapters | ZWCAD 2026 `net48` build; `Host.Reference` compiles against the frozen ports; `Host.Template` compiles against ZWCAD aliases; per-host smoke checklist (`OCRTEXT_INFO`, double NETLOAD, sample region, undo, clean) | `build.ps1` + checklist |
| Parity | command names, ribbon catalog, docs sync | `tools/check_commands.py` |

Core coverage target: fit planner, layout, annotation normalizers ≥ 90% branch coverage.

---

## 10. Milestones and Acceptance

| Stage | Content | Acceptance |
|---|---|---|
| M0 Skeleton (implemented) | Solution layout, Core ports + Scene + geometry, `FakeHost`, worker shell (`ping`), `OcrCad.Host.ZwCad` (net48, `HostDirZwCad = E:\zwcad\1`) with `OCRTEXT_INFO` + native Ribbon, `scripts/build.ps1`, `scripts/pack.ps1`, `tools/probe_host.py`, `tools/verify_deploy.py` | Build clean (0 warnings / 0 errors), 14/14 unit tests pass, FakeHost + real worker PASS, self-contained worker published to `deploy/Worker`, verifier passes; on ZWCAD 2026: NETLOAD twice shows one `OCR` tab, ribbon button logs command dispatch, `OCRTEXT_INFO` reports net48 + capabilities (host smoke pending on a live ZWCAD session) |
| M1 Scene + Render (implemented) | `SceneReader` (ZWCAD: base entities + heavy polylines, Solid/Trace, Xline/Ray; Hatch loops and spline sampling via `ZwQuirks`), flattening, Skia renderer, adaptive density, golden PNGs, `render_ocr` wired end-to-end through Core/FakeHost | Core.Tests 18/18, Worker.Tests 16/16 (pixel-exact rectangle edges + pixel→UCS round trip < 1e-9 in test, 4 golden fixtures match), FakeHost + real worker (build and deployed) PASS at 3000×750 / 0.04 upp, build 0 warnings / 0 errors; `ReliableExtents` / `TextStyleVertical` flags and live ZWCAD 2026 `OCRTEXT_INFO` smoke still pending on a GUI session |
| M2 Layout + Fit + Write (implemented) | Core layout/vertical detection/annotation chain, ExactFit planner+solver, host write-back with escaping, manifest + `OCRTEXT_CLEAN` validation | 9 size/scale/ink-ratio ExactFit cases pass via `InMemoryHost` read-back simulation; rotated 45°, upright per-char column, MText stack, analytic fallback, transaction failure abort, clean manifest checks covered in Core.Tests (67 total); preview edits applied before write |
| M3 Real OCR (implemented; accuracy corpus pending) | RapidOCR PP-OCRv5 (Chinese+English) engine, preprocessing chain, orientation/deskew with quad inverse mapping, tiling/dedup, WPF preview window, manifest | OCR identifies rendered Latin and Chinese test images, including an 8° skewed render deskewed and mapped back into original pixel bounds; preprocessing/arrow/line/noise/orientation/rotation/tiling/preview round-trip covered in Worker.Tests (33 total); 20 real PDF→DWG sample regions are not available on this machine, so the 88%/80% accuracy target is not yet measured |
| M4 Interface readiness (implemented) | `OcrCad.Host.Template` alias sample compiles against ZWCAD aliases; `tools/check_commands.py` parity check; Reference host proves frozen ports | Template project builds in the solution with 0 warnings; command parity script passes; `InMemoryHost` exposes all frozen ports |
| M5 Hardening & Pack (implemented; external Tesseract optional) | Tesseract CLI fallback + TSV parser, `WorkerClient` call timeout kills worker and restarts on next call, cancellation event, `verify_deploy.py` model/binary checks, docs, self-contained package | Timeout test passes; deploy verifier checks SkiaSharp/onnxruntime/RapidOcrNet and 4 OCR model files; Tesseract fallback requires `tesseract.exe` (env `OCRCAD_TESSERACT` or PATH) and reports a clear error when absent |

---

## 11. Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| ZWCAD .NET API differences vs its AutoCAD-like docs (hatch loops, spline sampling, extents before regen) | Scene capture or fit verification misbehaves on ZWCAD 2026 | `IHostQuirks` (`TryReadHatchLoops`, `TryGetSplinePoints`, `OnBeforeExtentsRead`); verified by M1 golden fixtures and the capability smoke checklist |
| ZWCAD Ribbon not initialized at `Initialize` or duplicated on NETLOAD | No icon, or duplicated tab | idempotent `EnsureRibbon()` (tab Id lookup), retries on `DocumentCreated`/command entry, `OCRTEXT_RIBBON` rebuild command, command-line fallback; never blocks commands |
| Future host API/TFM differences (only when a host is added) | Adapter build or runtime failures | `probe_host.py` first; capability flags + quirks; `OcrCad.Host.Template` + `Host.Reference` keep Core untouched |
| Ribbon API missing on a future host | No visible icon | CUI partial menu adapter, then command-line fallback; core flow never depends on ribbon availability |
| Single-line SHX glyph recall | Accuracy below target | stroke hardening, adaptive density, arrowhead/line removal; vector character-template backend as post-v1 option gated by fixtures |
| Vertical ambiguity (upright column vs narrow multi-row) | Wrong write-back orientation | scored hypothesis + `NeedsConfirm` + explicit per-block kind control in preview |
| Annotation semantics (wrong symbol/tolerance normalization) | Wrong drawing data | conservative symbol map, numeric corrections only in numeric context and low score, tolerance merge only on strict geometric pattern, always editable in preview |
| Extents unreliable before regen on some host | Fit does not converge via read-back | quirks `OnBeforeExtentsRead` (explicit regen); fall back to analytic calibration with `verified=analytic` |
| Worker footprint (self-contained WPF + ONNX) | ~120–160 MB package | framework-dependent option; one worker shared by all hosts |
| Large regions | Latency/memory | 24 MP cap, tiling, cancellation, budget-aware re-render |
| CJK glyphs show `?` in drawing | Corrupt output | `OCR_STYLE` created with CJK-capable font; MText fallback for special chars; font check on style creation |
| Accidental deletion in `OCRTEXT_CLEAN` | Data loss | separate command, manifest-only, fingerprint check, skip modified entities, undoable, skipped handles reported |

---

## 12. Changes (traceability)

v0.1 → v0.2:

| Area | v0.1 | v0.2 |
|---|---|---|
| Hosts | AutoCAD only | Core + adapters: AutoCAD, ZWCAD, GstarCAD, BricsCAD; capability model |
| Rendering | 3 host-side renderers | Scene capture in adapter → Skia rasterization in worker |
| Imaging/OCR/UI location | In-process | Worker sidecar (`net8.0-windows`), pipe protocol |
| Raster underlays / Plot fallback | Supported | Out of v1 |
| Write mode | ExactFit + InkFit | ExactFit only (InkFit internal debug) |
| Vertical text | Not supported | RotatedLine + UprightColumn (per-char default) |
| Annotations | Symbols only | Role classifier + normalizer chain + tolerance stacks |
| Preview | In-process WPF | Out-of-process in worker, owner-HWND hooked |

v0.2 → v0.3:

| Area | v0.2 | v0.3 |
|---|---|---|
| Host scope | 4 hosts in build | ZWCAD 2026 only (`net48`, `E:\zwcad\1`); others interface-only (`Host.Template` + frozen ports) |
| ZWCAD TFM / refs | expected `net48` | probed: host managed assemblies are .NET Framework 4.7; refs `ZwDatabaseMgd`, `ZwDatabaseMgdBrep`, `ZwManaged`, `ZcWindows`, `ZdWindows`, `ZwGeoManaged` |
| ZWCAD Ribbon | "CUI partial menu if no native API" | native .NET Ribbon (`ZwSoft.Windows`, `ZdWindows.dll`) with idempotent `EnsureRibbon` + command-entry retry + `OCRTEXT_RIBBON`; CUI only as future-host fallback |
| Open questions | 5 items in Section 13 | all closed; defaults recorded as D8 |

---

## 13. Resolved Defaults (v0.3, changeable via `settings.json`)

| Item | Decision |
|---|---|
| Primary host | ZWCAD 2026 zh-CN, adapter `OcrCad.Host.ZwCad` (`net48`, x64); `HostDirZwCad = E:\zwcad\1` |
| Other hosts | interfaces only: frozen Core ports, `HostBridge` alias pattern, `OcrCad.Host.Template`, `OcrCad.Host.Reference` contract tests |
| ZWCAD ribbon | native `ZwSoft.Windows` Ribbon (`ZdWindows.dll`, `ICommand.CommandHandler`); CUI partial menu only if a future host needs it |
| Upright vertical columns | per-character `DBText` default (`verticalMode = perChar`); single vertical `MText` opt-in |
| Text style | `OCR_STYLE` on `宋体 (SimSun)` TrueType with fallback chain; `shx-gb` preset (`gbenor.shx + gbcbig.shx`) optional |
| Worker packaging | `net8.0-windows` self-contained single folder (ReadyToRun), shared by all hosts; framework-dependent publish remains a build flag |
