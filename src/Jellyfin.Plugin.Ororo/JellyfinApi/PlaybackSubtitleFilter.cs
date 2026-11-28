using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Ororo.Playback;
using Jellyfin.Plugin.Ororo.Subtitles;
using MediaBrowser.Common.Extensions;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using Ororo.Client;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// Fetches the Ororo subtitle in the user's preferred language ahead of playback: when a detail page is opened
/// (<c>GET /Items/{id}</c>; for a series, its next-up episode), when episode N plays (episode N+1), and, as a last resort,
/// on <c>/Items/{id}/PlaybackInfo</c>. Clients choose their streams before PlaybackInfo returns (Wholphin, seen on the
/// TV), so the earlier hooks are what make the track show on the first play. Nothing is downloaded during library scans.
/// Budget: one cached Ororo detail call plus one small .vtt, only for titles someone actually plays. The .vtt is saved by
/// Jellyfin like any downloaded subtitle, so later plays need nothing.
/// </summary>
public sealed partial class PlaybackSubtitleFilter : IAsyncActionFilter
{
    /// <summary>The longest playback start is delayed by a subtitle fetch; after that it carries on in the background.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(4);

    private static readonly TimeSpan NegativeTtl = TimeSpan.FromHours(12);
    private static readonly ConcurrentDictionary<(Guid Item, string Lang), Task> InFlight = new();
    private static readonly ConcurrentDictionary<(Guid Item, string Lang), DateTimeOffset> Missing = new();

    // Fetched recently: never fetch twice, even before Jellyfin's stored streams show the new file (seen in e2e:
    // without this, repeated detail-page loads saved the same .vtt again and again).
    private static readonly ConcurrentDictionary<(Guid Item, string Lang), DateTimeOffset> Done = new();
    private static readonly PlayRateLimiter PrefetchLimit = new(20, TimeSpan.FromMinutes(1));

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IMediaSourceManager _mediaSources;
    private readonly ISubtitleManager _subtitles;
    private readonly IUserDataManager _userData;
    private readonly IFileSystem _fileSystem;
    private readonly PlaybackCache _cache;
    private readonly IPluginContext _context;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="PlaybackSubtitleFilter"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="mediaSources">Media source manager.</param>
    /// <param name="subtitles">Subtitle manager.</param>
    /// <param name="userData">User data (played state, for Next Up prefetch).</param>
    /// <param name="fileSystem">File system (for the post-download refresh).</param>
    /// <param name="cache">Playback cache.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="logger">Logger.</param>
    public PlaybackSubtitleFilter(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IMediaSourceManager mediaSources,
        ISubtitleManager subtitles,
        IUserDataManager userData,
        IFileSystem fileSystem,
        PlaybackCache cache,
        IPluginContext context,
        ILogger<PlaybackSubtitleFilter> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _mediaSources = mediaSources;
        _subtitles = subtitles;
        _userData = userData;
        _fileSystem = fileSystem;
        _cache = cache;
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// The subtitle id Jellyfin's subtitle manager expects: <c>{md5(lower-cased provider name)}_{our id}</c>
    /// (checked against the ids 12.4's subtitle search returns).
    /// </summary>
    /// <param name="ororoSubtitleId">Our subtitle id.</param>
    /// <returns>The full id.</returns>
    public static string JellyfinSubtitleId(string ororoSubtitleId) =>
        LibraryGateway.SubtitleProviderName.ToLowerInvariant().GetMD5().ToString("N", CultureInfo.InvariantCulture) + "_" + ororoSubtitleId;

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var path = context.HttpContext.Request.Path.Value ?? string.Empty;
        var playback = PlaybackInfoPath().Match(path);
        if (playback.Success && Guid.TryParse(playback.Groups[1].Value, out var itemId))
        {
            var userId = UserId(context);
            try
            {
                // Last resort: usually the detail page already prefetched it (clients choose streams before this call).
                var task = EnsureSubtitleAsync(itemId, userId);
                await task.WaitAsync(Budget, context.HttpContext.RequestAborted).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _logger.LogDebug("Ororo: subtitle fetch for {Item} is taking longer than {Budget}s; continuing in the background.", itemId, Budget.TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Ororo: could not fetch the subtitle at playback start for {Item}: {Error}", itemId, Redaction.Redact(ex.Message));
            }

            // Playing episode N: get N+1 ready for Next Up / autoplay.
            Prefetch(() => NextEpisode(itemId, userId), userId);
        }
        else if (HttpMethods.IsGet(context.HttpContext.Request.Method)
                 && DetailPath().Match(path) is { Success: true } detail
                 && Guid.TryParse(detail.Groups[1].Value, out var detailId))
        {
            // A detail page: fetch ahead, so the track is there when Play is pressed. Never delays the page.
            var userId = UserId(context);
            if (PrefetchLimit.TryAcquire(UserKey(userId)))
            {
                Prefetch(() => _libraryManager.GetItemById(detailId) is Series series ? NextUpEpisode(series, userId) : detailId, userId);
            }
        }

        await next().ConfigureAwait(false);
    }

    // Reuses the per-IP limiter keyed by user: 20 detail-page prefetches per user per minute (clients that fetch details
    // while scrolling must not turn browsing into a burst of Ororo calls).
    private static System.Net.IPAddress UserKey(Guid userId) => new(userId.ToByteArray());

    private void Prefetch(Func<Guid?> target, Guid userId)
    {
        if (userId == Guid.Empty)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (target() is { } id && id != Guid.Empty)
                {
                    await EnsureSubtitleAsync(id, userId).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug("Ororo: subtitle prefetch failed: {Error}", Redaction.Redact(ex.Message));
            }
        });
    }

    private Guid? NextEpisode(Guid itemId, Guid userId)
    {
        if (_libraryManager.GetItemById(itemId) is not Episode current || current.Series is not { } series)
        {
            return null;
        }

        var ordered = Episodes(series, userId);
        var index = ordered.FindIndex(e => e.Id == current.Id);
        return index >= 0 && index + 1 < ordered.Count ? ordered[index + 1].Id : null;
    }

    private Guid? NextUpEpisode(Series series, Guid userId)
    {
        if (_userManager.GetUserById(userId) is not { } user)
        {
            return null;
        }

        var ordered = Episodes(series, userId);
        var next = ordered.FirstOrDefault(e => _userData.GetUserData(user, e)?.Played != true);
        return next?.Id;
    }

    private List<Episode> Episodes(Series series, Guid userId) =>
        _libraryManager.GetItemList(new InternalItemsQuery(_userManager.GetUserById(userId))
            {
                AncestorIds = [series.Id],
                IncludeItemTypes = [BaseItemKind.Episode],
                Recursive = true,
            })
            .OfType<Episode>()
            .Where(e => (e.ParentIndexNumber ?? 1) > 0)
            .OrderBy(e => e.ParentIndexNumber ?? 1)
            .ThenBy(e => e.IndexNumber ?? 0)
            .ToList();

    private static Guid UserId(ActionExecutingContext context)
    {
        foreach (var name in new[] { "userId", "UserId" })
        {
            if (context.ActionArguments.TryGetValue(name, out var v) && v is Guid g && g != Guid.Empty)
            {
                return g;
            }

            if (context.HttpContext.Request.Query.TryGetValue(name, out var q) && Guid.TryParse(q, out var qg))
            {
                return qg;
            }
        }

        var claim = context.HttpContext.User.FindFirst("Jellyfin-UserId")?.Value
                    ?? context.HttpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(claim, out var cg) ? cg : Guid.Empty;
    }

    private Task EnsureSubtitleAsync(Guid itemId, Guid userId)
    {
        if (userId == Guid.Empty
            || _libraryManager.GetItemById(itemId) is not Video video
            || OroroSubtitleProvider.FindOroroId(video.ProviderIds, video.Path, _context.EffectiveRootPath()) is not { } target
            || _userManager.GetUserById(userId) is not { } user
            || user.SubtitleMode == Jellyfin.Database.Implementations.Enums.SubtitlePlaybackMode.None
            || string.IsNullOrWhiteSpace(user.SubtitleLanguagePreference))
        {
            return Task.CompletedTask;
        }

        var lang = user.SubtitleLanguagePreference.Trim();
        var key = (video.Id, lang.ToLowerInvariant());
        var now = DateTimeOffset.UtcNow;
        if ((Missing.TryGetValue(key, out var until) && until > now) || (Done.TryGetValue(key, out var doneUntil) && doneUntil > now))
        {
            return Task.CompletedTask;
        }

        var have = _mediaSources.GetMediaStreams(video.Id)
            .Any(s => s.Type == MediaStreamType.Subtitle && (LanguageCodes.Matches(s.Language, lang) || string.Equals(s.Language, lang, StringComparison.OrdinalIgnoreCase)));
        if (have)
        {
            return Task.CompletedTask;
        }

        // One fetch per item and language at a time; it isn't tied to this request, so a timeout doesn't waste it.
        return InFlight.GetOrAdd(key, k => Task.Run(
            async () =>
            {
                try
                {
                    await FetchAsync(video, target, lang, key).ConfigureAwait(false);
                }
                finally
                {
                    InFlight.TryRemove(key, out _);
                }
            },
            CancellationToken.None));
    }

    private async Task FetchAsync(Video video, (string Kind, int Id) target, string lang, (Guid, string) key)
    {
        var info = await _cache.GetAsync(target.Kind, target.Id, CancellationToken.None).ConfigureAwait(false);
        var track = (info.Subtitles ?? []).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Url) && LanguageCodes.Matches(s.Lang, lang));
        if (track?.Lang is null)
        {
            // Ororo has nothing in this language. Don't fall back to other providers (their quotas), and don't ask again for a while.
            Missing[key] = DateTimeOffset.UtcNow + NegativeTtl;
            TrimMissing();
            return;
        }

        var id = OroroSubtitleProvider.BuildSubtitleId(target.Kind, target.Id, track.Lang.Trim().ToLowerInvariant(), 0);
        await _subtitles.DownloadSubtitles(video, JellyfinSubtitleId(id), CancellationToken.None).ConfigureAwait(false);
        Done[key] = DateTimeOffset.UtcNow + TimeSpan.FromHours(24);
        TrimMissing();

        // DownloadSubtitles saves the file but doesn't update the item's stored streams, which is what clients read
        // from the detail page. A default metadata refresh picks the file up (checked on 12.4).
        await video.RefreshMetadata(
            new MetadataRefreshOptions(new DirectoryService(_fileSystem))
            {
                MetadataRefreshMode = MetadataRefreshMode.Default,
                ImageRefreshMode = MetadataRefreshMode.None,
                ReplaceAllMetadata = false,
                ReplaceAllImages = false,
            },
            CancellationToken.None).ConfigureAwait(false);
        _logger.LogInformation("Ororo: added the {Lang} subtitle for {Name} (ahead of playback).", lang, video.Name);
    }

    private static void TrimMissing()
    {
        if (Missing.Count + Done.Count < 5000)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var map in new[] { Missing, Done })
        {
            foreach (var kv in map)
            {
                if (kv.Value <= now)
                {
                    map.TryRemove(kv);
                }
            }
        }
    }

    [GeneratedRegex(@"/Items/([0-9a-fA-F-]{32,36})/PlaybackInfo/?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlaybackInfoPath();

    // GET /Items/{id} and /Users/{userId}/Items/{id}: the detail page of one item.
    [GeneratedRegex(@"/Items/([0-9a-fA-F-]{32,36})/?$", RegexOptions.IgnoreCase)]
    private static partial Regex DetailPath();
}
