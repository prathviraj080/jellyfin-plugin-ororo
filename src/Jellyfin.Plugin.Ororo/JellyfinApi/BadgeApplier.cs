using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Ororo.Badges;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// Puts the poster badge on Ororo titles: renders a badged copy of the Primary image of movies, series and episodes
/// (and the series Thumb used by landscape cards) into
/// <c>&lt;plugin data&gt;/badges/</c> and points the item at it. Re-badges when Jellyfin replaces the poster (e.g. TMDB)
/// or the label changes; restores the originals when the badge is switched off. Works in every client.
/// </summary>
public sealed class BadgeApplier
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly ILibraryManager _libraryManager;
    private readonly IPluginContext _context;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _skiaBroken;

    /// <summary>Initializes a new instance of the <see cref="BadgeApplier"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="logger">Logger.</param>
    public BadgeApplier(ILibraryManager libraryManager, IPluginContext context, ILogger<BadgeApplier> logger)
    {
        _libraryManager = libraryManager;
        _context = context;
        _logger = logger;
    }

    private string Folder => Path.Combine(_context.DataFolderPath, "badges");

    private string IndexPath => Path.Combine(Folder, "index.json");

    /// <summary>Applies (or removes) badges on every Ororo movie and series under <paramref name="root"/>.</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task ApplyAsync(string root, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ApplyCoreAsync(root, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ApplyCoreAsync(string root, CancellationToken cancellationToken)
    {
        var label = (_context.Configuration.PosterBadgeText ?? string.Empty).Trim();
        if (label.Length > 16)
        {
            label = label[..16];
        }

        var version = PosterBadge.TemplateVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + label;
        var index = LoadIndex();
        if (label.Length == 0 && index.Count == 0)
        {
            return;
        }

        var badged = 0;
        var restored = 0;
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode],
            Recursive = true,
            IsVirtualItem = false,
        });

        foreach (var item in items.Where(i => !string.IsNullOrEmpty(i.Path) && Sync.SafetyGuard.IsUnder(root, i.Path)))
        {
            // Posters for everything; for movies and series also the landscape Thumb that Continue Watching / Next Up
            // cards use. Without a Thumb, Wholphin falls back to the Backdrop (seen on the TV), so we create a badged
            // Thumb from the Backdrop and leave the Backdrop itself (the hero background) clean.
            var slots = item is MediaBrowser.Controller.Entities.TV.Episode ? new[] { ImageType.Primary } : new[] { ImageType.Primary, ImageType.Thumb };
            foreach (var type in slots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var changed = await ApplySlotAsync(item, type, label, version, index, cancellationToken).ConfigureAwait(false);
                if (changed > 0)
                {
                    badged++;
                }
                else if (changed < 0)
                {
                    restored++;
                }

                if (_skiaBroken)
                {
                    break;
                }
            }
        }

        SaveIndex(index);
        if (badged + restored > 0)
        {
            _logger.LogInformation("Ororo: poster badge {Action} on {Count} images.", label.Length == 0 ? "removed" : "\"" + label + "\" applied", badged + restored);
        }
    }

    /// <returns>1 = badged, -1 = restored/removed, 0 = nothing to do.</returns>
    private async Task<int> ApplySlotAsync(BaseItem item, ImageType type, string label, string version, Dictionary<string, BadgeEntry> index, CancellationToken cancellationToken)
    {
        var key = item.Id.ToString("N", System.Globalization.CultureInfo.InvariantCulture) + (type == ImageType.Primary ? string.Empty : "-" + type.ToString().ToLowerInvariant());
        var badgePath = Path.Combine(Folder, key + ".jpg");
        var image = item.GetImageInfo(type, 0);
        index.TryGetValue(key, out var entry);
        var showingBadge = image is not null && string.Equals(image.Path, badgePath, StringComparison.Ordinal);

        if (label.Length == 0)
        {
            var result = 0;
            if (showingBadge && image is not null)
            {
                if (entry is { Created: true })
                {
                    // A Thumb we made from the Backdrop: take it away again (never a real one).
                    item.RemoveImage(image);
                    await item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
                    result = -1;
                }
                else if (entry is not null && File.Exists(entry.OriginalPath))
                {
                    item.SetImage(new ItemImageInfo { Path = entry.OriginalPath, Type = type, DateModified = File.GetLastWriteTimeUtc(entry.OriginalPath) }, 0);
                    await item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
                    result = -1;
                }
            }

            TryDelete(badgePath);
            index.Remove(key);
            return result;
        }

        // Where to draw from: the current image, our recorded original, or (for a missing Thumb) the Backdrop.
        string? source;
        var created = false;
        if (image is null || (showingBadge && entry is { Created: true }))
        {
            if (type != ImageType.Thumb)
            {
                return 0;
            }

            var backdrop = item.GetImageInfo(ImageType.Backdrop, 0);
            if (backdrop is null || !backdrop.IsLocalFile || !File.Exists(backdrop.Path))
            {
                return 0;
            }

            source = backdrop.Path;
            created = true;
        }
        else if (showingBadge)
        {
            source = entry?.OriginalPath;
        }
        else
        {
            source = image.IsLocalFile ? image.Path : null; // a new or replaced image
        }

        if (source is null || !File.Exists(source))
        {
            return 0;
        }

        if (showingBadge && entry is not null && entry.Version == version && entry.OriginalPath == source && File.Exists(badgePath))
        {
            return 0; // up to date
        }

        if (!TryRender(source, badgePath, label, out var size))
        {
            return 0;
        }

        item.SetImage(new ItemImageInfo { Path = badgePath, Type = type, DateModified = DateTime.UtcNow, Width = size.Width, Height = size.Height }, 0);
        await item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
        index[key] = new BadgeEntry { OriginalPath = source, Label = label, Version = version, Created = created };
        return 1;
    }

    /// <summary>Gets the disk space used by badges, in bytes.</summary>
    /// <returns>Bytes.</returns>
    public long DiskUsage() =>
        Directory.Exists(Folder) ? new DirectoryInfo(Folder).EnumerateFiles("*.jpg").Sum(f => f.Length) : 0;

    private bool TryRender(string original, string badgePath, string label, out (int Width, int Height) size)
    {
        size = default;
        if (_skiaBroken)
        {
            return false;
        }

        try
        {
            var result = PosterBadge.Render(original, badgePath, label);
            if (result is null)
            {
                return false;
            }

            size = result.Value;
            return true;
        }
        catch (Exception ex) when (ex is TypeLoadException or DllNotFoundException or FileNotFoundException or TypeInitializationException or MissingMethodException)
        {
            // This Jellyfin build doesn't provide the SkiaSharp we compiled against: switch the feature off quietly.
            _skiaBroken = true;
            _logger.LogWarning("Ororo: poster badges are unavailable on this server (SkiaSharp not usable: {Error}).", ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug("Ororo: could not badge {Path}: {Error}", original, ex.Message);
            return false;
        }
    }

    private Dictionary<string, BadgeEntry> LoadIndex()
    {
        try
        {
            return File.Exists(IndexPath)
                ? JsonSerializer.Deserialize<Dictionary<string, BadgeEntry>>(File.ReadAllBytes(IndexPath), Json) ?? []
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return [];
        }
    }

    private void SaveIndex(Dictionary<string, BadgeEntry> index)
    {
        Directory.CreateDirectory(Folder);
        var tmp = IndexPath + ".tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(index, Json));
        File.Move(tmp, IndexPath, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class BadgeEntry
    {
        public string OriginalPath { get; set; } = string.Empty;

        public string Label { get; set; } = string.Empty;

        public string Version { get; set; } = string.Empty;

        public bool Created { get; set; }
    }
}
