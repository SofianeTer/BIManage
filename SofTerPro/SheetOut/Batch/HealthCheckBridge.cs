using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SofTerPro.Batch
{
    /// <summary>
    /// Runs Sofiane's HealthCheck (pyRevit) on an open document without any UI:
    /// writes a request file, presses the HealthCheck extension's "Batch Run" button
    /// (PostCommand), then waits for the response file the Python script writes.
    /// The Python checks stay the single source of truth; nothing is ported.
    /// </summary>
    public static class HealthCheckBridge
    {
        public static string Folder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIManage", "Batch");
        public static string RequestPath => Path.Combine(Folder, "hc_request.json");
        public static string ResponsePath => Path.Combine(Folder, "hc_response.json");

        public class Response
        {
            public string Id { get; set; }
            public bool Ok { get; set; }
            public string Error { get; set; }
            public string Html { get; set; }
            public string Json { get; set; }
            public double? Score { get; set; }
            public string Grade { get; set; }
            public int Checks { get; set; }
            public int Failed { get; set; }
        }

        /// <summary>Writes the request and posts the button press. Returns the request id.</summary>
        public static string Post(UIApplication uiapp, Document doc, HealthCheckOptions o, string outDir)
        {
            string cmdId = FindRibbonCommandId(o.ButtonText)
                ?? throw new InvalidOperationException(
                    "HealthCheck button '" + o.ButtonText + "' not found on the ribbon. Is the HealthCheck pyRevit extension loaded?");
            RevitCommandId cmd = RevitCommandId.LookupCommandId(cmdId)
                ?? throw new InvalidOperationException("Revit does not know the command id '" + cmdId + "'.");

            Directory.CreateDirectory(Folder);
            if (File.Exists(ResponsePath)) File.Delete(ResponsePath);

            string id = Guid.NewGuid().ToString("N");
            var req = new Dictionary<string, object>
            {
                ["id"] = id,
                ["doc_title"] = doc.Title,
                ["doc_path"] = doc.PathName,
                ["out_dir"] = outDir,
                ["check_ids"] = (o.Checks != null && o.Checks.Count > 0) ? o.Checks : null
            };
            File.WriteAllText(RequestPath, JsonSerializer.Serialize(req));

            if (!uiapp.CanPostCommand(cmd))
                throw new InvalidOperationException("Revit refused to run the HealthCheck button right now.");
            uiapp.PostCommand(cmd);
            return id;
        }

        /// <summary>Null while still running.</summary>
        public static Response TryRead(string id)
        {
            if (!File.Exists(ResponsePath)) return null;
            try
            {
                var r = JsonSerializer.Deserialize<Response>(File.ReadAllText(ResponsePath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return r != null && r.Id == id ? r : null;
            }
            catch (IOException) { return null; }      // still being written
            catch (JsonException) { return null; }
        }

        /// <summary>Finds a ribbon button by its visible text and returns its command id string.</summary>
        public static string FindRibbonCommandId(string buttonText)
        {
            string want = Norm(buttonText);
            var ribbon = Autodesk.Windows.ComponentManager.Ribbon;
            if (ribbon == null) return null;
            foreach (var tab in ribbon.Tabs)
                foreach (var panel in tab.Panels)
                {
                    var hit = Walk(panel.Source?.Items).FirstOrDefault(i => Norm(i.Text) == want);
                    if (hit != null && !string.IsNullOrEmpty(hit.Id)) return hit.Id;
                }
            return null;
        }

        private static IEnumerable<Autodesk.Windows.RibbonItem> Walk(IEnumerable<Autodesk.Windows.RibbonItem> items)
        {
            if (items == null) yield break;
            foreach (var i in items)
            {
                yield return i;
                IEnumerable<Autodesk.Windows.RibbonItem> children = null;
                if (i is Autodesk.Windows.RibbonListButton lb) children = lb.Items;
                else if (i is Autodesk.Windows.RibbonRowPanel rp) children = rp.Items;
                foreach (var c in Walk(children)) yield return c;
            }
        }

        private static string Norm(string s) =>
            Regex.Replace(s ?? "", @"\s+", " ").Trim().ToLowerInvariant();
    }
}
