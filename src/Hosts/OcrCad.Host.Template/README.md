# OcrCad.Host.Template

Future host adapter skeleton. The project compiles the shared `src/HostBridge` sources against an alias
sample (currently mapped to the ZWCAD 2026 managed API so it builds on this machine). To port to another
CAD:

1. Replace every `global using Ac* = ...` target in `TemplateAliases.cs` with the target host API names.
2. Implement `IHostQuirks` (`TryReadHatchLoops`, `TryGetSplinePoints`, `GetEllipseParameters`, extents regen).
3. Wire the ports in `TemplateHost`: `HostRegionPicker`, `HostSceneSource`, `HostTextEmitter`,
   `HostExtentsProbe`, `HostSourceEraser`, `HostStyleServices`.
4. Register the five commands listed in `TemplateCommands.CommandNames` and a ribbon/button surface.
5. Run the adapter smoke checklist: `OCRTEXT_INFO`, double load, sample region, `U` undo, `OCRTEXT_CLEAN`.
