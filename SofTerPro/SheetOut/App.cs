using System;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.UI;
using SofTerPro.Commands;
using SofTerPro.UI;

namespace SofTerPro
{
    /// <summary>Registers the "KCD" ribbon tab and the SofTer-Pro button.</summary>
    public class App : IExternalApplication
    {
        public const string TabName = "KCD";
        public const string PanelName = "Export";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                try { application.CreateRibbonTab(TabName); }
                catch { /* tab already created by another KCD tool */ }

                RibbonPanel panel = application.GetRibbonPanels(TabName).FirstOrDefault(p => p.Name == PanelName)
                                    ?? application.CreateRibbonPanel(TabName, PanelName);

                var data = new PushButtonData(
                    "KCD_SofTerPro",
                    "SofTer-Pro",
                    Assembly.GetExecutingAssembly().Location,
                    typeof(ShowSofTerProCommand).FullName)
                {
                    ToolTip = "SofTer-Pro - batch export sheets to PDF, DWG, DGN, DWF and 3D views to NWC, IFC.",
                    LongDescription = "Select sheets, build file names from project and sheet parameters, " +
                                      "review and edit revisions, choose the output folder and export everything in one go.",
                    LargeImage = IconFactory.Create(32),
                    Image = IconFactory.Create(16)
                };

                panel.AddItem(data);

#if REVIT2025_OR_GREATER
                // BIManage: cloud ID helper + unattended batch mode (only when started by BIManage).
                var ids = new PushButtonData(
                    "KCD_BIManage_CloudIds",
                    "Copy\ncloud IDs",
                    Assembly.GetExecutingAssembly().Location,
                    typeof(CopyCloudIdsCommand).FullName)
                {
                    ToolTip = "BIManage - copy this cloud model's region, project and model IDs for a scheduled job.",
                    LargeImage = IconFactory.Create(32),
                    Image = IconFactory.Create(16)
                };
                panel.AddItem(ids);

                SofTerPro.Batch.BatchRunner.StartIfRequested(application);
#endif
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("SofTer-Pro", "Failed to create the ribbon button:\n" + ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
    }
}
