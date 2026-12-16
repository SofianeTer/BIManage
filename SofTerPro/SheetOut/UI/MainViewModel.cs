using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SofTerPro.Core;
using SofTerPro.Models;
using SofTerPro.Services;
using WpfWindow = System.Windows.Window;
using WpfMessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace SofTerPro.UI
{
    public class MainViewModel : ObservableObject
    {
        public const int PageSheets = 0, PageNaming = 1, PageRevisions = 2, PageFormats = 3, PageModels = 4, PageOutput = 5;
        private const string AllSheetsSet = "All sheets";

        private readonly UIDocument _uidoc;
        private readonly NamingService _naming;
        private readonly DispatcherTimer _nameTimer;
        private Dictionary<string, HashSet<int>> _sheetSets = new Dictionary<string, HashSet<int>>();
        private bool _bulk;
        private bool _cancelRequested;

        public MainViewModel(UIDocument uidoc)
        {
            _uidoc = uidoc;
            Doc = uidoc.Document;
            _naming = new NamingService(Doc);
            Settings = ExportSettings.Load();

            SheetsView = CollectionViewSource.GetDefaultView(Sheets);
            SheetsView.Filter = FilterSheet;
            CheckedSheetsView = new ListCollectionView(Sheets) { Filter = o => ((SheetItem)o).IsChecked };
            RevisionsView = new ListCollectionView(Revisions) { Filter = FilterRevision };
            ViewsView = CollectionViewSource.GetDefaultView(Views);
            ViewsView.Filter = FilterView;

            _nameTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _nameTimer.Tick += (s, e) => { _nameTimer.Stop(); RefreshOutputNames(); };

            LoadStaticLists();
            LoadModelData(null);
            PreselectFromRevitSelection();
            LoadViews();
            LoadTokens();
            LoadPaperSizes();

            if (string.IsNullOrWhiteSpace(Settings.OutputFolder)) Settings.OutputFolder = DefaultOutputFolder();
            Settings.PropertyChanged += OnSettingsChanged;

            RefreshProfiles();
            if (!string.IsNullOrEmpty(Settings.LastProfile) && Profiles.Contains(Settings.LastProfile))
                SelectProfileQuietly(Settings.LastProfile);

            RefreshOutputNames();
            RefreshCounts();
            CreateCommands();
            foreach (string note in _startupNotes) AddLog(LogLevel.Info, note);
        }

        public Document Doc { get; }
        public ExportSettings Settings { get; }
        public WpfWindow Owner { get; set; }
        public string DocumentTitle => _naming.DocTitle;

        // =========================================================== navigation

        private int _pageIndex;
        public int PageIndex
        {
            get => _pageIndex;
            set
            {
                if (!Set(ref _pageIndex, value)) return;
                if (value == PageRevisions)
                {
                    RefreshCheckedSheetsView();
                    RefreshRevisionCounts();
                    if (SelectedRevisionSheet == null || !SelectedRevisionSheet.IsChecked)
                        SelectedRevisionSheet = Sheets.FirstOrDefault(s => s.IsChecked);
                }
                if (value == PageOutput) OnPropertyChanged(nameof(SummaryLines));
                if (value == PageFormats) RefreshPaperMappings();
            }
        }

        // =========================================================== sheets

        public ObservableCollection<SheetItem> Sheets { get; } = new ObservableCollection<SheetItem>();
        public ICollectionView SheetsView { get; }
        public ListCollectionView CheckedSheetsView { get; }
        public List<string> SheetSets { get; private set; }

        private string _sheetSearch = "";
        public string SheetSearch
        {
            get => _sheetSearch;
            set { if (Set(ref _sheetSearch, value)) SheetsView.Refresh(); }
        }

        private string _selectedSheetSet = AllSheetsSet;
        public string SelectedSheetSet
        {
            get => _selectedSheetSet;
            set { if (Set(ref _selectedSheetSet, value)) SheetsView.Refresh(); }
        }

        private bool _showCheckedOnly;
        public bool ShowCheckedOnly
        {
            get => _showCheckedOnly;
            set { if (Set(ref _showCheckedOnly, value)) SheetsView.Refresh(); }
        }

        public int CheckedSheetCount => Sheets.Count(s => s.IsChecked);
        public int TotalSheetCount => Sheets.Count;
        public string SheetCountText => CheckedSheetCount + " of " + TotalSheetCount + " sheets checked";

        private bool FilterSheet(object o)
        {
            var s = (SheetItem)o;
            if (_showCheckedOnly && !s.IsChecked) return false;
            if (_selectedSheetSet != AllSheetsSet)
            {
                HashSet<int> ids;
                if (_sheetSets.TryGetValue(_selectedSheetSet, out ids) && !ids.Contains(s.Id.IntId())) return false;
            }
            if (string.IsNullOrWhiteSpace(_sheetSearch)) return true;
            string q = _sheetSearch.Trim();
            return Contains(s.Number, q) || Contains(s.Name, q) || Contains(s.CurrentRevision, q);
        }

        private static bool Contains(string text, string q) =>
            text != null && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        public void SetChecked(IEnumerable<SheetItem> items, bool value)
        {
            _bulk = true;
            foreach (var s in items.ToList()) s.IsChecked = value;
            _bulk = false;
            AfterSheetCheckChanged();
        }

        private void InvertVisible()
        {
            _bulk = true;
            foreach (var s in SheetsView.Cast<SheetItem>().ToList()) s.IsChecked = !s.IsChecked;
            _bulk = false;
            AfterSheetCheckChanged();
        }

        private void OnSheetPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SheetItem.IsChecked) && !_bulk) AfterSheetCheckChanged();
        }

        private void AfterSheetCheckChanged()
        {
            if (_showCheckedOnly) SheetsView.Refresh();
            RefreshCheckedSheetsView();
            RefreshRevisionCounts();
            RefreshCounts();
        }

        private void RefreshCheckedSheetsView()
        {
            CheckedSheetsView.Refresh();
        }

        private void PreselectFromRevitSelection()
        {
            try
            {
                var ids = new HashSet<int>(_uidoc.Selection.GetElementIds().Select(i => i.IntId()));
                if (ids.Count == 0) return;
                _bulk = true;
                foreach (var s in Sheets.Where(s => ids.Contains(s.Id.IntId()))) s.IsChecked = true;
                _bulk = false;
            }
            catch
            {
                // selection not available
            }
        }

        // =========================================================== revisions

        public ObservableCollection<RevisionItem> Revisions { get; } = new ObservableCollection<RevisionItem>();
        public ListCollectionView RevisionsView { get; }
        public List<string> RevisionVisibilityOptions { get; } =
            new List<string> { RevisionItem.VisCloudAndTag, RevisionItem.VisTagOnly, RevisionItem.VisNone };

        private bool _onlyRevisionsOnChecked = true;
        public bool OnlyRevisionsOnChecked
        {
            get => _onlyRevisionsOnChecked;
            set { if (Set(ref _onlyRevisionsOnChecked, value)) SafeRefresh(RevisionsView); }
        }

        private bool FilterRevision(object o)
        {
            if (!_onlyRevisionsOnChecked) return true;
            var r = (RevisionItem)o;
            return r.CheckedSheetCount > 0 || r.IsDirty;
        }

        private SheetItem _selectedRevisionSheet;
        public SheetItem SelectedRevisionSheet
        {
            get => _selectedRevisionSheet;
            set
            {
                if (value != null) EnsureLinks(value);
                if (Set(ref _selectedRevisionSheet, value)) OnPropertyChanged(nameof(SelectedSheetLinks));
            }
        }

        public ObservableCollection<SheetRevisionLink> SelectedSheetLinks => _selectedRevisionSheet?.Links;

        private RevisionItem _bulkRevision;
        public RevisionItem BulkRevision { get => _bulkRevision; set => Set(ref _bulkRevision, value); }

        public int PendingRevisionChanges =>
            Revisions.Count(r => r.IsDirty) + Sheets.Count(s => s.HasLinkChanges);

        public string ApplyRevisionsText => PendingRevisionChanges == 0
            ? "Apply changes"
            : "Apply " + PendingRevisionChanges + " change" + (PendingRevisionChanges == 1 ? "" : "s");

        private void EnsureLinks(SheetItem sheet)
        {
            if (sheet.Links != null) return;
            sheet.Links = new ObservableCollection<SheetRevisionLink>();
            var viewSheet = Doc.GetElement(sheet.Id) as ViewSheet;
            foreach (var rev in Revisions)
            {
                bool on = sheet.RevisionIds.Contains(rev.IdValue);
                bool locked = on && !sheet.AdditionalRevisionIds.Contains(rev.IdValue);
                var link = new SheetRevisionLink(sheet, rev, on, locked);
                if (on && viewSheet != null)
                {
                    try { link.NumberOnSheet = viewSheet.GetRevisionNumberOnSheet(rev.Id); }
                    catch { /* revision not numbered on this sheet */ }
                }
                link.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(SheetRevisionLink.IsOnSheet)) OnRevisionDataChanged();
                };
                sheet.Links.Add(link);
            }
        }

        private void OnRevisionDataChanged(bool recount = true)
        {
            if (_bulk) return;
            // Editing a revision cell must not refresh the grid while the user is typing.
            if (recount) RefreshRevisionCounts();
            OnPropertyChanged(nameof(PendingRevisionChanges));
            OnPropertyChanged(nameof(ApplyRevisionsText));
        }

        private void RefreshRevisionCounts()
        {
            var checkedSheets = Sheets.Where(s => s.IsChecked).ToList();
            foreach (var r in Revisions)
                r.CheckedSheetCount = checkedSheets.Count(s => s.HasRevision(r.IdValue));
            SafeRefresh(RevisionsView);
            OnPropertyChanged(nameof(CheckedRevisionSummary));
        }

        public string CheckedRevisionSummary
        {
            get
            {
                int n = Revisions.Count(r => r.CheckedSheetCount > 0);
                return n + " revision" + (n == 1 ? "" : "s") + " found on the " + CheckedSheetCount + " checked sheet" + (CheckedSheetCount == 1 ? "" : "s");
            }
        }

        private void BulkAssign(bool add)
        {
            if (BulkRevision == null) { Info("Pick a revision first."); return; }
            int changed = 0, locked = 0;
            _bulk = true;
            foreach (var sheet in Sheets.Where(s => s.IsChecked))
            {
                EnsureLinks(sheet);
                var link = sheet.Links.First(l => l.Revision == BulkRevision);
                if (!link.CanEdit) { if (!add) locked++; continue; }
                if (link.IsOnSheet != add) { link.IsOnSheet = add; changed++; }
            }
            _bulk = false;
            OnRevisionDataChanged();
            string msg = changed + " sheet(s) will be updated when you apply the changes.";
            if (locked > 0) msg += "\n" + locked + " sheet(s) keep the revision because it is shown by a revision cloud.";
            Info(msg);
        }

        private void ApplyRevisionChanges()
        {
            var revs = Revisions.Where(r => r.IsDirty).ToList();
            var sheets = Sheets.Where(s => s.HasLinkChanges).ToList();
            if (revs.Count == 0 && sheets.Count == 0) { Info("There are no pending revision changes."); return; }

            try
            {
                string report = RevisionService.Apply(Doc, revs, sheets);
                AddLog(LogLevel.Success, "Revisions: " + report.Split('\n')[0]);
                ReloadFromModel();
                Info(report);
            }
            catch (Exception ex)
            {
                Error("Could not update revisions:\n" + ex.Message);
            }
        }

        private void RevertRevisionChanges()
        {
            _bulk = true;
            foreach (var r in Revisions) r.RejectChanges();
            foreach (var s in Sheets.Where(s => s.Links != null))
                foreach (var l in s.Links) l.IsOnSheet = l.OriginalOnSheet;
            _bulk = false;
            OnRevisionDataChanged();
        }

        private void NewRevision()
        {
            if (PendingRevisionChanges > 0)
            {
                Info("Apply or revert your pending revision changes before adding a new revision.");
                return;
            }
            try
            {
                ElementId id = RevisionService.CreateRevision(Doc, "New revision");
                ReloadFromModel();
                BulkRevision = Revisions.FirstOrDefault(r => r.Id == id);
                AddLog(LogLevel.Success, "Created a new revision. Edit it in the table and add it to the checked sheets.");
                OnlyRevisionsOnChecked = false;
            }
            catch (Exception ex)
            {
                Error("Could not create a revision:\n" + ex.Message);
            }
        }

        private static void SafeRefresh(ICollectionView view)
        {
            var editable = view as IEditableCollectionView;
            if (editable != null)
            {
                if (editable.IsEditingItem) editable.CommitEdit();
                if (editable.IsAddingNew) editable.CommitNew();
            }
            try { view.Refresh(); }
            catch (InvalidOperationException) { /* grid busy, will refresh next time */ }
        }

        // =========================================================== 3D views

        public ObservableCollection<ViewItem> Views { get; } = new ObservableCollection<ViewItem>();
        public ICollectionView ViewsView { get; }
        public bool NavisworksAvailable { get; private set; }

        private string _viewSearch = "";
        public string ViewSearch
        {
            get => _viewSearch;
            set { if (Set(ref _viewSearch, value)) ViewsView.Refresh(); }
        }

        private bool FilterView(object o) =>
            string.IsNullOrWhiteSpace(_viewSearch) || Contains(((ViewItem)o).Name, _viewSearch.Trim());

        public int CheckedViewCount => Views.Count(v => v.IsChecked);

        private void LoadViews()
        {
            foreach (View3D v in RevitData.Get3DViews(Doc))
            {
                var item = new ViewItem(v.Id) { Name = v.Name, IsPerspective = v.IsPerspective };
                item.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(ViewItem.IsChecked)) RefreshCounts(); };
                Views.Add(item);
            }
            try { NavisworksAvailable = OptionalFunctionalityUtils.IsNavisworksExporterAvailable(); }
            catch { NavisworksAvailable = false; }
        }

        private void SetViewsChecked(bool value)
        {
            foreach (var v in ViewsView.Cast<ViewItem>()) v.IsChecked = value;
        }

        // =========================================================== naming

        public List<ParameterToken> Tokens { get; private set; }
        public ICollectionView TokensView { get; private set; }

        private string _tokenSearch = "";
        public string TokenSearch
        {
            get => _tokenSearch;
            set { if (Set(ref _tokenSearch, value)) TokensView?.Refresh(); }
        }

        public List<NamingPreset> SheetPresets { get; } = new List<NamingPreset>
        {
            new NamingPreset { Label = "Number - Name", Template = "{Sheet Number} - {Sheet Name}" },
            new NamingPreset { Label = "Number_Rev", Template = "{Sheet Number}_{Current Revision}" },
            new NamingPreset { Label = "Project-Number-Rev", Template = "{P:Project Number}-{Sheet Number}-{Current Revision}" },
            new NamingPreset { Label = "Number - Name [Rev]", Template = "{Sheet Number} - {Sheet Name} [{Current Revision}]" },
            new NamingPreset { Label = "Date_Number", Template = "{Date}_{Sheet Number}" },
        };

        public List<NamingPreset> ModelPresets { get; } = new List<NamingPreset>
        {
            new NamingPreset { Label = "Title - View", Template = "{Doc Title} - {View Name}" },
            new NamingPreset { Label = "View only", Template = "{View Name}" },
            new NamingPreset { Label = "Project_View_Date", Template = "{P:Project Number}_{View Name}_{Date}" },
        };

        private string _sheetPreview, _modelPreview, _combinedPreview;
        public string SheetPreview { get => _sheetPreview; private set => Set(ref _sheetPreview, value); }
        public string ModelPreview { get => _modelPreview; private set => Set(ref _modelPreview, value); }
        public string CombinedPreview { get => _combinedPreview; private set => Set(ref _combinedPreview, value); }

        private bool _hasDuplicateNames;
        public bool HasDuplicateNames { get => _hasDuplicateNames; private set => Set(ref _hasDuplicateNames, value); }

        private void LoadTokens()
        {
            Element sampleSheet = Sheets.Count > 0 ? Doc.GetElement((Sheets.FirstOrDefault(s => s.IsChecked) ?? Sheets[0]).Id) : null;
            Element sampleView = Views.Count > 0 ? Doc.GetElement(Views[0].Id) : null;
            Tokens = RevitData.GetTokens(Doc, sampleSheet, sampleView, _naming);
            TokensView = new ListCollectionView(Tokens);
            TokensView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ParameterToken.Group)));
            TokensView.Filter = o =>
            {
                var t = (ParameterToken)o;
                return string.IsNullOrWhiteSpace(_tokenSearch) || Contains(t.Name, _tokenSearch.Trim()) || Contains(t.Sample, _tokenSearch.Trim());
            };
            OnPropertyChanged(nameof(Tokens));
            OnPropertyChanged(nameof(TokensView));
        }

        private void RefreshOutputNames()
        {
            bool rs = Settings.ReplaceSpaces, up = Settings.UpperCase;

            foreach (var s in Sheets)
                s.OutputName = _naming.Resolve(Settings.SheetTemplate, Doc.GetElement(s.Id), rs, up, s.Number);
            foreach (var v in Views)
                v.OutputName = _naming.Resolve(Settings.ModelTemplate, Doc.GetElement(v.Id), rs, up, v.Name);

            var first = Sheets.FirstOrDefault(s => s.IsChecked) ?? Sheets.FirstOrDefault();
            SheetPreview = first != null ? first.OutputName : "(no sheets in this project)";

            var firstView = Views.FirstOrDefault(v => v.IsChecked) ?? Views.FirstOrDefault();
            ModelPreview = firstView != null ? firstView.OutputName
                : _naming.Resolve(Settings.ModelTemplate, Doc.ProjectInformation, rs, up, _naming.DocTitle);
            CombinedPreview = _naming.Resolve(Settings.CombinedTemplate, Doc.ProjectInformation, rs, up, _naming.DocTitle);

            HasDuplicateNames = NamingService.HasDuplicates(Sheets.Where(s => s.IsChecked).Select(s => s.OutputName));
        }

        // =========================================================== formats

        public List<string> Printers { get; private set; }
        public List<string> DwgSetups { get; private set; }
        public List<string> DgnSetups { get; private set; }
        public List<string> ColorModes { get; } = new List<string> { "Color", "Grayscale", "Black lines" };
        public List<string> RasterQualities { get; } = new List<string> { "Low", "Medium", "High", "Presentation" };
        public List<string> DwfQualities { get; } = new List<string> { "Default", "Low", "Medium", "High" };
        public List<string> IfcVersions { get; } = new List<string> { "IFC2x3CV2", "IFC2x3", "IFC2x3FM", "IFC4RV", "IFC4DTV", "IFC4" };
        public List<string> IfcSpaceBoundaryOptions { get; } = new List<string> { "None", "1st level", "2nd level" };

        private List<string> _paperSizes = new List<string>();
        public List<string> PaperSizes { get => _paperSizes; private set => Set(ref _paperSizes, value); }

        private PdfDriverInfo _pdfDriver = new PdfDriverInfo { Mode = PdfOutputMode.Prompting };
        public bool PdfDriverSilent => _pdfDriver.IsSilent;
        public string PdfDriverHint => _pdfDriver.Hint;
        private readonly List<string> _startupNotes = new List<string>();

        private void LoadStaticLists()
        {
            Printers = RevitData.GetPrinters();
            string best = PdfDrivers.BestPrinter(Printers);
            if (string.IsNullOrEmpty(Settings.PdfPrinter) || !Printers.Contains(Settings.PdfPrinter))
            {
                Settings.PdfPrinter = best;
            }
            else if (!PdfDrivers.Detect(Settings.PdfPrinter).IsSilent && best != null && PdfDrivers.Detect(best).IsSilent)
            {
                _startupNotes.Add("PDF printer switched from '" + Settings.PdfPrinter + "' to '" + best +
                                  "' so PDFs save straight to the output folder without a Save dialog.");
                Settings.PdfPrinter = best;
            }
            ValidateSettingLists();
        }

        /// <summary>Makes sure saved names (setups, versions) still exist in this project / on this PC.</summary>
        private void ValidateSettingLists()
        {
            if (DwgSetups == null) DwgSetups = RevitData.GetDwgSetups(Doc);
            if (DgnSetups == null) DgnSetups = RevitData.GetDgnSetups(Doc);
            if (PrintSetups == null)
            {
                PrintSetups = new List<string> { ExportSettings.UseSheetOutSetup };
                PrintSetups.AddRange(RevitData.GetPrintSetups(Doc));
            }
            if (!PrintSetups.Contains(Settings.PdfPrintSetup ?? "")) Settings.PdfPrintSetup = ExportSettings.UseSheetOutSetup;
            if (!ZoomModes.Contains(Settings.PdfZoomMode ?? "")) Settings.PdfZoomMode = ExportSettings.Zoom100;
            if (!Placements.Contains(Settings.PdfPlacement ?? "")) Settings.PdfPlacement = ExportSettings.PlaceCenter;
            if (!MarginTypes.Contains(Settings.PdfMarginType ?? "")) Settings.PdfMarginType = ExportSettings.MarginNone;
            if (!Orientations.Contains(Settings.PdfOrientation ?? "")) Settings.PdfOrientation = ExportSettings.OrientAuto;
            if (Settings.PdfPaperMappings == null) Settings.PdfPaperMappings = new List<PaperMapping>();
            if (!Printers.Contains(Settings.PdfPrinter ?? "")) Settings.PdfPrinter = PdfDrivers.BestPrinter(Printers);
            if (!DwgSetups.Contains(Settings.DwgSetup ?? "")) Settings.DwgSetup = DwgSetups.FirstOrDefault();
            if (!DgnSetups.Contains(Settings.DgnSetup ?? "")) Settings.DgnSetup = DgnSetups.FirstOrDefault();
            if (!IfcVersions.Contains(Settings.IfcVersion ?? "")) Settings.IfcVersion = IfcVersions[0];
        }

        private void LoadPaperSizes()
        {
            var list = new List<string> { ExportSettings.PaperAuto };
            list.AddRange(RevitData.GetPaperSizes(Doc, Settings.PdfPrinter));
            PaperSizes = list;
            if (!list.Contains(Settings.PdfPaper ?? "")) Settings.PdfPaper = ExportSettings.PaperAuto;

            _pdfDriver = PdfDrivers.Detect(Settings.PdfPrinter);
            OnPropertyChanged(nameof(PdfDriverSilent));
            OnPropertyChanged(nameof(PdfDriverHint));
            RefreshPaperMappings();
        }

        // ---- print layout lists
        public List<string> PrintSetups { get; private set; }
        public List<string> ZoomModes { get; } = new List<string> { ExportSettings.Zoom100, ExportSettings.ZoomFit, ExportSettings.ZoomCustom };
        public List<string> Placements { get; } = new List<string> { ExportSettings.PlaceCenter, ExportSettings.PlaceCorner };
        public List<string> MarginTypes { get; } = new List<string> { ExportSettings.MarginNone, ExportSettings.MarginPrinter, ExportSettings.MarginUser };
        public List<string> Orientations { get; } = new List<string> { ExportSettings.OrientAuto, ExportSettings.OrientLandscape, ExportSettings.OrientPortrait };

        /// <summary>One row per title-block size found in the project, with the paper it will print on.</summary>
        public ObservableCollection<PaperMappingItem> PaperMappings { get; } = new ObservableCollection<PaperMappingItem>();

        private void RefreshPaperMappings()
        {
            PaperMappings.Clear();
            var papers = PaperSizes.Where(p => p != ExportSettings.PaperAuto).ToList();
            var matcher = new PaperMatcher(Settings.PdfPrinter, papers);

            var groups = Sheets.GroupBy(s => PaperMatcher.Key(s.WidthMm, s.HeightMm))
                               .OrderByDescending(g => g.Count(s => s.IsChecked))
                               .ThenByDescending(g => g.Count());
            foreach (var g in groups)
            {
                SheetItem first = g.First();
                string label = g.Key == "unknown" ? "Unknown size (no title block)" : RevitData.SizeLabel(first.WidthMm, first.HeightMm);
                string auto = g.Key == "unknown" ? null : matcher.Pick(first.WidthMm, first.HeightMm);
                PaperMappings.Add(new PaperMappingItem(Settings, g.Key, label, g.Count(), g.Count(s => s.IsChecked), auto, papers));
            }
        }

        // =========================================================== profiles

        public ObservableCollection<string> Profiles { get; } = new ObservableCollection<string>();
        private bool _suppressProfileLoad;

        private string _selectedProfile;
        public string SelectedProfile
        {
            get => _selectedProfile;
            set
            {
                if (!Set(ref _selectedProfile, value)) return;
                if (!_suppressProfileLoad && value != null) ApplyProfile(value);
            }
        }

        private void SelectProfileQuietly(string name)
        {
            _suppressProfileLoad = true;
            SelectedProfile = name;
            _suppressProfileLoad = false;
            Settings.LastProfile = name;
        }

        private void RefreshProfiles()
        {
            Profiles.Clear();
            foreach (string p in ProfileService.List()) Profiles.Add(p);
        }

        private void ApplyProfile(string name)
        {
            try
            {
                ExportSettings p = ProfileService.Load(name);
                Settings.CopyFrom(p);
                Settings.LastProfile = name;
                ValidateSettingLists();
                LoadPaperSizes();
                RefreshOutputNames();
                RefreshCounts();
                AddLog(LogLevel.Info, "Profile '" + name + "' loaded.");
            }
            catch (Exception ex)
            {
                Error("Could not load profile '" + name + "':\n" + ex.Message);
            }
        }

        private void SaveProfile()
        {
            if (string.IsNullOrEmpty(SelectedProfile)) { SaveProfileAs(); return; }
            try
            {
                ProfileService.Save(SelectedProfile, Settings);
                AddLog(LogLevel.Success, "Profile '" + SelectedProfile + "' saved.");
            }
            catch (Exception ex)
            {
                Error("Could not save the profile:\n" + ex.Message);
            }
        }

        private void SaveProfileAs()
        {
            string name = NameDialog.Ask(Owner, "Save profile", "Name for this setup (formats, naming, PDF options, output folder ...):",
                                         SelectedProfile ?? _naming.DocTitle);
            if (string.IsNullOrWhiteSpace(name)) return;
            name = NamingService.Sanitize(name, false, false);

            if (ProfileService.Exists(name) && name != SelectedProfile &&
                WpfMessageBox.Show(Owner, "A profile named '" + name + "' already exists. Replace it?", "SofTer-Pro",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            try
            {
                ProfileService.Save(name, Settings);
                RefreshProfiles();
                SelectProfileQuietly(name);
                AddLog(LogLevel.Success, "Profile '" + name + "' saved.");
            }
            catch (Exception ex)
            {
                Error("Could not save the profile:\n" + ex.Message);
            }
        }

        private void DeleteProfile()
        {
            if (string.IsNullOrEmpty(SelectedProfile)) return;
            if (WpfMessageBox.Show(Owner, "Delete profile '" + SelectedProfile + "'?\nYour current settings stay as they are.",
                    "SofTer-Pro", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                string name = SelectedProfile;
                ProfileService.Delete(name);
                SelectProfileQuietly(null);
                RefreshProfiles();
                AddLog(LogLevel.Info, "Profile '" + name + "' deleted.");
            }
            catch (Exception ex)
            {
                Error("Could not delete the profile:\n" + ex.Message);
            }
        }

        private void ImportProfile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import a SofTer-Pro profile",
                Filter = "SofTer-Pro profile (*.xml)|*.xml",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(Owner) != true) return;
            try
            {
                string name = ProfileService.Import(dlg.FileName);
                RefreshProfiles();
                SelectedProfile = name; // loads it
            }
            catch (Exception ex)
            {
                Error("This file is not a valid SofTer-Pro profile:\n" + ex.Message);
            }
        }

        private void ExportProfile()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export the current setup as a profile file",
                Filter = "SofTer-Pro profile (*.xml)|*.xml",
                FileName = (SelectedProfile ?? "SofTer-Pro profile") + ".xml"
            };
            if (dlg.ShowDialog(Owner) != true) return;
            try
            {
                var copy = new ExportSettings();
                copy.CopyFrom(Settings);
                copy.SaveTo(dlg.FileName);
                AddLog(LogLevel.Success, "Profile exported to " + dlg.FileName);
            }
            catch (Exception ex)
            {
                Error("Could not export the profile:\n" + ex.Message);
            }
        }

        // =========================================================== output / summary

        public IEnumerable<string> SummaryLines
        {
            get
            {
                var sheetFormats = new List<string>();
                if (Settings.ExportPdf) sheetFormats.Add(Settings.PdfCombine ? "PDF (combined)" : "PDF");
                if (Settings.ExportDwg) sheetFormats.Add("DWG");
                if (Settings.ExportDgn) sheetFormats.Add("DGN");
                if (Settings.ExportDwf) sheetFormats.Add("DWF");
                var modelFormats = new List<string>();
                if (Settings.ExportNwc) modelFormats.Add("NWC");
                if (Settings.ExportIfc) modelFormats.Add("IFC");

                var lines = new List<string>();
                lines.Add(sheetFormats.Count == 0
                    ? "Sheets: no sheet format selected"
                    : "Sheets: " + CheckedSheetCount + " sheet(s) to " + string.Join(", ", sheetFormats));
                lines.Add(modelFormats.Count == 0
                    ? "3D models: no model format selected"
                    : "3D models: " + (Settings.ModelUseViews ? CheckedViewCount + " view(s)" : "entire model") + " to " + string.Join(", ", modelFormats));
                if (PendingRevisionChanges > 0)
                    lines.Add("Revisions: " + PendingRevisionChanges + " pending change(s) - you will be asked to apply them first");
                lines.Add("Files: " + TotalFiles + " file(s) will be written");
                return lines;
            }
        }

        public int TotalFiles => ExportService.CountSteps(Settings, CheckedSheetCount, ModelTargetCount);
        private int ModelTargetCount => Settings.ModelUseViews ? CheckedViewCount : 1;

        public string SidebarSummary
        {
            get
            {
                var f = new List<string>();
                if (Settings.ExportPdf) f.Add("PDF");
                if (Settings.ExportDwg) f.Add("DWG");
                if (Settings.ExportDgn) f.Add("DGN");
                if (Settings.ExportDwf) f.Add("DWF");
                if (Settings.ExportNwc) f.Add("NWC");
                if (Settings.ExportIfc) f.Add("IFC");
                return f.Count == 0 ? "No format selected" : string.Join(" · ", f);
            }
        }

        private void RefreshCounts()
        {
            OnPropertyChanged(nameof(CheckedSheetCount));
            OnPropertyChanged(nameof(TotalSheetCount));
            OnPropertyChanged(nameof(SheetCountText));
            OnPropertyChanged(nameof(CheckedViewCount));
            OnPropertyChanged(nameof(SummaryLines));
            OnPropertyChanged(nameof(TotalFiles));
            OnPropertyChanged(nameof(SidebarSummary));
            OnPropertyChanged(nameof(CheckedRevisionSummary));
            _nameTimer?.Stop();
            _nameTimer?.Start(); // preview & duplicate check follow the checked sheets
        }

        private static readonly HashSet<string> NamingProps = new HashSet<string>
        {
            nameof(ExportSettings.SheetTemplate), nameof(ExportSettings.ModelTemplate), nameof(ExportSettings.CombinedTemplate),
            nameof(ExportSettings.ReplaceSpaces), nameof(ExportSettings.UpperCase)
        };

        private void OnSettingsChanged(object sender, PropertyChangedEventArgs e)
        {
            if (NamingProps.Contains(e.PropertyName))
            {
                _nameTimer.Stop();
                _nameTimer.Start();
            }
            else if (e.PropertyName == nameof(ExportSettings.PdfPrinter))
            {
                LoadPaperSizes();
            }
            RefreshCounts();
        }

        private string DefaultOutputFolder()
        {
            try
            {
                if (!string.IsNullOrEmpty(Doc.PathName) && !Doc.IsModelInCloud && Path.IsPathRooted(Doc.PathName))
                    return Path.Combine(Path.GetDirectoryName(Doc.PathName), "SofTer-Pro Export");
            }
            catch
            {
                // central / cloud paths
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SofTer-Pro Export");
        }

        public void BrowseFolder()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Choose the folder SofTer-Pro will export to";
                dlg.ShowNewFolderButton = true;
                if (Directory.Exists(Settings.OutputFolder)) dlg.SelectedPath = Settings.OutputFolder;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) Settings.OutputFolder = dlg.SelectedPath;
            }
        }

        private void OpenFolder(string folder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folder)) return;
                if (!Directory.Exists(folder)) { Info("The folder does not exist yet. It will be created on export."); return; }
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
            catch (Exception ex)
            {
                Error(ex.Message);
            }
        }

        // =========================================================== log & progress

        public ObservableCollection<LogEntry> Log { get; } = new ObservableCollection<LogEntry>();

        private bool _isBusy;
        public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }

        private int _progressValue, _progressMax = 1;
        private string _progressText;
        public int ProgressValue
        {
            get => _progressValue;
            private set
            {
                if (!Set(ref _progressValue, value)) return;
                OnPropertyChanged(nameof(ProgressCounter));
                OnPropertyChanged(nameof(PercentText));
            }
        }
        public int ProgressMax { get => _progressMax; private set { if (Set(ref _progressMax, value)) OnPropertyChanged(nameof(ProgressCounter)); } }
        public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
        public string ProgressCounter => Math.Min(ProgressValue, ProgressMax) + " of " + ProgressMax + " files";
        public string PercentText => (ProgressMax <= 0 ? 0 : (int)Math.Round(100.0 * Math.Min(ProgressValue, ProgressMax) / ProgressMax)) + "%";

        // ---------- export queue (shown in the progress panel)
        public ObservableCollection<ExportJob> Queue { get; } = new ObservableCollection<ExportJob>();
        private readonly Dictionary<string, ExportJob> _jobIndex = new Dictionary<string, ExportJob>();
        private readonly Stopwatch _exportWatch = new Stopwatch();

        private ExportJob _currentJob;
        public ExportJob CurrentJob { get => _currentJob; private set => Set(ref _currentJob, value); }

        private bool _showProgress;
        /// <summary>Progress panel is open: while exporting, and afterwards until the user closes it.</summary>
        public bool ShowProgress { get => _showProgress; private set => Set(ref _showProgress, value); }

        private string _progressTitle = "EXPORTING";
        public string ProgressTitle { get => _progressTitle; private set => Set(ref _progressTitle, value); }

        private int _doneCount, _failedCount, _skippedCount;
        public int DoneCount { get => _doneCount; private set => Set(ref _doneCount, value); }
        public int FailedCount { get => _failedCount; private set => Set(ref _failedCount, value); }
        public int SkippedCount { get => _skippedCount; private set => Set(ref _skippedCount, value); }

        private string _timeText;
        public string TimeText { get => _timeText; private set => Set(ref _timeText, value); }

        private void BuildQueue(IList<ExportTarget> sheets, IList<ExportTarget> models, string combinedName)
        {
            Queue.Clear();
            _jobIndex.Clear();
            void Add(string format, string name, string ext)
            {
                var job = new ExportJob(Queue.Count + 1, format, name, ext);
                if (_jobIndex.ContainsKey(job.Key)) return;
                _jobIndex[job.Key] = job;
                Queue.Add(job);
            }

            if (sheets.Count > 0)
            {
                if (Settings.ExportPdf)
                {
                    if (Settings.PdfCombine) Add("PDF", combinedName, ".pdf");
                    else foreach (var t in sheets) Add("PDF", t.Name, ".pdf");
                }
                if (Settings.ExportDwg) foreach (var t in sheets) Add("DWG", t.Name, ".dwg");
                if (Settings.ExportDgn) foreach (var t in sheets) Add("DGN", t.Name, ".dgn");
                if (Settings.ExportDwf) foreach (var t in sheets) Add("DWF", t.Name, ".dwf");
            }
            if (models.Count > 0)
            {
                if (Settings.ExportNwc) foreach (var t in models) Add("NWC", t.Name, ".nwc");
                if (Settings.ExportIfc) foreach (var t in models) Add("IFC", t.Name, ".ifc");
            }
            DoneCount = FailedCount = SkippedCount = 0;
            CurrentJob = null;
        }

        private ExportJob FindJob(string format, string name)
        {
            ExportJob job;
            return _jobIndex.TryGetValue(format + "|" + name, out job) ? job : null;
        }

        private void UpdateTime()
        {
            TimeSpan elapsed = _exportWatch.Elapsed;
            string text = elapsed.ToString(@"m\:ss") + " elapsed";
            int finished = Math.Min(ProgressValue, ProgressMax);
            if (IsBusy && finished > 0 && finished < ProgressMax)
            {
                var left = TimeSpan.FromTicks(elapsed.Ticks / finished * (ProgressMax - finished));
                text += "  ·  about " + left.ToString(@"m\:ss") + " left";
            }
            TimeText = text;
        }

        /// <summary>Receives per-file progress from ExportService.</summary>
        private class QueueProgress : IExportProgress
        {
            private readonly MainViewModel _vm;
            public QueueProgress(MainViewModel vm) { _vm = vm; }

            public void Start(string format, string name)
            {
                ExportJob job = _vm.FindJob(format, name);
                if (job != null) job.State = JobState.Running;
                _vm.CurrentJob = job;
                _vm.ProgressText = format + "  " + (job != null ? job.FileName : name);
                _vm.UpdateTime();
                PumpUi();
            }

            public void Finish(string format, string name, JobState state, string note)
            {
                ExportJob job = _vm.FindJob(format, name);
                if (job != null)
                {
                    if (job.IsFinished) return; // already counted
                    job.State = state;
                    job.Note = note;
                }
                if (state == JobState.Done) _vm.DoneCount++;
                else if (state == JobState.Failed) _vm.FailedCount++;
                else _vm.SkippedCount++;
                _vm.ProgressValue++;
                _vm.UpdateTime();
                PumpUi();
            }
        }

        private void CloseProgress()
        {
            if (IsBusy) return;
            ShowProgress = false;
        }

        private void AddLog(LogLevel level, string msg)
        {
            Log.Insert(0, new LogEntry(level, msg));
        }

        private static void PumpUi()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
        }

        // =========================================================== export

        private void Export()
        {
            if (IsBusy) return;
            Settings.Save();

            bool anySheetFormat = Settings.ExportPdf || Settings.ExportDwg || Settings.ExportDgn || Settings.ExportDwf;
            bool anyModelFormat = Settings.ExportNwc || Settings.ExportIfc;

            if (!anySheetFormat && !anyModelFormat) { Info("Turn on at least one format (Sheet formats or 3D models)."); PageIndex = PageFormats; return; }
            if (string.IsNullOrWhiteSpace(Settings.OutputFolder)) { Info("Choose an output folder."); PageIndex = PageOutput; return; }
            if (anySheetFormat && CheckedSheetCount == 0 && !anyModelFormat) { Info("Check at least one sheet."); PageIndex = PageSheets; return; }
            if (anyModelFormat && Settings.ModelUseViews && CheckedViewCount == 0 && !anySheetFormat) { Info("Check at least one 3D view, or choose 'Entire model'."); PageIndex = PageModels; return; }

            if (PendingRevisionChanges > 0)
            {
                var answer = WpfMessageBox.Show(Owner,
                    "You have " + PendingRevisionChanges + " revision change(s) that are not applied yet.\n\n" +
                    "Yes - apply them to the model, then export\nNo - export without them\nCancel - go back",
                    "SofTer-Pro", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return;
                if (answer == MessageBoxResult.Yes)
                {
                    ApplyRevisionChanges();
                    if (PendingRevisionChanges > 0) return;
                }
            }

            RefreshOutputNames();

            var checkedSheets = Sheets.Where(s => s.IsChecked).ToList();
            var sheetNames = NamingService.MakeUnique(checkedSheets.Select(s => s.OutputName));
            var sheetTargets = anySheetFormat
                ? checkedSheets.Select((s, i) => new ExportTarget(Doc.GetElement(s.Id), sheetNames[i])).ToList()
                : new List<ExportTarget>();

            var modelTargets = new List<ExportTarget>();
            if (anyModelFormat)
            {
                if (Settings.ModelUseViews)
                {
                    var checkedViews = Views.Where(v => v.IsChecked).ToList();
                    var viewNames = NamingService.MakeUnique(checkedViews.Select(v => v.OutputName));
                    modelTargets = checkedViews.Select((v, i) => new ExportTarget(Doc.GetElement(v.Id), viewNames[i])).ToList();
                }
                else
                {
                    modelTargets.Add(new ExportTarget(Doc.ProjectInformation,
                        _naming.Resolve(Settings.ModelTemplate.Replace("{View Name}", "").Trim(' ', '-', '_'),
                                        Doc.ProjectInformation, Settings.ReplaceSpaces, Settings.UpperCase, _naming.DocTitle)));
                }
            }

            BuildQueue(sheetTargets, modelTargets, CombinedPreview);
            int steps = Queue.Count;
            if (steps == 0) { Info("Nothing to export - check sheets and/or 3D views."); return; }

            _cancelRequested = false;
            ProgressMax = steps;
            ProgressValue = 0;
            ProgressText = "Preparing...";
            ProgressTitle = "EXPORTING";
            IsBusy = true;
            ShowProgress = true;
            PageIndex = PageOutput;
            _exportWatch.Restart();
            UpdateTime();
            PumpUi();

            var watch = Stopwatch.StartNew();
            AddLog(LogLevel.Info, "Export started: " + steps + " file(s) to " + Settings.OutputFolder);

            ExportResult result = null;
            try
            {
                var service = new ExportService(Doc, Settings,
                    (lvl, msg) => { AddLog(lvl, msg); PumpUi(); },
                    new QueueProgress(this),
                    () => { PumpUi(); return _cancelRequested; },
                    PumpUi);

                result = service.Run(sheetTargets, modelTargets, CombinedPreview);
            }
            catch (Exception ex)
            {
                AddLog(LogLevel.Error, "Export stopped: " + ex.Message);
            }
            finally
            {
                // Anything still open was interrupted (cancel, timeout or an error that stopped a whole format).
                foreach (ExportJob job in Queue)
                {
                    if (job.State == JobState.Running) { job.State = JobState.Failed; job.Note = job.Note ?? "Stopped"; FailedCount++; }
                    else if (job.State == JobState.Waiting)
                    {
                        job.State = _cancelRequested ? JobState.Cancelled : JobState.Skipped;
                        job.Note = _cancelRequested ? "Cancelled" : "Not exported - see the log";
                        SkippedCount++;
                    }
                }
                ProgressValue = ProgressMax;
                _exportWatch.Stop();
                IsBusy = false;
                CurrentJob = null;
                ProgressTitle = _cancelRequested ? "CANCELLED" : FailedCount > 0 ? "DONE WITH ERRORS" : "DONE";
                ProgressText = DoneCount + " exported" + (FailedCount > 0 ? ", " + FailedCount + " failed" : "") +
                               (SkippedCount > 0 ? ", " + SkippedCount + " not exported" : "");
                UpdateTime();
                CommandManager.InvalidateRequerySuggested();
            }

            if (result == null) return;
            watch.Stop();
            string summary = (result.Cancelled ? "Export cancelled. " : "Export finished. ") +
                             result.Succeeded + " ok, " + result.Failed + " failed, " + result.Skipped + " skipped in " +
                             watch.Elapsed.ToString(@"m\:ss") + ".";
            AddLog(result.Failed > 0 ? LogLevel.Warning : LogLevel.Success, summary);

            if (Settings.OpenFolderWhenDone && result.Succeeded > 0) OpenFolder(result.RootFolder);
        }

        // =========================================================== reload

        private void ReloadFromModel()
        {
            var keep = new HashSet<int>(Sheets.Where(s => s.IsChecked).Select(s => s.Id.IntId()));
            int selectedSheet = SelectedRevisionSheet?.Id.IntId() ?? -1;
            LoadModelData(keep);
            SelectedRevisionSheet = Sheets.FirstOrDefault(s => s.Id.IntId() == selectedSheet && s.IsChecked)
                                    ?? Sheets.FirstOrDefault(s => s.IsChecked);
            RefreshOutputNames();
            RefreshCounts();
            OnRevisionDataChanged();
        }

        /// <summary>
        /// Project-wide revision number. With per-sheet numbering Revit throws here,
        /// because the number only exists on each sheet (see SheetRevisionLink.NumberOnSheet).
        /// </summary>
        private static string SafeRevisionNumber(Revision r)
        {
            try { return r.RevisionNumber; }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return null; }
        }

        private void LoadModelData(HashSet<int> keepChecked)
        {
            _naming.ClearCache();
            _bulk = true;

            // --- revisions
            Revisions.Clear();
            foreach (Revision r in RevitData.GetRevisions(Doc))
            {
                var item = new RevisionItem(r.Id)
                {
                    Sequence = r.SequenceNumber,
                    Number = SafeRevisionNumber(r),
                    Description = r.Description,
                    Date = r.RevisionDate,
                    IssuedTo = r.IssuedTo,
                    IssuedBy = r.IssuedBy,
                    Issued = r.Issued,
                    Visibility = RevisionItem.FromRevit(r.Visibility)
                };
                item.AcceptChanges();
                item.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(RevisionItem.IsDirty)) OnRevisionDataChanged(false); };
                Revisions.Add(item);
            }

            // --- sheets
            foreach (var s in Sheets) s.PropertyChanged -= OnSheetPropertyChanged;
            Sheets.Clear();

            var sizes = RevitData.GetTitleBlockSizes(Doc);
            foreach (ViewSheet vs in RevitData.GetSheets(Doc))
            {
                Tuple<double, double> size;
                if (!sizes.TryGetValue(vs.Id.IntId(), out size))
                {
                    double ow, oh;
                    RevitData.OutlineSizeMm(vs, out ow, out oh);
                    if (ow > 0 && oh > 0) size = Tuple.Create(ow, oh);
                }
                var item = new SheetItem(vs.Id)
                {
                    Number = vs.SheetNumber,
                    Name = vs.Name,
                    CurrentRevision = vs.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION)?.AsString(),
                    CurrentRevisionDate = vs.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION_DATE)?.AsString(),
                    WidthMm = size?.Item1 ?? 0,
                    HeightMm = size?.Item2 ?? 0,
                    SizeLabel = size == null ? "-" : RevitData.SizeLabel(size.Item1, size.Item2),
                    IsChecked = keepChecked != null && keepChecked.Contains(vs.Id.IntId())
                };
                foreach (ElementId id in vs.GetAllRevisionIds()) item.RevisionIds.Add(id.IntId());
                foreach (ElementId id in vs.GetAdditionalRevisionIds()) item.AdditionalRevisionIds.Add(id.IntId());
                item.PropertyChanged += OnSheetPropertyChanged;
                Sheets.Add(item);
            }

            foreach (var r in Revisions)
                r.TotalSheetCount = Sheets.Count(s => s.RevisionIds.Contains(r.IdValue));

            // --- sheet sets
            _sheetSets = RevitData.GetSheetSets(Doc);
            SheetSets = new List<string> { AllSheetsSet };
            SheetSets.AddRange(_sheetSets.Keys.OrderBy(k => k, NaturalComparer.Instance));
            if (!SheetSets.Contains(_selectedSheetSet)) _selectedSheetSet = AllSheetsSet;
            OnPropertyChanged(nameof(SheetSets));
            OnPropertyChanged(nameof(SelectedSheetSet));

            _bulk = false;
            SheetsView.Refresh();
            RefreshCheckedSheetsView();
            RefreshRevisionCounts();
        }

        // =========================================================== dialogs

        private void Info(string msg) =>
            WpfMessageBox.Show(Owner, msg, "SofTer-Pro", MessageBoxButton.OK, MessageBoxImage.Information);

        private void Error(string msg) =>
            WpfMessageBox.Show(Owner, msg, "SofTer-Pro", MessageBoxButton.OK, MessageBoxImage.Error);

        public void SaveSettings() => Settings.Save();

        // =========================================================== commands

        public ICommand CheckAllCommand { get; private set; }
        public ICommand UncheckAllCommand { get; private set; }
        public ICommand InvertCommand { get; private set; }
        public ICommand CheckAllViewsCommand { get; private set; }
        public ICommand UncheckAllViewsCommand { get; private set; }
        public ICommand ApplyRevisionsCommand { get; private set; }
        public ICommand RevertRevisionsCommand { get; private set; }
        public ICommand NewRevisionCommand { get; private set; }
        public ICommand BulkAddCommand { get; private set; }
        public ICommand BulkRemoveCommand { get; private set; }
        public ICommand BrowseFolderCommand { get; private set; }
        public ICommand OpenFolderCommand { get; private set; }
        public ICommand ExportCommand { get; private set; }
        public ICommand CancelCommand { get; private set; }
        public ICommand CloseProgressCommand { get; private set; }
        public ICommand ClearLogCommand { get; private set; }
        public ICommand ReloadCommand { get; private set; }
        public ICommand GoToPageCommand { get; private set; }
        public ICommand SaveProfileCommand { get; private set; }
        public ICommand SaveProfileAsCommand { get; private set; }
        public ICommand DeleteProfileCommand { get; private set; }
        public ICommand ImportProfileCommand { get; private set; }
        public ICommand ExportProfileCommand { get; private set; }

        private void CreateCommands()
        {
            CheckAllCommand = new RelayCommand(() => SetChecked(SheetsView.Cast<SheetItem>(), true));
            UncheckAllCommand = new RelayCommand(() => SetChecked(SheetsView.Cast<SheetItem>(), false));
            InvertCommand = new RelayCommand(InvertVisible);
            CheckAllViewsCommand = new RelayCommand(() => SetViewsChecked(true));
            UncheckAllViewsCommand = new RelayCommand(() => SetViewsChecked(false));
            ApplyRevisionsCommand = new RelayCommand(ApplyRevisionChanges, () => PendingRevisionChanges > 0);
            RevertRevisionsCommand = new RelayCommand(RevertRevisionChanges, () => PendingRevisionChanges > 0);
            NewRevisionCommand = new RelayCommand(NewRevision);
            BulkAddCommand = new RelayCommand(() => BulkAssign(true), () => BulkRevision != null && CheckedSheetCount > 0);
            BulkRemoveCommand = new RelayCommand(() => BulkAssign(false), () => BulkRevision != null && CheckedSheetCount > 0);
            BrowseFolderCommand = new RelayCommand(BrowseFolder);
            OpenFolderCommand = new RelayCommand(() => OpenFolder(Settings.OutputFolder));
            ExportCommand = new RelayCommand(Export, () => !IsBusy);
            CancelCommand = new RelayCommand(() => { _cancelRequested = true; ProgressText = "Cancelling after the current file..."; }, () => IsBusy);
            CloseProgressCommand = new RelayCommand(CloseProgress, () => !IsBusy);
            ClearLogCommand = new RelayCommand(() => Log.Clear());
            ReloadCommand = new RelayCommand(() =>
            {
                if (PendingRevisionChanges > 0 &&
                    WpfMessageBox.Show(Owner, "Reloading discards pending revision changes. Continue?", "SofTer-Pro",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                ReloadFromModel();
                AddLog(LogLevel.Info, "Reloaded sheets and revisions from the model.");
            });
            GoToPageCommand = new RelayCommand(p => { int i; if (int.TryParse(p as string, out i)) PageIndex = i; });
            SaveProfileCommand = new RelayCommand(SaveProfile);
            SaveProfileAsCommand = new RelayCommand(SaveProfileAs);
            DeleteProfileCommand = new RelayCommand(DeleteProfile, () => !string.IsNullOrEmpty(SelectedProfile));
            ImportProfileCommand = new RelayCommand(ImportProfile);
            ExportProfileCommand = new RelayCommand(ExportProfile);
        }
    }
}
