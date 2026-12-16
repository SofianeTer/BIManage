# BIManage

Scheduled BIM tasks for Revit 2025: NWC / IFC / PDF / DWG exports, HealthCheck reports,
Audit, Purge and Sync with compact, on ACC cloud models, unattended.

| Folder | What it is |
|---|---|
| `SofTerPro/` | SofTer-Pro Revit add-in (exports, profiles). BIManage's Revit worker lives in `SofTerPro/SheetOut/Batch/`. |
| `HealthCheck/` | HealthCheck pyRevit extension. `Batch Run` button lets BIManage run it without dialogs. |
| `tools/` | `Run-Job.cmd` (start a job now) and `sample-job.json`. |
| `docs/` | Test guide and notes. |

## How a run works

1. The scheduler (later: the BIManage desktop app; for now `tools/Run-Job.cmd`) starts Revit with
   the environment variable `BIMANAGE_JOB` pointing at a job file.
2. SofTer-Pro sees the variable at start-up and runs the job on Revit's Idling event:
   for each model: open from the cloud (Audit if ticked) → export the 3D views whose names
   match the view rules, using a SofTer-Pro profile → run HealthCheck → close.
3. A log (`.log`) and a summary (`.json`) are written to the log folder, then Revit exits.

Without `BIMANAGE_JOB`, Revit and SofTer-Pro behave exactly as before.

See [docs/TESTING-STEP1.md](docs/TESTING-STEP1.md) to try it.

## Plan

1. Proof of concept (this): cloud open, view rules, NWC/IFC via profile, HealthCheck. ← here
2. Full engine: per-model Export / HealthCheck / Audit / Purge / Sync with compact, date
   parameters (`MODEL - Last Audit`, `MODEL - Last Purge`, `MODEL - Last Compact`, dd/mm/yyyy),
   sheet formats, better dialog handling.
3. Desktop app (Notion-style dark UI) + Windows Task Scheduler.
4. Rollout: installer, shared job templates, guide.
