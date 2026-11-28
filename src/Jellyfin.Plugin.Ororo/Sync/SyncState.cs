using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Persistent sync state (<c>SyncState.json</c>, schema version 1). Unknown fields are kept.</summary>
public sealed class SyncState
{
    /// <summary>The current schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>History entries kept.</summary>
    public const int HistoryLength = 20;

    /// <summary>Gets or sets the schema version.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the end time of the last successful run.</summary>
    public DateTime? LastSuccessUtc { get; set; }

    /// <summary>Gets or sets the catalogue sizes seen in the last good fetch.</summary>
    public CatalogCounts? LastCatalogCounts { get; set; }

    /// <summary>Gets or sets synced movies by Ororo id.</summary>
    public Dictionary<string, MovieState> Movies { get; set; } = [];

    /// <summary>Gets or sets synced shows by Ororo id.</summary>
    public Dictionary<string, ShowState> Shows { get; set; } = [];

    /// <summary>Gets or sets the API host that last worked.</summary>
    public string? LastGoodDomain { get; set; }

    /// <summary>Gets or sets the base URL written into the .strm files.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Gets or sets a fingerprint of the signing secret used (not the secret).</summary>
    public string? SignerFingerprint { get; set; }

    /// <summary>Gets or sets the NFO render version the files were written with (template + NFO-affecting settings).</summary>
    public string? RenderVersion { get; set; }

    /// <summary>Gets or sets the last run's status line.</summary>
    public string? LastStatus { get; set; }

    /// <summary>Gets or sets the last guard block, if the last run was blocked.</summary>
    public string? LastGuardBlock { get; set; }

    /// <summary>Gets or sets genres seen in the catalogue (for the settings page).</summary>
    public List<string> Genres { get; set; } = [];

    /// <summary>Gets or sets countries seen in the catalogue.</summary>
    public List<string> Countries { get; set; } = [];

    /// <summary>Gets or sets recent runs, newest first.</summary>
    public List<RunRecord> History { get; set; } = [];

    /// <summary>Gets or sets fields this version doesn't know about (kept on save).</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Gets the total number of synced titles.</summary>
    [JsonIgnore]
    public int ManagedTitles => Movies.Count + Shows.Count;

    /// <summary>Adds a run record, keeping the newest <see cref="HistoryLength"/>.</summary>
    /// <param name="run">The run.</param>
    public void AddHistory(RunRecord run)
    {
        History.Insert(0, run);
        if (History.Count > HistoryLength)
        {
            History.RemoveRange(HistoryLength, History.Count - HistoryLength);
        }
    }
}

/// <summary>Catalogue sizes.</summary>
public sealed class CatalogCounts
{
    /// <summary>Gets or sets the number of movies, or null if not fetched.</summary>
    public int? Movies { get; set; }

    /// <summary>Gets or sets the number of shows, or null if not fetched.</summary>
    public int? Shows { get; set; }
}

/// <summary>State of one synced movie.</summary>
public sealed class MovieState
{
    /// <summary>Gets or sets the SHA-256 of the rendered files.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>Gets or sets Ororo's updated_at.</summary>
    public long? UpdatedAt { get; set; }

    /// <summary>Gets or sets the folder, relative to the managed root.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the file base name inside the folder (without extension).</summary>
    public string? File { get; set; }

    /// <summary>Gets or sets the title, for display.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets when the title first fell out of the selection.</summary>
    public DateTime? FirstUnselectedUtc { get; set; }

    /// <summary>Gets or sets unknown fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>State of one synced show.</summary>
public sealed class ShowState
{
    /// <summary>Gets or sets Ororo's newest_video.</summary>
    public long? NewestVideo { get; set; }

    /// <summary>Gets or sets Ororo's updated_at.</summary>
    public long? UpdatedAt { get; set; }

    /// <summary>Gets or sets the folder, relative to the managed root.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the SHA-256 of tvshow.nfo.</summary>
    public string? Hash { get; set; }

    /// <summary>Gets or sets the title, for display.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the episodes by Ororo id.</summary>
    public Dictionary<string, EpisodeState> Episodes { get; set; } = [];

    /// <summary>Gets or sets when the title first fell out of the selection.</summary>
    public DateTime? FirstUnselectedUtc { get; set; }

    /// <summary>Gets or sets unknown fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>State of one synced episode.</summary>
public sealed class EpisodeState
{
    /// <summary>Gets or sets the SHA-256 of the rendered .strm + .nfo.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>Gets or sets the .strm path relative to the show folder (without extension).</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets unknown fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>One sync run.</summary>
public sealed class RunRecord
{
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

    /// <summary>Gets or sets the duration in seconds.</summary>
    public double DurationSec { get; set; }

    /// <summary>Gets or sets the outcome.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Gets or sets a guard block reason, if removals were blocked.</summary>
    public string? GuardBlock { get; set; }

    /// <summary>Gets or sets titles still waiting because of MaxTitlesPerRun.</summary>
    public int Pending { get; set; }
}
