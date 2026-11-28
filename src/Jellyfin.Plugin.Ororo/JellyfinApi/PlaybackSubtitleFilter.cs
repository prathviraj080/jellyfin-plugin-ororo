using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Ororo.Playback;
using Jellyfin.Plugin.Ororo.Subtitles;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using Ororo.Client;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// Fetches the Ororo subtitle in the user's preferred language when playback starts (on
/// <c>/Items/{id}/PlaybackInfo</c>), so it shows on the very first play without any download during library scans.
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

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IMediaSourceManager _mediaSources;
    private readonly ISubtitleManager _subtitles;
    private readonly PlaybackCache _cache;
    private readonly IPluginContext _context;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="PlaybackSubtitleFilter"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="mediaSources">Media source manager.</param>
    /// <param name="subtitles">Subtitle manager.</param>
    /// <param name="cache">Playback cache.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="logger">Logger.</param>
    public PlaybackSubtitleFilter(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IMediaSourceManager mediaSources,
        ISubtitleManager subtitles,
        PlaybackCache cache,
        IPluginContext context,
        ILogger<PlaybackSubtitleFilter> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _mediaSources = mediaSources;
        _subtitles = subtitles;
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
        var match = PlaybackInfoPath().Match(context.HttpContext.Request.Path.Value ?? string.Empty);
        if (match.Success && Guid.TryParse(match.Groups[1].Value, out var itemId))
        {
            try
            {
                var task = EnsureSubtitleAsync(itemId, UserId(context), context.HttpContext.RequestAborted);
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
        }

        await next().ConfigureAwait(false);
    }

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

    private Task EnsureSubtitleAsync(Guid itemId, Guid userId, CancellationToken cancellationToken)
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
        if (Missing.TryGetValue(key, out var until) && until > DateTimeOffset.UtcNow)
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
        _logger.LogInformation("Ororo: added the {Lang} subtitle for {Name} at playback start.", lang, video.Name);
    }

    private static void TrimMissing()
    {
        if (Missing.Count < 5000)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var kv in Missing)
        {
            if (kv.Value <= now)
            {
                Missing.TryRemove(kv);
            }
        }
    }

    [GeneratedRegex(@"/Items/([0-9a-fA-F-]{32,36})/PlaybackInfo/?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlaybackInfoPath();
}
