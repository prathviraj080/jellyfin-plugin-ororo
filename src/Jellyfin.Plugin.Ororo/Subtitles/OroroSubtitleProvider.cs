using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Ororo.JellyfinApi;
using Jellyfin.Plugin.Ororo.Playback;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;
using Ororo.Client;
using Ororo.Client.Errors;

namespace Jellyfin.Plugin.Ororo.Subtitles;

/// <summary>
/// Offers Ororo's own WebVTT subtitles (§7.7). Nothing is fetched until a user or Jellyfin's
/// "Download missing subtitles" task asks.
/// </summary>
public sealed partial class OroroSubtitleProvider : ISubtitleProvider
{
    private readonly PlaybackCache _cache;
    private readonly IOroroClient _client;
    private readonly IPluginContext _context;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="OroroSubtitleProvider"/> class.</summary>
    /// <param name="cache">Playback cache.</param>
    /// <param name="client">Ororo client.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="logger">Logger.</param>
    public OroroSubtitleProvider(PlaybackCache cache, IOroroClient client, IPluginContext context, ILogger<OroroSubtitleProvider> logger)
    {
        _cache = cache;
        _client = client;
        _context = context;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => LibraryGateway.SubtitleProviderName;

    /// <inheritdoc />
    public IEnumerable<VideoContentType> SupportedMediaTypes => [VideoContentType.Movie, VideoContentType.Episode];

    /// <summary>
    /// Finds the Ororo (kind, id): first the "Ororo" provider id, then — for a .strm under the managed root —
    /// the play URL inside it.
    /// </summary>
    /// <param name="providerIds">The item's provider ids.</param>
    /// <param name="mediaPath">The item's media path.</param>
    /// <param name="managedRoot">The managed root.</param>
    /// <returns>The kind and id, or null.</returns>
    public static (string Kind, int Id)? FindOroroId(IReadOnlyDictionary<string, string>? providerIds, string? mediaPath, string managedRoot)
    {
        // Jellyfin 12.4 stores the NFO's <uniqueid type="ororo"> under the key "ororo" (P0.6), so match any case.
        var value = providerIds?.FirstOrDefault(kv => string.Equals(kv.Key, OroroExternalId.ProviderKey, StringComparison.OrdinalIgnoreCase)).Value;
        if (ProviderIdRegex().Match(value ?? string.Empty) is { Success: true } m
            && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
            && pid > 0)
        {
            return (m.Groups[1].Value.ToLowerInvariant(), pid);
        }

        // For .strm items Jellyfin may pass the URL inside the .strm as the media path.
        if (mediaPath is not null && mediaPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            && PlayUrlRegex().Match(mediaPath) is { Success: true } um
            && int.TryParse(um.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var uid) && uid > 0)
        {
            return (um.Groups[1].Value.ToLowerInvariant(), uid);
        }

        if (string.IsNullOrEmpty(mediaPath)
            || !mediaPath.EndsWith(".strm", StringComparison.OrdinalIgnoreCase)
            || !Sync.SafetyGuard.IsUnder(managedRoot, mediaPath)
            || !File.Exists(mediaPath))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(mediaPath);
            if (info.Length > 4096)
            {
                return null;
            }

            var text = File.ReadAllText(mediaPath);
            var pm = PlayUrlRegex().Match(text);
            if (pm.Success && int.TryParse(pm.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
            {
                return (pm.Groups[1].Value.ToLowerInvariant(), id);
            }
        }
        catch (IOException)
        {
        }

        return null;
    }

    /// <summary>Builds a subtitle id: <c>{kind}-{id}-{lang}[-{n}]</c>.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="id">The id.</param>
    /// <param name="lang">The ISO 639-1 language.</param>
    /// <param name="index">Index among tracks with the same language (0 = first).</param>
    /// <returns>The id.</returns>
    public static string BuildSubtitleId(string kind, int id, string lang, int index) =>
        string.Create(CultureInfo.InvariantCulture, $"{kind}-{id}-{lang}") + (index > 0 ? "-" + index.ToString(CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>Parses a subtitle id.</summary>
    /// <param name="subtitleId">The id.</param>
    /// <returns>The parts, or null.</returns>
    public static (string Kind, int Id, string Lang, int Index)? ParseSubtitleId(string? subtitleId)
    {
        var m = SubtitleIdRegex().Match(subtitleId ?? string.Empty);
        if (!m.Success || !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return null;
        }

        var index = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
        return (m.Groups[1].Value, id, m.Groups[3].Value, index);
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSubtitleInfo>> Search(SubtitleSearchRequest request, CancellationToken cancellationToken)
    {
        var target = FindOroroId(request.ProviderIds, request.MediaPath, _context.EffectiveRootPath());
        if (target is not { } t)
        {
            return [];
        }

        global::Ororo.Client.Models.PlaybackInfo info;
        try
        {
            info = await _cache.GetAsync(t.Kind, t.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (OroroException ex)
        {
            _logger.LogWarning("Ororo subtitle search for {Kind} {Id} failed: {Error}", t.Kind, t.Id, Redaction.Redact(ex.Message));
            return [];
        }

        var results = new List<RemoteSubtitleInfo>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in info.Subtitles ?? [])
        {
            if (string.IsNullOrWhiteSpace(track.Lang) || string.IsNullOrWhiteSpace(track.Url))
            {
                continue;
            }

            var lang = track.Lang.Trim().ToLowerInvariant();
            var index = seen.TryGetValue(lang, out var n) ? n + 1 : 0;
            seen[lang] = index;
            if (!LanguageCodes.Matches(lang, request.Language))
            {
                continue;
            }

            var three = LanguageCodes.ToThreeLetter(lang) ?? lang;
            results.Add(new RemoteSubtitleInfo
            {
                Id = BuildSubtitleId(t.Kind, t.Id, lang, index),
                ProviderName = Name,
                Name = "Ororo.tv " + three + (index > 0 ? " " + (index + 1).ToString(CultureInfo.InvariantCulture) : string.Empty),
                Format = "vtt",
                ThreeLetterISOLanguageName = string.IsNullOrWhiteSpace(request.Language) ? three : request.Language,
                Author = "Ororo.tv",
                IsHashMatch = true,
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<SubtitleResponse> GetSubtitles(string id, CancellationToken cancellationToken)
    {
        var parsed = ParseSubtitleId(id) ?? throw new ArgumentException("Not an Ororo subtitle id.", nameof(id));
        var info = await _cache.GetAsync(parsed.Kind, parsed.Id, cancellationToken).ConfigureAwait(false);
        var track = (info.Subtitles ?? [])
            .Where(s => string.Equals(s.Lang?.Trim(), parsed.Lang, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Url))
            .Skip(parsed.Index)
            .FirstOrDefault()
            ?? throw new FileNotFoundException("Ororo no longer lists this subtitle.");

        if (!Uri.TryCreate(track.Url, UriKind.Absolute, out var url))
        {
            throw new FileNotFoundException("Ororo returned an invalid subtitle URL.");
        }

        var bytes = await _client.DownloadAsync(url, cancellationToken).ConfigureAwait(false);
        return new SubtitleResponse
        {
            Format = "vtt",
            Language = LanguageCodes.ToThreeLetter(parsed.Lang) ?? parsed.Lang,
            IsForced = false,
            IsHearingImpaired = false,
            Stream = new MemoryStream(bytes),
        };
    }

    [GeneratedRegex(@"^\s*(movie|episode)-(\d+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderIdRegex();

    [GeneratedRegex(@"/Ororo/Play/(movie|episode)/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PlayUrlRegex();

    [GeneratedRegex(@"^(movie|episode)-(\d+)-([a-z]{2,3}(?:[-_][A-Za-z]{2,4})?)(?:-(\d+))?$")]
    private static partial Regex SubtitleIdRegex();
}
