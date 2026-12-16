# SofTer-Pro

A Revit 2025 add-in (net8.0; a Revit 2021 build is still possible with `-p:RevitVersion=2021`) that batch-exports sheets to **PDF, DWG, DGN, DWF** and 3D views (or the whole model) to **NWC, IFC**. It builds file names from project and sheet parameters, and it lets you review and edit sheet revisions before you print.

![Sheets](docs/1-sheets.png)

## Features

| Sidebar page | What it does |
|---|---|
| **Sheets** | Lists every sheet (sorted naturally: A-2 before A-10) with its current revision, title-block size and resulting file name. Search, filter by Revit sheet set, check all / none / invert, or check highlighted rows. Sheets selected in the Project Browser are checked when the window opens. |
| **File naming** | Templates such as `{P:Project Number}-{Sheet Number}-{Current Revision}`. Double-click a parameter to insert it at the cursor. Includes presets, separator chips, a live preview and a duplicate-name warning. There are separate templates for sheets, the combined PDF and 3D models. Options: replace spaces, UPPERCASE. |
| **Revisions** | Collects every revision on the checked sheets. You can edit date, description, issued to / by, issued flag and visibility. You can add or remove revisions per sheet, or for all checked sheets at once. Revisions shown by a revision cloud are locked. Pending changes are highlighted and applied in a single transaction. Issued revisions are un-issued for the edit and re-issued afterwards. You are prompted to apply pending changes before export. |
| **Sheet formats** | **PDF:** any installed printer, automatic paper size from the title block (A0–A4 or a matching custom size), colour, raster quality, zoom, and hide options. Can also combine everything into one PDF. **DWG / DGN:** uses the export setups saved in the project, one merged file per sheet. **DWF:** image quality, object data. |
| **3D models** | Pick 3D views (one file each) or export the entire model. **NWC:** shared/internal coordinates, properties, levels, IDs, URLs, links, rooms, parts. **IFC:** version, space boundaries, visible elements only, property sets, base quantities, wall/column splitting, linked files. |
| **Output & export** | Output folder (Browse / Open), sub-folder per format, dated sub-folder, overwrite or auto-number, and an option to open the folder when finished. Shows a summary, a colour-coded export log, and a progress overlay with Cancel. |

Your settings are remembered in `%AppData%\KCD\SheetOut\settings.xml` (the folder keeps its old name so existing profiles still load).

### PDF print settings

* **Print setup:** use a print setup saved in the project exactly as it is, or keep *SofTer-Pro options* and set everything below.
* **Paper size:** *Auto* or one fixed paper for all sheets.
* **Paper per title-block size:** one row for each title-block size found in the project, showing the paper Auto will use. Choose a different paper for any size. Rows where nothing matched are highlighted. Auto matches by the printer's real paper dimensions (±4 mm), then by ISO name.
* **Layout:** orientation (auto/landscape/portrait), zoom (100 %, fit to page, custom %), placement (center or offset from corner) and margin (none, printer limit, user-defined X/Y in mm).
* **Appearance:** colors, raster quality, vector processing, halftone as thin lines, mask coincident lines, links in blue.
* **Hide:** ref/work planes, scope boxes, crop boundaries, unreferenced view tags.
* The export log lists the title-block size, paper, orientation and zoom used for every sheet.

> **Not yet tested:** the user-defined margin offset is converted from mm to Revit internal units (feet). Check one print before relying on it.

### Profiles

The **Profile** card in the sidebar saves your whole setup as a named profile: formats, naming templates, PDF/DWG/NWC/IFC options and output folder. Choosing a profile loads it immediately. The buttons are **Save** (overwrite the current profile), **Save as**, **Delete**, **Import** and **Export**. Import and Export use an `.xml` file you can share with colleagues. Profiles are stored in `%AppData%\KCD\SheetOut\Profiles`.

### PDF without a Save dialog per file

SofTer-Pro checks how each printer behaves and shows it on the PDF card:

* **PDF24 printer in auto-save mode** (e.g. `diroots.prosheets`): saves silently. SofTer-Pro picks up each PDF from the printer's auto-save folder and moves it into your output folder with the right name. Large paper sizes are supported.
* **Microsoft Print to PDF**: saves silently, but only offers paper sizes up to A3.
* **Other drivers** (Foxit, Adobe, the standard PDF24 printer, etc.) show a Save dialog for every file. SofTer-Pro warns you, and at start-up it switches to a silent printer when one is available.

## Build

You need either Visual Studio 2019/2022 or the .NET SDK, and Revit 2025 installed at `C:\Program Files\Autodesk\Revit 2025`.

```bash
dotnet build SheetOut\SofTerPro.csproj -c Release -p:Platform=x64
```

If Revit is installed somewhere else, add `-p:RevitInstallDir="D:\Apps\Revit 2021"`. To deploy to the add-ins folder automatically after each build, add `-p:DeployToRevit=true`.

## Install

Close Revit, then double-click `Install-SofTerPro.cmd`, or run:

```bash
Install-SofTerPro.cmd
```

This copies `SofTerPro.addin` and the `SofTerPro\` folder to `%AppData%\Autodesk\Revit\Addins\2025`. The button then appears under **KCD › Export › SofTer-Pro**. To remove it, run `Install-SofTerPro.cmd uninstall`.

`Install-SofTerPro.ps1` does the same thing, but Windows blocks unsigned PowerShell scripts that run from a network drive. Use the `.cmd` file when the folder is on a share.

## Notes and limitations (Revit 2021)

* **PDF goes through a printer driver.** Revit 2021 has no built-in PDF export; that arrived in Revit 2022.
  * *Microsoft Print to PDF* works, but only offers sizes up to A3.
  * For A1/A0 sheets, use a driver with large paper sizes (PDF24, Adobe PDF, Bluebeam, etc.). Configure it to **save automatically without a "Save as" dialog**, otherwise the driver may ignore the file name SofTer-Pro sends.
  * SofTer-Pro waits up to *n* seconds per file (configurable) to confirm the PDF was written. Files that aren't confirmed in time are logged as warnings.
  * All print settings are applied in-session and rolled back, so the project's print setup is never changed.
* **NWC** requires *Navisworks Exporters 2021* for Revit. The page shows a warning if it isn't installed.
* **IFC** uses the IFC exporter installed with Revit. Export runs inside a rolled-back transaction, so the model isn't modified.
* **DWG/DGN** setups are read from the project (*File › Export › Options › Export Setups*). Each sheet is exported as one merged file without xrefs.
* Parameter names in templates are those shown in Revit's UI language. A missing parameter resolves to an empty string.

## Project layout

```
SheetOut/  (source folder, project SofTerPro.csproj)
  App.cs                     ribbon tab "KCD" + button
  Commands/ShowSofTerProCommand.cs
  Core/Mvvm.cs               ObservableObject, RelayCommand, natural sort
  Models/                    sheet / revision / view items, settings (XML)
  Services/RevitData.cs      collectors (sheets, title-block sizes, sets, setups, printers, tokens)
  Services/NamingService.cs  template resolution + file-name cleanup
  Services/RevisionService.cs apply revision edits & sheet assignments
  Services/ExportService.cs  PDF / DWG / DGN / DWF / NWC / IFC
  UI/                        WPF window, light-blue theme, view model, icon
```
