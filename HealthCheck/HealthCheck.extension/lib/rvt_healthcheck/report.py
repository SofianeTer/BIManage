# -*- coding: utf-8 -*-
"""Writes the JSON result + self-contained HTML dashboard. Pure Python."""
import io
import json
import os
import re
import datetime

HERE = os.path.dirname(os.path.abspath(__file__))
TEMPLATE = os.path.join(HERE, "dashboard_template.html")
PLACEHOLDER = "/*HC_DATA*/null"


def default_output_dir():
    return os.path.join(os.path.expanduser("~"), "Documents", "Revit Health Checks")


def safe_name(s):
    return re.sub(r"[^\w\-. ]+", "_", s or "model").strip() or "model"


def _model_key(report):
    m = report["model"]
    return (m.get("central_path") or m.get("path") or m.get("title") or "").lower()


def load_history(out_dir, report, limit=20):
    """Previous runs of the same model found in out_dir (oldest first)."""
    hist = []
    if not os.path.isdir(out_dir):
        return hist
    key = _model_key(report)
    for f in os.listdir(out_dir):
        if not f.lower().endswith(".json"):
            continue
        try:
            with io.open(os.path.join(out_dir, f), "r", encoding="utf-8") as fh:
                d = json.load(fh)
            if _model_key(d) != key:
                continue
            vals = dict((c["id"], c["value"]) for c in d.get("checks", []))
            hist.append({"date": d["run"]["date"], "score": d["overall"]["score"],
                         "file_size_mb": vals.get("file_size_mb"),
                         "warnings_total": vals.get("warnings_total")})
        except Exception:
            continue
    hist.sort(key=lambda h: h["date"])
    return hist[-limit:]


def write(report, out_dir=None, open_after=False):
    out_dir = out_dir or default_output_dir()
    if not os.path.isdir(out_dir):
        os.makedirs(out_dir)
    now = datetime.datetime.now()
    report.setdefault("run", {})
    report["run"]["date"] = now.strftime("%Y-%m-%d %H:%M")
    history = load_history(out_dir, report)
    history.append({"date": report["run"]["date"], "score": report["overall"]["score"],
                    "file_size_mb": _val(report, "file_size_mb"),
                    "warnings_total": _val(report, "warnings_total")})
    report["history"] = history

    base = u"{}_{}".format(safe_name(report["model"].get("title")), now.strftime("%Y%m%d_%H%M%S"))
    json_path = os.path.join(out_dir, base + ".json")
    html_path = os.path.join(out_dir, base + ".html")

    stored = dict(report)
    stored.pop("history", None)
    with io.open(json_path, "w", encoding="utf-8") as f:
        f.write(_dumps(stored, indent=1))

    with io.open(TEMPLATE, "r", encoding="utf-8") as f:
        html = f.read()
    payload = _dumps(report).replace(u"</", u"<\\/")
    html = html.replace(PLACEHOLDER, payload, 1)
    with io.open(html_path, "w", encoding="utf-8") as f:
        f.write(html)

    if open_after:
        try:
            os.startfile(html_path)
        except Exception:
            pass
    return html_path, json_path


def _val(report, cid):
    for c in report["checks"]:
        if c["id"] == cid:
            return c["value"]
    return None


def _dumps(obj, indent=None):
    s = json.dumps(obj, ensure_ascii=False, indent=indent)
    try:
        return unicode(s)  # IronPython 2 / Py2
    except NameError:
        return s
