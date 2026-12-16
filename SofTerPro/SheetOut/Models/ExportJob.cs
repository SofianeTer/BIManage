using SofTerPro.Core;

namespace SofTerPro.Models
{
    public enum JobState { Waiting, Running, Done, Failed, Skipped, Cancelled }

    /// <summary>One file in the export queue (one sheet or model in one format).</summary>
    public class ExportJob : ObservableObject
    {
        public ExportJob(int index, string format, string name, string extension)
        {
            Index = index;
            Format = format;
            Name = name;
            Extension = extension;
        }

        public int Index { get; }
        public string Format { get; }
        public string Name { get; }
        public string Extension { get; }
        public string FileName => Name + Extension;
        public string Key => Format + "|" + Name;

        private JobState _state;
        public JobState State
        {
            get => _state;
            set
            {
                if (!Set(ref _state, value)) return;
                OnPropertyChanged(nameof(StateText));
                OnPropertyChanged(nameof(IsFinished));
            }
        }

        private string _note;
        /// <summary>Short result shown on the right of the row (error text, paper used...).</summary>
        public string Note { get => _note; set => Set(ref _note, value); }

        public bool IsFinished => _state != JobState.Waiting && _state != JobState.Running;

        public string StateText
        {
            get
            {
                switch (_state)
                {
                    case JobState.Running: return "Exporting...";
                    case JobState.Done: return "Done";
                    case JobState.Failed: return "Failed";
                    case JobState.Skipped: return "Skipped";
                    case JobState.Cancelled: return "Cancelled";
                    default: return "Waiting";
                }
            }
        }
    }

    /// <summary>ExportService reports each file through this, in the same order the queue was built.</summary>
    public interface IExportProgress
    {
        void Start(string format, string name);
        void Finish(string format, string name, JobState state, string note);
    }
}
