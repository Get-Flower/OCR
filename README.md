# OcrCad

CAD vector-stroke text recognition plugin (ZWCAD 2026 first): pick a region, render vector geometry in a sidecar worker, run RapidOCR, correct recognized Chinese text with the bundled open-source MacBERT4CSC ONNX model, restore rows/rotated lines/vertical columns, normalize annotations, preview (red in-place text on the image, editable) and write editable TEXT/MTEXT back at the recognized 1:1 size (ExactFit), then optionally clean recorded sources.

- Usage guide (Chinese): [docs/USAGE.md](docs/USAGE.md)
- Design specification: [docs/DESIGN.md](docs/DESIGN.md)

Quick start:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\pack.ps1
```

In ZWCAD 2026: `NETLOAD deploy\ZwCad2026\OcrCad.Host.ZwCad.dll`, then run `OCRTEXT` (or use the OCR ribbon tab).
