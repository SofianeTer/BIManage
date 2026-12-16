# -*- coding: utf-8 -*-
"""Revit Model Health Check."""
__version__ = "1.1.0"


def run(doc, out_dir=None, progress=None, open_after=True, check_ids=None):
    """Collect, score and write the dashboard. Returns (html_path, json_path, report).

    check_ids: ids to run (default: every enabled check in checks_config.json).
    """
    from rvt_healthcheck import collect, scoring, report
    config = scoring.load_config()
    enabled = scoring.enabled_check_ids(config)
    ids = [c for c in enabled if check_ids is None or c in set(check_ids)]
    raw = collect.collect(doc, ids, progress=progress,
                          workset_rules=config.get("workset_rules"),
                          print_rules=config.get("print_rules"))
    rep = scoring.score(raw, config, selected=ids)
    html_path, json_path = report.write(rep, out_dir=out_dir, open_after=open_after)
    return html_path, json_path, rep
