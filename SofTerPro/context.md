# SheetOut by KCD — Project Context

Revit 2021 add-in that exports **sheets** (PDF, DWG, DGN, DWF) and **models** (NWC, IFC), with sheet selection, parameter-based file naming, a save-folder picker, and editing of all revisions on the sheets before export.

- Source root: `Z:\10789_09_WASL_R1029_IslandDev_DXB\06_Design\00_BIM\18_Tools\05_Model Health Check\Plugins\Exporter`
- Installed to: `%AppData%\Autodesk\Revit\Addins\2021\SheetOut.addin` + `SheetOut\SheetOut.dll` (the DLL is locked while Revit runs; close Revit before installing).

## Stack
- Revit 2021 API, .NET Framework 4.8, C# 7.3, WPF (+ WinForms), x64.
- SDK-style csproj; RevitAPI/RevitAPIUI referenced with `Private=false`; also System.Drawing and System.Management.
- Build: `%LOCALAPPDATA%\Microsoft\dotnet-sdk8\dotnet.exe build SheetOut\SheetOut.csproj -c Release -p:Platform=x64`
- Install: `Install-SheetOut.cmd` (`uninstall` argument removes it). The `.ps1` is blocked on the Z: network drive (unsigned).

## Architecture
| Area | Files |
|---|---|
| Entry | `App.cs` (ribbon tab "KCD" > panel "Export" > button "SheetOut"), `Commands/ShowSheetOutCommand.cs` (modal WPF window, so API calls are valid from the UI) |
| Core | `Core/Mvvm.cs` (ObservableObject, RelayCommand, NaturalComparer) |
| Models | `Models/Items.cs` (SheetItem, RevisionItem, SheetRevisionLink, PaperMappingItem, ...), `Models/ExportSettings.cs` (all options, XML-serialized) |
| Services | `RevitData.cs` (sheets, views, revisions, printers, paper sizes, print setups, title-block sizes), `NamingService.cs`, `RevisionService.cs`, `ExportService.cs`, `PdfDrivers.cs`, `PaperMatcher.cs`, `ProfileService.cs` |
| UI | `MainWindow.xaml/.cs`, `MainViewModel.cs`, `Theme.xaml` (light blue), `NameDialog.cs`, `IconFactory.cs`, `Converters.cs` |

UI: sidebar (logo, profile card, 6 nav pages, Export button) with pages **Sheets, File naming, Revisions, Sheet formats, 3D models, Output** (folder, summary, log). Busy overlay with progress and Cancel.

## Key behaviours
- **File naming:** tokens `{Param}`, `{P:Param}`, `{Date}`, `{Time}`, `{Doc Title}`, `{View Name}`; sanitised, made unique; presets.
- **Revisions:** edit properties directly; issued revisions are temporarily un-issued then re-issued; sheet assignment via `ViewSheet.Get/SetAdditionalRevisionIds` (cloud-linked ones locked). Per-sheet numbering uses `ViewSheet.GetRevisionNumberOnSheet` (`Revision.RevisionNumber` throws).
- **Profiles:** saved to `%AppData%\KCD\SheetOut\Profiles\*.xml`; last settings in `%AppData%\KCD\SheetOut\settings.xml`.
- **Single save path:** all files are written to the chosen folder in one run (no per-file dialogs).
- **PDF (no native PDF export in Revit 2021)** via PrintManager with a rolled-back transaction. Driver modes:
  - *PrintToFile* (Microsoft Print to PDF)
  - *WatchFolder* (silent drivers such as PDF24 autoSave / diroots.prosheets: print, detect the new PDF in the auto-save dir, move and rename)
  - *Prompting* (Foxit, Adobe, standard PDF24: one dialog per file)
  - `BestPrinter` prefers a silent driver (currently diroots.prosheets on the user's PC).
- **PDF layout controls:** project print setup or in-session; paper (auto / fixed / mapped per title-block size using dimension matching, +-4 mm, then ISO name); orientation; zoom (fit/100%/custom); placement; margins (none/printer/user-defined); colour/raster; hide options; halftone, coincident lines, blue links. The log records a line per sheet (title block size, paper, orientation, zoom).
- **DWG/DGN/DWF:** project export setups, MergedViews, exported to temp then moved/renamed. **IFC:** rolled-back transaction. **NWC:** needs the Navisworks exporter (`OptionalFunctionalityUtils.IsNavisworksExporterAvailable()`).
- Revit 2021 enum limits: `PaperPlacementType = {Center, Margins}`, `MarginType = {NoMargin, PrinterLimit, UserDefined}`.

## History / fixes
1. Initial build and install.
2. Fixed per-sheet revision numbering crash.
3. Added profiles and save-all-at-once behaviour (silent PDF drivers).
4. Fixed title block printing smaller than the paper: added paper matching by dimensions, mapping per title-block size, layout options, and per-sheet logging.
5. Latest build installed 2026-06-11 (matches source).
6. 2026-11-17: retargeted to Revit 2025 (net8.0-windows; `-p:RevitVersion=2021` still builds net48). `ElementId.IntegerValue` wrapped in `Core/IdExtensions.IntId()`.
7. 2026-11-17: renamed to **SofTer-Pro** (assembly `SofTerPro.dll`, namespace `SofTerPro`, `SofTerPro.addin`, new AddInId, `Install-SofTerPro.cmd`). Settings/profiles path kept at `%AppData%\KCD\SheetOut`. UI redesigned: dark scarlet theme, `UI/DotMatrixText.cs` (5x7 LED font for brand, page titles, export readout), grouped sidebar (Select / Configure / Deliver) built from RadioButtons + `IntEqualsConverter`, dark title bar (`UI/DarkTitleBar.cs`).
8. 2026-11-17: PDF via Revit's own exporter (`PDFExportOptions`, `PaperFormat = Default` = sheet size) when `PdfNative` (default on, Revit 2022+, `REVIT2022_OR_GREATER`); printer driver path kept as option. Fixes "paper bigger than sheet". Live export queue: `Models/ExportJob.cs` + `IExportProgress` (ExportService reports Start/Finish per file); progress panel lists every file with status, %, elapsed/ETA, stays open after export (Close / Open folder). Note: RadioButton pairs bound to one bool must NOT share a group (WPF unchecks both) - each sits in its own Border.

## Status and next steps
- No automated end-to-end test in Revit; the user confirmed the exporter worked before the paper-size feedback.
- To verify in Revit 2021: re-export the sheet that printed small, check **Sheet formats > Paper per title-block size** (e.g. A0 for 1189 x 841) and the export log line. If still wrong, send the log line.
- Unverified: the user-defined margin unit (mm / 304.8 to feet).
- Known: PDF24 standard printer and Foxit prompt for every file; use a silent driver for batch export.
