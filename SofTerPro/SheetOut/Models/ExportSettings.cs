using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Serialization;
using SofTerPro.Core;

namespace SofTerPro.Models
{
    public class PaperMapping
    {
        public string Size { get; set; }
        public string Paper { get; set; }
    }

    /// <summary>All user options. Saved to %AppData%\KCD\SheetOut\settings.xml.</summary>
    public class ExportSettings : ObservableObject
    {
        public const string PaperAuto = "Auto (match title block)";

        // ---------- Naming ----------
        private string _sheetTemplate = "{Sheet Number} - {Sheet Name}";
        private string _modelTemplate = "{Doc Title} - {View Name}";
        private string _combinedTemplate = "{Doc Title} - Sheets";
        private bool _replaceSpaces;
        private bool _upperCase;

        public string SheetTemplate { get => _sheetTemplate; set => Set(ref _sheetTemplate, value); }
        public string ModelTemplate { get => _modelTemplate; set => Set(ref _modelTemplate, value); }
        public string CombinedTemplate { get => _combinedTemplate; set => Set(ref _combinedTemplate, value); }
        public bool ReplaceSpaces { get => _replaceSpaces; set => Set(ref _replaceSpaces, value); }
        public bool UpperCase { get => _upperCase; set => Set(ref _upperCase, value); }

        // ---------- Formats on/off ----------
        private bool _pdf = true, _dwg = true, _dgn, _dwf, _nwc, _ifc;
        public bool ExportPdf { get => _pdf; set => Set(ref _pdf, value); }
        public bool ExportDwg { get => _dwg; set => Set(ref _dwg, value); }
        public bool ExportDgn { get => _dgn; set => Set(ref _dgn, value); }
        public bool ExportDwf { get => _dwf; set => Set(ref _dwf, value); }
        public bool ExportNwc { get => _nwc; set => Set(ref _nwc, value); }
        public bool ExportIfc { get => _ifc; set => Set(ref _ifc, value); }

        // ---------- PDF ----------
        private string _pdfPrinter;
        private string _pdfPaper = PaperAuto;
        private string _pdfColor = "Color";
        private string _pdfRaster = "High";
        private bool _pdfVector = true;
        private bool _hideRefPlanes = true, _hideScopeBoxes = true, _hideCrop = true, _hideUnrefTags = true;
        private bool _pdfCombine;
        private int _pdfWaitSeconds = 60;

        public string PdfPrinter { get => _pdfPrinter; set => Set(ref _pdfPrinter, value); }
        public string PdfPaper { get => _pdfPaper; set => Set(ref _pdfPaper, value); }

        private bool _pdfNative = true;
        /// <summary>Revit 2022+: use Revit's own PDF export. Each page gets exactly its title block's size; no printer driver.</summary>
        public bool PdfNative
        {
            get => _pdfNative;
            set
            {
                if (!Set(ref _pdfNative, value)) return;
                OnPropertyChanged(nameof(PdfUsesPrinter));
                OnPropertyChanged(nameof(PdfLayoutEditable));
            }
        }
        /// <summary>Zoom / placement / appearance can be edited: always with Revit export, or with the printer when no project print setup is chosen.</summary>
        [XmlIgnore] public bool PdfLayoutEditable => !PdfUsesPrinter || PdfUseSheetOutLayout;
        /// <summary>True when the printer driver path is in use (always on Revit 2021).</summary>
        [XmlIgnore] public bool PdfUsesPrinter => !PdfNativeAvailable || !_pdfNative;
        [XmlIgnore] public bool PdfNativeAvailable
        {
            get
            {
#if REVIT2022_OR_GREATER
                return true;
#else
                return false;
#endif
            }
        }
        // layout
        public const string UseSheetOutSetup = "<SofTer-Pro options below>";
        public const string ZoomFit = "Fit to page", Zoom100 = "100% (actual size)", ZoomCustom = "Custom %";
        public const string PlaceCenter = "Center", PlaceCorner = "Offset from corner";
        public const string MarginNone = "No margin", MarginPrinter = "Printer limit", MarginUser = "User defined";
        public const string OrientAuto = "Auto (from sheet)", OrientLandscape = "Landscape", OrientPortrait = "Portrait";

        private string _pdfPrintSetup = UseSheetOutSetup;
        private string _pdfZoomMode = Zoom100, _pdfPlacement = PlaceCenter, _pdfMarginType = MarginNone, _pdfOrientation = OrientAuto;
        private int _pdfZoomPercent = 100;
        private double _pdfMarginX, _pdfMarginY;
        private bool _pdfHalftoneThin, _pdfMaskCoincident = true, _pdfLinksBlue;

        /// <summary>A print setup saved in the project, or UseSheetOutSetup to use the options in SheetOut.</summary>
        public string PdfPrintSetup
        {
            get => _pdfPrintSetup;
            set
            {
                if (!Set(ref _pdfPrintSetup, value)) return;
                OnPropertyChanged(nameof(PdfUseSheetOutLayout));
                OnPropertyChanged(nameof(PdfLayoutEditable));
            }
        }
        [XmlIgnore]
        public bool PdfUseSheetOutLayout => string.IsNullOrEmpty(_pdfPrintSetup) || _pdfPrintSetup == UseSheetOutSetup;

        public string PdfZoomMode
        {
            get => _pdfZoomMode;
            set { if (Set(ref _pdfZoomMode, value)) OnPropertyChanged(nameof(PdfZoomIsCustom)); }
        }
        [XmlIgnore] public bool PdfZoomIsCustom => _pdfZoomMode == ZoomCustom;
        public int PdfZoomPercent { get => _pdfZoomPercent; set => Set(ref _pdfZoomPercent, Math.Max(2, Math.Min(1000, value))); }

        public string PdfPlacement
        {
            get => _pdfPlacement;
            set { if (Set(ref _pdfPlacement, value)) OnPropertyChanged(nameof(PdfPlacementIsCorner)); }
        }
        [XmlIgnore] public bool PdfPlacementIsCorner => _pdfPlacement == PlaceCorner;

        public string PdfMarginType
        {
            get => _pdfMarginType;
            set { if (Set(ref _pdfMarginType, value)) OnPropertyChanged(nameof(PdfMarginIsUser)); }
        }
        [XmlIgnore] public bool PdfMarginIsUser => _pdfMarginType == MarginUser;
        /// <summary>Offset from the paper corner in mm (user defined margin).</summary>
        public double PdfMarginXmm { get => _pdfMarginX; set => Set(ref _pdfMarginX, Math.Max(0, value)); }
        public double PdfMarginYmm { get => _pdfMarginY; set => Set(ref _pdfMarginY, Math.Max(0, value)); }

        public string PdfOrientation { get => _pdfOrientation; set => Set(ref _pdfOrientation, value); }
        public bool PdfHalftoneThinLines { get => _pdfHalftoneThin; set => Set(ref _pdfHalftoneThin, value); }
        public bool PdfMaskCoincidentLines { get => _pdfMaskCoincident; set => Set(ref _pdfMaskCoincident, value); }
        public bool PdfLinksInBlue { get => _pdfLinksBlue; set => Set(ref _pdfLinksBlue, value); }

        /// <summary>Title-block size ("1189 x 841") -> paper name chosen by the user. Empty paper = automatic.</summary>
        public List<PaperMapping> PdfPaperMappings { get; set; } = new List<PaperMapping>();

        public string MappedPaper(string sizeKey)
        {
            var m = PdfPaperMappings?.FirstOrDefault(x => x.Size == sizeKey);
            return m == null || string.IsNullOrEmpty(m.Paper) ? null : m.Paper;
        }
        public string PdfColor { get => _pdfColor; set => Set(ref _pdfColor, value); }
        public string PdfRaster { get => _pdfRaster; set => Set(ref _pdfRaster, value); }
        public bool PdfVectorProcessing { get => _pdfVector; set => Set(ref _pdfVector, value); }
        public bool PdfHideRefPlanes { get => _hideRefPlanes; set => Set(ref _hideRefPlanes, value); }
        public bool PdfHideScopeBoxes { get => _hideScopeBoxes; set => Set(ref _hideScopeBoxes, value); }
        public bool PdfHideCropBoundaries { get => _hideCrop; set => Set(ref _hideCrop, value); }
        public bool PdfHideUnreferencedTags { get => _hideUnrefTags; set => Set(ref _hideUnrefTags, value); }
        public bool PdfCombine { get => _pdfCombine; set => Set(ref _pdfCombine, value); }
        /// <summary>How long to wait for the PDF driver to write each file before moving on.</summary>
        public int PdfWaitSeconds { get => _pdfWaitSeconds; set => Set(ref _pdfWaitSeconds, Math.Max(0, Math.Min(120, value))); }

        // ---------- DWG / DGN / DWF ----------
        private string _dwgSetup, _dgnSetup;
        private string _dwfQuality = "High";
        private bool _dwfObjectData = true;

        public string DwgSetup { get => _dwgSetup; set => Set(ref _dwgSetup, value); }
        public string DgnSetup { get => _dgnSetup; set => Set(ref _dgnSetup, value); }
        public string DwfImageQuality { get => _dwfQuality; set => Set(ref _dwfQuality, value); }
        public bool DwfExportObjectData { get => _dwfObjectData; set => Set(ref _dwfObjectData, value); }

        // ---------- 3D models ----------
        private bool _modelUseViews = true;
        public bool ModelUseViews
        {
            get => _modelUseViews;
            set { if (Set(ref _modelUseViews, value)) OnPropertyChanged(nameof(ModelWholeModel)); }
        }
        [XmlIgnore]
        public bool ModelWholeModel { get => !_modelUseViews; set => ModelUseViews = !value; }

        private bool _nwcShared = true, _nwcLinks, _nwcRooms, _nwcProps = true, _nwcLevels = true, _nwcParts, _nwcIds = true, _nwcUrls = true;
        public bool NwcSharedCoordinates
        {
            get => _nwcShared;
            set { if (Set(ref _nwcShared, value)) OnPropertyChanged(nameof(NwcInternalCoordinates)); }
        }
        [XmlIgnore]
        public bool NwcInternalCoordinates { get => !_nwcShared; set => NwcSharedCoordinates = !value; }
        public bool NwcExportLinks { get => _nwcLinks; set => Set(ref _nwcLinks, value); }
        public bool NwcRoomGeometry { get => _nwcRooms; set => Set(ref _nwcRooms, value); }
        public bool NwcConvertProperties { get => _nwcProps; set => Set(ref _nwcProps, value); }
        public bool NwcDivideIntoLevels { get => _nwcLevels; set => Set(ref _nwcLevels, value); }
        public bool NwcExportParts { get => _nwcParts; set => Set(ref _nwcParts, value); }
        public bool NwcElementIds { get => _nwcIds; set => Set(ref _nwcIds, value); }
        public bool NwcUrls { get => _nwcUrls; set => Set(ref _nwcUrls, value); }

        private string _ifcVersion = "IFC2x3CV2";
        private bool _ifcBaseQ, _ifcSplit, _ifcVisible = true, _ifcLinked, _ifcRevitPsets = true, _ifcCommonPsets = true;
        private int _ifcSpaceBoundaries;
        public string IfcVersion { get => _ifcVersion; set => Set(ref _ifcVersion, value); }
        public bool IfcBaseQuantities { get => _ifcBaseQ; set => Set(ref _ifcBaseQ, value); }
        public bool IfcSplitWallsAndColumns { get => _ifcSplit; set => Set(ref _ifcSplit, value); }
        public bool IfcVisibleElementsOnly { get => _ifcVisible; set => Set(ref _ifcVisible, value); }
        public bool IfcExportLinkedFiles { get => _ifcLinked; set => Set(ref _ifcLinked, value); }
        public bool IfcRevitPropertySets { get => _ifcRevitPsets; set => Set(ref _ifcRevitPsets, value); }
        public bool IfcCommonPropertySets { get => _ifcCommonPsets; set => Set(ref _ifcCommonPsets, value); }
        public int IfcSpaceBoundaries { get => _ifcSpaceBoundaries; set => Set(ref _ifcSpaceBoundaries, value); }

        // ---------- Output ----------
        private string _outputFolder;
        private bool _subfolderPerFormat = true, _dateSubfolder, _overwrite = true, _openFolder = true;
        public string OutputFolder { get => _outputFolder; set => Set(ref _outputFolder, value); }
        public bool SubfolderPerFormat { get => _subfolderPerFormat; set => Set(ref _subfolderPerFormat, value); }
        public bool DateSubfolder { get => _dateSubfolder; set => Set(ref _dateSubfolder, value); }
        public bool OverwriteExisting { get => _overwrite; set => Set(ref _overwrite, value); }
        public bool OpenFolderWhenDone { get => _openFolder; set => Set(ref _openFolder, value); }

        /// <summary>Name of the profile loaded last (kept in settings.xml, never copied between profiles).</summary>
        private string _lastProfile;
        public string LastProfile { get => _lastProfile; set => Set(ref _lastProfile, value); }

        // ---------- Persistence ----------
        public static string AppFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KCD", "SofTer-Pro");

        private static string SettingsPath => Path.Combine(AppFolder, "settings.xml");

        public static ExportSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var s = LoadFrom(SettingsPath);
                    if (s.PdfWaitSeconds == 8) s.PdfWaitSeconds = 60; // old default was too short for PDF24
                    return s;
                }
            }
            catch
            {
                // corrupt or older file: fall back to defaults
            }
            return new ExportSettings();
        }

        public void Save()
        {
            try { SaveTo(SettingsPath); }
            catch
            {
                // settings are a convenience; never block the user because of them
            }
        }

        public static ExportSettings LoadFrom(string path)
        {
            using (var fs = File.OpenRead(path))
                return (ExportSettings)new XmlSerializer(typeof(ExportSettings)).Deserialize(fs);
        }

        public void SaveTo(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var fs = File.Create(temp))
                new XmlSerializer(typeof(ExportSettings)).Serialize(fs, this);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        /// <summary>Copies every saved option from another settings object (used to apply a profile).</summary>
        public void CopyFrom(ExportSettings other)
        {
            foreach (PropertyInfo p in typeof(ExportSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || !p.CanWrite || p.Name == nameof(LastProfile)) continue;
                if (p.GetCustomAttribute<XmlIgnoreAttribute>() != null) continue;
                if (p.Name == nameof(PdfPaperMappings))
                {
                    PdfPaperMappings = (other.PdfPaperMappings ?? new List<PaperMapping>())
                        .Select(m => new PaperMapping { Size = m.Size, Paper = m.Paper }).ToList();
                    continue;
                }
                p.SetValue(this, p.GetValue(other));
            }
        }
    }
}
