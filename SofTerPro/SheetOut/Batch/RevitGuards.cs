using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace SofTerPro.Batch
{
    /// <summary>
    /// Keeps an unattended run moving: answers Revit pop-ups and clears warnings,
    /// logging each one so the dialogs can be reviewed (and handled better) later.
    /// </summary>
    public sealed class RevitGuards : IDisposable
    {
        private readonly UIControlledApplication _app;
        private readonly BatchLog _log;

        public RevitGuards(UIControlledApplication app, BatchLog log)
        {
            _app = app;
            _log = log;
            _app.DialogBoxShowing += OnDialog;
            _app.ControlledApplication.FailuresProcessing += OnFailures;
        }

        private void OnDialog(object sender, DialogBoxShowingEventArgs e)
        {
            try
            {
                if (e is TaskDialogShowingEventArgs td)
                {
                    _log.Warn("Dialog answered automatically: " + td.DialogId + " - " + Short(td.Message));
                    // Close = the dialog's default "dismiss" path. Revisit per DialogId if one needs another answer.
                    e.OverrideResult((int)TaskDialogResult.Close);
                }
                else if (e is MessageBoxShowingEventArgs mb)
                {
                    _log.Warn("Message box answered with OK: " + Short(mb.Message));
                    e.OverrideResult(1); // IDOK
                }
                else
                {
                    _log.Warn("Dialog answered automatically: " + e.DialogId);
                    e.OverrideResult(1);
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Could not answer dialog " + e.DialogId + ": " + ex.Message);
            }
        }

        private void OnFailures(object sender, FailuresProcessingEventArgs e)
        {
            try
            {
                FailuresAccessor fa = e.GetFailuresAccessor();
                bool hasErrors = false;
                foreach (FailureMessageAccessor f in fa.GetFailureMessages())
                {
                    if (f.GetSeverity() == FailureSeverity.Warning)
                    {
                        fa.DeleteWarning(f);
                    }
                    else
                    {
                        hasErrors = true;
                        _log.Warn("Revit error during '" + fa.GetTransactionName() + "': " + Short(f.GetDescriptionText()));
                        if (f.HasResolutions()) fa.ResolveFailure(f);
                    }
                }
                e.SetProcessingResult(hasErrors ? FailureProcessingResult.ProceedWithCommit : FailureProcessingResult.Continue);
            }
            catch (Exception ex)
            {
                _log.Warn("Failure handling error: " + ex.Message);
            }
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 200 ? s.Substring(0, 200) + "..." : s;
        }

        public void Dispose()
        {
            _app.DialogBoxShowing -= OnDialog;
            _app.ControlledApplication.FailuresProcessing -= OnFailures;
        }
    }
}
