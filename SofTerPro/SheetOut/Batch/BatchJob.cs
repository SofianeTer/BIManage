using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SofTerPro.Batch
{
    /// <summary>
    /// One scheduled run, read from the JSON file named by the BIMANAGE_JOB environment variable.
    /// The desktop scheduler writes this file; for the proof of concept it can be written by hand
    /// (see Batch/README.md and tools/sample-job.json).
    /// </summary>
    public class BatchJob
    {
        public string Name { get; set; } = "Batch job";

        /// <summary>Root folder for exported files. A dated sub-folder is added per run.</summary>
        public string OutputFolder { get; set; }

        /// <summary>Folder for run logs and the run summary (defaults to OutputFolder\_logs).</summary>
        public string LogFolder { get; set; }

        /// <summary>SofTer-Pro profile (name in %AppData%\KCD\SofTer-Pro\Profiles) that holds the export options.</summary>
        public string Profile { get; set; }

        public ViewRules ViewRules { get; set; } = new ViewRules();
        public HealthCheckOptions HealthCheck { get; set; } = new HealthCheckOptions();

        /// <summary>Close Revit when the job is finished (normal for scheduled runs).</summary>
        public bool ExitRevitWhenDone { get; set; } = true;

        public List<BatchModel> Models { get; set; } = new List<BatchModel>();

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static BatchJob Load(string path)
        {
            var job = JsonSerializer.Deserialize<BatchJob>(File.ReadAllText(path), Json)
                      ?? throw new InvalidDataException("The job file is empty.");
            if (string.IsNullOrWhiteSpace(job.OutputFolder))
                throw new InvalidDataException("The job has no outputFolder.");
            if (string.IsNullOrWhiteSpace(job.LogFolder))
                job.LogFolder = Path.Combine(job.OutputFolder, "_logs");
            return job;
        }

        public static string ToJson(object o) => JsonSerializer.Serialize(o, Json);
    }

    public class BatchModel
    {
        /// <summary>Display name used in logs and file names when the model title is not known yet.</summary>
        public string Name { get; set; }

        /// <summary>ACC / BIM 360 cloud model. Leave null for a file on disk.</summary>
        public CloudModelRef Cloud { get; set; }

        /// <summary>Local or network .rvt path, used when Cloud is null.</summary>
        public string Path { get; set; }

        public ModelTasks Tasks { get; set; } = new ModelTasks();

        public override string ToString() => Name ?? Path ?? Cloud?.ModelGuid ?? "model";
    }

    /// <summary>Copy these values with the "Copy cloud IDs" button on the KCD tab.</summary>
    public class CloudModelRef
    {
        /// <summary>"US", "EMEA", or any region string Revit reports (ModelPath.Region).</summary>
        public string Region { get; set; } = "US";
        public string ProjectGuid { get; set; }
        public string ModelGuid { get; set; }
    }

    public class ModelTasks
    {
        public bool Export { get; set; } = true;
        public bool HealthCheck { get; set; }
        public bool Audit { get; set; }
        // Step 2: Purge, SyncCompact, date parameters.
    }

    public enum MatchMode { Contains, Exact, Wildcard }
    public enum SeveralMatch { EachView, FirstOnly }
    public enum NoneMatch { SkipAndFlag, WholeModel }

    /// <summary>How the worker picks the 3D views to export for NWC and IFC.</summary>
    public class ViewRules
    {
        public List<string> Nwc { get; set; } = new List<string> { "NWC", "Navis" };
        public List<string> Ifc { get; set; } = new List<string> { "IFC" };
        public MatchMode Match { get; set; } = MatchMode.Contains;
        public bool IgnoreCase { get; set; } = true;
        public SeveralMatch Several { get; set; } = SeveralMatch.EachView;
        public NoneMatch None { get; set; } = NoneMatch.SkipAndFlag;
    }

    public class HealthCheckOptions
    {
        /// <summary>Where reports go. Defaults to OutputFolder\HealthCheck.</summary>
        public string OutputFolder { get; set; }

        /// <summary>Check ids to run; null or empty runs every enabled check.</summary>
        public List<string> Checks { get; set; }

        /// <summary>Text of the pyRevit button that runs HealthCheck in batch mode.</summary>
        public string ButtonText { get; set; } = "Batch Run";

        /// <summary>How long to wait for one HealthCheck run.</summary>
        public int TimeoutMinutes { get; set; } = 30;
    }
}
