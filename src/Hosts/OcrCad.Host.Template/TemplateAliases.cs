// Alias sample for a future host adapter. Replace the ZwSoft.ZwCAD.* targets with the target
// CAD API names and the shared HostBridge sources compile unchanged.
global using AcApp = ZwSoft.ZwCAD.ApplicationServices.Application;
global using AcSv = ZwSoft.ZwCAD.ApplicationServices;
global using AcDb = ZwSoft.ZwCAD.DatabaseServices;
global using AcEd = ZwSoft.ZwCAD.EditorInput;
global using AcGe = ZwSoft.ZwCAD.Geometry;
global using AcRi = ZwSoft.ZwCAD.Runtime;
global using AcLwPolyline = ZwSoft.ZwCAD.DatabaseServices.Polyline;
global using AcColor = ZwSoft.ZwCAD.Colors.Color;
global using AcColorMethod = ZwSoft.ZwCAD.Colors.ColorMethod;
global using AcFontDescriptor = ZwSoft.ZwCAD.GraphicsInterface.FontDescriptor;
