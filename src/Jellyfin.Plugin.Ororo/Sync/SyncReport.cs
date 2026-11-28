using System.Globalization;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>What one sync run did.</summary>
public sealed class SyncReport
{
    private const int MaxMessages = 20;

    /// <summary>Gets or sets the start time.</summary>
    public DateTime StartedUtc { get; set; }

    /// <summary>Gets or sets titles added.</summary>
    public int Added { get; set; }

    /// <summary>Gets or sets titles updated.</summary>
    public int Updated { get; set; }

    /// <summary>Gets or sets titles removed.</summary>
    public int Removed { get; set; }

    /// <summary>Gets or sets errors.</summary>
    public int Errors { get; set; }

    /// <summary>Gets or sets files written.</summary>
    public int FilesWritten { get; set; }

    /// <summary>Gets or sets new titles left for later runs because of MaxTitlesPerRun.</summary>
    public int Pending { get; set; }

    /// <summary>Gets or sets the duration.</summary>
    public TimeSpan Duration { get; set; }

    /// <summary>Gets or sets the outcome line.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the run finished (possibly with per-title errors).</summary>
    public bool Completed { get; set; }

    /// <summary>Gets or sets why removals were blocked, if they were.</summary>
    public string? GuardBlock { get; set; }

    /// <summary>Gets the titles added this run (for the log).</summary>
    public List<string> AddedTitles { get; } = [];

    /// <summary>Gets the titles removed this run (for the log).</summary>
    public List<string> RemovedTitles { get; } = [];

    /// <summary>Gets the first error and warning messages (secret-free).</summary>
    public List<string> Messages { get; } = [];

    /// <summary>Gets a value indicating whether anything on disk changed.</summary>
    public bool Changed => Added + Updated + Removed > 0;

    /// <summary>Records a message.</summary>
    /// <param name="message">The message.</param>
    public void AddMessage(string message)
    {
        if (Messages.Count < MaxMessages)
        {
            Messages.Add(message);
        }
    }

    /// <summary>The one-line summary logged per run.</summary>
    /// <returns>The summary.</returns>
    public string Summary() => string.Create(
        CultureInfo.InvariantCulture,
        $"Ororo sync: +{Added} ~{Updated} -{Removed} ({Errors} errors) in {Duration.TotalSeconds:0}s");

    /// <summary>Converts to a history record.</summary>
    /// <returns>The record.</returns>
    public RunRecord ToRecord() => new()
    {
        StartedUtc = StartedUtc,
        Added = Added,
        Updated = Updated,
        Removed = Removed,
        Errors = Errors,
        FilesWritten = FilesWritten,
        DurationSec = Math.Round(Duration.TotalSeconds, 1),
        Status = Status,
        GuardBlock = GuardBlock,
        Pending = Pending,
    };
}
