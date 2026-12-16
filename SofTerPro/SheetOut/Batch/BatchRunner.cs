using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SofTerPro.Models;
using SofTerPro.Services;

namespace SofTerPro.Batch
{
    /// <summary>
    /// BIManage worker. When Revit is started with the BIMANAGE_JOB environment variable,
    /// this runs the job unattended: for each model open (with Audit if ticked), export the
    /// views picked by name through a SofTer-Pro profile, run HealthCheck, close. Then exit Revit.
    ///
    /// It runs as a small state machine on Revit's Idling event, one step per tick, because
    /// HealthCheck is a pyRevit button that can only run after control returns to Revit.
    /// </summary>
    public sealed class BatchRunner
    {
        public const string EnvVar = "BIMANAGE_JOB";

        private enum Step { Start, Open, Export, PostHealthCheck, WaitHealthCheck, Close, Finish, Done }

        private readonly UIControlledApplication _app;
        private readonly string _jobPath;
        private BatchJob _job;
        private BatchLog _log;
        private RevitGuards _guards;
        private RunSummary _summary;

        private Step _step = Step.Start;
        private int _index = -1;
        private Document _doc;
        private ModelSummary _ms;
        private string _hcId;
        private DateTime _hcDeadline;

        private BatchRunner(UIControlledApplication app, string jobPath)
        {
            _app = app;
            _jobPath = jobPath;
        }

        /// <summary>Called from App.OnStartup. Does nothing unless Revit was started by BIManage.</summary>
        public static void StartIfRequested(UIControlledApplication app)
        {
            string path = Environment.GetEnvironmentVariable(EnvVar);
            if (string.IsNullOrWhiteSpace(path)) return;
            var runner = new BatchRunner(app, path.Trim('"'));
            app.Idling += runner.OnIdling;
        }

        private BatchModel Model => _job.Models[_index];

        private void OnIdling(object sender, IdlingEventArgs e)
        {
            var uiapp = sender as UIApplication;
            if (uiapp == null) return;
            e.SetRaiseWithoutDelay();   // keep ticking while the job runs

            try
            {
                Tick(uiapp);
            }
            catch (Exception ex)
            {
                if (_log == null)
                {
                    // The job file could not be read: leave a note next to it and stop.
                    try { File.WriteAllText(_jobPath + ".error.txt", DateTime.Now + "  " + ex); } catch { }
                    _step = Step.Done;
                }
                else if (_step == Step.Finish)
                {
                    try { _log.Error("Could not finish the job cleanly: " + ex.Message); _guards?.Dispose(); _log.Dispose(); } catch { }
                    _step = Step.Done;
                }
                else
                {
                    // A step blew up: record it against the current model and move on.
                    _log.Error((_index >= 0 && _index < _job.Models.Count ? Model + ": " : "") + ex.Message);
                    if (_ms != null) { _ms.Status = "Failed"; _ms.Messages.Add(ex.Message); }
                    _step = _doc != null && _step != Step.Close ? Step.Close : NextModelOrFinish();
                    if (_doc != null && _step != Step.Close) _doc = null; // Close itself failed: drop the handle
                }
            }

            if (_step == Step.Done)
            {
                _app.Idling -= OnIdling;
                if (_job == null || _job.ExitRevitWhenDone) ExitRevit(uiapp);
            }
        }

        private void Tick(UIApplication uiapp)
        {
            switch (_step)
            {
                case Step.Start:
                    _job = BatchJob.Load(_jobPath);
                    _log = new BatchLog(_job.LogFolder, _job.Name);
                    _guards = new RevitGuards(_app, _log);
                    _summary = new RunSummary { Job = _job.Name, Started = DateTime.Now, LogFile = _log.FilePath };
                    _log.Info("BIManage job '" + _job.Name + "' started, " + _job.Models.Count + " model(s). Job file: " + _jobPath);
                    _step = NextModelOrFinish();
                    break;

                case Step.Open:
                    _ms = new ModelSummary { Model = Model.ToString() };
                    _summary.Models.Add(_ms);
                    _doc = Open(uiapp, Model);
                    _ms.Model = _doc.Title;
                    _log.Ok("Opened " + _doc.Title + (Model.Tasks.Audit ? " (with Audit)" : ""));
                    _step = Model.Tasks.Export ? Step.Export : Model.Tasks.HealthCheck ? Step.PostHealthCheck : Step.Close;
                    break;

                case Step.Export:
                    Export(_doc, Model);
                    _step = Model.Tasks.HealthCheck ? Step.PostHealthCheck : Step.Close;
                    break;

                case Step.PostHealthCheck:
                    string hcOut = _job.HealthCheck.OutputFolder;
                    if (string.IsNullOrWhiteSpace(hcOut)) hcOut = Path.Combine(_job.OutputFolder, "HealthCheck");
                    Directory.CreateDirectory(hcOut);
                    _hcId = HealthCheckBridge.Post(uiapp, _doc, _job.HealthCheck, hcOut);
                    _hcDeadline = DateTime.Now.AddMinutes(Math.Max(1, _job.HealthCheck.TimeoutMinutes));
                    _log.Info("HealthCheck started on " + _doc.Title);
                    _step = Step.WaitHealthCheck;
                    break;

                case Step.WaitHealthCheck:
                    var r = HealthCheckBridge.TryRead(_hcId);
                    if (r == null)
                    {
                        if (DateTime.Now > _hcDeadline)
                        {
                            Fail("HealthCheck did not answer within " + _job.HealthCheck.TimeoutMinutes + " min.");
                            _step = Step.Close;
                        }
                        break; // keep waiting
                    }
                    if (r.Ok)
                    {
                        _ms.HealthScore = r.Score; _ms.HealthGrade = r.Grade; _ms.HealthReport = r.Html;
                        _ms.Files.Add(r.Html);
                        _log.Ok("HealthCheck " + _doc.Title + ": score " + r.Score + " (" + r.Grade + "), " + r.Checks + " checks. " + r.Html);
                    }
                    else Fail("HealthCheck failed: " + r.Error);
                    _step = Step.Close;
                    break;

                case Step.Close:
                    if (_doc != null)
                    {
                        string title = _doc.Title;
                        _doc.Close(false);
                        _log.Info("Closed " + title);
                        _doc = null;
                    }
                    _step = NextModelOrFinish();
                    break;

                case Step.Finish:
                    _summary.Finished = DateTime.Now;
                    _summary.Status = _summary.Models.Any(m => m.Status == "Failed") ? "Failed"
                                    : _log.Warnings > 0 || _summary.Models.Any(m => m.Status == "Warning") ? "Warning" : "Done";
                    string summaryPath = Path.ChangeExtension(_log.FilePath, ".json");
                    File.WriteAllText(summaryPath, BatchJob.ToJson(_summary));
                    _log.Info("Job finished: " + _summary.Status + ". Summary: " + summaryPath);
                    _guards?.Dispose();
                    _log.Dispose();
                    _step = Step.Done;
                    break;
            }
        }

        private Step NextModelOrFinish()
        {
            _ms = null;
            _index++;
            return _index < _job.Models.Count ? Step.Open : Step.Finish;
        }

        private void Fail(string message)
        {
            _log.Error(Model + ": " + message);
            _ms.Status = "Failed";
            _ms.Messages.Add(message);
        }

        private void Warn(string message)
        {
            _log.Warn(Model + ": " + message);
            if (_ms.Status == "Done") _ms.Status = "Warning";
            _ms.Messages.Add(message);
        }

        // ------------------------------------------------------------------ open

        private Document Open(UIApplication uiapp, BatchModel m)
        {
            var app = uiapp.Application;
            var opts = new OpenOptions { Audit = m.Tasks.Audit };
            opts.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));

            if (m.Cloud != null)
            {
                // Live cloud central: always the latest synced state, no publish needed.
                ModelPath path = ModelPathUtils.ConvertCloudGUIDsToCloudPath(
                    Region(m.Cloud.Region), Guid.Parse(m.Cloud.ProjectGuid), Guid.Parse(m.Cloud.ModelGuid));
                opts.DetachFromCentralOption = DetachFromCentralOption.DoNotDetach;
                _log.Info("Opening cloud model " + m + " (" + m.Cloud.Region + ")...");
                return app.OpenDocumentFile(path, opts, new DefaultOpenFromCloudCallback());
            }

            if (string.IsNullOrWhiteSpace(m.Path) || !File.Exists(m.Path))
                throw new FileNotFoundException("Model file not found: " + m.Path);

            ModelPath local = ModelPathUtils.ConvertUserVisiblePathToModelPath(m.Path);
            BasicFileInfo info = BasicFileInfo.Extract(m.Path);
            if (info.IsWorkshared)
            {
                // Proof of concept: read-only work on file-server centrals uses a detached copy,
                // so we never lock or change the central. Step 2 adds open-as-local + sync.
                opts.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;
                _log.Info("Opening " + m.Path + " detached (file-based central).");
            }
            else _log.Info("Opening " + m.Path + "...");
            return app.OpenDocumentFile(local, opts);
        }

        private static string Region(string r)
        {
            switch ((r ?? "").Trim().ToUpperInvariant())
            {
                case "":
                case "US": return ModelPathUtils.CloudRegionUS;
                case "EMEA":
                case "EU": return ModelPathUtils.CloudRegionEMEA;
                default: return r.Trim(); // any region string Revit reported (see Copy cloud IDs)
            }
        }

        // ------------------------------------------------------------------ export

        private void Export(Document doc, BatchModel m)
        {
            if (string.IsNullOrWhiteSpace(_job.Profile))
            {
                Warn("Export ticked but the job has no SofTer-Pro profile.");
                return;
            }
            if (!ProfileService.Exists(_job.Profile))
                throw new FileNotFoundException("SofTer-Pro profile '" + _job.Profile + "' not found in " + ProfileService.Folder);

            ExportSettings profile = ProfileService.Load(_job.Profile);
            if (profile.ExportPdf || profile.ExportDwg || profile.ExportDgn || profile.ExportDwf)
                _log.Info("Profile '" + _job.Profile + "' also has sheet formats; sheet export arrives in step 2, so only NWC/IFC run now.");
            if (!profile.ExportNwc && !profile.ExportIfc)
            {
                Warn("Profile '" + _job.Profile + "' has neither NWC nor IFC ticked; nothing to export.");
                return;
            }

            if (profile.ExportNwc) ExportFormat(doc, profile, "NWC", _job.ViewRules.Nwc);
            if (profile.ExportIfc) ExportFormat(doc, profile, "IFC", _job.ViewRules.Ifc);
        }

        private void ExportFormat(Document doc, ExportSettings profile, string format, List<string> viewNames)
        {
            var s = new ExportSettings();
            s.CopyFrom(profile);
            s.ExportPdf = s.ExportDwg = s.ExportDgn = s.ExportDwf = false;
            s.ExportNwc = format == "NWC";
            s.ExportIfc = format == "IFC";
            s.OutputFolder = _job.OutputFolder;
            s.DateSubfolder = true;
            s.SubfolderPerFormat = true;
            s.OpenFolderWhenDone = false;

            var naming = new NamingService(doc);
            var targets = new List<ExportTarget>();
            var views = ViewFinder.Find(doc, viewNames, _job.ViewRules);

            if (views.Count > 0)
            {
                var names = NamingService.MakeUnique(views.Select(v =>
                    naming.Resolve(s.ModelTemplate, v, s.ReplaceSpaces, s.UpperCase, naming.DocTitle + " - " + v.Name)));
                for (int i = 0; i < views.Count; i++) targets.Add(new ExportTarget(views[i], names[i]));
                _log.Info(format + ": " + views.Count + " view(s) matched: " + string.Join(", ", views.Select(v => v.Name)));
            }
            else if (_job.ViewRules.None == NoneMatch.WholeModel)
            {
                _log.Info(format + ": no view matched [" + string.Join(", ", viewNames) + "], exporting the whole model.");
                string name = naming.Resolve(s.ModelTemplate.Replace("{View Name}", "").Trim(' ', '-', '_'),
                    doc.ProjectInformation, s.ReplaceSpaces, s.UpperCase, naming.DocTitle);
                targets.Add(new ExportTarget(doc.ProjectInformation, name));
            }
            else
            {
                Warn(format + " skipped: no 3D view named like [" + string.Join(", ", viewNames) + "].");
                return;
            }

            var progress = new SummaryProgress(_ms, format);
            var result = new ExportService(doc, s, _log.FromExport, progress, () => false, null)
                .Run(new List<ExportTarget>(), targets, null);
            if (result.Failed > 0) { _ms.Status = "Failed"; _ms.Messages.Add(format + ": " + result.Failed + " file(s) failed"); }
        }

        private sealed class SummaryProgress : IExportProgress
        {
            private readonly ModelSummary _ms;
            private readonly string _format;
            public SummaryProgress(ModelSummary ms, string format) { _ms = ms; _format = format; }
            public void Start(string format, string name) { }
            public void Finish(string format, string name, JobState state, string note)
            {
                if (state == JobState.Done && !string.IsNullOrEmpty(note)) _ms.Files.Add(_format + "/" + note);
            }
        }

        // ------------------------------------------------------------------ exit

        private void ExitRevit(UIApplication uiapp)
        {
            try
            {
                var exit = RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit);
                if (uiapp.CanPostCommand(exit)) uiapp.PostCommand(exit);
            }
            catch { /* the scheduler also has a timeout that ends Revit */ }
        }
    }
}
