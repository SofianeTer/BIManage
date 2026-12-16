using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;

namespace SofTerPro.Services
{
    public enum PdfOutputMode
    {
        /// <summary>Revit writes the driver output straight to the target file (Microsoft Print to PDF).</summary>
        PrintToFile,
        /// <summary>The driver auto-saves into a folder; SofTer-Pro picks the file up and renames it (PDF24 auto-save printers).</summary>
        WatchFolder,
        /// <summary>The driver shows its own Save dialog for every file (Foxit, Adobe, standard PDF24 ...).</summary>
        Prompting
    }

    public class PdfDriverInfo
    {
        public string Printer;
        public PdfOutputMode Mode;
        public List<string> WatchDirs = new List<string>();
        public string Hint;
        public bool IsSilent => Mode != PdfOutputMode.Prompting;
    }

    /// <summary>Works out how a PDF printer behaves, so SofTer-Pro can export without Save dialogs.</summary>
    public static class PdfDrivers
    {
        private static Dictionary<string, Tuple<string, string>> _printers; // name -> (driver, port)

        public static void Reset() => _printers = null;

        public static PdfDriverInfo Detect(string printer)
        {
            var info = new PdfDriverInfo { Printer = printer, Mode = PdfOutputMode.Prompting };
            if (string.IsNullOrEmpty(printer))
            {
                info.Hint = "Choose a PDF printer.";
                return info;
            }

            Tuple<string, string> p;
            Printers().TryGetValue(printer, out p);
            string driver = p?.Item1 ?? "";
            string port = p?.Item2 ?? "";

            if (printer.IndexOf("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                driver.IndexOf("Microsoft Print To PDF", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.Mode = PdfOutputMode.PrintToFile;
                info.Hint = "Saves silently. Microsoft Print to PDF only offers paper sizes up to A3.";
                return info;
            }

            if (driver.IndexOf("PDF24", StringComparison.OrdinalIgnoreCase) >= 0 && port.Length > 0)
            {
                string handler;
                bool chooser;
                List<string> dirs = Pdf24AutoSaveDirs(port, out handler, out chooser);
                if (string.Equals(handler, "autoSave", StringComparison.OrdinalIgnoreCase) && !chooser && dirs.Count > 0)
                {
                    info.Mode = PdfOutputMode.WatchFolder;
                    info.WatchDirs = dirs;
                    info.Hint = "Saves silently. PDF24 auto-saves each sheet and SofTer-Pro moves it into your output folder with the right name.";
                    return info;
                }
                info.Hint = "This PDF24 printer opens the PDF24 assistant for every file. Pick a PDF24 printer set to auto-save, or Microsoft Print to PDF.";
                return info;
            }

            info.Hint = "This driver asks where to save every file. Pick a printer marked 'saves silently' for one-click export.";
            return info;
        }

        /// <summary>Best printer for silent export: PDF24 auto-save, then Microsoft Print to PDF, then any PDF printer.</summary>
        public static string BestPrinter(IList<string> printers)
        {
            return printers.FirstOrDefault(p => Detect(p).Mode == PdfOutputMode.WatchFolder)
                   ?? printers.FirstOrDefault(p => Detect(p).Mode == PdfOutputMode.PrintToFile)
                   ?? printers.FirstOrDefault(p => p.IndexOf("pdf", StringComparison.OrdinalIgnoreCase) >= 0)
                   ?? printers.FirstOrDefault();
        }

        private static Dictionary<string, Tuple<string, string>> Printers()
        {
            if (_printers != null) return _printers;
            _printers = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, DriverName, PortName FROM Win32_Printer"))
                {
                    foreach (ManagementBaseObject o in searcher.Get())
                    {
                        string name = o["Name"] as string;
                        if (name == null) continue;
                        _printers[name] = Tuple.Create(o["DriverName"] as string ?? "", o["PortName"] as string ?? "");
                    }
                }
            }
            catch
            {
                // WMI unavailable: every printer is treated as prompting
            }
            return _printers;
        }

        /// <summary>Reads PDF24 service settings (HKCU and HKLM) for the service bound to this port.</summary>
        private static List<string> Pdf24AutoSaveDirs(string port, out string handler, out bool chooser)
        {
            handler = null;
            chooser = false;
            var dirs = new List<string>();

            var roots = new[]
            {
                Tuple.Create(Registry.LocalMachine, @"SOFTWARE\PDF24\Services"),
                Tuple.Create(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\PDF24\Services"),
                Tuple.Create(Registry.CurrentUser, @"Software\PDF24\Services"),
            };

            foreach (var root in roots)
            {
                try
                {
                    using (RegistryKey services = root.Item1.OpenSubKey(root.Item2))
                    {
                        if (services == null) continue;
                        foreach (string name in services.GetSubKeyNames())
                        {
                            using (RegistryKey svc = services.OpenSubKey(name))
                            {
                                if (svc == null) continue;
                                if (!string.Equals(svc.GetValue("Port") as string, port, StringComparison.OrdinalIgnoreCase)) continue;

                                // The machine-wide handler is what PDF24 actually uses; per-user only fills gaps.
                                string h = svc.GetValue("Handler") as string;
                                if (handler == null && !string.IsNullOrEmpty(h)) handler = h;
                                if (Convert.ToString(svc.GetValue("AutoSaveUseFileChooser")) == "1") chooser = true;

                                string dir = svc.GetValue("AutoSaveDir") as string;
                                if (!string.IsNullOrWhiteSpace(dir))
                                {
                                    dir = Environment.ExpandEnvironmentVariables(dir);
                                    if (!dirs.Contains(dir, StringComparer.OrdinalIgnoreCase)) dirs.Add(dir);
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // registry not readable - ignore this root
                }
            }

            foreach (string d in dirs)
            {
                try { Directory.CreateDirectory(d); }
                catch { /* PDF24 will create it */ }
            }
            return dirs;
        }
    }
}
