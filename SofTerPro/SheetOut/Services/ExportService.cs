using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using SofTerPro.Models;

namespace SofTerPro.Services
{
    public class ExportResult
    {
        public int Succeeded;
        public int Failed;
        public int Skipped;
        public bool Cancelled;
        public string RootFolder;
    }

    /// <summary>
    /// Runs the actual exports. Sheets: PDF (print driver), DWG, DGN, DWF.
    /// 3D views / model: NWC (Navisworks exporter), IFC.
    /// </summary>
    public class ExportService
    {
        private readonly Document _doc;
        private readonly ExportSettings _s;
        private readonly Action<LogLevel, string> _log;
        private readonly IExportProgress _progress;
        private readonly Func<bool> _isCancelled;
        private readonly Action _pump;
        private ExportResult _result;

        public ExportService(Document doc, ExportSettings settings,
            Action<LogLevel, string> log, IExportProgress progress, Func<bool> isCancelled, Action pumpUi)
        {
            _doc = doc;
            _s = settings;
            _log = log;
            _progress = progress;
            _isCancelled = isCancelled;
            _pump = pumpUi ?? (() => { });
        }

        public static int CountSteps(ExportSettings s, int sheets, int models)
        {
            int n = 0;
            if (s.ExportPdf) n += s.PdfCombine ? 1 : sheets;
            if (s.ExportDwg) n += sheets;
            if (s.ExportDgn) n += sheets;
            if (s.ExportDwf) n += sheets;
            if (s.ExportNwc) n += models;
            if (s.ExportIfc) n += models;
            return n;
        }

        public ExportResult Run(IList<ExportTarget> sheets, IList<ExportTarget> models, string combinedPdfName)
        {
            _result = new ExportResult();
            string root = _s.OutputFolder;
            if (_s.DateSubfolder) root = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(root);
            _result.RootFolder = root;

            if (sheets.Count > 0)
            {
                if (_s.ExportPdf && !Stop()) ExportPdf(sheets, Folder(root, "PDF"), combinedPdfName);
                if (_s.ExportDwg && !Stop()) ExportEach(sheets, "DWG", ".dwg", Folder(root, "DWG"), ExportDwg);
                if (_s.ExportDgn && !Stop()) ExportEach(sheets, "DGN", ".dgn", Folder(root, "DGN"), ExportDgn);
                if (_s.ExportDwf && !Stop()) ExportEach(sheets, "DWF", ".dwf", Folder(root, "DWF"), ExportDwf);
            }

            if (models.Count > 0)
            {
                if (_s.ExportNwc && !Stop())
                {
                    if (!OptionalFunctionalityUtils.IsNavisworksExporterAvailable())
                    {
                        _log(LogLevel.Error, "NWC skipped: the Navisworks exporter for this Revit version is not installed.");
                        foreach (var m in models) { _result.Skipped++; _progress.Finish("NWC", m.Name, JobState.Skipped, "Navisworks exporter not installed"); }
                    }
                    else ExportEach(models, "NWC", ".nwc", Folder(root, "NWC"), ExportNwc);
                }
                if (_s.ExportIfc && !Stop()) ExportEach(models, "IFC", ".ifc", Folder(root, "IFC"), ExportIfc);
            }

            _result.Cancelled = _isCancelled();
            return _result;
        }

        private bool Stop() => _isCancelled();

        private string Folder(string root, string format)
        {
            string f = _s.SubfolderPerFormat ? Path.Combine(root, format) : root;
            Directory.CreateDirectory(f);
            return f;
        }

        // ------------------------------------------------------------------ generic

        private delegate void Exporter(ExportTarget target, string tempFolder);

        /// <summary>Exports each target into a temp folder, then moves the result to its final name.</summary>
        private void ExportEach(IList<ExportTarget> targets, string format, string ext, string folder, Exporter exporter)
        {
            foreach (ExportTarget t in targets)
            {
                if (Stop()) return;
                _progress.Start(format, t.Name);

                string temp = Path.Combine(Path.GetTempPath(), "SofTer-Pro", Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(temp);
                    exporter(t, temp);
                    string final = MoveResult(temp, ext, folder, t.Name);
                    _result.Succeeded++;
                    _log(LogLevel.Success, format + ": " + Path.GetFileName(final));
                    _progress.Finish(format, t.Name, JobState.Done, Path.GetFileName(final));
                }
                catch (Exception ex)
                {
                    _result.Failed++;
                    _log(LogLevel.Error, format + " failed for '" + t.Name + "': " + ex.Message);
                    _progress.Finish(format, t.Name, JobState.Failed, ex.Message);
                }
                finally
                {
                    TryDeleteFolder(temp);
                }
                _pump();
            }
        }

        private string MoveResult(string temp, string ext, string folder, string name)
        {
            var produced = Directory.GetFiles(temp, "*" + ext, SearchOption.AllDirectories);
            if (produced.Length == 0)
                throw new InvalidOperationException("Revit did not produce a " + ext + " file.");

            string main = produced.OrderByDescending(f => new FileInfo(f).Length).First();
            string target = TargetPath(folder, name, ext);
            File.Move(main, target);

            // Companion files (raster images, xrefs, .pcp ...) go next to the main file.
            foreach (string extra in Directory.GetFiles(temp, "*", SearchOption.AllDirectories))
            {
                string dest = Path.Combine(folder, Path.GetFileName(extra));
                try
                {
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(extra, dest);
                }
                catch
                {
                    // companion file is optional
                }
            }
            return target;
        }

        /// <summary>Final path, honouring the overwrite option.</summary>
        private string TargetPath(string folder, string name, string ext)
        {
            string path = Path.Combine(folder, name + ext);
            if (!File.Exists(path)) return path;

            if (_s.OverwriteExisting)
            {
                try
                {
                    File.Delete(path);
                    return path;
                }
                catch
                {
                    _log(LogLevel.Warning, Path.GetFileName(path) + " is in use - writing a numbered copy instead.");
                }
            }
            int i = 1;
            string candidate;
            do { candidate = Path.Combine(folder, name + " (" + i++ + ")" + ext); } while (File.Exists(candidate));
            return candidate;
        }

        private static void TryDeleteFolder(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch { /* temp clean-up only */ }
        }

        // ------------------------------------------------------------------ DWG / DGN / DWF

        private DWGExportOptions _dwgOptions;
        private void ExportDwg(ExportTarget t, string temp)
        {
            if (_dwgOptions == null)
            {
                var setup = new FilteredElementCollector(_doc).OfClass(typeof(ExportDWGSettings))
                    .Cast<ExportDWGSettings>().FirstOrDefault(x => x.Name == _s.DwgSetup);
                _dwgOptions = setup != null ? setup.GetDWGExportOptions() : new DWGExportOptions();
                _dwgOptions.MergedViews = true; // one self-contained DWG per sheet, no xrefs
                if (setup == null && !string.IsNullOrEmpty(_s.DwgSetup))
                    _log(LogLevel.Warning, "DWG setup '" + _s.DwgSetup + "' not found - using Revit defaults.");
            }
            if (!_doc.Export(temp, t.Name, new List<ElementId> { t.Element.Id }, _dwgOptions))
                throw new InvalidOperationException("Revit reported the DWG export as unsuccessful.");
        }

        private DGNExportOptions _dgnOptions;
        private void ExportDgn(ExportTarget t, string temp)
        {
            if (_dgnOptions == null)
            {
                var setup = new FilteredElementCollector(_doc).OfClass(typeof(ExportDGNSettings))
                    .Cast<ExportDGNSettings>().FirstOrDefault(x => x.Name == _s.DgnSetup);
                _dgnOptions = setup != null ? setup.GetDGNExportOptions() : new DGNExportOptions();
                _dgnOptions.MergedViews = true;
                if (setup == null && !string.IsNullOrEmpty(_s.DgnSetup))
                    _log(LogLevel.Warning, "DGN setup '" + _s.DgnSetup + "' not found - using Revit defaults.");
            }
            if (!_doc.Export(temp, t.Name, new List<ElementId> { t.Element.Id }, _dgnOptions))
                throw new InvalidOperationException("Revit reported the DGN export as unsuccessful.");
        }

        private void ExportDwf(ExportTarget t, string temp)
        {
            var o = new DWFExportOptions
            {
                MergedViews = false,
                ExportObjectData = _s.DwfExportObjectData,
                ExportingAreas = false,
                PaperFormat = ExportPaperFormat.Default
            };
            DWFImageQuality q;
            if (Enum.TryParse(_s.DwfImageQuality, out q)) o.ImageQuality = q;

            var set = new ViewSet();
            set.Insert((View)t.Element);
            if (!_doc.Export(temp, t.Name, set, o))
                throw new InvalidOperationException("Revit reported the DWF export as unsuccessful.");
        }

        // ------------------------------------------------------------------ NWC / IFC

        private void ExportNwc(ExportTarget t, string temp)
        {
            var o = new NavisworksExportOptions
            {
                ExportLinks = _s.NwcExportLinks,
                ExportRoomGeometry = _s.NwcRoomGeometry,
                ConvertElementProperties = _s.NwcConvertProperties,
                DivideFileIntoLevels = _s.NwcDivideIntoLevels,
                ExportParts = _s.NwcExportParts,
                ExportElementIds = _s.NwcElementIds,
                ExportUrls = _s.NwcUrls,
                FindMissingMaterials = true,
                Coordinates = _s.NwcSharedCoordinates ? NavisworksCoordinates.Shared : NavisworksCoordinates.Internal
            };

            if (t.Element is View3D)
            {
                o.ExportScope = NavisworksExportScope.View;
                o.ViewId = t.Element.Id;
            }
            else
            {
                o.ExportScope = NavisworksExportScope.Model;
            }
            _doc.Export(temp, t.Name, o);
        }

        private void ExportIfc(ExportTarget t, string temp)
        {
            var o = new IFCExportOptions
            {
                ExportBaseQuantities = _s.IfcBaseQuantities,
                WallAndColumnSplitting = _s.IfcSplitWallsAndColumns,
                SpaceBoundaryLevel = _s.IfcSpaceBoundaries
            };
            IFCVersion version;
            o.FileVersion = Enum.TryParse(_s.IfcVersion, out version) ? version : IFCVersion.IFC2x3CV2;

            o.AddOption("ExportInternalRevitPropertySets", _s.IfcRevitPropertySets ? "true" : "false");
            o.AddOption("ExportIFCCommonPropertySets", _s.IfcCommonPropertySets ? "true" : "false");
            o.AddOption("ExportLinkedFiles", _s.IfcExportLinkedFiles ? "true" : "false");

            if (t.Element is View3D)
            {
                o.FilterViewId = t.Element.Id;
                o.AddOption("VisibleElementsOfCurrentView", _s.IfcVisibleElementsOnly ? "true" : "false");
            }

            // IFC export must run inside a transaction; roll back so the model is untouched.
            using (var tr = new Transaction(_doc, "SofTer-Pro - IFC export"))
            {
                tr.Start();
                try
                {
                    if (!_doc.Export(temp, t.Name + ".ifc", o))
                        throw new InvalidOperationException("Revit reported the IFC export as unsuccessful.");
                }
                finally
                {
                    if (tr.HasStarted() && !tr.HasEnded()) tr.RollBack();
                }
            }
        }

        // ------------------------------------------------------------------ PDF

        private void ExportPdf(IList<ExportTarget> sheets, string folder, string combinedName)
        {
#if REVIT2022_OR_GREATER
            if (!_s.PdfUsesPrinter)
            {
                ExportPdfNative(sheets, folder, combinedName);
                return;
            }
#endif
            if (string.IsNullOrEmpty(_s.PdfPrinter))
            {
                _log(LogLevel.Error, "PDF skipped: no PDF printer selected (Sheet formats > PDF).");
                _result.Skipped += _s.PdfCombine ? 1 : sheets.Count;
                if (_s.PdfCombine) _progress.Finish("PDF", combinedName, JobState.Skipped, "No PDF printer selected");
                else foreach (var t in sheets) _progress.Finish("PDF", t.Name, JobState.Skipped, "No PDF printer selected");
                return;
            }

            _pdfDriver = PdfDrivers.Detect(_s.PdfPrinter);
            if (_pdfDriver.Mode == PdfOutputMode.WatchFolder)
                _log(LogLevel.Info, "PDF: '" + _s.PdfPrinter + "' auto-saves to " + string.Join(", ", _pdfDriver.WatchDirs) + " - files are moved to the output folder.");
            else if (_pdfDriver.Mode == PdfOutputMode.Prompting)
                _log(LogLevel.Warning, "PDF: '" + _s.PdfPrinter + "' will ask where to save each file. " + _pdfDriver.Hint);

            PrintManager pm = _doc.PrintManager;
            using (var tr = new Transaction(_doc, "SofTer-Pro - PDF"))
            {
                tr.Start();
                try
                {
                    pm.SelectNewPrintDriver(_s.PdfPrinter);
                    pm.PrintRange = PrintRange.Select;
                    // Auto-save drivers must receive the job through their port; writing to file would bypass them.
                    pm.PrintToFile = _pdfDriver.Mode != PdfOutputMode.WatchFolder;
                    pm.CombinedFile = true;
                    var papers = new List<PaperSize>();
                    foreach (PaperSize p in pm.PaperSizes) papers.Add(p);
                    _matcher = new PaperMatcher(_s.PdfPrinter, papers.Select(p => p.Name));

                    _savedSetup = null;
                    if (!_s.PdfUseSheetOutLayout)
                    {
                        _savedSetup = new FilteredElementCollector(_doc).OfClass(typeof(PrintSetting))
                            .Cast<PrintSetting>().FirstOrDefault(x => x.Name == _s.PdfPrintSetup);
                        if (_savedSetup == null)
                            _log(LogLevel.Warning, "PDF: print setup '" + _s.PdfPrintSetup + "' not found in this project - using the SofTer-Pro options.");
                        else
                            _log(LogLevel.Info, "PDF: using the project print setup '" + _savedSetup.Name + "' (paper, zoom and appearance come from it).");
                    }
                    pm.PrintSetup.CurrentPrintSetting = _savedSetup != null ? (IPrintSetting)_savedSetup : pm.PrintSetup.InSession;

                    if (_s.PdfCombine)
                    {
                        _progress.Start("PDF", combinedName);
                        var all = new ViewSet();
                        foreach (var t in sheets) all.Insert((View)t.Element);
                        PrintOne(pm, papers, all, sheets[0], folder, combinedName);
                    }
                    else
                    {
                        foreach (ExportTarget t in sheets)
                        {
                            if (Stop()) break;
                            if (_pdfTimedOut)
                            {
                                // A late file could be picked up under the next sheet's name - stop instead.
                                _log(LogLevel.Error, "PDF export stopped after a timeout so file names cannot get mixed up. Raise 'Max wait per PDF' and export the remaining sheets again.");
                                break;
                            }
                            _progress.Start("PDF", t.Name);
                            var one = new ViewSet();
                            one.Insert((View)t.Element);
                            PrintOne(pm, papers, one, t, folder, t.Name);
                            _pump();
                        }
                    }
                }
                catch (Exception ex)
                {
                    _result.Failed++;
                    _log(LogLevel.Error, "PDF printing stopped: " + ex.Message);
                }
                finally
                {
                    // Discard all in-session print changes so the project's print setup is untouched.
                    if (tr.HasStarted() && !tr.HasEnded()) tr.RollBack();
                }
            }
        }

        private void PrintOne(PrintManager pm, List<PaperSize> papers, ViewSet views, ExportTarget sizeSource, string folder, string name)
        {
            try
            {
                var sheet = (ViewSheet)sizeSource.Element;
                if (_savedSetup == null) ApplyLayout(pm, papers, sheet, name);

                ViewSheetSetting vss = pm.ViewSheetSetting;
                vss.CurrentViewSheetSet = vss.InSession;
                vss.CurrentViewSheetSet.Views = views;

                string target = TargetPath(folder, name, ".pdf");

                if (_pdfDriver.Mode == PdfOutputMode.WatchFolder)
                {
                    pm.Apply();
                    var before = SnapshotPdfs(_pdfDriver.WatchDirs);
                    if (!pm.SubmitPrint())
                        throw new InvalidOperationException("the print job was rejected by Revit.");

                    string produced = WaitForNewPdf(_pdfDriver.WatchDirs, before);
                    if (produced == null) _pdfTimedOut = true;
                    if (produced == null)
                        throw new InvalidOperationException("no PDF appeared in " + string.Join(", ", _pdfDriver.WatchDirs) +
                                                            " within " + _s.PdfWaitSeconds + " s. Increase 'Max wait per PDF' for large sheets.");
                    File.Move(produced, target);
                    _result.Succeeded++;
                    _log(LogLevel.Success, "PDF: " + Path.GetFileName(target));
                    _progress.Finish("PDF", name, JobState.Done, Path.GetFileName(target));
                    return;
                }

                pm.PrintToFileName = target;
                pm.Apply();

                if (!pm.SubmitPrint())
                    throw new InvalidOperationException("the print job was rejected by Revit.");

                if (WaitForFile(target))
                {
                    _result.Succeeded++;
                    _log(LogLevel.Success, "PDF: " + Path.GetFileName(target));
                    _progress.Finish("PDF", name, JobState.Done, Path.GetFileName(target));
                }
                else
                {
                    _result.Succeeded++;
                    _log(LogLevel.Warning, "PDF: " + Path.GetFileName(target) +
                                           " sent to '" + _s.PdfPrinter + "' - file not confirmed yet (driver may still be writing or may ignore the file name).");
                    _progress.Finish("PDF", name, JobState.Done, "Sent - file not confirmed yet");
                }
            }
            catch (Exception ex)
            {
                _result.Failed++;
                _log(LogLevel.Error, "PDF failed for '" + name + "': " + ex.Message);
                _progress.Finish("PDF", name, JobState.Failed, ex.Message);
            }
        }

#if REVIT2022_OR_GREATER
        // ------------------------------------------------------------------ PDF (Revit's own exporter, 2022+)

        /// <summary>
        /// Revit's PDF export with PaperFormat = Default ("use sheet size"): every page is exactly the size of
        /// its title block, so nothing prints small on a bigger paper and no printer driver is involved.
        /// </summary>
        private void ExportPdfNative(IList<ExportTarget> sheets, string folder, string combinedName)
        {
            _log(LogLevel.Info, "PDF: Revit PDF export - each page uses its sheet's own size.");
            PDFExportOptions o = BuildNativePdfOptions();

            if (_s.PdfCombine)
            {
                _progress.Start("PDF", combinedName);
                NativePdfJob(sheets.Select(t => t.Element.Id).ToList(), o, folder, combinedName,
                             sheets.Count + " sheets, sheet-sized pages");
                return;
            }

            foreach (ExportTarget t in sheets)
            {
                if (Stop()) return;
                _progress.Start("PDF", t.Name);
                double w, h;
                RevitData.SheetSizeMm(_doc, (ViewSheet)t.Element, out w, out h);
                string size = w > 0 ? RevitData.SizeLabel(w, h) : "sheet size";
                NativePdfJob(new List<ElementId> { t.Element.Id }, o, folder, t.Name, size);
                _pump();
            }
        }

        private void NativePdfJob(IList<ElementId> ids, PDFExportOptions o, string folder, string name, string sizeNote)
        {
            string temp = Path.Combine(Path.GetTempPath(), "SofTerPro", Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temp);
                o.Combine = true;          // one file per call; we name it ourselves
                o.FileName = "export";
                if (!_doc.Export(temp, ids, o))
                    throw new InvalidOperationException("Revit reported the PDF export as unsuccessful.");
                string final = MoveResult(temp, ".pdf", folder, name);
                _result.Succeeded++;
                _log(LogLevel.Success, "PDF: " + Path.GetFileName(final) + " (" + sizeNote + ")");
                _progress.Finish("PDF", name, JobState.Done, sizeNote);
            }
            catch (Exception ex)
            {
                _result.Failed++;
                _log(LogLevel.Error, "PDF failed for '" + name + "': " + ex.Message);
                _progress.Finish("PDF", name, JobState.Failed, ex.Message);
            }
            finally
            {
                TryDeleteFolder(temp);
            }
        }

        private PDFExportOptions BuildNativePdfOptions()
        {
            var o = new PDFExportOptions();
            Try(() => o.PaperFormat = ExportPaperFormat.Default);   // "Use sheet size"
            Try(() => o.StopOnError = false);

            if (_s.PdfOrientation == ExportSettings.OrientLandscape) Try(() => o.PaperOrientation = PageOrientationType.Landscape);
            else if (_s.PdfOrientation == ExportSettings.OrientPortrait) Try(() => o.PaperOrientation = PageOrientationType.Portrait);
            else Try(() => o.PaperOrientation = PageOrientationType.Auto);

            if (_s.PdfZoomMode == ExportSettings.ZoomFit) Try(() => o.ZoomType = ZoomType.FitToPage);
            else
            {
                int z = _s.PdfZoomMode == ExportSettings.ZoomCustom ? _s.PdfZoomPercent : 100;
                Try(() => { o.ZoomType = ZoomType.Zoom; o.ZoomPercentage = z; });
            }

            if (_s.PdfPlacement == ExportSettings.PlaceCorner)
            {
                Try(() => o.PaperPlacement = PaperPlacementType.LowerLeft);
                Try(() => { o.OriginOffsetX = _s.PdfMarginXmm / 304.8; o.OriginOffsetY = _s.PdfMarginYmm / 304.8; });
            }
            else Try(() => o.PaperPlacement = PaperPlacementType.Center);

            Try(() => o.ColorDepth = ParseColor(_s.PdfColor));
            Try(() => o.RasterQuality = ParseRaster(_s.PdfRaster));
            Try(() => o.AlwaysUseRaster = !_s.PdfVectorProcessing);
            Try(() => o.HideReferencePlane = _s.PdfHideRefPlanes);
            Try(() => o.HideScopeBoxes = _s.PdfHideScopeBoxes);
            Try(() => o.HideCropBoundaries = _s.PdfHideCropBoundaries);
            Try(() => o.HideUnreferencedViewTags = _s.PdfHideUnreferencedTags);
            Try(() => o.ReplaceHalftoneWithThinLines = _s.PdfHalftoneThinLines);
            Try(() => o.MaskCoincidentLines = _s.PdfMaskCoincidentLines);
            Try(() => o.ViewLinksInBlue = _s.PdfLinksInBlue);
            return o;
        }
#endif

        private PdfDriverInfo _pdfDriver;
        private bool _pdfTimedOut;

        private static HashSet<string> SnapshotPdfs(IEnumerable<string> dirs)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in dirs)
            {
                try { foreach (string f in Directory.GetFiles(d, "*.pdf")) set.Add(f); }
                catch { /* folder not there yet */ }
            }
            return set;
        }

        /// <summary>Waits for a new, fully written PDF in any of the folders.</summary>
        private string WaitForNewPdf(IList<string> dirs, HashSet<string> before)
        {
            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            DateTime until = DateTime.Now.AddSeconds(Math.Max(5, _s.PdfWaitSeconds));
            while (DateTime.Now < until)
            {
                foreach (string d in dirs)
                {
                    string[] files;
                    try { files = Directory.GetFiles(d, "*.pdf"); }
                    catch { continue; }

                    foreach (string f in files)
                    {
                        if (before.Contains(f)) continue;
                        long len;
                        try { len = new FileInfo(f).Length; }
                        catch { continue; }

                        // ready when the size is stable between two polls and nobody holds the file
                        long last;
                        if (len > 0 && sizes.TryGetValue(f, out last) && last == len)
                        {
                            try
                            {
                                using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                                return f;
                            }
                            catch (IOException) { /* still being written */ }
                        }
                        sizes[f] = len;
                    }
                }
                _pump();
                System.Threading.Thread.Sleep(250);
            }
            return null;
        }

        private bool WaitForFile(string path)
        {
            DateTime until = DateTime.Now.AddSeconds(_s.PdfWaitSeconds);
            while (DateTime.Now < until)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) return true;
                    }
                    catch (IOException)
                    {
                        // still being written
                    }
                }
                _pump();
                System.Threading.Thread.Sleep(150);
            }
            return File.Exists(path);
        }

        private PaperMatcher _matcher;
        private PrintSetting _savedSetup;

        /// <summary>Paper chosen for a sheet size: fixed paper, then the user's mapping, then automatic.</summary>
        private string ChoosePaperName(double w, double h, out string how)
        {
            if (!string.IsNullOrEmpty(_s.PdfPaper) && _s.PdfPaper != ExportSettings.PaperAuto)
            {
                how = "fixed";
                return _s.PdfPaper;
            }
            string mapped = _s.MappedPaper(PaperMatcher.Key(w, h));
            if (mapped != null)
            {
                how = "mapped";
                return mapped;
            }
            how = "auto";
            return _matcher.Pick(w, h);
        }

        private void ApplyLayout(PrintManager pm, List<PaperSize> papers, ViewSheet sheet, string name)
        {
            double w, h;
            RevitData.SheetSizeMm(_doc, sheet, out w, out h);

            string how;
            string paperName = ChoosePaperName(w, h, out how);
            PaperSize paper = paperName == null ? null : papers.FirstOrDefault(p => p.Name == paperName);

            bool landscape;
            if (_s.PdfOrientation == ExportSettings.OrientLandscape) landscape = true;
            else if (_s.PdfOrientation == ExportSettings.OrientPortrait) landscape = false;
            else landscape = w <= 0 || w >= h;

            PrintParameters pp = pm.PrintSetup.CurrentPrintSetting.PrintParameters;
            Try(() => { if (paper != null) pp.PaperSize = paper; });
            Try(() => pp.PageOrientation = landscape ? PageOrientationType.Landscape : PageOrientationType.Portrait);

            if (_s.PdfPlacement == ExportSettings.PlaceCorner)
            {
                Try(() => pp.PaperPlacement = PaperPlacementType.Margins);
                if (_s.PdfMarginType == ExportSettings.MarginPrinter) Try(() => pp.MarginType = MarginType.PrinterLimit);
                else if (_s.PdfMarginType == ExportSettings.MarginUser)
                {
                    Try(() => pp.MarginType = MarginType.UserDefined);
                    Try(() => { pp.UserDefinedMarginX = _s.PdfMarginXmm / 304.8; pp.UserDefinedMarginY = _s.PdfMarginYmm / 304.8; });
                }
                else Try(() => pp.MarginType = MarginType.NoMargin);
            }
            else
            {
                Try(() => pp.PaperPlacement = PaperPlacementType.Center);
            }

            string zoomText;
            if (_s.PdfZoomMode == ExportSettings.ZoomFit)
            {
                Try(() => pp.ZoomType = ZoomType.FitToPage);
                zoomText = "fit to page";
            }
            else
            {
                int z = _s.PdfZoomMode == ExportSettings.ZoomCustom ? _s.PdfZoomPercent : 100;
                Try(() => { pp.ZoomType = ZoomType.Zoom; pp.Zoom = z; });
                zoomText = z + "%";
            }

            Try(() => pp.HiddenLineViews = _s.PdfVectorProcessing ? HiddenLineViewsType.VectorProcessing : HiddenLineViewsType.RasterProcessing);
            Try(() => pp.ColorDepth = ParseColor(_s.PdfColor));
            Try(() => pp.RasterQuality = ParseRaster(_s.PdfRaster));
            Try(() => pp.HideReforWorkPlanes = _s.PdfHideRefPlanes);
            Try(() => pp.HideScopeBoxes = _s.PdfHideScopeBoxes);
            Try(() => pp.HideCropBoundaries = _s.PdfHideCropBoundaries);
            Try(() => pp.HideUnreferencedViewTags = _s.PdfHideUnreferencedTags);
            Try(() => pp.ReplaceHalftoneWithThinLines = _s.PdfHalftoneThinLines);
            Try(() => pp.MaskCoincidentLines = _s.PdfMaskCoincidentLines);
            Try(() => pp.ViewLinksinBlue = _s.PdfLinksInBlue);

            string sizeText = w > 0 ? RevitData.SizeLabel(w, h) : "unknown size";
            if (paper == null)
            {
                _log(LogLevel.Warning, name + ": title block " + sizeText + " - no matching paper on '" + _s.PdfPrinter +
                                       "', the printer default is used. Pick a paper for this size under Sheet formats > Paper per title-block size.");
            }
            else
            {
                string dims = _matcher.Describe(paper.Name);
                _log(LogLevel.Info, name + ": title block " + sizeText + " -> paper '" + paper.Name + "'" +
                                    (dims != null ? " (" + dims + ")" : "") + " [" + how + "], " +
                                    (landscape ? "landscape" : "portrait") + ", " + zoomText);
            }
        }

        private static ColorDepthType ParseColor(string s)
        {
            if (s == "Grayscale") return ColorDepthType.GrayScale;
            if (s == "Black lines") return ColorDepthType.BlackLine;
            return ColorDepthType.Color;
        }

        private static RasterQualityType ParseRaster(string s)
        {
            RasterQualityType r;
            return Enum.TryParse(s, out r) ? r : RasterQualityType.High;
        }

        private static void Try(Action a)
        {
            try { a(); }
            catch { /* option not supported by this driver / view */ }
        }
    }
}
