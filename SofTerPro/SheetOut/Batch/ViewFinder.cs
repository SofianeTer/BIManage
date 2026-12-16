using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SofTerPro.Batch
{
    /// <summary>Finds the 3D views to export by name, following the job's view rules.</summary>
    public static class ViewFinder
    {
        public static List<View3D> Find(Document doc, IEnumerable<string> names, ViewRules rules)
        {
            var patterns = (names ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
            if (patterns.Count == 0) return new List<View3D>();

            var cmp = rules.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var matches = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .Where(v => !v.IsTemplate)
                .Where(v => patterns.Any(p => IsMatch(v.Name, p, rules.Match, cmp, rules.IgnoreCase)))
                .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (rules.Several == SeveralMatch.FirstOnly && matches.Count > 1)
            {
                // "First" = the view matching the earliest pattern in the list, then by name.
                matches = matches
                    .OrderBy(v => patterns.FindIndex(p => IsMatch(v.Name, p, rules.Match, cmp, rules.IgnoreCase)))
                    .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(1).ToList();
            }
            return matches;
        }

        public static bool IsMatch(string viewName, string pattern, MatchMode mode, StringComparison cmp, bool ignoreCase)
        {
            if (viewName == null) return false;
            switch (mode)
            {
                case MatchMode.Exact:
                    return string.Equals(viewName.Trim(), pattern, cmp);
                case MatchMode.Wildcard:
                    string rx = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
                    return Regex.IsMatch(viewName, rx, ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
                default:
                    return viewName.IndexOf(pattern, cmp) >= 0;
            }
        }
    }
}
