using Jellyfin.Plugin.Ororo.Configuration;
using Ororo.Client;

namespace Jellyfin.Plugin.Ororo;

/// <summary>Plugin configuration and paths, without Jellyfin types (implemented in JellyfinApi/).</summary>
public interface IPluginContext
{
    /// <summary>Gets the live configuration.</summary>
    PluginConfiguration Configuration { get; }

    /// <summary>Gets the plugin data folder (sync state lives here).</summary>
    string DataFolderPath { get; }

    /// <summary>Gets the default managed root, <c>&lt;Jellyfin data&gt;/ororo</c>.</summary>
    string DefaultRootPath { get; }

    /// <summary>Gets the plugin version.</summary>
    string Version { get; }

    /// <summary>Saves the configuration.</summary>
    /// <param name="configuration">The configuration to store.</param>
    void SaveConfiguration(PluginConfiguration configuration);
}

/// <summary>Helpers on <see cref="IPluginContext"/>.</summary>
public static class PluginContextExtensions
{
    /// <summary>Gets the managed root in effect.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The absolute root path.</returns>
    public static string EffectiveRootPath(this IPluginContext context) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(context.Configuration.RootPath) ? context.DefaultRootPath : context.Configuration.RootPath.Trim());

    /// <summary>Gets the configured Ororo login.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The credentials.</returns>
    public static OroroCredentials Credentials(this IPluginContext context) =>
        new(context.Configuration.Username?.Trim() ?? string.Empty, context.Configuration.Password ?? string.Empty);
}

/// <summary>Works out the base URL written into .strm files (§7.6.3).</summary>
public interface IServerUrlProvider
{
    /// <summary>Gets the effective base URL, without a trailing slash.</summary>
    /// <returns>The base URL.</returns>
    string GetBaseUrl();

    /// <summary>Gets what Auto mode would use right now, for the settings page.</summary>
    /// <returns>The auto URL.</returns>
    string GetAutoBaseUrl();

    /// <summary>Works out the server URL as seen by the admin's browser (honours Jellyfin's published URL).</summary>
    /// <param name="request">The admin's request.</param>
    /// <returns>The URL without a trailing slash, or null.</returns>
    string? DetectFromRequest(Microsoft.AspNetCore.Http.HttpRequest request);
}

/// <summary>A library that points into the managed root.</summary>
/// <param name="Name">Display name.</param>
/// <param name="CollectionType">movies or tvshows.</param>
/// <param name="Locations">Folder paths.</param>
public sealed record OroroLibrary(string Name, string CollectionType, IReadOnlyList<string> Locations);

/// <summary>Result of creating libraries.</summary>
/// <param name="Created">Names created.</param>
/// <param name="Existing">Names that already existed.</param>
public sealed record CreateLibrariesResult(IReadOnlyList<string> Created, IReadOnlyList<string> Existing);

/// <summary>Jellyfin library operations the plugin needs (implemented in JellyfinApi/).</summary>
public interface ILibraryGateway
{
    /// <summary>Lists libraries whose folders are inside <paramref name="root"/>.</summary>
    /// <param name="root">The managed root.</param>
    /// <returns>The libraries.</returns>
    IReadOnlyList<OroroLibrary> GetOroroLibraries(string root);

    /// <summary>Creates "Ororo Movies" and "Ororo Shows" if missing.</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="createMovies">Whether to create the movies library.</param>
    /// <param name="createShows">Whether to create the shows library.</param>
    /// <returns>What was done.</returns>
    Task<CreateLibrariesResult> CreateLibrariesAsync(string root, bool createMovies, bool createShows);

    /// <summary>Queues a scan of only the Ororo libraries (never a full scan).</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    Task RefreshOroroLibrariesAsync(string root, CancellationToken cancellationToken);

    /// <summary>Applies or removes the poster badge on Ororo titles (after a settings change).</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    Task ApplyBadgesAsync(string root, CancellationToken cancellationToken);

    /// <summary>Gets the disk space used by poster badges, in bytes.</summary>
    /// <returns>Bytes.</returns>
    long BadgeDiskUsage();
}

/// <summary>Reads Jellyfin favourites for the "keep favourites" preset (§7.8).</summary>
public interface IFavoritesSource
{
    /// <summary>Gets Ororo ids that any user has favourited, as <c>movie-123</c> / <c>show-45</c>.</summary>
    /// <returns>The ids.</returns>
    IReadOnlyCollection<string> GetFavoriteOroroIds();
}

/// <summary>Finds titles the user already has in other libraries.</summary>
public interface IOwnedTitlesSource
{
    /// <summary>Gets the ids of movies and series in libraries outside <paramref name="root"/>.</summary>
    /// <param name="root">The managed root.</param>
    /// <returns>The ids.</returns>
    Catalog.OwnedTitles GetOwnedTitles(string root);
}

/// <summary>Queues the sync task.</summary>
public interface ISyncTrigger
{
    /// <summary>Queues a sync unless one is running.</summary>
    void QueueSync();
}
