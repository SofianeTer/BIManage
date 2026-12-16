# -*- coding: utf-8 -*-
"""Revit model data collection for the health check.

Compatible with IronPython 2.7 / 3.4 and CPython (pythonnet) engines in pyRevit,
Revit 2021 - 2026. Every check is isolated: if one fails it is reported as an
error and the rest still run.
"""
import os
import re
import time
import traceback

from Autodesk.Revit import DB
from System.Collections.Generic import HashSet

MAX_ITEMS = 150  # max element names listed per check in the dashboard


# --------------------------------------------------------------------------- helpers
def eid(element_id):
    """ElementId -> int (Revit 2024+ uses .Value, older .IntegerValue)."""
    try:
        return int(element_id.Value)
    except AttributeError:
        return int(element_id.IntegerValue)


def ename(el):
    if el is None:
        return u"<none>"
    for getter in (lambda e: e.Name,
                   lambda e: DB.Element.Name.GetValue(e),
                   lambda e: DB.Element.Name.__get__(e)):
        try:
            n = getter(el)
            if n is not None:
                return n
        except Exception:
            pass
    return u"<unnamed>"


def item(el, label=None, extra=None):
    d = {"id": eid(el.Id), "name": label if label is not None else ename(el)}
    if extra:
        d["info"] = extra
    return d


def fec(doc):
    return DB.FilteredElementCollector(doc)


def of_class(doc, cls):
    return list(fec(doc).OfClass(cls))


def of_cat_instances(doc, bic):
    return list(fec(doc).OfCategory(bic).WhereElementIsNotElementType())


def of_cat_types(doc, bic):
    return list(fec(doc).OfCategory(bic).WhereElementIsElementType())


def is_invalid(element_id):
    return element_id is None or element_id == DB.ElementId.InvalidElementId


def result(value, items=None, note=None, na=False):
    r = {"value": value, "na": na}
    if items:
        r["items_total"] = len(items)
        r["items"] = items[:MAX_ITEMS]
    if note:
        r["note"] = note
    return r


def na(note):
    return result(None, note=note, na=True)


# --------------------------------------------------------------------------- shared context
class Context(object):
    """Expensive collections computed once and shared by all checks."""

    def __init__(self, doc, rules=None, print_rules=None, selected=None):
        self.doc = doc
        self.app = doc.Application
        self.version = int(self.app.VersionNumber)
        self.rules = rules or {}
        self.print_rules = print_rules or {}
        self.selected = set(selected) if selected else None
        self.workshared = bool(doc.IsWorkshared)
        self._print = None

        self.used_type_ids = set()
        self.category_counts = {}
        self.ws_categories = {}  # workset id -> {category name: count}
        self.model_element_ids = []
        self.element_count = 0
        self._team = None
        self._team_done = False
        for el in fec(doc).WhereElementIsNotElementType():
            cat = el.Category
            if cat is None:
                continue
            self.element_count += 1
            if self.workshared:
                try:
                    d = self.ws_categories.setdefault(eid(el.WorksetId), {})
                    cn = cat.Name
                    d[cn] = d.get(cn, 0) + 1
                except Exception:
                    pass
            try:
                tid = el.GetTypeId()
                if not is_invalid(tid):
                    self.used_type_ids.add(eid(tid))
            except Exception:
                pass
            try:
                if cat.CategoryType == DB.CategoryType.Model:
                    n = cat.Name
                    self.category_counts[n] = self.category_counts.get(n, 0) + 1
                    self.model_element_ids.append(el.Id)
            except Exception:
                pass

        self.warnings = list(doc.GetWarnings())

        all_views = of_class(doc, DB.View)
        self.templates = [v for v in all_views if v.IsTemplate]
        self.views = [v for v in all_views if not v.IsTemplate]

        self.on_sheet = set()
        self.schedule_owner_sheets = set()
        for vp in of_class(doc, DB.Viewport):
            self.on_sheet.add(eid(vp.ViewId))
        for ss in of_class(doc, DB.ScheduleSheetInstance):
            try:
                if ss.IsTitleblockRevisionSchedule:
                    continue
            except Exception:
                pass
            self.on_sheet.add(eid(ss.ScheduleId))
            self.schedule_owner_sheets.add(eid(ss.OwnerViewId))

        self._unused = None
        self._unused_done = False

    def unused_ids(self):
        """Purgeable element ids (Revit 2024+), else None."""
        if not self._unused_done:
            self._unused_done = True
            if hasattr(self.doc, "GetUnusedElements"):
                try:
                    s = self.doc.GetUnusedElements(HashSet[DB.ElementId]())
                    self._unused = set(eid(i) for i in s)
                except Exception:
                    self._unused = None
        return self._unused


# --------------------------------------------------------------------------- File & performance
def _cloud_cache_file(ctx):
    """Find the local cache .rvt of a cloud model."""
    try:
        guid = str(ctx.doc.GetCloudModelPath().GetModelGUID())
    except Exception:
        return None
    base = os.path.join(os.environ.get("LOCALAPPDATA", ""), "Autodesk", "Revit",
                        "Autodesk Revit {}".format(ctx.version), "CollaborationCache")
    if not os.path.isdir(base):
        return None
    target = guid.lower() + ".rvt"
    for root, dirs, files in os.walk(base):
        dirs[:] = [d for d in dirs if d.lower() != "backup"]
        for f in files:
            if f.lower() == target:
                return os.path.join(root, f)
    return None


def chk_file_size_mb(ctx):
    doc = ctx.doc
    path = None
    note = None
    try:
        in_cloud = doc.IsModelInCloud
    except Exception:
        in_cloud = False
    if in_cloud:
        path = _cloud_cache_file(ctx)
        note = "Cloud model - measured from local cache"
    elif doc.IsWorkshared:
        try:
            cp = DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(
                doc.GetWorksharingCentralModelPath())
            if os.path.isfile(cp):
                path, note = cp, "Measured on central file"
        except Exception:
            pass
    if not path and doc.PathName and os.path.isfile(doc.PathName):
        path, note = doc.PathName, "Measured on " + ("local file" if doc.IsWorkshared else "file")
    if not path:
        return na("File not saved or not reachable")
    size = round(os.path.getsize(path) / 1048576.0, 1)
    return result(size, note=note)


def chk_element_count(ctx):
    return result(ctx.element_count)


def chk_purgeable_elements(ctx):
    u = ctx.unused_ids()
    if u is None:
        return na("Needs Revit 2024 or newer")
    items = []
    for i in list(u)[:MAX_ITEMS]:
        el = ctx.doc.GetElement(DB.ElementId(i))
        if el is not None:
            cat = el.Category.Name if el.Category else el.GetType().Name
            items.append({"id": i, "name": ename(el), "info": cat})
    r = result(len(u), items)
    r["items_total"] = len(u)
    return r


def _curves(ctx, kind):
    out = []
    for c in of_class(ctx.doc, DB.CurveElement):
        try:
            if c.CurveElementType == kind:
                out.append(c)
        except Exception:
            pass
    return out


def chk_model_lines(ctx):
    return result(len(_curves(ctx, DB.CurveElementType.ModelCurve)))


def chk_detail_lines(ctx):
    return result(len(_curves(ctx, DB.CurveElementType.DetailCurve)))


# --------------------------------------------------------------------------- Warnings
def _warning_groups(ctx):
    groups = {}
    for w in ctx.warnings:
        d = w.GetDescriptionText()
        groups.setdefault(d, []).append(w)
    return groups


def _warning_items(ctx, warnings):
    items = []
    for w in warnings:
        ids = list(w.GetFailingElements())
        names = []
        for i in ids[:3]:
            el = ctx.doc.GetElement(i)
            names.append(u"{} [{}]".format(ename(el), eid(i)))
        items.append({"id": eid(ids[0]) if ids else None,
                      "name": u", ".join(names),
                      "info": w.GetDescriptionText()})
        if len(items) >= MAX_ITEMS:
            break
    return items


def _warnings_matching(ctx, patterns):
    rx = re.compile(patterns, re.I)
    return [w for w in ctx.warnings if rx.search(w.GetDescriptionText())]


def chk_warnings_total(ctx):
    return result(len(ctx.warnings))


def chk_warnings_per_1k(ctx):
    if ctx.element_count == 0:
        return result(0)
    return result(round(len(ctx.warnings) * 1000.0 / ctx.element_count, 1))


def chk_warnings_duplicates(ctx):
    ws = _warnings_matching(ctx, r"identical instances|duplicate")
    r = result(len(ws), _warning_items(ctx, ws))
    r["items_total"] = len(ws)
    return r


def chk_warnings_overlaps(ctx):
    ws = _warnings_matching(ctx, r"overlap")
    r = result(len(ws), _warning_items(ctx, ws))
    r["items_total"] = len(ws)
    return r


def chk_warnings_room(ctx):
    ws = _warnings_matching(ctx, r"(room|area|space).*(enclosed|redundant|separation)|(enclosed|redundant).*(room|area|space)")
    r = result(len(ws), _warning_items(ctx, ws))
    r["items_total"] = len(ws)
    return r


# --------------------------------------------------------------------------- Families & groups
def _families(ctx):
    return of_class(ctx.doc, DB.Family)


def chk_families_total(ctx):
    return result(len(_families(ctx)))


def chk_families_inplace(ctx):
    items = [item(f, extra=f.FamilyCategory.Name if f.FamilyCategory else None)
             for f in _families(ctx) if f.IsInPlace]
    return result(len(items), items)


def chk_families_unused(ctx):
    unused = ctx.unused_ids()
    items = []
    for f in _families(ctx):
        if f.IsInPlace:
            continue
        sym_ids = [eid(i) for i in f.GetFamilySymbolIds()]
        if unused is not None:
            is_unused = eid(f.Id) in unused or (sym_ids and all(s in unused for s in sym_ids))
        else:
            is_unused = not any(s in ctx.used_type_ids for s in sym_ids)
        if is_unused:
            items.append(item(f, extra=f.FamilyCategory.Name if f.FamilyCategory else None))
    note = None if unused is not None else "Approximate (no placed instances) - Revit 2023 or older"
    return result(len(items), items, note)


def chk_families_duplicate_names(ctx):
    fams = _families(ctx)
    names = set(ename(f) for f in fams)
    rx = re.compile(r"^(.*?)\s*\d+$")
    items = []
    for f in fams:
        n = ename(f)
        m = rx.match(n)
        if m and m.group(1) and m.group(1) != n and m.group(1) in names:
            items.append(item(f, extra=u"duplicate of '{}'".format(m.group(1))))
    return result(len(items), items)


def chk_mirrored_instances(ctx):
    items = []
    for bic in (DB.BuiltInCategory.OST_Doors, DB.BuiltInCategory.OST_Windows):
        for fi in fec(ctx.doc).OfCategory(bic).OfClass(DB.FamilyInstance):
            try:
                if fi.Mirrored:
                    items.append(item(fi, u"{} : {}".format(fi.Symbol.FamilyName, ename(fi)),
                                      fi.Category.Name))
            except Exception:
                pass
    return result(len(items), items)


def chk_group_types_unused(ctx):
    items = []
    for bic in (DB.BuiltInCategory.OST_IOSModelGroups, DB.BuiltInCategory.OST_IOSDetailGroups):
        for gt in of_cat_types(ctx.doc, bic):
            try:
                if gt.Groups.Size == 0:
                    items.append(item(gt, extra=gt.Category.Name))
            except Exception:
                pass
    return result(len(items), items)


def chk_model_group_instances(ctx):
    groups = of_cat_instances(ctx.doc, DB.BuiltInCategory.OST_IOSModelGroups)
    return result(len([g for g in groups if isinstance(g, DB.Group)]))


# --------------------------------------------------------------------------- Views & sheets
GRAPHIC_VIEW_TYPES = None


def _graphic_types():
    global GRAPHIC_VIEW_TYPES
    if GRAPHIC_VIEW_TYPES is None:
        names = ["FloorPlan", "CeilingPlan", "Elevation", "Section", "Detail", "ThreeD",
                 "AreaPlan", "EngineeringPlan", "DraftingView"]
        GRAPHIC_VIEW_TYPES = set(getattr(DB.ViewType, n) for n in names if hasattr(DB.ViewType, n))
    return GRAPHIC_VIEW_TYPES


def _graphic_views(ctx):
    return [v for v in ctx.views if v.ViewType in _graphic_types()]


def _schedules(ctx):
    out = []
    for v in ctx.views:
        if not isinstance(v, DB.ViewSchedule):
            continue
        try:
            if v.IsTitleblockRevisionSchedule or v.IsInternalKeynoteSchedule:
                continue
        except Exception:
            pass
        out.append(v)
    return out


def _sheets(ctx):
    out = []
    for v in ctx.views:
        if isinstance(v, DB.ViewSheet):
            try:
                if v.IsPlaceholder:
                    continue
            except Exception:
                pass
            out.append(v)
    return out


def chk_views_total(ctx):
    return result(len([v for v in ctx.views
                       if v.ViewType not in (DB.ViewType.ProjectBrowser, DB.ViewType.SystemBrowser,
                                             DB.ViewType.Internal, DB.ViewType.Undefined)]))


def chk_sheets_total(ctx):
    return result(len(_sheets(ctx)))


def chk_views_not_on_sheets_pct(ctx):
    views = _graphic_views(ctx)
    if not views:
        return result(0)
    off = [v for v in views if eid(v.Id) not in ctx.on_sheet]
    items = [item(v, extra=str(v.ViewType)) for v in off]
    r = result(round(100.0 * len(off) / len(views), 1), items,
               "{} of {} graphical views".format(len(off), len(views)))
    return r


def chk_sheet_views_no_template_pct(ctx):
    candidates = []
    for v in _graphic_views(ctx):
        if eid(v.Id) not in ctx.on_sheet or v.ViewType == DB.ViewType.DraftingView:
            continue
        try:
            if not is_invalid(v.GetPrimaryViewId()):
                continue  # dependent views follow their parent
        except Exception:
            pass
        candidates.append(v)
    if not candidates:
        return result(0)
    missing = [v for v in candidates if is_invalid(v.ViewTemplateId)]
    items = [item(v, extra=str(v.ViewType)) for v in missing]
    return result(round(100.0 * len(missing) / len(candidates), 1), items,
                  "{} of {} views on sheets".format(len(missing), len(candidates)))


def chk_view_templates_unused(ctx):
    used = set(eid(v.ViewTemplateId) for v in ctx.views if not is_invalid(v.ViewTemplateId))
    for vft in of_class(ctx.doc, DB.ViewFamilyType):
        try:
            if not is_invalid(vft.DefaultTemplateId):
                used.add(eid(vft.DefaultTemplateId))
        except Exception:
            pass
    items = [item(t, extra=str(t.ViewType)) for t in ctx.templates if eid(t.Id) not in used]
    return result(len(items), items)


DEFAULT_NAME_RX = re.compile(
    r"^(Section|Elevation|Callout|Detail|Drafting View|3D View|Legend|Schedule|Plan)\s+\d+$"
    r"|^Callout of "
    r"|^Copy of "
    r"|\sCopy(\s*\d+)?$"
    r"|^\{3D - .+\}$"
    r"|\(\d+\)$", re.I)


def chk_views_default_names(ctx):
    items = [item(v, extra=str(v.ViewType)) for v in ctx.views
             if v.ViewType not in (DB.ViewType.ProjectBrowser, DB.ViewType.SystemBrowser,
                                   DB.ViewType.Internal, DB.ViewType.Undefined)
             and DEFAULT_NAME_RX.search(ename(v) or u"")]
    return result(len(items), items)


def chk_sheets_empty(ctx):
    items = []
    for s in _sheets(ctx):
        if s.GetAllViewports().Count == 0 and eid(s.Id) not in ctx.schedule_owner_sheets:
            items.append(item(s, u"{} - {}".format(s.SheetNumber, ename(s))))
    return result(len(items), items)


def chk_schedules_not_on_sheets(ctx):
    items = [item(s) for s in _schedules(ctx) if eid(s.Id) not in ctx.on_sheet]
    return result(len(items), items)


def chk_view_filters_unused(ctx):
    used = set()
    for v in ctx.views + ctx.templates:
        try:
            if v.AreGraphicsOverridesAllowed():
                for f in v.GetFilters():
                    used.add(eid(f))
        except Exception:
            pass
    items = [item(f) for f in of_class(ctx.doc, DB.ParameterFilterElement) if eid(f.Id) not in used]
    return result(len(items), items)


# --------------------------------------------------------------------------- Links & imports
def _imports(ctx):
    return of_class(ctx.doc, DB.ImportInstance)


def _import_label(ctx, imp):
    t = ctx.doc.GetElement(imp.GetTypeId())
    name = ename(t) if t is not None else ename(imp)
    owner = None
    try:
        if imp.ViewSpecific:
            ov = ctx.doc.GetElement(imp.OwnerViewId)
            owner = u"view: " + ename(ov)
    except Exception:
        pass
    return name, owner


def chk_cad_imports(ctx):
    items = []
    for imp in _imports(ctx):
        if not imp.IsLinked:
            n, o = _import_label(ctx, imp)
            items.append(item(imp, n, o))
    return result(len(items), items)


def chk_cad_links(ctx):
    items = []
    for imp in _imports(ctx):
        if imp.IsLinked:
            n, o = _import_label(ctx, imp)
            items.append(item(imp, n, o))
    return result(len(items), items)


def chk_cad_not_view_specific(ctx):
    items = []
    for imp in _imports(ctx):
        if not imp.ViewSpecific:
            n, o = _import_label(ctx, imp)
            items.append(item(imp, n, "linked" if imp.IsLinked else "IMPORTED"))
    return result(len(items), items)


def _link_types(ctx):
    out = []
    for lt in of_class(ctx.doc, DB.RevitLinkType):
        try:
            if lt.IsNestedLink:
                continue
        except Exception:
            pass
        out.append(lt)
    return out


def chk_revit_links_unloaded(ctx):
    items = []
    for lt in _link_types(ctx):
        try:
            st = lt.GetLinkedFileStatus()
            if st != DB.LinkedFileStatus.Loaded:
                items.append(item(lt, extra=str(st)))
        except Exception:
            pass
    return result(len(items), items)


def chk_revit_links_unpinned(ctx):
    items = [item(li) for li in of_class(ctx.doc, DB.RevitLinkInstance) if not li.Pinned]
    return result(len(items), items)


def chk_revit_links_attached(ctx):
    items = [item(lt) for lt in _link_types(ctx)
             if lt.AttachmentType == DB.AttachmentType.Attachment]
    return result(len(items), items)


def chk_raster_images(ctx):
    items = [item(t) for t in of_cat_types(ctx.doc, DB.BuiltInCategory.OST_RasterImages)]
    return result(len(items), items)


def chk_point_clouds(ctx):
    return result(len(of_class(ctx.doc, DB.PointCloudType)))


# --------------------------------------------------------------------------- Worksharing & coordination
DEFAULT_WS_RULES = {
    "discipline_prefixes": ["AX", "SX", "MX", "IX", "LX"],
    "name_pattern": r"^({prefixes})-\S.*$",
    "link_prefixes": ["AX", "IX", "EX", "PX", "MX", "LX", "SX"],
    "link_pattern": r"^Link_({prefixes})_\S.*$",
    "link_worksets": [],  # optional exact link workset names (legacy)
    "allowed_exceptions": [],
    "allowed_patterns": [r"(?i)shared[\s_-]*levels?[\s_-]*(and|&)[\s_-]*grids?"],
    "case_sensitive": True,
}


def _ws_rules(ctx):
    r = dict(DEFAULT_WS_RULES)
    r.update(dict((k, v) for k, v in ctx.rules.items() if not k.startswith("_")))
    cs = bool(r.get("case_sensitive", True))
    prefixes = u"|".join(re.escape(p) for p in r["discipline_prefixes"])
    rx = re.compile(r["name_pattern"].replace("{prefixes}", prefixes), 0 if cs else re.I)
    norm = (lambda s: s) if cs else (lambda s: s.lower())
    link_prefixes = u"|".join(re.escape(p) for p in r["link_prefixes"])
    link_rx = re.compile(r["link_pattern"].replace("{prefixes}", link_prefixes), 0 if cs else re.I)
    exact = set(norm(n) for n in (r.get("link_worksets") or []))
    links = _LinkNames(link_rx, exact, norm)
    exceptions = set(norm(n) for n in r["allowed_exceptions"])
    return rx, links, exceptions, norm, r


class _LinkNames(object):
    """Supports `norm(name) in links`: matches link_pattern or an exact legacy name."""

    def __init__(self, rx, exact, norm):
        self.rx, self.exact, self.norm = rx, exact, norm

    def __contains__(self, name):
        return bool(self.rx.match(name)) or name in self.exact


def _link_rule_text(r):
    return u"Link_{}_<Description>".format(u"/".join(r["link_prefixes"]))


def _user_worksets(ctx):
    ws = list(DB.FilteredWorksetCollector(ctx.doc).OfKind(DB.WorksetKind.UserWorkset))
    ws.sort(key=lambda w: w.Name.lower())
    return ws


def _ws_name_ok(ctx, name):
    rx, links, exceptions, norm, r = _ws_rules(ctx)
    if rx.match(name) or norm(name) in links or norm(name) in exceptions:
        return True
    for p in r.get("allowed_patterns") or []:
        if re.search(p, name):
            return True
    return False


def _ws_summary(ctx, w, top=6):
    cats = ctx.ws_categories.get(eid(w.Id), {})
    pairs = sorted(cats.items(), key=lambda x: -x[1])
    txt = u", ".join(u"{} ({})".format(k, v) for k, v in pairs[:top])
    if len(pairs) > top:
        txt += u", +{} more".format(len(pairs) - top)
    return txt or u"(empty)"


def chk_worksets_user(ctx):
    if not ctx.workshared:
        return na("Model is not workshared")
    ws = _user_worksets(ctx)
    return result(len(ws), [{"id": None, "name": w.Name, "info": _ws_summary(ctx, w)} for w in ws])


def chk_worksets_naming(ctx):
    if not ctx.workshared:
        return na("Model is not workshared")
    _, _, _, _, r = _ws_rules(ctx)
    bad = [w for w in _user_worksets(ctx) if not _ws_name_ok(ctx, w.Name)]
    items = [{"id": None, "name": w.Name, "info": _ws_summary(ctx, w, 4)} for w in bad]
    note = u"Valid: {}-<Description> or {}".format(u"/".join(r["discipline_prefixes"]), _link_rule_text(r))
    return result(len(items), items, note)


def chk_links_workset(ctx):
    if not ctx.workshared:
        return na("Model is not workshared")
    _, links, _, norm, r = _ws_rules(ctx)
    table = ctx.doc.GetWorksetTable()
    items = []
    insts = of_class(ctx.doc, DB.RevitLinkInstance)
    for li in insts:
        wname = table.GetWorkset(li.WorksetId).Name
        if norm(wname) not in links:
            items.append(item(li, extra=u"on workset '{}'".format(wname)))
    note = u"{} link instance(s) checked. Required: {}".format(len(insts), _link_rule_text(r))
    return result(len(items), items, note)


def chk_levels_grids_workset(ctx):
    doc = ctx.doc
    if not doc.IsWorkshared:
        return na("Model is not workshared")
    table = doc.GetWorksetTable()
    items = []
    for el in of_class(doc, DB.Level) + of_class(doc, DB.Grid):
        wname = table.GetWorkset(el.WorksetId).Name
        low = wname.lower()
        if "level" not in low and "grid" not in low:
            items.append(item(el, extra=u"on '{}'".format(wname)))
    return result(len(items), items)


def chk_levels_unpinned(ctx):
    items = [item(l) for l in of_class(ctx.doc, DB.Level) if not l.Pinned]
    return result(len(items), items)


def chk_grids_unpinned(ctx):
    items = [item(g) for g in of_class(ctx.doc, DB.Grid) if not g.Pinned]
    return result(len(items), items)


PROJECT_DEFAULTS = set([u"", u"project name", u"project number", u"owner", u"enter address here",
                        u"client name", u"building name", u"author", u"project address"])


def chk_project_info_missing(ctx):
    pi = ctx.doc.ProjectInformation
    fields = [("Project Name", "Name"), ("Project Number", "Number"), ("Client Name", "ClientName"),
              ("Building Name", "BuildingName"), ("Project Address", "Address"),
              ("Author", "Author"), ("Organization Name", "OrganizationName")]
    items = []
    for label, attr in fields:
        try:
            v = getattr(pi, attr)
        except Exception:
            continue
        if v is None or v.strip().lower() in PROJECT_DEFAULTS:
            items.append({"id": eid(pi.Id), "name": label, "info": v or u"(empty)"})
    return result(len(items), items)


def chk_starting_view_missing(ctx):
    try:
        sv = DB.StartingViewSettings.GetStartingViewSettings(ctx.doc)
        if is_invalid(sv.ViewId):
            return result(1, note="No starting view - Revit opens the last view saved")
        v = ctx.doc.GetElement(sv.ViewId)
        return result(0, note=u"Starting view: " + ename(v))
    except Exception:
        return na("Not available")


def chk_design_options(ctx):
    items = [item(o) for o in of_class(ctx.doc, DB.DesignOption)]
    return result(len(items), items)


def chk_phases(ctx):
    items = [{"id": eid(p.Id), "name": ename(p)} for p in ctx.doc.Phases]
    return result(len(items), items)


# --------------------------------------------------------------------------- Rooms, areas, spaces
def _spatial(ctx, bic):
    unplaced, open_ = [], []
    for e in of_cat_instances(ctx.doc, bic):
        if not isinstance(e, DB.SpatialElement):
            continue
        label = ename(e)
        try:
            num = e.Number
            label = u"{} {}".format(num, label)
        except Exception:
            pass
        if e.Location is None:
            unplaced.append(item(e, label, "unplaced"))
        elif e.Area <= 0:
            open_.append(item(e, label, "not enclosed / redundant"))
    return unplaced, open_


def chk_rooms_total(ctx):
    return result(len([e for e in of_cat_instances(ctx.doc, DB.BuiltInCategory.OST_Rooms)
                       if isinstance(e, DB.SpatialElement)]))


def chk_rooms_unplaced(ctx):
    u, _ = _spatial(ctx, DB.BuiltInCategory.OST_Rooms)
    return result(len(u), u)


def chk_rooms_not_enclosed(ctx):
    _, o = _spatial(ctx, DB.BuiltInCategory.OST_Rooms)
    return result(len(o), o)


def chk_areas_issues(ctx):
    u, o = _spatial(ctx, DB.BuiltInCategory.OST_Areas)
    return result(len(u) + len(o), u + o)


def chk_spaces_issues(ctx):
    u, o = _spatial(ctx, DB.BuiltInCategory.OST_MEPSpaces)
    return result(len(u) + len(o), u + o)


# --------------------------------------------------------------------------- Standards
def chk_line_styles(ctx):
    cat = DB.Category.GetCategory(ctx.doc, DB.BuiltInCategory.OST_Lines)
    return result(cat.SubCategories.Size)


def chk_line_patterns_imported(ctx):
    items = [item(p) for p in of_class(ctx.doc, DB.LinePatternElement)
             if ename(p).upper().startswith("IMPORT")]
    return result(len(items), items)


CAD_EXT_RX = re.compile(r"\.(dwg|dxf|dgn|sat|skp|3dm|ifc)$", re.I)


def chk_cad_object_styles(ctx):
    items = []
    for c in ctx.doc.Settings.Categories:
        try:
            if CAD_EXT_RX.search(c.Name):
                items.append({"id": eid(c.Id), "name": c.Name})
        except Exception:
            pass
    return result(len(items), items)


def chk_text_types(ctx):
    return result(len(of_class(ctx.doc, DB.TextNoteType)))


def chk_dimension_types(ctx):
    kinds = set()
    for n in ("Linear", "Angular", "Radial", "Diameter", "ArcLength"):
        if hasattr(DB.DimensionStyleType, n):
            kinds.add(getattr(DB.DimensionStyleType, n))
    n = 0
    for d in of_class(ctx.doc, DB.DimensionType):
        try:
            if d.StyleType in kinds and ename(d):
                n += 1
        except Exception:
            pass
    return result(n)


def chk_fill_patterns(ctx):
    return result(len(of_class(ctx.doc, DB.FillPatternElement)))


def chk_materials(ctx):
    return result(len(of_class(ctx.doc, DB.Material)))


def chk_ref_planes_unnamed(ctx):
    n = 0
    for rp in of_class(ctx.doc, DB.ReferencePlane):
        if ename(rp).strip() in (u"", u"Reference Plane"):
            n += 1
    return result(n)


def chk_text_notes(ctx):
    return result(len(of_class(ctx.doc, DB.TextNote)))


# --------------------------------------------------------------------------- Sheets & printing
MM = 304.8  # mm per internal foot

PRINT_DEFAULTS = {
    "paper_sizes_mm": {"A0": [1189, 841], "A1": [841, 594], "A2": [594, 420], "A3": [420, 297], "A4": [297, 210]},
    "tolerance_mm": 6,
    "off_sheet_margin_mm": 50,
    "viewport_oversize_factor": 1.05,
    "max_name_length": 100,
    "max_image_px": 4000,
}

PRINT_CHECKS = ["print_content_off_sheet", "print_viewport_oversize", "print_sheet_name_chars",
                "print_sheet_name_unicode", "print_sheet_name_length", "print_titleblock_missing",
                "print_titleblock_multiple", "print_titleblock_nonstandard", "print_views_uncropped",
                "print_far_clip_off", "print_raster_styles", "print_cad_on_sheets", "print_large_images"]

FILENAME_BAD_RX = re.compile(u'[\\\\/:*?"<>|\x00-\x1f]')
NON_LATIN_RX = re.compile(u"[^\x00-\x7e -ɏ]")  # outside Basic Latin + Latin-1/Extended


def _print_rules(ctx):
    r = dict(PRINT_DEFAULTS)
    r.update(dict((k, v) for k, v in (ctx.print_rules or {}).items() if not k.startswith("_")))
    return r


def _sheet_label(s):
    return u"{} - {}".format(s.SheetNumber, ename(s))


def _paper_name(w_mm, h_mm, r):
    a, b = max(w_mm, h_mm), min(w_mm, h_mm)
    tol = float(r["tolerance_mm"])
    for name, size in r["paper_sizes_mm"].items():
        pa, pb = max(size), min(size)
        if abs(a - pa) <= tol and abs(b - pb) <= tol:
            return name
    return None


def _box2d(el, sheet):
    """(minx, miny, maxx, maxy) of an element on a sheet, in feet."""
    if isinstance(el, DB.Viewport):
        o = el.GetBoxOutline()
        return (o.MinimumPoint.X, o.MinimumPoint.Y, o.MaximumPoint.X, o.MaximumPoint.Y)
    bb = el.get_BoundingBox(sheet)
    if bb is None:
        return None
    return (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y)


def _cat(el):
    try:
        return el.Category.Name
    except Exception:
        return el.GetType().Name


def _print_scan(ctx):
    """Scans every sheet once for print/export blockers. Cached on ctx."""
    if ctx._print is not None:
        return ctx._print
    doc = ctx.doc
    r = _print_rules(ctx)
    items = dict((c, []) for c in PRINT_CHECKS)
    affected = dict((c, set()) for c in PRINT_CHECKS)
    per_sheet = {}

    def flag(cid, sheet, text, el=None, label=None):
        sid = eid(sheet.Id)
        affected[cid].add(sid)
        if len(items[cid]) < 2000:
            items[cid].append({"id": eid((el if el is not None else sheet).Id),
                               "name": label or _sheet_label(sheet), "info": text})
        entry = per_sheet.setdefault(sid, {"id": sid, "number": sheet.SheetNumber, "name": ename(sheet), "issues": []})
        for iss in entry["issues"]:
            if iss["check"] == cid:
                if text not in iss["text"] and len(iss["text"]) < 400:
                    iss["text"] += u"; " + text
                return
        entry["issues"].append({"check": cid, "text": text})

    sheets = [v for v in ctx.views if isinstance(v, DB.ViewSheet)]
    placeholders = []
    real = []
    for s in sheets:
        try:
            ph = s.IsPlaceholder
        except Exception:
            ph = False
        (placeholders if ph else real).append(s)

    # owners: title blocks, viewports, imports, images
    tbs = {}
    for tb in fec(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType():
        tbs.setdefault(eid(tb.OwnerViewId), []).append(tb)
    vps = {}
    view_to_sheet = {}
    for vp in of_class(doc, DB.Viewport):
        vps.setdefault(eid(vp.SheetId), []).append(vp)
        view_to_sheet[eid(vp.ViewId)] = eid(vp.SheetId)
    sheet_ids = set(eid(s.Id) for s in real)
    by_id = dict((eid(s.Id), s) for s in real)

    def owning_sheet(owner_id):
        o = eid(owner_id)
        if o in sheet_ids:
            return o, True
        return view_to_sheet.get(o), False

    crop_types = set(getattr(DB.ViewType, n) for n in
                     ("FloorPlan", "CeilingPlan", "Elevation", "Section", "Detail", "AreaPlan", "EngineeringPlan")
                     if hasattr(DB.ViewType, n))
    clip_types = set(getattr(DB.ViewType, n) for n in ("Elevation", "Section", "Detail") if hasattr(DB.ViewType, n))
    raster_styles = set(getattr(DB.DisplayStyle, n) for n in ("Realistic", "RealisticWithEdges", "Raytrace")
                        if hasattr(DB.DisplayStyle, n))

    for s in real:
        sid = eid(s.Id)
        num, nm = s.SheetNumber or u"", ename(s) or u""

        # --- file-name problems
        probs = []
        bad = sorted(set(FILENAME_BAD_RX.findall(num + nm)))
        if bad:
            probs.append(u"invalid characters " + u" ".join(repr(c)[1:-1] if ord(c) < 32 else c for c in bad))
        if num != num.strip() or nm != nm.strip():
            probs.append(u"leading/trailing spaces")
        if nm.rstrip().endswith(u".") or num.rstrip().endswith(u"."):
            probs.append(u"ends with '.'")
        if probs:
            flag("print_sheet_name_chars", s, u"; ".join(probs))
        nl = sorted(set(NON_LATIN_RX.findall(num + nm)))
        if nl:
            flag("print_sheet_name_unicode", s, u"non-Latin characters: " + u"".join(nl[:12]))
        full = u"{} - {}".format(num, nm)
        if len(full) > int(r["max_name_length"]):
            flag("print_sheet_name_length", s, u"{} characters (limit {})".format(len(full), r["max_name_length"]))

        # --- title block
        tlist = tbs.get(sid, [])
        tb_box = None
        if not tlist:
            flag("print_titleblock_missing", s, u"no title block on sheet")
        else:
            if len(tlist) > 1:
                flag("print_titleblock_multiple", s, u"{} title blocks".format(len(tlist)), tlist[1])
            try:
                tb_box = _box2d(tlist[0], s)
            except Exception:
                tb_box = None
            if tb_box:
                w, h = (tb_box[2] - tb_box[0]) * MM, (tb_box[3] - tb_box[1]) * MM
                if not _paper_name(w, h, r):
                    tbt = doc.GetElement(tlist[0].GetTypeId())
                    flag("print_titleblock_nonstandard", s,
                         u"{:.0f} x {:.0f} mm ({})".format(max(w, h), min(w, h), ename(tbt)), tlist[0])

        fac = float(r["viewport_oversize_factor"])
        lim_w = (tb_box[2] - tb_box[0]) * fac if tb_box else 1250.0 / MM
        lim_h = (tb_box[3] - tb_box[1]) * fac if tb_box else 1250.0 / MM

        # --- content outside the title block
        if tb_box:
            margin = float(r["off_sheet_margin_mm"]) / MM
            tb_ids = set(eid(t.Id) for t in tlist)
            outside = []
            for el in DB.FilteredElementCollector(doc, s.Id).WhereElementIsNotElementType():
                try:
                    if eid(el.Id) in tb_ids or eid(el.OwnerViewId) != sid:
                        continue
                    if el.Category is not None and el.Category.Id == DB.ElementId(DB.BuiltInCategory.OST_GuideGrid):
                        continue
                    b = _box2d(el, s)
                except Exception:
                    continue
                if b is None:
                    continue
                if isinstance(el, DB.Viewport) and (b[2] - b[0] > lim_w or b[3] - b[1] > lim_h):
                    continue  # reported by the oversized-viewport check instead
                dist = max(tb_box[0] - b[0], tb_box[1] - b[1], b[2] - tb_box[2], b[3] - tb_box[3])
                if dist > margin:
                    outside.append((el, dist))
            for el, dist in sorted(outside, key=lambda x: -x[1])[:20]:
                flag("print_content_off_sheet", s,
                     u"{} {:,.0f} mm outside title block".format(_cat(el), dist * MM), el,
                     u"{} › {}".format(_sheet_label(s), _cat(el)))

        # --- viewports and their views
        for vp in vps.get(sid, []):
            v = doc.GetElement(vp.ViewId)
            if v is None:
                continue
            vlabel = u"{} › {}".format(_sheet_label(s), ename(v))
            try:
                o = vp.GetBoxOutline()
                w, h = o.MaximumPoint.X - o.MinimumPoint.X, o.MaximumPoint.Y - o.MinimumPoint.Y
                if w > lim_w or h > lim_h:
                    flag("print_viewport_oversize", s,
                         u"'{}' viewport is {:,.0f} x {:,.0f} mm".format(ename(v), w * MM, h * MM), vp, vlabel)
            except Exception:
                pass
            try:
                if v.ViewType in crop_types and not v.CropBoxActive:
                    flag("print_views_uncropped", s, u"'{}' crop off".format(ename(v)), v, vlabel)
            except Exception:
                pass
            try:
                if v.ViewType in clip_types:
                    p = v.get_Parameter(DB.BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING)
                    if p is not None and p.AsInteger() == 0:
                        flag("print_far_clip_off", s, u"'{}' far clip off".format(ename(v)), v, vlabel)
            except Exception:
                pass
            try:
                why = []
                if v.DisplayStyle in raster_styles:
                    why.append(str(v.DisplayStyle))
                try:
                    if v.GetSketchyLines().EnableSketchyLines:
                        why.append("sketchy lines")
                except Exception:
                    pass
                if why:
                    flag("print_raster_styles", s, u"'{}' {}".format(ename(v), u" + ".join(why)), v, vlabel)
            except Exception:
                pass

    # --- CAD and images owned by sheets or by views placed on sheets
    for imp in _imports(ctx):
        try:
            if not imp.ViewSpecific:
                continue
            ssid, on_sheet = owning_sheet(imp.OwnerViewId)
        except Exception:
            continue
        if ssid in by_id:
            n, _ = _import_label(ctx, imp)
            where = u"on sheet" if on_sheet else u"in view '{}'".format(ename(doc.GetElement(imp.OwnerViewId)))
            flag("print_cad_on_sheets", by_id[ssid], u"{} {} ({})".format(n, where, "linked" if imp.IsLinked else "IMPORTED"), imp)
    max_px = int(r["max_image_px"])
    for img in of_cat_instances(doc, DB.BuiltInCategory.OST_RasterImages):
        try:
            ssid, on_sheet = owning_sheet(img.OwnerViewId)
        except Exception:
            continue
        if ssid not in by_id:
            continue
        t = doc.GetElement(img.GetTypeId())
        wpx = getattr(t, "WidthInPixels", None) if t is not None else None
        hpx = getattr(t, "HeightInPixels", None) if t is not None else None
        if wpx and hpx and max(wpx, hpx) > max_px:
            flag("print_large_images", by_id[ssid], u"{} ({} x {} px)".format(ename(t), wpx, hpx), img)

    ordered = sorted(per_sheet.values(), key=lambda e: (-len(e["issues"]), e["number"]))
    ctx._print = {
        "items": items,
        "affected": affected,
        "sheets": ordered,
        "sheets_total": len(real),
        "placeholders": [{"id": eid(p.Id), "name": _sheet_label(p)} for p in placeholders],
    }
    return ctx._print


def _print_result(ctx, cid):
    p = _print_scan(ctx)
    r = result(len(p["affected"][cid]), p["items"][cid],
               u"{} of {} sheets".format(len(p["affected"][cid]), p["sheets_total"]))
    r["items_total"] = len(p["items"][cid])
    return r


def chk_print_content_off_sheet(ctx):
    return _print_result(ctx, "print_content_off_sheet")


def chk_print_viewport_oversize(ctx):
    return _print_result(ctx, "print_viewport_oversize")


def chk_print_sheet_name_chars(ctx):
    return _print_result(ctx, "print_sheet_name_chars")


def chk_print_sheet_name_unicode(ctx):
    return _print_result(ctx, "print_sheet_name_unicode")


def chk_print_sheet_name_length(ctx):
    return _print_result(ctx, "print_sheet_name_length")


def chk_print_titleblock_missing(ctx):
    return _print_result(ctx, "print_titleblock_missing")


def chk_print_titleblock_multiple(ctx):
    return _print_result(ctx, "print_titleblock_multiple")


def chk_print_titleblock_nonstandard(ctx):
    return _print_result(ctx, "print_titleblock_nonstandard")


def chk_print_views_uncropped(ctx):
    return _print_result(ctx, "print_views_uncropped")


def chk_print_far_clip_off(ctx):
    return _print_result(ctx, "print_far_clip_off")


def chk_print_raster_styles(ctx):
    return _print_result(ctx, "print_raster_styles")


def chk_print_cad_on_sheets(ctx):
    return _print_result(ctx, "print_cad_on_sheets")


def chk_print_large_images(ctx):
    return _print_result(ctx, "print_large_images")


def chk_print_sheets_with_issues(ctx):
    p = _print_scan(ctx)
    sel = ctx.selected or set(PRINT_CHECKS)
    rows = [e for e in p["sheets"] if any(i["check"] in sel for i in e["issues"])]
    items = [{"id": e["id"], "name": u"{} - {}".format(e["number"], e["name"]),
              "info": u"{} issue type(s)".format(len([i for i in e["issues"] if i["check"] in sel]))} for e in rows]
    return result(len(rows), items, u"{} of {} sheets".format(len(rows), p["sheets_total"]))


def chk_print_placeholder_sheets(ctx):
    p = _print_scan(ctx)
    return result(len(p["placeholders"]), p["placeholders"])


# --------------------------------------------------------------------------- Collaboration & users
TEAM_SAMPLE_MAX = 60000  # max elements queried for creator / last-changed-by


def _team(ctx):
    """Who created / last changed / currently borrows elements + sync history."""
    if ctx._team_done:
        return ctx._team
    ctx._team_done = True
    if not ctx.workshared:
        return None
    ids = ctx.model_element_ids
    step = max(1, int(len(ids) / float(TEAM_SAMPLE_MAX) + 0.999))
    creators, changed, owners = {}, {}, {}
    queried = 0
    for i in range(0, len(ids), step):
        try:
            info = DB.WorksharingUtils.GetWorksharingTooltipInfo(ctx.doc, ids[i])
        except Exception:
            continue
        queried += 1
        for d, name in ((creators, info.Creator), (changed, info.LastChangedBy), (owners, info.Owner)):
            if name:
                d[name] = d.get(name, 0) + step
    def rows(d):
        return [{"label": k, "value": v} for k, v in sorted(d.items(), key=lambda x: -x[1])]
    team = {
        "elements_total": len(ids),
        "elements_queried": queried,
        "sampled": step > 1,
        "created_by": rows(creators),
        "last_changed_by": rows(changed),
        "borrowed_by": rows(owners),
        "sync": None,
        "sync_note": None,
    }
    try:
        from rvt_healthcheck import synclog
        central = None
        try:
            central = DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(
                ctx.doc.GetWorksharingCentralModelPath())
        except Exception:
            pass
        in_cloud = False
        try:
            in_cloud = ctx.doc.IsModelInCloud
        except Exception:
            pass
        if in_cloud:
            team["sync_note"] = "Cloud model - Revit keeps no sync log (.slog) for ACC/BIM 360 models"
        else:
            team["sync"] = synclog.read_history(central)
            if team["sync"] is None:
                team["sync_note"] = "Sync log not found next to the central model (<Central>_backup/<Central>.slog)"
    except Exception as ex:
        team["sync_note"] = u"Could not read sync log: {}".format(ex)
    ctx._team = team
    return team


def _team_or_na(ctx):
    t = _team(ctx)
    return t, (None if t else na("Model is not workshared"))


def chk_team_last_sync_days(ctx):
    t, missing = _team_or_na(ctx)
    if missing:
        return missing
    s = t["sync"]
    if not s:
        return na(t["sync_note"] or "No sync history")
    return result(s["days_since_last_sync"],
                  [{"id": None, "name": r["user"], "info": u"last sync " + r["date"]} for r in s["user_last_sync"]],
                  u"Last sync by {} on {}".format(s["last_sync"]["user"], s["last_sync"]["date"]))


def chk_team_active_users(ctx):
    t, missing = _team_or_na(ctx)
    if missing:
        return missing
    s = t["sync"]
    if s:
        return result(len(s["syncs_by_user"]),
                      [{"id": None, "name": r["label"], "info": u"{} syncs".format(r["value"])} for r in s["syncs_by_user"]],
                      u"Users who synchronized in the last {} days".format(s["syncs_window_days"]))
    return result(len(t["last_changed_by"]),
                  [{"id": None, "name": r["label"], "info": u"~{} elements last changed".format(r["value"])}
                   for r in t["last_changed_by"]],
                  "Users who last changed elements (no sync log available)")


def chk_team_syncs_30d(ctx):
    t, missing = _team_or_na(ctx)
    if missing:
        return missing
    if not t["sync"]:
        return na(t["sync_note"] or "No sync history")
    return result(t["sync"]["syncs_in_window"])


def chk_team_top_contributor_pct(ctx):
    t, missing = _team_or_na(ctx)
    if missing:
        return missing
    total = sum(r["value"] for r in t["created_by"])
    if not total:
        return result(0)
    top = t["created_by"][0]
    items = [{"id": None, "name": r["label"], "info": u"{:.1f}% of elements created".format(100.0 * r["value"] / total)}
             for r in t["created_by"]]
    return result(round(100.0 * top["value"] / total, 1), items,
                  u"Top contributor: {}".format(top["label"]))


def chk_team_borrowed_elements(ctx):
    t, missing = _team_or_na(ctx)
    if missing:
        return missing
    items = [{"id": None, "name": r["label"], "info": u"~{} elements borrowed".format(r["value"])}
             for r in t["borrowed_by"]]
    note = "Estimated from a sample" if t["sampled"] else None
    return result(sum(r["value"] for r in t["borrowed_by"]), items, note)


# --------------------------------------------------------------------------- charts & runner
def chart_data(ctx):
    groups = _warning_groups(ctx)
    top_w = sorted(((k, len(v)) for k, v in groups.items()), key=lambda x: -x[1])[:10]
    top_c = sorted(ctx.category_counts.items(), key=lambda x: -x[1])[:12]
    gviews = _graphic_views(ctx)
    off = len([v for v in gviews if eid(v.Id) not in ctx.on_sheet])
    fams = _families(ctx)
    inplace = len([f for f in fams if f.IsInPlace])
    try:
        unused = chk_families_unused(ctx)["value"]
    except Exception:
        unused = 0
    worksets = []
    if ctx.workshared:
        _, links, _, norm, _ = _ws_rules(ctx)
        for w in _user_worksets(ctx):
            cats = ctx.ws_categories.get(eid(w.Id), {})
            worksets.append({
                "name": w.Name,
                "valid": _ws_name_ok(ctx, w.Name),
                "is_link_ws": norm(w.Name) in links,
                "elements": sum(cats.values()),
                "categories": [{"label": k, "value": v}
                               for k, v in sorted(cats.items(), key=lambda x: -x[1])],
            })
    return {
        "team": ctx._team if ctx._team_done else None,
        "worksets": worksets,
        "warnings_by_type": [{"label": k, "value": v} for k, v in top_w],
        "warning_types_total": len(groups),
        "elements_by_category": [{"label": k, "value": v} for k, v in top_c],
        "views_breakdown": [
            {"label": "On sheets", "value": len(gviews) - off},
            {"label": "Not on sheets", "value": off},
            {"label": "Schedules", "value": len(_schedules(ctx))},
            {"label": "View templates", "value": len(ctx.templates)},
        ],
        "families_breakdown": [
            {"label": "Used", "value": max(len(fams) - inplace - unused, 0)},
            {"label": "Unused", "value": unused},
            {"label": "In-place", "value": inplace},
        ],
    }


def model_info(doc):
    app = doc.Application
    info = {
        "title": doc.Title,
        "path": doc.PathName or u"(not saved)",
        "revit_version": app.VersionName,
        "revit_build": app.VersionBuild,
        "user": app.Username,
        "workshared": bool(doc.IsWorkshared),
        "cloud": False,
        "central_path": None,
    }
    try:
        info["cloud"] = bool(doc.IsModelInCloud)
    except Exception:
        pass
    if doc.IsWorkshared:
        try:
            info["central_path"] = DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(
                doc.GetWorksharingCentralModelPath())
        except Exception:
            pass
    return info


def collect(doc, check_ids, progress=None, workset_rules=None, print_rules=None):
    """Run every enabled check. Returns raw data dict (unscored)."""
    t0 = time.time()
    if progress:
        progress(0, len(check_ids) + 1, "Indexing model...")
    ctx = Context(doc, workset_rules, print_rules, selected=check_ids)
    raw = {}
    g = globals()
    for i, cid in enumerate(check_ids):
        if progress:
            progress(i + 1, len(check_ids) + 1, cid)
        fn = g.get("chk_" + cid)
        if fn is None:
            raw[cid] = {"value": None, "na": True, "error": "No collector for this check id"}
            continue
        try:
            raw[cid] = fn(ctx)
        except Exception as ex:
            raw[cid] = {"value": None, "na": True, "error": u"{}".format(ex),
                        "trace": traceback.format_exc()[-800:]}
    charts = {}
    try:
        charts = chart_data(ctx)
    except Exception:
        pass
    if ctx._print is not None:
        sel = set(check_ids)
        p = ctx._print
        rows = []
        for e in p["sheets"]:
            iss = [i for i in e["issues"] if i["check"] in sel]
            if iss:
                rows.append({"id": e["id"], "number": e["number"], "name": e["name"], "issues": iss})
        charts["print"] = {
            "sheets_total": p["sheets_total"],
            "placeholders": len(p["placeholders"]),
            "sheets": rows[:1000],
            "sheets_with_issues": len(rows),
            "issue_counts": [{"check": c, "value": len(p["affected"][c])}
                             for c in PRINT_CHECKS if c in sel and p["affected"][c]],
        }
    return {
        "model": model_info(doc),
        "checks": raw,
        "charts": charts,
        "duration_s": round(time.time() - t0, 1),
    }
