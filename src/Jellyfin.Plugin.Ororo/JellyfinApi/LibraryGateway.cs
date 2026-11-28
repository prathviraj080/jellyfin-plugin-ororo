using System.Text.Json;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>Creates and refreshes the Ororo libraries through Jellyfin's library manager.</summary>
public sealed class LibraryGateway : ILibraryGateway
{
    /// <summary>The movies library name.</summary>
    public const string MoviesLibraryName = "Ororo Movies";

    /// <summary>The shows library name.</summary>
    public const string ShowsLibraryName = "Ororo Shows";

    /// <summary>Our subtitle provider's name (put first in the fetcher order).</summary>
    public const string SubtitleProviderName = "Ororo.tv";

    private readonly ILibraryManager _libraryManager;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="LibraryGateway"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="logger">Logger.</param>
    public LibraryGateway(ILibraryManager libraryManager, IFileSystem fileSystem, ILogger<LibraryGateway> logger)
    {
        _libraryManager = libraryManager;
        _fileSystem = fileSystem;
        _logger = logger;
    }

    /// <inheritdoc />
    public IReadOnlyList<OroroLibrary> GetOroroLibraries(string root) =>
        _libraryManager.GetVirtualFolders()
            .Where(f => (f.Locations ?? []).Any(l => IsInside(root, l)))
            .Select(f => new OroroLibrary(f.Name, f.CollectionType?.ToString() ?? string.Empty, f.Locations ?? []))
            .ToList();

    /// <inheritdoc />
    public async Task<CreateLibrariesResult> CreateLibrariesAsync(string root, bool createMovies, bool createShows)
    {
        var created = new List<string>();
        var existing = new List<string>();
        var folders = _libraryManager.GetVirtualFolders();

        foreach (var (name, type, sub, enabled) in new[]
                 {
                     (MoviesLibraryName, CollectionTypeOptions.movies, Sync.Naming.MoviesFolder, createMovies),
                     (ShowsLibraryName, CollectionTypeOptions.tvshows, Sync.Naming.ShowsFolder, createShows),
                 })
        {
            if (!enabled)
            {
                continue;
            }

            var path = Path.Combine(root, sub);
            Directory.CreateDirectory(path);
            var match = folders.FirstOrDefault(f => (f.Locations ?? []).Any(l => SamePath(l, path)));
            if (match is not null)
            {
                existing.Add(match.Name);
                continue;
            }

            var finalName = folders.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) ? name + " (plugin)" : name;
            var template = folders.FirstOrDefault(f => f.CollectionType == type && !(f.Locations ?? []).Any(l => IsInside(root, l)))?.LibraryOptions;
            var options = BuildOptions(template, path);

            // refreshLibrary: false avoids Jellyfin's full-library scan; we refresh only our folder below.
            await _libraryManager.AddVirtualFolder(finalName, type, options, refreshLibrary: false).ConfigureAwait(false);
            created.Add(finalName);
            _logger.LogInformation("Ororo: created library {Name} at {Path}", finalName, path);
        }

        if (created.Count > 0)
        {
            await _libraryManager.ValidateTopLibraryFolders(CancellationToken.None).ConfigureAwait(false);
            await RefreshOroroLibrariesAsync(root, CancellationToken.None).ConfigureAwait(false);
        }

        return new CreateLibrariesResult(created, existing);
    }

    /// <inheritdoc />
    public async Task RefreshOroroLibrariesAsync(string root, CancellationToken cancellationToken)
    {
        // Scan only our folders, never a full library scan. Found in e2e (12.4): CollectionFolder.ValidateChildren
        // is a no-op and ProviderManager.QueueRefresh didn't pick up new files, because the physical folder items
        // only exist once the aggregate root has been validated. So: validate the root non-recursively (cheap: it
        // only checks the top-level library folders), then scan each Ororo folder recursively.
        var ours = _libraryManager.GetVirtualFolders().Where(f => (f.Locations ?? []).Any(l => IsInside(root, l))).ToList();
        var locations = ours
            .SelectMany(f => f.Locations ?? [])
            .Where(l => IsInside(root, l))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (locations.Count == 0)
        {
            _logger.LogInformation("Ororo: no Ororo libraries to scan yet. Use \"Create libraries\" in the plugin settings.");
            return;
        }

        var options = new MetadataRefreshOptions(new DirectoryService(_fileSystem))
        {
            MetadataRefreshMode = MetadataRefreshMode.Default,
            ImageRefreshMode = MetadataRefreshMode.Default,
            ReplaceAllMetadata = false,
            ReplaceAllImages = false,
        };
        await _libraryManager.RootFolder.ValidateChildren(new Progress<double>(), options, recursive: false, allowRemoveRoot: false, cancellationToken).ConfigureAwait(false);

        // The collection folders (the user-facing libraries) cache their physical locations; refresh them so
        // a library created while its folder was empty links to the folder's items.
        foreach (var library in ours)
        {
            if (Guid.TryParse(library.ItemId, out var libraryId) && _libraryManager.GetItemById(libraryId) is Folder collection)
            {
                await collection.RefreshMetadata(options, cancellationToken).ConfigureAwait(false);
            }
        }

        var count = 0;
        foreach (var location in locations)
        {
            if (_libraryManager.FindByPath(location, isFolder: true) is not Folder folder)
            {
                _logger.LogWarning("Ororo: library folder {Path} isn't known to Jellyfin yet; it will be picked up by the next library scan.", location);
                continue;
            }

            await folder.ValidateChildren(new Progress<double>(), options, recursive: true, allowRemoveRoot: false, cancellationToken).ConfigureAwait(false);
            count++;
        }

        _logger.LogInformation("Ororo: scanned {Count} Ororo library folders", count);
    }

    private static LibraryOptions BuildOptions(LibraryOptions? template, string path)
    {
        // Start from the user's own library of the same type, so their metadata/subtitle choices carry over.
        var options = template is null
            ? new LibraryOptions()
            : JsonSerializer.Deserialize<LibraryOptions>(JsonSerializer.Serialize(template)) ?? new LibraryOptions();

        options.PathInfos = [new MediaPathInfo(path)];
        options.EnableRealtimeMonitor = false;
        options.SaveLocalMetadata = false;
        options.EnableChapterImageExtraction = false;
        options.ExtractChapterImagesDuringLibraryScan = false;
        options.EnableTrickplayImageExtraction = false;
        options.SaveSubtitlesWithMedia = false;
        options.DisabledLocalMetadataReaders = (options.DisabledLocalMetadataReaders ?? [])
            .Where(r => !r.Contains("Nfo", StringComparison.OrdinalIgnoreCase)).ToArray();
        options.SubtitleFetcherOrder = new[] { SubtitleProviderName }
            .Concat((options.SubtitleFetcherOrder ?? []).Where(n => n != SubtitleProviderName)).ToArray();
        options.DisabledSubtitleFetchers = (options.DisabledSubtitleFetchers ?? []).Where(n => n != SubtitleProviderName).ToArray();
        if (options.SubtitleDownloadLanguages is null || options.SubtitleDownloadLanguages.Length == 0)
        {
            options.SubtitleDownloadLanguages = ["eng"];
        }

        return options;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.Ordinal);

    private static bool IsInside(string root, string path) =>
        Sync.SafetyGuard.IsUnder(root, path) || SamePath(root, path);
}
