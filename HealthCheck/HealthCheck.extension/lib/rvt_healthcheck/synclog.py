# -*- coding: utf-8 -*-
"""Reads Revit's worksharing log (<Central>_backup/<Central>.slog) to get
synchronize-with-central history per user. Pure Python, no Revit API.

The .slog is written by Revit next to every file-server central model. Cloud
(ACC/BIM 360) models have no .slog, so sync history is unavailable for them.
"""
import datetime
import io
import os
import re
import shutil
import tempfile

LINE_RX = re.compile(r"^\s*\$([0-9A-Za-z]+)\s+(\d{4}-\d{2}-\d{2})[ T](\d{2}:\d{2}:\d{2})(?:\.\d+)?\s+(.*)$")
USER_RX = re.compile(r'user="([^"]*)"')
FMT = "%Y-%m-%d %H:%M:%S"


def slog_path(central_path):
    """<dir>/<name>_backup/<name>.slog for a central .rvt path, or None."""
    if not central_path or not os.path.isfile(central_path):
        return None
    folder, fname = os.path.split(central_path)
    name = os.path.splitext(fname)[0]
    p = os.path.join(folder, name + "_backup", name + ".slog")
    return p if os.path.isfile(p) else None


def _read_text(path):
    try:
        with io.open(path, "rb") as f:
            data = f.read()
    except (IOError, OSError):
        tmp = os.path.join(tempfile.gettempdir(), "hc_slog_copy.slog")
        shutil.copyfile(path, tmp)
        with io.open(tmp, "rb") as f:
            data = f.read()
    head = data[:400]
    if head[:2] in (b"\xff\xfe", b"\xfe\xff") or b"\x00" in head:
        return data.decode("utf-16", "replace")
    return data.decode("utf-8", "replace")


def parse(text):
    """Returns list of (user, datetime) for every Synchronize with Central."""
    users = {}
    syncs = []
    last_sid = None
    for line in text.splitlines():
        m = LINE_RX.match(line)
        if m:
            sid, d, t, rest = m.groups()
            last_sid = sid
        else:
            sid, rest = last_sid, line
        um = USER_RX.search(rest)
        if um and sid:
            users[sid] = um.group(1)
            continue
        if m and rest.strip() == ">STC":
            try:
                syncs.append((sid, datetime.datetime.strptime(d + " " + t, FMT)))
            except ValueError:
                pass
    return [(users.get(sid, "unknown"), dt) for sid, dt in syncs]


def summarize(syncs, now=None, days=30):
    now = now or datetime.datetime.now()
    if not syncs:
        return None
    syncs = sorted(syncs, key=lambda s: s[1])
    last_user, last_dt = syncs[-1]
    start = now - datetime.timedelta(days=days)
    recent = [s for s in syncs if s[1] >= start]
    by_user = {}
    for u, _ in recent:
        by_user[u] = by_user.get(u, 0) + 1
    per_day = []
    for i in range(days - 1, -1, -1):
        day = (now - datetime.timedelta(days=i)).date()
        per_day.append({"label": day.strftime("%Y-%m-%d"),
                        "value": len([1 for _, dt in recent if dt.date() == day])})
    last_by_user = {}
    for u, dt in syncs:
        last_by_user[u] = dt
    return {
        "source": "slog",
        "last_sync": {"user": last_user, "date": last_dt.strftime("%Y-%m-%d %H:%M")},
        "days_since_last_sync": round((now - last_dt).total_seconds() / 86400.0, 1),
        "syncs_total": len(syncs),
        "syncs_window_days": days,
        "syncs_in_window": len(recent),
        "syncs_by_user": [{"label": u, "value": n}
                          for u, n in sorted(by_user.items(), key=lambda x: -x[1])],
        "syncs_per_day": per_day,
        "recent_syncs": [{"user": u, "date": dt.strftime("%Y-%m-%d %H:%M")}
                         for u, dt in reversed(syncs[-12:])],
        "user_last_sync": [{"user": u, "date": dt.strftime("%Y-%m-%d %H:%M")}
                           for u, dt in sorted(last_by_user.items(), key=lambda x: x[1], reverse=True)],
    }


def read_history(central_path, days=30, now=None):
    p = slog_path(central_path)
    if not p:
        return None
    return summarize(parse(_read_text(p)), now=now, days=days)
