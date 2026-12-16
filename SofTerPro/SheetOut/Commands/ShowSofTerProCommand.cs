using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SofTerPro.UI;

namespace SofTerPro.Commands
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class ShowSofTerProCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIApplication uiapp = commandData.Application;
            UIDocument uidoc = uiapp.ActiveUIDocument;

            if (uidoc == null || uidoc.Document == null)
            {
                TaskDialog.Show("SofTer-Pro", "Please open a Revit project first.");
                return Result.Cancelled;
            }
            if (uidoc.Document.IsFamilyDocument)
            {
                TaskDialog.Show("SofTer-Pro", "SofTer-Pro works on project files only, not on families.");
                return Result.Cancelled;
            }

            try
            {
                // The window is modal: every button handler runs inside this command,
                // so the Revit API can be called directly from the UI.
                var vm = new MainViewModel(uidoc);
                var window = new MainWindow(vm);
                new WindowInteropHelper(window).Owner = uiapp.MainWindowHandle;
                window.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("SofTer-Pro", "Unexpected error:\n\n" + ex);
                return Result.Failed;
            }
        }
    }
}
