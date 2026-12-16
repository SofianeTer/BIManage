# -*- coding: utf-8 -*-
"""Scoring - pure Python, no Revit API (testable outside Revit)."""
import io
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
CONFIG_PATH = os.path.join(HERE, "checks_config.json")

GRADES = [(90, "A", "Excellent"), (75, "B", "Good"), (60, "C", "Fair"), (45, "D", "Poor"), (0, "F", "Critical")]


def load_config(path=None):
    with io.open(path or CONFIG_PATH, "r", encoding="utf-8") as f:
        return json.load(f)


def enabled_check_ids(config):
    return [cid for cid, c in config["checks"].items() if c.get("enabled", True)]


def score_value(v, good, warn):
    """100 at/below good, 60 at warn, 0 at 2x warn (linear in between)."""
    if v <= good:
        return 100.0
    if warn <= good:  # zero tolerance check
        return 0.0
    if v <= warn:
        return 100.0 - 40.0 * (v - good) / float(warn - good)
    limit = warn * 2.0 if warn > 0 else good + 1
    if v >= limit:
        return 0.0
    return 60.0 - 60.0 * (v - warn) / float(limit - warn)


def status_for(v, good, warn):
    if v <= good:
        return "pass"
    if v <= warn:
        return "warn"
    return "fail"


def grade_for(score):
    for floor, letter, label in GRADES:
        if score >= floor:
            return letter, label
    return "F", "Critical"


def _wavg(pairs):
    tw = sum(w for _, w in pairs)
    if tw <= 0:
        return None
    return round(sum(s * w for s, w in pairs) / tw, 1)


def score(raw, config, selected=None):
    """Merge collected raw data with config -> full report dict.

    selected: optional list of check ids that were run; others are left out of the report.
    """
    cats = config["categories"]
    sel = set(selected) if selected is not None else None
    checks_out = []
    for cid, meta in config["checks"].items():
        if not meta.get("enabled", True) or (sel is not None and cid not in sel):
            continue
        r = raw["checks"].get(cid, {"value": None, "na": True, "error": "Not collected"})
        c = {
            "id": cid,
            "cat": meta["cat"],
            "title": meta["title"],
            "unit": meta.get("unit", ""),
            "good": meta["good"],
            "warn": meta["warn"],
            "weight": meta.get("weight", 1),
            "advice": meta.get("advice", ""),
            "value": r.get("value"),
            "note": r.get("note"),
            "error": r.get("error"),
            "items": r.get("items", []),
            "items_total": r.get("items_total", len(r.get("items", []))),
        }
        if r.get("error"):
            c["status"], c["score"] = "error", None
        elif r.get("na") or c["value"] is None:
            c["status"], c["score"] = "na", None
        elif c["weight"] <= 0:
            c["status"], c["score"] = "info", None
        else:
            v = float(c["value"])
            c["status"] = status_for(v, c["good"], c["warn"])
            c["score"] = round(score_value(v, c["good"], c["warn"]), 1)
        checks_out.append(c)

    order = dict((cat["id"], i) for i, cat in enumerate(cats))
    checks_out.sort(key=lambda c: (order.get(c["cat"], 99), -c["weight"], c["title"]))

    cat_out = []
    for cat in cats:
        cc = [c for c in checks_out if c["cat"] == cat["id"]]
        if not cc:
            continue  # nothing selected in this category
        scored = [(c["score"], c["weight"]) for c in cc if c["score"] is not None]
        s = _wavg(scored)
        cat_out.append({
            "id": cat["id"], "name": cat["name"], "score": s,
            "grade": grade_for(s)[0] if s is not None else None,
            "pass": len([c for c in cc if c["status"] == "pass"]),
            "warn": len([c for c in cc if c["status"] == "warn"]),
            "fail": len([c for c in cc if c["status"] == "fail"]),
        })

    overall = _wavg([(c["score"], c["weight"]) for c in checks_out if c["score"] is not None]) or 0.0
    letter, label = grade_for(overall)

    priorities = sorted([c for c in checks_out if c["status"] in ("fail", "warn")],
                        key=lambda c: -(c["weight"] * (100 - c["score"])))[:6]

    return {
        "model": raw["model"],
        "run": raw.get("run", {}),
        "duration_s": raw.get("duration_s"),
        "overall": {"score": overall, "grade": letter, "label": label,
                    "pass": len([c for c in checks_out if c["status"] == "pass"]),
                    "warn": len([c for c in checks_out if c["status"] == "warn"]),
                    "fail": len([c for c in checks_out if c["status"] == "fail"])},
        "categories": cat_out,
        "checks": checks_out,
        "checks_available": len(enabled_check_ids(config)),
        "priorities": [c["id"] for c in priorities],
        "charts": raw.get("charts", {}),
    }
