using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SofTerPro.Models;

namespace SofTerPro.Batch
{
    /// <summary>Plain-text run log, flushed after every line so a crash still leaves a readable log.</summary>
    public sealed class BatchLog : IDisposable
    {
        private readonly StreamWriter _w;
        public string FilePath { get; }
        public int Errors { get; private set; }
        public int Warnings { get; private set; }

        public BatchLog(string folder, string jobName)
        {
            Directory.CreateDirectory(folder);
            string safe = Services.NamingService.Sanitize(jobName ?? "job", true, false);
            FilePath = Path.Combine(folder, safe + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
            _w = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public void Info(string m) => Write("INFO ", m);
        public void Ok(string m) => Write("OK   ", m);
        public void Warn(string m) { Warnings++; Write("WARN ", m); }
        public void Error(string m) { Errors++; Write("ERROR", m); }

        /// <summary>Adapter for SofTer-Pro's ExportService logger.</summary>
        public void FromExport(LogLevel level, string m)
        {
            switch (level)
            {
                case LogLevel.Error: Error(m); break;
                case LogLevel.Warning: Warn(m); break;
                case LogLevel.Success: Ok(m); break;
                default: Info(m); break;
            }
        }

        private void Write(string tag, string m)
        {
            try { _w.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + tag + "  " + m); }
            catch { /* never let logging stop a run */ }
        }

        public void Dispose() { try { _w.Dispose(); } catch { } }
    }

    /// <summary>Machine-readable summary written next to the log (read by the desktop app).</summary>
    public class RunSummary
    {
        public string Job { get; set; }
        public DateTime Started { get; set; }
        public DateTime Finished { get; set; }
        public string Status { get; set; }
        public string LogFile { get; set; }
        public List<ModelSummary> Models { get; set; } = new List<ModelSummary>();
    }

    public class ModelSummary
    {
        public string Model { get; set; }
        public string Status { get; set; } = "Done";
        public List<string> Files { get; set; } = new List<string>();
        public List<string> Messages { get; set; } = new List<string>();
        public double? HealthScore { get; set; }
        public string HealthGrade { get; set; }
        public string HealthReport { get; set; }
    }
}
