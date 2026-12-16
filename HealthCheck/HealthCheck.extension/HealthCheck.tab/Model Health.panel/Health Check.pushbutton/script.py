# -*- coding: utf-8 -*-
"""Runs the model health check on the active model and opens the dashboard.

Click: choose the checks to run (your last selection is remembered), then Run.
Shift+Click: also choose the output folder.
"""
__title__ = "Health\nCheck"
__author__ = "BIM"
__doc__ = ("Audits the active model against modelling best practices "
           "(file size, warnings, families, views, CAD, links, worksets, rooms, standards, users) "
           "and opens a visual dashboard.\n\nClick to pick the checks to run. "
           "Shift+Click to also choose the output folder.")

import os

from pyrevit import revit, forms, script

import rvt_healthcheck
from rvt_healthcheck import report, scoring

doc = revit.doc
logger = script.get_logger()
cfg = script.get_config("rvt_healthcheck")  # shared with the Reports Folder button


def get_opt(name):
    """Read a saved option; None if missing (pyRevit 4.8 raises instead of returning a default)."""
    try:
        val = cfg.get_option(name, "")
    except Exception:
        return None
    return val or None

if doc is None or doc.IsFamilyDocument:
    forms.alert("Open a project model (not a family) to run the health check.", exitscript=True)


# ------------------------------------------------------------------ check picker
config = scoring.load_config()
cat_names = dict((c["id"], c["name"]) for c in config["categories"])
cat_order = dict((c["id"], i) for i, c in enumerate(config["categories"]))
all_ids = scoring.enabled_check_ids(config)

saved = get_opt("selected_checks")
known = get_opt("known_checks")
saved = set(saved.split(",")) if saved else None
known = set(known.split(",")) if known else set()


class CheckItem(forms.TemplateListItem):
    @property
    def name(self):
        meta = config["checks"][self.item]
        tag = "  (info)" if meta.get("weight", 1) <= 0 else ""
        return u"{}   ›   {}{}".format(cat_names.get(meta["cat"], meta["cat"]), meta["title"], tag)


def is_checked(cid):
    if saved is None:
        return True          # first run: everything ticked
    if cid not in known:
        return True          # checks added since last run start ticked
    return cid in saved


ordered = sorted(all_ids, key=lambda c: (cat_order.get(config["checks"][c]["cat"], 99),
                                         config["checks"][c]["title"]))
items = [CheckItem(cid, checked=is_checked(cid)) for cid in ordered]

selected = forms.SelectFromList.show(
    items,
    title="Model Health Check - choose the checks to run",
    multiselect=True,
    button_name="Run health check",
    width=640,
    height=720,
)
if not selected:
    script.exit()

cfg.selected_checks = ",".join(selected)
cfg.known_checks = ",".join(all_ids)
script.save_config()

# ------------------------------------------------------------------ output folder
out_dir = get_opt("output_dir") or report.default_output_dir()
if __shiftclick__:  # noqa: F821 (injected by pyRevit)
    picked = forms.pick_folder(title="Save health check reports to...")
    if not picked:
        script.exit()
    out_dir = picked
    cfg.output_dir = picked
    script.save_config()

# ------------------------------------------------------------------ run
with forms.ProgressBar(title="Model health check: {value}/{max_value}", cancellable=False) as pb:
    def progress(i, n, label):
        pb.update_progress(i, n)

    html_path, json_path, rep = rvt_healthcheck.run(doc, out_dir=out_dir, progress=progress,
                                                    open_after=False, check_ids=selected)

try:
    os.startfile(html_path)
except Exception:
    from System.Diagnostics import Process
    Process.Start(html_path)

o = rep["overall"]
errors = [c for c in rep["checks"] if c["status"] == "error"]
out = script.get_output()
out.print_md("## Health score: **{} / 100** (grade {} - {})".format(o["score"], o["grade"], o["label"]))
out.print_md("{} checks run: {} passed, {} warnings, {} failed".format(
    len(rep["checks"]), o["pass"], o["warn"], o["fail"]))
out.print_md("Dashboard: `{}`".format(html_path))
if errors:
    out.print_md("**{} checks could not run:**".format(len(errors)))
    for c in errors:
        out.print_md("- {}: {}".format(c["title"], c["error"]))
