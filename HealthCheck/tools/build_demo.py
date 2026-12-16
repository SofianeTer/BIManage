# -*- coding: utf-8 -*-
"""Builds a demo dashboard from sample data (no Revit needed).

    python tools/build_demo.py
Output: demo/  (open the newest .html)
"""
import io
import json
import os
import random
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "HealthCheck.extension", "lib"))
from rvt_healthcheck import scoring, report  # noqa: E402

OUT = os.path.join(ROOT, "demo")
random.seed(4)


def items(n, prefix, info=None):
    return [{"id": 100000 + random.randint(0, 900000), "name": "{} {}".format(prefix, i + 1), "info": info}
            for i in range(min(n, 150))]


def chk(v, its=None, note=None, na=False, total=None):
    d = {"value": v, "na": na}
    if its:
        d["items"], d["items_total"] = its, total or len(its)
    if note:
        d["note"] = note
    return d


def ws(name, valid, cats, link=False):
    c = [{"label": k, "value": v} for k, v in cats]
    return {"name": name, "valid": valid, "is_link_ws": link, "elements": sum(v for _, v in cats), "categories": c}


WORKSETS = [
    ws("AX-Elements", True, [("Walls", 9120), ("Doors", 4211), ("Floors", 3120), ("Windows", 2455), ("Ceilings", 1530),
                             ("Railings", 980), ("Stairs", 212), ("Roofs", 44), ("Generic Models", 610), ("Columns", 88)]),
    ws("AX-Facade", True, [("Curtain Panels", 16210), ("Curtain Wall Mullions", 15988), ("Walls", 2240)]),
    ws("AX-Interior Walls", True, [("Walls", 7062), ("Generic Models", 140)]),
    ws("IX-Furniture", True, [("Furniture", 9804), ("Casework", 1210), ("Furniture Systems", 344)]),
    ws("AX-Levels and Grids", True, [("Levels", 46), ("Grids", 38), ("Scope Boxes", 6)]),
    ws("Link_SX_Structure", True, [("RVT Links", 1)], True),
    ws("Link_MX_Services", True, [], True),
    ws("Link_AX_Podium", True, [("RVT Links", 2)], True),
    ws("Link-AX", False, [("RVT Links", 1)]),
    ws("Workset1", True, [("Generic Models", 2140), ("Plumbing Fixtures", 1977), ("RVT Links", 1), ("Furniture", 12)]),
    ws("_Shared levels and grids", True, [("Levels", 12), ("Grids", 9)]),
    ws("Arch_Site", False, [("Topography", 3), ("Planting", 412), ("Site", 96), ("Parking", 210)]),
    ws("SX_Columns", False, [("Structural Columns", 312)]),
]

def team_data():
    import datetime
    from rvt_healthcheck import synclog
    now = datetime.datetime(2026, 11, 5, 12, 0)
    people = [("sterzout", 9), ("a.haddad", 6), ("m.khan", 5), ("j.fernandes", 3), ("r.nair", 2), ("l.petrov", 1)]
    syncs = []
    for d in range(45):
        day = now - datetime.timedelta(days=d)
        if day.weekday() == 4:  # Friday off in Dubai
            continue
        for user, rate in people:
            for _ in range(random.randint(0, rate // 2 + 1)):
                syncs.append((user, day.replace(hour=random.randint(8, 18), minute=random.randint(0, 59))))
    syncs = [s for s in syncs if s[1] <= now - datetime.timedelta(minutes=95)]
    syncs.append(("a.haddad", now - datetime.timedelta(minutes=95)))
    s = synclog.summarize(syncs, now=now)
    created = [("sterzout", 61200), ("a.haddad", 44100), ("m.khan", 38900), ("j.fernandes", 17800),
               ("r.nair", 9100), ("l.petrov", 6200), ("k.osei", 4100), ("t.ivanova", 2833)]
    changed = [("a.haddad", 52800), ("sterzout", 50400), ("m.khan", 41000), ("j.fernandes", 21900),
               ("r.nair", 11300), ("l.petrov", 6833)]
    borrowed = [("a.haddad", 1240), ("m.khan", 310), ("sterzout", 56)]
    rows = lambda l: [{"label": k, "value": v} for k, v in l]
    return {"elements_total": 184233, "elements_queried": 61411, "sampled": True,
            "created_by": rows(created), "last_changed_by": rows(changed), "borrowed_by": rows(borrowed),
            "sync": s, "sync_note": None}


TEAM = team_data()

raw = {
    "model": {"title": "KC_DXB_Tower_ARCH_Central", "path": r"C:\Revit Local\KC_DXB_Tower_ARCH_Central_sterzout.rvt",
              "revit_version": "Autodesk Revit 2025", "revit_build": "25.3.10.31", "user": "sterzout",
              "workshared": True, "cloud": False,
              "central_path": r"\\kc-dxb-fs01\Projects\2417 Tower\BIM\KC_DXB_Tower_ARCH_Central.rvt"},
    "duration_s": 18.4,
    "checks": {
        "file_size_mb": chk(312.4, note="Measured on central file"),
        "element_count": chk(184233),
        "purgeable_elements": chk(742, items(150, "Unused type", "Family Symbol"), total=742),
        "model_lines": chk(412),
        "detail_lines": chk(8120),
        "warnings_total": chk(1137),
        "warnings_per_1k": chk(6.2),
        "warnings_duplicates": chk(46, items(46, "Basic Wall : 200mm Block", "There are identical instances in the same place")),
        "warnings_overlaps": chk(212, items(150, "Floor : 150 Slab", "Highlighted floors overlap"), total=212),
        "warnings_room": chk(18, items(18, "Room", "Room is not in a properly enclosed region")),
        "families_total": chk(486),
        "families_inplace": chk(23, items(23, "Model In-Place", "Generic Models")),
        "families_unused": chk(64, items(64, "Family", "Furniture")),
        "families_duplicate_names": chk(3, [{"id": 455120, "name": "KC_Door_Single1", "info": "duplicate of 'KC_Door_Single'"},
                                             {"id": 455188, "name": "KC_Window_Fixed2", "info": "duplicate of 'KC_Window_Fixed'"},
                                             {"id": 455301, "name": "Desk1", "info": "duplicate of 'Desk'"}]),
        "mirrored_instances": chk(37, items(37, "KC_Door_Single : 900x2100", "Doors")),
        "group_types_unused": chk(4, items(4, "Group", "Model Groups")),
        "model_group_instances": chk(126),
        "views_total": chk(1214),
        "sheets_total": chk(186),
        "views_not_on_sheets_pct": chk(41.3, items(150, "Section", "Section"), "402 of 973 graphical views", total=402),
        "sheet_views_no_template_pct": chk(12.4, items(71, "Level", "FloorPlan"), "71 of 571 views on sheets"),
        "view_templates_unused": chk(9, items(9, "Template", "FloorPlan")),
        "views_default_names": chk(88, items(88, "Section", "Section")),
        "sheets_empty": chk(2, [{"id": 600112, "name": "A-900 - UNNAMED"}, {"id": 600113, "name": "A-901 - UNNAMED"}]),
        "schedules_not_on_sheets": chk(14, items(14, "QA Schedule")),
        "view_filters_unused": chk(11, items(11, "Filter")),
        "cad_imports": chk(3, [{"id": 712001, "name": "site_survey.dwg", "info": "view: Site Plan"},
                               {"id": 712002, "name": "logo.dwg", "info": "view: Legend"},
                               {"id": 712003, "name": "struct_grid.dwg", "info": None}]),
        "cad_links": chk(17, items(17, "MEP_layout.dwg", "view: L01")),
        "cad_not_view_specific": chk(1, [{"id": 712003, "name": "struct_grid.dwg", "info": "IMPORTED"}]),
        "revit_links_unloaded": chk(1, [{"id": 800001, "name": "KC_DXB_Tower_FACADE.rvt", "info": "NotFound"}]),
        "revit_links_unpinned": chk(2, [{"id": 800010, "name": "KC_DXB_Tower_STR.rvt : 1"}, {"id": 800011, "name": "KC_DXB_Tower_MEP.rvt : 1"}]),
        "revit_links_attached": chk(0),
        "raster_images": chk(12, items(12, "image.png")),
        "point_clouds": chk(0),
        "worksets_user": chk(len(WORKSETS), [{"id": None, "name": w["name"], "info": ", ".join(
            "{} ({})".format(c["label"], c["value"]) for c in w["categories"][:6])} for w in WORKSETS]),
        "worksets_naming": chk(len([w for w in WORKSETS if not w["valid"]]),
                               [{"id": None, "name": w["name"], "info": None} for w in WORKSETS if not w["valid"]],
                               "Valid: AX/SX/MX/IX/LX/EX/PX-<Description> or Link_AX/IX/EX/PX/MX/LX/SX_<Description>"),
        "links_workset": chk(2, [{"id": 800011, "name": "KC_DXB_Tower_MEP.rvt : 1", "info": "on workset 'Workset1'"},
                                 {"id": 800012, "name": "KC_DXB_Tower_FACADE.rvt : 1", "info": "on workset 'Link-AX'"}],
                             "5 link instance(s) checked. Required: Link_AX/IX/EX/PX/MX/LX/SX_<Description>"),
        "levels_grids_workset": chk(0),
        "levels_unpinned": chk(0),
        "grids_unpinned": chk(6, items(6, "Grid", None)),
        "project_info_missing": chk(1, [{"id": 1001, "name": "Client Name", "info": "Owner"}]),
        "starting_view_missing": chk(0, note="Starting view: 00 - START HERE"),
        "design_options": chk(3),
        "phases": chk(2),
        "rooms_total": chk(842),
        "rooms_unplaced": chk(5, items(5, "Room", "unplaced")),
        "rooms_not_enclosed": chk(9, items(9, "Room", "not enclosed / redundant")),
        "areas_issues": chk(0),
        "spaces_issues": chk(0, na=True, note="No spaces in model"),
        "line_styles": chk(94),
        "line_patterns_imported": chk(27, items(27, "IMPORT-DASHED")),
        "cad_object_styles": chk(22, items(22, "survey.dwg")),
        "text_types": chk(19),
        "dimension_types": chk(16),
        "fill_patterns": chk(118),
        "materials": chk(311),
        "ref_planes_unnamed": chk(44),
        "text_notes": chk(5380),
        "team_last_sync_days": chk(TEAM["sync"]["days_since_last_sync"],
                                   note="Last sync by {} on {}".format(TEAM["sync"]["last_sync"]["user"], TEAM["sync"]["last_sync"]["date"])),
        "team_active_users": chk(len(TEAM["sync"]["syncs_by_user"]), note="Users who synchronized in the last 30 days"),
        "team_syncs_30d": chk(TEAM["sync"]["syncs_in_window"]),
        "team_top_contributor_pct": chk(33.2, note="Top contributor: sterzout"),
        "team_borrowed_elements": chk(1606, note="Estimated from a sample"),
    },
    "charts": {
        "worksets": WORKSETS,
        "team": TEAM,
        "warning_types_total": 27,
        "warnings_by_type": [
            {"label": "Highlighted floors overlap.", "value": 212},
            {"label": "Highlighted walls overlap. One of them may be ignored when Revit finds room boundaries.", "value": 188},
            {"label": "Elements have duplicate 'Mark' values.", "value": 164},
            {"label": "Line is slightly off axis and may cause inaccuracies.", "value": 131},
            {"label": "Highlighted elements are joined but do not intersect.", "value": 102},
            {"label": "Wall is slightly off axis and may cause inaccuracies.", "value": 77},
            {"label": "There are identical instances in the same place.", "value": 46},
            {"label": "Room separation line is slightly off axis.", "value": 39},
            {"label": "Room is not in a properly enclosed region.", "value": 18},
            {"label": "Area is not in a properly enclosed region.", "value": 11},
        ],
        "elements_by_category": [
            {"label": "Walls", "value": 18422}, {"label": "Curtain Panels", "value": 16210},
            {"label": "Curtain Wall Mullions", "value": 15988}, {"label": "Furniture", "value": 9804},
            {"label": "Doors", "value": 4211}, {"label": "Floors", "value": 3120},
            {"label": "Generic Models", "value": 2890}, {"label": "Windows", "value": 2455},
            {"label": "Plumbing Fixtures", "value": 1977}, {"label": "Ceilings", "value": 1530},
            {"label": "Railings", "value": 980}, {"label": "Stairs", "value": 212},
        ],
        "views_breakdown": [{"label": "On sheets", "value": 571}, {"label": "Not on sheets", "value": 402},
                            {"label": "Schedules", "value": 96}, {"label": "View templates", "value": 64}],
        "families_breakdown": [{"label": "Used", "value": 399}, {"label": "Unused", "value": 64},
                               {"label": "In-place", "value": 23}],
    },
}

if __name__ == "__main__":
    if not os.path.isdir(OUT):
        os.makedirs(OUT)
    config = scoring.load_config()
    rep = scoring.score(raw, config)
    # seed a few fake previous runs so the trend chart shows
    for i, (date, s, w, fs) in enumerate([("2026-08-03 09:10", 52.4, 1890, 341.0), ("2026-09-07 10:02", 58.1, 1622, 312.5),
                                           ("2026-10-05 16:40", 63.7, 1355, 287.9)]):
        old = json.loads(json.dumps(rep))
        old["run"] = {"date": date}
        old["overall"]["score"] = s
        for c in old["checks"]:
            if c["id"] == "warnings_total":
                c["value"] = w
            if c["id"] == "file_size_mb":
                c["value"] = fs
        p = os.path.join(OUT, "KC_DXB_Tower_ARCH_Central_hist{}.json".format(i))
        if not os.path.exists(p):
            with io.open(p, "w", encoding="utf-8") as f:
                f.write(json.dumps(old, ensure_ascii=False))
    html, js = report.write(rep, out_dir=OUT)
    print("Score:", rep["overall"])
    print(html)
