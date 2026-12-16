# Revit Model Health Check (pyRevit extension)

One click in Revit audits the active model against modelling best practices and opens a visual dashboard (HTML, works offline, light/dark, printable to PDF).

## Install (one time)

1. pyRevit must be installed (it is on this machine).
2. In Revit: **pyRevit tab › Settings › Custom Extension Directories › Add folder** and choose this folder (the one containing `HealthCheck.extension`). Save & Reload.
   Or from a terminal:
   ```bash
   pyrevit extensions paths add "C:\Users\Sofiane.Terzout\OneDrive - KLING CONSULT GMBH - DUBAI BRANCH\Desktop\CLAUDE\Health check"
   ```
3. A new **HealthCheck** tab appears with **Health Check** and **Reports Folder** buttons.

## Use

- **Health Check**: opens a checklist of all checks (grouped by category, with a search box and Check all / Uncheck all). Tick the checks you want and press **Run health check**. Your selection is remembered for next time; checks added later start ticked. The dashboard then opens. Reports are saved to `Documents\Revit Health Checks\` as `.html` and `.json`.
- **Shift+Click** Health Check to pick a different output folder (for example a shared project folder, so the score history is shared). The folder is remembered and used by the **Reports Folder** button.
- The score only covers the checks you ran, so comparing a partial run with a full run in the history chart is not like-for-like.
- Each run of the same model is added to the **Score history** chart.
- In the checklist, click a row to see how to fix it and the affected elements. **Copy IDs** → Revit **Manage › Select by ID** → paste.

## What it checks (56 checks, 8 categories)

| Category | Checks |
|---|---|
| File & Performance | file size (central / local / cloud cache), element count, purgeable elements (Revit 2024+), model lines, detail lines |
| Warnings | total, per 1,000 elements, duplicate instances, overlaps, room/area boundary warnings, top-10 warning types chart |
| Families & Groups | in-place, unused, duplicate-loaded (`Door1`), mirrored doors/windows, unused group types, model group instances |
| Views & Sheets | views not on sheets %, sheet views without template %, unused view templates, default/copy view names, empty sheets, schedules not on sheets, unused filters |
| Links & Imports | imported CAD, linked CAD, CAD in all views, unloaded/unpinned/attached Revit links, raster images, point clouds |
| Worksharing & Coordination | worksets, levels/grids workset, unpinned levels and grids, project information, starting view, design options, phases |
| Rooms, Areas & Spaces | unplaced and not-enclosed rooms, areas, MEP spaces |
| Standards & Annotation | line styles, imported line patterns, CAD object styles, text types, dimension types, fill patterns, materials, unnamed reference planes |
| Collaboration & Users (info) | last synchronize (who and when), active users and syncs in the last 30 days, % of elements created / last changed / borrowed per user |

### Collaboration & users data

- **Sync history** is read from Revit's worksharing log next to the central model: `<Central>_backup\<Central>.slog`. The user running the check needs read access to that folder. Cloud (ACC/BIM 360) models have no `.slog`, so sync history is not shown for them.
- **User contribution** uses Revit's worksharing info (Creator, Last Changed By, Owner) for each model element. On models with more than 60,000 model elements a uniform sample is used and the dashboard says so.

## Scoring

Each check compares its value to two thresholds: **≤ good → Pass (100)**, **≤ warn → Warning (100→60)**, above warn → **Fail (60→0)**.
Category and overall scores are weighted averages. Grade: A ≥ 90, B ≥ 75, C ≥ 60, D ≥ 45, F below that.

**To change thresholds, weights, advice text or turn checks off**, edit
`HealthCheck.extension/lib/rvt_healthcheck/checks_config.json` (`weight: 0` = info only, `"enabled": false` = skip). No code changes are needed.

### Workset standard

Set in the `workset_rules` block of `checks_config.json`:

- Model worksets must be named `<Discipline>-<Description>`, with discipline **AX**, **SX**, **MX**, **IX**, **LX**, **EX** or **PX**. Example: `AX-Elements`.
- Revit link instances must sit on a workset named `Link_<Discipline>_<Description>` (AX, IX, EX, PX, MX, LX, SX). Example: `Link_SX_Structure`. A description is required, so `Link_AX` on its own fails.
- Any workset containing "Shared Levels and Grids" is accepted, whatever the prefix, suffix or case (e.g. `_Shared levels and grids`). This is set by `allowed_patterns` (regex); add more patterns there.
- Add exact names to `allowed_exceptions` to accept them anyway. Set `case_sensitive` to false to accept `ax-elements`.
- The dashboard's **Worksets** panel lists every user workset, whether its name passes, and the categories (with counts) hosted on it.

## Adding a check

1. Add an entry to `checks_config.json` with a new id.
2. Add `def chk_<id>(ctx):` to `collect.py` that returns `result(value, items)`.

## Files

```
HealthCheck.extension/
  HealthCheck.tab/Model Health.panel/
    Health Check.pushbutton/script.py    # button: run + open dashboard
    Reports Folder.pushbutton/script.py  # button: open reports folder
  lib/rvt_healthcheck/
    collect.py              # Revit API data collection (all checks)
    scoring.py              # thresholds -> scores/grades (pure Python)
    report.py               # writes JSON + HTML, score history
    checks_config.json      # thresholds, weights, advice
    dashboard_template.html # the dashboard
tools/build_demo.py         # builds a demo dashboard from sample data (no Revit)
```

Compatible with Revit 2021–2026 and the IronPython 2.7/3 and CPython pyRevit engines.
