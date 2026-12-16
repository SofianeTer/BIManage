using System;
using System.Collections.Generic;
using System.Linq;
using PrinterSettings = System.Drawing.Printing.PrinterSettings;
using Autodesk.Revit.DB;
using SofTerPro.Core;
using SofTerPro.Models;

namespace SofTerPro.Services
{
    /// <summary>Read-only queries against the Revit document.</summary>
    public static class RevitData
    {
        private const double FeetToMm = 304.8;

        public static List<ViewSheet> GetSheets(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder && !s.IsTemplate)
                .OrderBy(s => s.SheetNumber, NaturalComparer.Instance)
                .ToList();
        }

        public static List<View3D> Get3DViews(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .Where(v => !v.IsTemplate)
                .OrderBy(v => v.Name, NaturalComparer.Instance)
                .ToList();
        }

        public static List<Revision> GetRevisions(Document doc)
        {
            return Revision.GetAllRevisionIds(doc)
                .Select(id => doc.GetElement(id) as Revision)
                .Where(r => r != null)
                .OrderBy(r => r.SequenceNumber)
                .ToList();
        }

        /// <summary>Sheet id -> (width, height) of its title block in millimetres.</summary>
        public static Dictionary<int, Tuple<double, double>> GetTitleBlockSizes(Document doc)
        {
            var result = new Dictionary<int, Tuple<double, double>>();
            var titleBlocks = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType();

            foreach (Element tb in titleBlocks)
            {
                if (tb.OwnerViewId == ElementId.InvalidElementId) continue;
                int key = tb.OwnerViewId.IntId();

                double w, h;
                TitleBlockSize(doc, tb, out w, out h);
                if (w <= 0 || h <= 0) continue;

                // several title blocks on one sheet (legend frames, logos ...): keep the largest
                Tuple<double, double> existing;
                if (result.TryGetValue(key, out existing) && existing.Item1 * existing.Item2 >= w * h) continue;
                result[key] = Tuple.Create(w, h);
            }
            return result;
        }

        private static void TitleBlockSize(Document doc, Element tb, out double wMm, out double hMm)
        {
            double w = ReadLength(tb, BuiltInParameter.SHEET_WIDTH);
            double h = ReadLength(tb, BuiltInParameter.SHEET_HEIGHT);
            if (w <= 0 || h <= 0)
            {
                Element type = doc.GetElement(tb.GetTypeId());
                if (type != null)
                {
                    if (w <= 0) w = ReadLength(type, BuiltInParameter.SHEET_WIDTH);
                    if (h <= 0) h = ReadLength(type, BuiltInParameter.SHEET_HEIGHT);
                }
            }
            wMm = w * FeetToMm;
            hMm = h * FeetToMm;
        }

        /// <summary>Printable size of a sheet in mm: largest title block, else the sheet outline.</summary>
        public static void SheetSizeMm(Document doc, ViewSheet sheet, out double wMm, out double hMm)
        {
            wMm = hMm = 0;
            var tbs = new FilteredElementCollector(doc, sheet.Id)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType();
            foreach (Element tb in tbs)
            {
                double w, h;
                TitleBlockSize(doc, tb, out w, out h);
                if (w * h > wMm * hMm) { wMm = w; hMm = h; }
            }
            if (wMm <= 0 || hMm <= 0) OutlineSizeMm(sheet, out wMm, out hMm);
        }

        /// <summary>Extents of everything on the sheet - fallback when the title block has no size parameters.</summary>
        public static void OutlineSizeMm(ViewSheet sheet, out double wMm, out double hMm)
        {
            wMm = hMm = 0;
            try
            {
                BoundingBoxUV o = sheet.Outline;
                if (o == null) return;
                wMm = (o.Max.U - o.Min.U) * FeetToMm;
                hMm = (o.Max.V - o.Min.V) * FeetToMm;
            }
            catch
            {
                // no outline available
            }
        }

        public static List<string> GetPrintSetups(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(PrintSetting))
                .Select(e => e.Name).OrderBy(n => n, NaturalComparer.Instance).ToList();
        }

        private static double ReadLength(Element e, BuiltInParameter bip)
        {
            Parameter p = e.get_Parameter(bip);
            return p != null && p.StorageType == StorageType.Double ? p.AsDouble() : 0;
        }

        /// <summary>Returns "A0".."A4" when the size matches an ISO sheet (5 mm tolerance), otherwise null.</summary>
        public static string IsoName(double wMm, double hMm)
        {
            double a = Math.Max(wMm, hMm), b = Math.Min(wMm, hMm);
            var iso = new[]
            {
                Tuple.Create("A0", 1189.0, 841.0), Tuple.Create("A1", 841.0, 594.0),
                Tuple.Create("A2", 594.0, 420.0), Tuple.Create("A3", 420.0, 297.0),
                Tuple.Create("A4", 297.0, 210.0)
            };
            foreach (var s in iso)
                if (Math.Abs(a - s.Item2) <= 5 && Math.Abs(b - s.Item3) <= 5) return s.Item1;
            return null;
        }

        public static string SizeLabel(double wMm, double hMm)
        {
            if (wMm <= 0 || hMm <= 0) return "-";
            string iso = IsoName(wMm, hMm);
            string dims = Math.Round(wMm) + " x " + Math.Round(hMm);
            return iso == null ? dims : iso + "  (" + dims + ")";
        }

        /// <summary>Sheet set name -> sheet ids.</summary>
        public static Dictionary<string, HashSet<int>> GetSheetSets(Document doc)
        {
            var result = new Dictionary<string, HashSet<int>>();
            foreach (ViewSheetSet set in new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)))
            {
                var ids = new HashSet<int>();
                foreach (View v in set.Views)
                    if (v is ViewSheet) ids.Add(v.Id.IntId());
                if (ids.Count > 0) result[set.Name] = ids;
            }
            return result;
        }

        public static List<string> GetDwgSetups(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ExportDWGSettings))
                .Select(e => e.Name).OrderBy(n => n).ToList();
        }

        public static List<string> GetDgnSetups(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ExportDGNSettings))
                .Select(e => e.Name).OrderBy(n => n).ToList();
        }

        public static List<string> GetPrinters()
        {
            var list = new List<string>();
            try
            {
                foreach (string p in PrinterSettings.InstalledPrinters) list.Add(p);
            }
            catch
            {
                // spooler not available
            }
            return list.OrderBy(p => p.IndexOf("pdf", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1)
                       .ThenBy(p => p).ToList();
        }

        /// <summary>Lists paper sizes for a printer (temporarily switches the driver, then rolls back).</summary>
        public static List<string> GetPaperSizes(Document doc, string printer)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(printer)) return list;

            using (var t = new Transaction(doc, "SofTer-Pro - read paper sizes"))
            {
                try
                {
                    t.Start();
                    PrintManager pm = doc.PrintManager;
                    pm.SelectNewPrintDriver(printer);
                    foreach (PaperSize ps in pm.PaperSizes) list.Add(ps.Name);
                }
                catch
                {
                    // driver could not be selected - leave the list empty
                }
                finally
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                }
            }
            return list.Distinct().ToList();
        }

        /// <summary>Parameters a user can use in a naming template.</summary>
        public static List<ParameterToken> GetTokens(Document doc, Element sampleSheet, Element sampleView, NamingService naming)
        {
            var tokens = new List<ParameterToken>
            {
                new ParameterToken { Group = "General", Name = "Doc Title", Token = "{Doc Title}" },
                new ParameterToken { Group = "General", Name = "Date (yyyyMMdd)", Token = "{Date}" },
                new ParameterToken { Group = "General", Name = "Time (HHmm)", Token = "{Time}" },
            };

            if (sampleSheet != null) tokens.AddRange(ParamsOf(sampleSheet, "Sheet", ""));
            if (doc.ProjectInformation != null) tokens.AddRange(ParamsOf(doc.ProjectInformation, "Project information", "P:"));
            if (sampleView != null)
            {
                tokens.Add(new ParameterToken { Group = "3D view", Name = "View Name", Token = "{View Name}" });
                tokens.AddRange(ParamsOf(sampleView, "3D view", "").Where(t => t.Name != "View Name"));
            }

            foreach (var t in tokens)
            {
                Element e = t.Group == "3D view" ? sampleView : sampleSheet;
                t.Sample = naming.ResolveRaw(t.Token, e);
            }
            return tokens;
        }

        private static IEnumerable<ParameterToken> ParamsOf(Element e, string group, string prefix)
        {
            var names = new HashSet<string>();
            foreach (Parameter p in e.Parameters)
            {
                if (p.Definition == null) continue;
                string n = p.Definition.Name;
                if (string.IsNullOrWhiteSpace(n) || n.Contains("{") || n.Contains("}")) continue;
                if (p.StorageType == StorageType.None) continue;
                names.Add(n);
            }
            return names.OrderBy(n => n, NaturalComparer.Instance)
                        .Select(n => new ParameterToken { Group = group, Name = n, Token = "{" + prefix + n + "}" });
        }
    }
}
