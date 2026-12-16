# -*- coding: utf-8 -*-
"""Runs the health check for BIManage (no dialogs).

BIManage writes a request file, then presses this button. The script finds the
requested open model, runs the checks, and writes a response file. Clicking it by
hand without a pending request just shows a short note.
"""
__title__ = "Batch Run"
__author__ = "BIM"
__context__ = "zero-doc"   # must work even when the model is open in the background
__doc__ = "Used by BIManage to run the health check unattended. Not needed for normal use."

import io
import json
import os
import traceback

from System import Environment

import rvt_healthcheck

FOLDER = os.path.join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                      "BIManage", "Batch")
REQUEST = os.path.join(FOLDER, "hc_request.json")
RESPONSE = os.path.join(FOLDER, "hc_response.json")


def write_response(data):
    tmp = RESPONSE + ".tmp"
    with io.open(tmp, "w", encoding="utf-8") as f:
        f.write(json.dumps(data, ensure_ascii=False))
    if os.path.exists(RESPONSE):
        os.remove(RESPONSE)
    os.rename(tmp, RESPONSE)  # appears in one piece for the waiting C# side


def find_doc(app, title, path):
    for d in app.Documents:
        if d.IsLinked or d.IsFamilyDocument:
            continue
        if path and d.PathName and d.PathName.lower() == path.lower():
            return d
        if title and d.Title == title:
            return d
    return None


def main():
    if not os.path.exists(REQUEST):
        from pyrevit import forms
        forms.alert("No BIManage request is waiting. Use the Health Check button instead.")
        return

    with io.open(REQUEST, "r", encoding="utf-8") as f:
        req = json.load(f)
    os.remove(REQUEST)  # one request, one run

    resp = {"id": req.get("id"), "ok": False}
    try:
        doc = find_doc(__revit__.Application, req.get("doc_title"), req.get("doc_path"))  # noqa: F821
        if doc is None:
            raise Exception("Model '{}' is not open in Revit.".format(req.get("doc_title")))
        html, js, rep = rvt_healthcheck.run(doc, out_dir=req.get("out_dir"), progress=None,
                                            open_after=False, check_ids=req.get("check_ids"))
        o = rep["overall"]
        resp.update({"ok": True, "html": html, "json": js, "score": o.get("score"),
                     "grade": o.get("grade"), "checks": len(rep["checks"]), "failed": o.get("fail", 0)})
    except Exception as ex:
        resp["error"] = u"{}\n{}".format(ex, traceback.format_exc())
    write_response(resp)


main()
