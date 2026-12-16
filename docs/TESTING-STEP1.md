# Testing step 1 (proof of concept)

Goal: Revit starts on its own, opens one ACC cloud model, exports the "NWC" 3D view
through a SofTer-Pro profile, runs HealthCheck, closes the model and exits. About 15 minutes.

## 1. Build and install SofTer-Pro (with BIManage batch mode)

Close Revit, then in a terminal at the repository root:

```bat
dotnet build SofTerPro\SheetOut\SofTerPro.csproj -c Release -p:Platform=x64
SofTerPro\Install-SofTerPro.cmd
```

(Same build command as before; if `dotnet` isn't on PATH use
`%LOCALAPPDATA%\Microsoft\dotnet-sdk8\dotnet.exe`.)

On the **KCD** tab you should now see a second button: **Copy cloud IDs**.

## 2. Add the HealthCheck "Batch Run" button

Copy the folder
`HealthCheck\HealthCheck.extension\HealthCheck.tab\Model Health.panel\Batch Run.pushbutton`
into the same place in the HealthCheck extension pyRevit loads on your PC
(or point pyRevit's custom extension directory at this repository's `HealthCheck` folder).
Then **pyRevit › Reload**. A **Batch Run** button appears on the HealthCheck tab.
Clicking it by hand just says no request is waiting; that's expected.

## 3. Prepare one test model

1. Open an ACC cloud model in Revit 2025.
2. Make sure it has a 3D view whose name contains **NWC** or **Navis** (e.g. `{3D} NWC`).
3. Click **KCD › Copy cloud IDs**. The model's IDs are now on the clipboard.
4. In SofTer-Pro, save a profile with **NWC** ticked (3D models page), e.g. `Navis - Shared coords`.
5. Close Revit.

## 4. Write the job file

Copy `tools\sample-job.json` to e.g. `C:\BIManage\job.json` and edit it:

- `outputFolder`: where files should go, e.g. `C:\BIManage\Output`
- `profile`: the exact SofTer-Pro profile name from step 3.4
- `models`: replace the example with what you pasted from **Copy cloud IDs**

## 5. Run it

```bat
tools\Run-Job.cmd "C:\BIManage\job.json"
```

Revit opens, works by itself, and closes. Don't click inside Revit while it runs.

## 6. Check the result

In `outputFolder`:

- `yyyy-MM-dd\NWC\<file>.nwc`: the export
- `HealthCheck\<model>_<date>.html`: the HealthCheck dashboard
- `_logs\<job>_<date>.log` and `.json`: what happened, step by step

**Send me the `.log` file** whatever the outcome. If Revit got stuck on a dialog,
a screenshot of the dialog helps too. If the job file itself had a problem,
look for `job.json.error.txt` next to it.

## Known limits of step 1

- Sheet formats in the profile (PDF/DWG/DGN/DWF) are skipped; they come in step 2.
- File-server (non-cloud) centrals are opened detached, read-only.
- Purge, Sync with compact and the date parameters come in step 2.
