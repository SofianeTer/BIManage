using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SofTerPro.Models;

using SofTerPro.Core;

namespace SofTerPro.Services
{
    /// <summary>Writes revision edits and sheet/revision assignments back to the model.</summary>
    public static class RevisionService
    {
        public static ElementId CreateRevision(Document doc, string description)
        {
            using (var t = new Transaction(doc, "SofTer-Pro - New revision"))
            {
                t.Start();
                Revision r = Revision.Create(doc);
                r.Description = description;
                r.RevisionDate = DateTime.Now.ToString("dd.MM.yyyy");
                t.Commit();
                return r.Id;
            }
        }

        /// <summary>Applies all pending changes in one transaction. Returns a short report.</summary>
        public static string Apply(Document doc, IList<RevisionItem> editedRevisions, IList<SheetItem> editedSheets)
        {
            int revCount = 0, sheetCount = 0;
            var warnings = new List<string>();

            using (var tg = new TransactionGroup(doc, "SofTer-Pro - Update revisions"))
            {
                tg.Start();
                using (var t = new Transaction(doc, "SofTer-Pro - Update revisions"))
                {
                    t.Start();

                    // Revisions touched by sheet assignment changes must be temporarily un-issued
                    // because Revit locks issued revisions.
                    var linkRevIds = new HashSet<int>(editedSheets
                        .SelectMany(s => s.Links.Where(l => l.IsDirty))
                        .Select(l => l.Revision.IdValue));

                    var reissue = new List<Revision>();
                    foreach (int id in linkRevIds)
                    {
                        var r = doc.GetElement(new ElementId(id)) as Revision;
                        if (r != null && r.Issued)
                        {
                            r.Issued = false;
                            reissue.Add(r);
                        }
                    }

                    // 1. Sheet / revision assignments
                    foreach (SheetItem item in editedSheets)
                    {
                        var sheet = doc.GetElement(item.Id) as ViewSheet;
                        if (sheet == null) continue;

                        var additional = new HashSet<int>(sheet.GetAdditionalRevisionIds().Select(i => i.IntId()));
                        foreach (var link in item.Links.Where(l => l.IsDirty && l.CanEdit))
                        {
                            if (link.IsOnSheet) additional.Add(link.Revision.IdValue);
                            else additional.Remove(link.Revision.IdValue);
                        }
                        try
                        {
                            sheet.SetAdditionalRevisionIds(additional.Select(i => new ElementId(i)).ToList());
                            sheetCount++;
                        }
                        catch (Exception ex)
                        {
                            warnings.Add(item.Number + ": " + ex.Message);
                        }
                    }

                    foreach (Revision r in reissue) r.Issued = true;

                    // 2. Revision properties
                    foreach (RevisionItem item in editedRevisions)
                    {
                        var r = doc.GetElement(item.Id) as Revision;
                        if (r == null) continue;
                        try
                        {
                            if (r.Issued) r.Issued = false; // unlock for editing
                            if (r.Description != item.Description) r.Description = item.Description ?? "";
                            if (r.RevisionDate != item.Date) r.RevisionDate = item.Date ?? "";
                            if (r.IssuedTo != item.IssuedTo) r.IssuedTo = item.IssuedTo ?? "";
                            if (r.IssuedBy != item.IssuedBy) r.IssuedBy = item.IssuedBy ?? "";
                            RevisionVisibility vis = RevisionItem.ToRevit(item.Visibility);
                            if (r.Visibility != vis) r.Visibility = vis;
                            r.Issued = item.Issued;
                            revCount++;
                        }
                        catch (Exception ex)
                        {
                            warnings.Add("Revision " + item.Sequence + ": " + ex.Message);
                        }
                    }

                    t.Commit();
                }
                tg.Assimilate();
            }

            string report = revCount + " revision(s) and " + sheetCount + " sheet(s) updated.";
            if (warnings.Count > 0) report += "\n\nWarnings:\n" + string.Join("\n", warnings);
            return report;
        }
    }
}
