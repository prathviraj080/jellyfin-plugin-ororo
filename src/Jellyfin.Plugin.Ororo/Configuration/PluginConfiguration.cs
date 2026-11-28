using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Ororo.Configuration;

/// <summary>Movie or show.</summary>
public enum TitleKind
{
    /// <summary>A movie.</summary>
    Movie,

    /// <summary>A TV show.</summary>
    Show,
}

/// <summary>Sort order for the selection.</summary>
public enum SortOrder
{
    /// <summary>Ororo's default: most recently added/updated first.</summary>
    Newest,

    /// <summary>By release year.</summary>
    ReleaseYear,

    /// <summary>By IMDb rating.</summary>
    ImdbRating,

    /// <summary>By Ororo popularity (shows).</summary>
    Popularity,

    /// <summary>Alphabetical.</summary>
    Title,
}

/// <summary>Resolution filter.</summary>
public enum ResolutionFilter
{
    /// <summary>No filter.</summary>
    Any,

    /// <summary>HD only.</summary>
    HD,

    /// <summary>SD only.</summary>
    SD,
}

/// <summary>Show status filter.</summary>
public enum ShowStatusFilter
{
    /// <summary>No filter.</summary>
    Any,

    /// <summary>Still running.</summary>
    Running,

    /// <summary>Ended.</summary>
    Ended,
}

/// <summary>Which stream the play endpoint hands out.</summary>
public enum PlaybackQuality
{
    /// <summary>Progressive MP4 at the best resolution (1080p where available).</summary>
    Best,

    /// <summary>HLS adaptive stream.</summary>
    Adaptive,

    /// <summary>At most 1080p.</summary>
    Max1080,

    /// <summary>At most 720p.</summary>
    Max720,

    /// <summary>At most 480p.</summary>
    Max480,
}

/// <summary>How the play endpoint hands the stream to the player.</summary>
public enum PlaybackDelivery
{
    /// <summary>Proxy when the play URL is plain http (ExoPlayer clients refuse http→https redirects), redirect when it's https.</summary>
    Auto,

    /// <summary>Stream through Jellyfin. Works with every client; uses the server's bandwidth (~6 Mbit/s per 1080p stream).</summary>
    Proxy,

    /// <summary>302 to Ororo's CDN. Lowest server load; needs clients that follow the redirect (or an https play URL).</summary>
    Redirect,
}

/// <summary>How the plugin works out the base URL written into .strm files.</summary>
public enum BaseUrlMode
{
    /// <summary>Work it out from Jellyfin's settings.</summary>
    Auto,

    /// <summary>Use <see cref="PluginConfiguration.CustomBaseUrl"/>.</summary>
    Custom,
}

/// <summary>Ororo-style filters.</summary>
public class CatalogFilters
{
    /// <summary>Gets or sets genres; a title needs at least one of them. Empty = any.</summary>
    public string[] IncludeGenres { get; set; } = [];

    /// <summary>Gets or sets genres that exclude a title.</summary>
    public string[] ExcludeGenres { get; set; } = [];

    /// <summary>Gets or sets country codes; a title needs at least one. Empty = any.</summary>
    public string[] Countries { get; set; } = [];

    /// <summary>Gets or sets the earliest year.</summary>
    public int? YearFrom { get; set; }

    /// <summary>Gets or sets the latest year.</summary>
    public int? YearTo { get; set; }

    /// <summary>Gets or sets the minimum IMDb rating.</summary>
    public double? MinImdbRating { get; set; }

    /// <summary>Gets or sets the resolution filter.</summary>
    public ResolutionFilter Resolution { get; set; } = ResolutionFilter.Any;

    /// <summary>Gets or sets the minimum length in minutes.</summary>
    public int? MinLength { get; set; }

    /// <summary>Gets or sets the maximum length in minutes.</summary>
    public int? MaxLength { get; set; }

    /// <summary>Gets or sets the show status filter (shows only).</summary>
    public ShowStatusFilter ShowStatus { get; set; } = ShowStatusFilter.Any;

    /// <summary>Gets or sets a cut-off: only titles added or updated since then.</summary>
    public DateTime? AddedSinceUtc { get; set; }
}

/// <summary>Sort, limit and filters for one kind.</summary>
public class SelectionOptions
{
    /// <summary>Gets or sets the sort order. Default: newest.</summary>
    public SortOrder Sort { get; set; } = SortOrder.Newest;

    /// <summary>Gets or sets a value indicating whether to sort descending. Default: true.</summary>
    public bool SortDescending { get; set; } = true;

    /// <summary>Gets or sets the maximum number of titles; null = all.</summary>
    public int? Limit { get; set; }

    /// <summary>Gets or sets the filters.</summary>
    public CatalogFilters Filters { get; set; } = new();
}

/// <summary>A per-title override.</summary>
public class TitleRef
{
    /// <summary>Gets or sets the kind.</summary>
    public TitleKind Kind { get; set; }

    /// <summary>Gets or sets the Ororo id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the title, for display only.</summary>
    public string? Name { get; set; }
}

/// <summary>Plugin configuration, schema version 1. See IMPLEMENTATION_PLAN.md §7.2.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>The current schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets or sets the schema version.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the Ororo email.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Gets or sets the Ororo password. Never logged or sent back to the settings page.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether to sync movies.</summary>
    public bool EnableMovies { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to sync shows.</summary>
    public bool EnableShows { get; set; } = true;

    /// <summary>Gets or sets the movie selection.</summary>
    public SelectionOptions Movies { get; set; } = new();

    /// <summary>Gets or sets the show selection.</summary>
    public SelectionOptions Shows { get; set; } = new();

    /// <summary>Gets or sets titles that are always synced.</summary>
    public TitleRef[] AlwaysInclude { get; set; } = [];

    /// <summary>Gets or sets titles that are never synced.</summary>
    public TitleRef[] AlwaysExclude { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether titles a Jellyfin user has favourited stay synced (Phase 2 preset).</summary>
    public bool KeepJellyfinFavorites { get; set; }

    /// <summary>Gets or sets a value indicating whether titles already in the user's other libraries are skipped (IMDb/TMDB match).</summary>
    public bool SkipOwnedTitles { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether NFOs mark titles with the studio and tag "Ororo.tv".</summary>
    public bool MarkOroroTitles { get; set; } = true;

    /// <summary>Gets or sets the poster badge label (e.g. "ORORO"); empty = no badge.</summary>
    public string PosterBadgeText { get; set; } = string.Empty;

    /// <summary>Gets or sets the maximum number of new titles per run; 0 = unlimited.</summary>
    public int MaxTitlesPerRun { get; set; } = 500;

    /// <summary>Gets or sets the stream quality.</summary>
    public PlaybackQuality Quality { get; set; } = PlaybackQuality.Best;

    /// <summary>Gets or sets how streams are delivered.</summary>
    public PlaybackDelivery Delivery { get; set; } = PlaybackDelivery.Auto;

    /// <summary>Gets or sets the managed root. Empty = <c>&lt;Jellyfin data&gt;/ororo</c>.</summary>
    public string RootPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the base URL mode.</summary>
    public BaseUrlMode BaseUrlMode { get; set; } = BaseUrlMode.Auto;

    /// <summary>Gets or sets the custom base URL.</summary>
    public string CustomBaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the base URL detected from the admin's browser (used by Auto mode).</summary>
    public string DetectedBaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the catalogue-drop percentage that blocks removals.</summary>
    public int DeleteThresholdPercent { get; set; } = 10;

    /// <summary>Gets or sets the days a title stays after it stops being selected.</summary>
    public int RemovalGraceDays { get; set; } = 7;

    /// <summary>Gets or sets a value indicating whether NFOs link Ororo's poster and backdrop.</summary>
    public bool WriteOroroArtwork { get; set; } = true;

    /// <summary>Gets or sets the HMAC secret for play URLs (base64, 32 bytes). Never shown in the UI.</summary>
    public string SigningSecret { get; set; } = string.Empty;

    /// <summary>Gets the selection for a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The selection options.</returns>
    public SelectionOptions For(TitleKind kind) => kind == TitleKind.Movie ? Movies : Shows;

    /// <summary>Gets whether a kind is enabled.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>True if enabled.</returns>
    public bool IsEnabled(TitleKind kind) => kind == TitleKind.Movie ? EnableMovies : EnableShows;
}
