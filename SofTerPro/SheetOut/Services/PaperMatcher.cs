using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SofTerPro.Services
{
    /// <summary>
    /// Picks the printer paper that fits a title block. Uses the real paper dimensions reported by
    /// the Windows driver first, then ISO names (A0..A4), then names containing both dimensions.
    /// </summary>
    public class PaperMatcher
    {
        private const double ToleranceMm = 4;
        private readonly List<string> _names;
        private readonly Dictionary<string, Tuple<double, double>> _dims; // name -> (short, long) mm

        public PaperMatcher(string printer, IEnumerable<string> revitPaperNames)
        {
            _names = revitPaperNames.ToList();
            _dims = ReadDriverPaperSizes(printer);
        }

        public static string Key(double wMm, double hMm)
        {
            if (wMm <= 0 || hMm <= 0) return "unknown";
            return Math.Round(Math.Max(wMm, hMm)) + " x " + Math.Round(Math.Min(wMm, hMm));
        }

        /// <summary>Returns the paper name for this sheet size, or null when nothing fits.</summary>
        public string Pick(double wMm, double hMm)
        {
            if (wMm <= 0 || hMm <= 0 || _names.Count == 0) return null;
            double s = Math.Min(wMm, hMm), l = Math.Max(wMm, hMm);

            // 1. exact physical size from the driver
            var bySize = _names
                .Where(n => _dims.ContainsKey(n.Trim()))
                .Select(n => new { n, d = _dims[n.Trim()] })
                .Where(x => Math.Abs(x.d.Item1 - s) <= ToleranceMm && Math.Abs(x.d.Item2 - l) <= ToleranceMm)
                .OrderBy(x => Math.Abs(x.d.Item1 - s) + Math.Abs(x.d.Item2 - l))
                .ThenBy(x => x.n.Length)
                .FirstOrDefault();
            if (bySize != null) return bySize.n;

            // 2. ISO name
            string iso = RevitData.IsoName(wMm, hMm);
            if (iso != null)
            {
                string exact = _names.FirstOrDefault(n => n.Equals(iso, StringComparison.OrdinalIgnoreCase)
                                                       || n.Equals("ISO " + iso, StringComparison.OrdinalIgnoreCase)
                                                       || n.Equals("ISO" + iso, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;
                var rx = new Regex(@"(^|[^A-Za-z0-9])(ISO\s*)?" + iso + @"($|[^0-9])", RegexOptions.IgnoreCase);
                string loose = _names.Where(n => rx.IsMatch(n)).OrderBy(n => n.Length).FirstOrDefault();
                if (loose != null) return loose;
            }

            // 3. a custom paper named after its dimensions, e.g. "1000x700mm"
            string a = Math.Round(l).ToString(), b = Math.Round(s).ToString();
            return _names.FirstOrDefault(n => n.Contains(a) && n.Contains(b));
        }

        /// <summary>Size text for a paper, e.g. "841 x 1189 mm", or null when the driver does not report it.</summary>
        public string Describe(string paper)
        {
            Tuple<double, double> d;
            if (paper == null || !_dims.TryGetValue(paper.Trim(), out d)) return null;
            return Math.Round(d.Item2) + " x " + Math.Round(d.Item1) + " mm";
        }

        private static Dictionary<string, Tuple<double, double>> ReadDriverPaperSizes(string printer)
        {
            var result = new Dictionary<string, Tuple<double, double>>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(printer)) return result;
            try
            {
                var ps = new System.Drawing.Printing.PrinterSettings { PrinterName = printer };
                foreach (System.Drawing.Printing.PaperSize p in ps.PaperSizes)
                {
                    // hundredths of an inch -> mm
                    double w = p.Width * 0.254, h = p.Height * 0.254;
                    string name = (p.PaperName ?? "").Trim();
                    if (name.Length == 0 || result.ContainsKey(name)) continue;
                    result[name] = Tuple.Create(Math.Min(w, h), Math.Max(w, h));
                }
            }
            catch
            {
                // driver not reachable: name matching only
            }
            return result;
        }
    }
}
