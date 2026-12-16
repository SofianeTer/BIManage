using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SofTerPro.Commands
{
    /// <summary>
    /// Copies the open cloud model's region, project GUID and model GUID to the clipboard,
    /// as a ready-to-paste model entry for a BIManage job.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class CopyCloudIdsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument?.Document;
            if (doc == null || !doc.IsModelInCloud)
            {
                TaskDialog.Show("BIManage", "Open an ACC / BIM 360 cloud model first.");
                return Result.Cancelled;
            }

            ModelPath p = doc.GetCloudModelPath();
            string title = doc.Title;
            string json =
                "{\n" +
                "  \"name\": \"" + title.Replace("\"", "'") + "\",\n" +
                "  \"cloud\": {\n" +
                "    \"region\": \"" + p.Region + "\",\n" +
                "    \"projectGuid\": \"" + p.GetProjectGUID() + "\",\n" +
                "    \"modelGuid\": \"" + p.GetModelGUID() + "\"\n" +
                "  },\n" +
                "  \"tasks\": { \"export\": true, \"healthCheck\": true, \"audit\": false }\n" +
                "}";

            try { System.Windows.Clipboard.SetText(json); }
            catch (Exception ex) { message = ex.Message; }

            TaskDialog.Show("BIManage - cloud IDs copied",
                "Copied to the clipboard. Paste it into the job's \"models\" list:\n\n" + json);
            return Result.Succeeded;
        }
    }
}
