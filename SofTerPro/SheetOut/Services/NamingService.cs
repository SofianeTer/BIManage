using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

using SofTerPro.Core;

namespace SofTerPro.Services
{
    /// <summary>
    /// Resolves templates such as "{P:Project Number}-{Sheet Number}-{Current Revision}".
    ///   {Name}     parameter of the sheet / view (falls back to Project Information)
    ///   {P:Name}   parameter of Project Information
    ///   {Date} {Time} {Doc Title} {View Name}
    /// </summary>
    public class NamingService
    {
        private static readonly Regex TokenRx = new Regex(@"\{([^{}]+)\}", RegexOptions.Compiled);
        private static readonly HashSet<char> Invalid = new HashSet<char>(Path.GetInvalidFileNameChars());

        private readonly Document _doc;
        private readonly Dictionary<string, string> _cache = new Dictionary<string, string>();

        public NamingService(Document doc) { _doc = doc; }

        public void ClearCache() => _cache.Clear();

        public string DocTitle
        {
            get
            {
                string t = _doc.Title ?? "";
                if (t.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4);
                return t;
            }
        }

        /// <summary>Template -> safe file name (no extension).</summary>
        public string Resolve(string template, Element element, bool replaceSpaces, bool upperCase, string fallback)
        {
            string raw = ResolveRaw(template, element);
            string name = Sanitize(raw, replaceSpaces, upperCase);
            if (string.IsNullOrWhiteSpace(name)) name = Sanitize(fallback ?? "export", replaceSpaces, upperCase);
            return name;
        }

        /// <summary>Template -> text, without file-name cleanup.</summary>
        public string ResolveRaw(string template, Element element)
        {
            if (string.IsNullOrEmpty(template)) return "";
            return TokenRx.Replace(template, m => TokenValue(m.Groups[1].Value.Trim(), element));
        }

        private string TokenValue(string token, Element e)
        {
            if (token.StartsWith("P:", StringComparison.OrdinalIgnoreCase))
                return ParamValue(_doc.ProjectInformation, token.Substring(2).Trim()) ?? "";

            switch (token.ToLowerInvariant())
            {
                case "date": return DateTime.Now.ToString("yyyyMMdd");
                case "time": return DateTime.Now.ToString("HHmm");
                case "doc title": return DocTitle;
            }

            string v = e != null ? ParamValue(e, token) : null;
            if (v == null && e is View && token.Equals("View Name", StringComparison.OrdinalIgnoreCase))
                v = ((View)e).Name;
            if (v == null && e is ViewSheet)
            {
                var s = (ViewSheet)e;
                if (token.Equals("Sheet Number", StringComparison.OrdinalIgnoreCase)) v = s.SheetNumber;
                else if (token.Equals("Sheet Name", StringComparison.OrdinalIgnoreCase)) v = s.Name;
            }
            if (v == null) v = ParamValue(_doc.ProjectInformation, token);
            return v ?? "";
        }

        /// <summary>Value of a parameter by name, as displayed in Revit. Null if the parameter does not exist.</summary>
        public string ParamValue(Element e, string name)
        {
            if (e == null) return null;
            string key = e.Id.IntId() + "|" + name;
            string cached;
            if (_cache.TryGetValue(key, out cached)) return cached;

            string value = null;
            Parameter p = e.LookupParameter(name);
            if (p != null)
            {
                switch (p.StorageType)
                {
                    case StorageType.String:
                        value = p.AsString() ?? "";
                        break;
                    case StorageType.ElementId:
                        ElementId id = p.AsElementId();
                        Element target = id != null && id != ElementId.InvalidElementId ? _doc.GetElement(id) : null;
                        value = target != null ? target.Name : (p.AsValueString() ?? "");
                        break;
                    default:
                        value = p.AsValueString() ?? "";
                        break;
                }
            }
            _cache[key] = value;
            return value;
        }

        public static string Sanitize(string name, bool replaceSpaces, bool upperCase)
        {
            if (name == null) return "";
            var sb = new StringBuilder(name.Length);
            foreach (char c in name) sb.Append(Invalid.Contains(c) ? '_' : c);

            string s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.');
            if (replaceSpaces) s = s.Replace(' ', '_');
            if (upperCase) s = s.ToUpperInvariant();
            if (s.Length > 180) s = s.Substring(0, 180).Trim();
            return s;
        }

        /// <summary>Appends _2, _3 ... to names that are already used.</summary>
        public static List<string> MakeUnique(IEnumerable<string> names)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (string n in names)
            {
                string candidate = n;
                int i = 2;
                while (!used.Add(candidate)) candidate = n + "_" + i++;
                result.Add(candidate);
            }
            return result;
        }

        public static bool HasDuplicates(IEnumerable<string> names)
        {
            var list = names.ToList();
            return list.Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Count;
        }
    }
}
