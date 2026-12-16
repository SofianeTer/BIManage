using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Autodesk.Revit.DB;
using SofTerPro.Core;

namespace SofTerPro.Models
{
    public class SheetItem : ObservableObject
    {
        public SheetItem(ElementId id) { Id = id; }

        public ElementId Id { get; }
        public string Number { get; set; }
        public string Name { get; set; }
        public string CurrentRevision { get; set; }
        public string CurrentRevisionDate { get; set; }
        public string SizeLabel { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public string Display => Number + " - " + Name;

        /// <summary>All revisions shown on the sheet (clouds + manually added).</summary>
        public HashSet<int> RevisionIds { get; } = new HashSet<int>();
        /// <summary>Revisions added manually via "Revisions on Sheet".</summary>
        public HashSet<int> AdditionalRevisionIds { get; } = new HashSet<int>();

        /// <summary>Built on demand when the sheet is edited on the Revisions page.</summary>
        public ObservableCollection<SheetRevisionLink> Links { get; set; }

        public bool HasRevision(int revisionId)
        {
            if (Links != null)
            {
                var l = Links.FirstOrDefault(x => x.Revision.IdValue == revisionId);
                if (l != null) return l.IsOnSheet;
            }
            return RevisionIds.Contains(revisionId);
        }

        public bool HasLinkChanges => Links != null && Links.Any(l => l.IsDirty);

        private bool _isChecked;
        public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }

        private string _outputName;
        public string OutputName { get => _outputName; set => Set(ref _outputName, value); }
    }

    public class SheetRevisionLink : ObservableObject
    {
        public SheetRevisionLink(SheetItem sheet, RevisionItem revision, bool onSheet, bool lockedByCloud)
        {
            Sheet = sheet;
            Revision = revision;
            _isOnSheet = onSheet;
            OriginalOnSheet = onSheet;
            IsLockedByCloud = lockedByCloud;
        }

        public SheetItem Sheet { get; }
        public RevisionItem Revision { get; }
        public bool OriginalOnSheet { get; }
        public bool IsLockedByCloud { get; }
        public bool CanEdit => !IsLockedByCloud;

        /// <summary>Revision number as printed on this sheet (needed for per-sheet numbering).</summary>
        public string NumberOnSheet { get; set; }

        public string Display => string.IsNullOrEmpty(NumberOnSheet)
            ? Revision.Display
            : "Rev " + NumberOnSheet + "  -  " + Revision.Description;
        public string LockHint => IsLockedByCloud ? "Shown by a revision cloud on this sheet - remove the cloud to remove it." : null;

        private bool _isOnSheet;
        public bool IsOnSheet
        {
            get => _isOnSheet;
            set { if (Set(ref _isOnSheet, value)) OnPropertyChanged(nameof(IsDirty)); }
        }

        public bool IsDirty => _isOnSheet != OriginalOnSheet;
    }

    public class RevisionItem : ObservableObject
    {
        public const string VisCloudAndTag = "Cloud and Tag";
        public const string VisTagOnly = "Tag only";
        public const string VisNone = "None";

        public RevisionItem(ElementId id) { Id = id; }

        public ElementId Id { get; }
        public int IdValue => Id.IntId();
        public int Sequence { get; set; }
        public string Number { get; set; }
        public string Display => string.IsNullOrEmpty(Number)
            ? "Seq. " + Sequence + "  " + Description
            : "Rev " + Number + "  -  " + Description;

        private string _description, _date, _issuedTo, _issuedBy, _visibility;
        private bool _issued;
        private string _oDescription, _oDate, _oIssuedTo, _oIssuedBy, _oVisibility;
        private bool _oIssued;

        public string Description { get => _description; set { if (Set(ref _description, value)) Changed(); } }
        public string Date { get => _date; set { if (Set(ref _date, value)) Changed(); } }
        public string IssuedTo { get => _issuedTo; set { if (Set(ref _issuedTo, value)) Changed(); } }
        public string IssuedBy { get => _issuedBy; set { if (Set(ref _issuedBy, value)) Changed(); } }
        public bool Issued { get => _issued; set { if (Set(ref _issued, value)) Changed(); } }
        public string Visibility { get => _visibility; set { if (Set(ref _visibility, value)) Changed(); } }

        public bool OriginalIssued => _oIssued;

        public bool IsDirty =>
            _description != _oDescription || _date != _oDate || _issuedTo != _oIssuedTo ||
            _issuedBy != _oIssuedBy || _issued != _oIssued || _visibility != _oVisibility;

        private int _checkedSheetCount;
        public int CheckedSheetCount { get => _checkedSheetCount; set => Set(ref _checkedSheetCount, value); }

        public int TotalSheetCount { get; set; }

        private void Changed()
        {
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(Display));
        }

        public void AcceptChanges()
        {
            _oDescription = _description; _oDate = _date; _oIssuedTo = _issuedTo;
            _oIssuedBy = _issuedBy; _oIssued = _issued; _oVisibility = _visibility;
            OnPropertyChanged(nameof(IsDirty));
        }

        public void RejectChanges()
        {
            Description = _oDescription; Date = _oDate; IssuedTo = _oIssuedTo;
            IssuedBy = _oIssuedBy; Issued = _oIssued; Visibility = _oVisibility;
        }

        public static string FromRevit(RevisionVisibility v)
        {
            switch (v)
            {
                case RevisionVisibility.Hidden: return VisNone;
                case RevisionVisibility.TagVisible: return VisTagOnly;
                default: return VisCloudAndTag;
            }
        }

        public static RevisionVisibility ToRevit(string v)
        {
            if (v == VisNone) return RevisionVisibility.Hidden;
            if (v == VisTagOnly) return RevisionVisibility.TagVisible;
            return RevisionVisibility.CloudAndTagVisible;
        }
    }

    public class ViewItem : ObservableObject
    {
        public ViewItem(ElementId id) { Id = id; }
        public ElementId Id { get; }
        public string Name { get; set; }
        public bool IsPerspective { get; set; }
        public string Kind => IsPerspective ? "Camera" : "3D";

        private bool _isChecked;
        public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }

        private string _outputName;
        public string OutputName { get => _outputName; set => Set(ref _outputName, value); }
    }

    /// <summary>One row of "Paper per title-block size" on the Sheet formats page.</summary>
    public class PaperMappingItem : ObservableObject
    {
        private readonly ExportSettings _settings;

        public PaperMappingItem(ExportSettings settings, string size, string label, int count, int checkedCount,
                                string autoPaper, IEnumerable<string> papers)
        {
            _settings = settings;
            Size = size;
            Label = label;
            CountText = checkedCount + " checked / " + count + " sheet" + (count == 1 ? "" : "s");
            AutoChoice = autoPaper == null ? "Automatic (no match - pick one)" : "Automatic (" + autoPaper + ")";
            HasAutoMatch = autoPaper != null;
            Choices = new List<string> { AutoChoice };
            Choices.AddRange(papers);
            _selected = settings.MappedPaper(size) ?? AutoChoice;
            if (!Choices.Contains(_selected)) _selected = AutoChoice;
        }

        public string Size { get; }
        public string Label { get; }
        public string CountText { get; }
        public string AutoChoice { get; }
        public bool HasAutoMatch { get; }
        public List<string> Choices { get; }
        public bool NeedsAttention => _selected == AutoChoice && !HasAutoMatch;

        private string _selected;
        public string Selected
        {
            get => _selected;
            set
            {
                if (!Set(ref _selected, value)) return;
                _settings.PdfPaperMappings.RemoveAll(m => m.Size == Size);
                if (value != null && value != AutoChoice)
                    _settings.PdfPaperMappings.Add(new PaperMapping { Size = Size, Paper = value });
                OnPropertyChanged(nameof(NeedsAttention));
            }
        }
    }

    public class ParameterToken
    {
        public string Group { get; set; }
        public string Name { get; set; }
        public string Token { get; set; }
        public string Sample { get; set; }
    }

    public class NamingPreset
    {
        public string Label { get; set; }
        public string Template { get; set; }
    }

    public enum LogLevel { Info, Success, Warning, Error }

    public class LogEntry
    {
        public LogEntry(LogLevel level, string message)
        {
            Level = level;
            Message = message;
            Time = DateTime.Now;
        }

        public DateTime Time { get; }
        public LogLevel Level { get; }
        public string Message { get; }
        public string TimeText => Time.ToString("HH:mm:ss");

        public string Glyph
        {
            get
            {
                switch (Level)
                {
                    case LogLevel.Success: return ""; // check
                    case LogLevel.Warning: return ""; // warning
                    case LogLevel.Error: return "";   // error badge
                    default: return "";               // info
                }
            }
        }
    }

    /// <summary>An element to export plus its resolved file name (no extension).</summary>
    public class ExportTarget
    {
        public ExportTarget(Element element, string name)
        {
            Element = element;
            Name = name;
        }

        public Element Element { get; }
        public string Name { get; }
    }
}
