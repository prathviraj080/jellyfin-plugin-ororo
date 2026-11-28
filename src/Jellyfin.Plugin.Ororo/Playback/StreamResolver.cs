using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using Jellyfin.Plugin.Ororo.Configuration;
using Microsoft.Extensions.Logging;
using Ororo.Client.Errors;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>Why a stream couldn't be resolved.</summary>
public enum ResolveError
{
    /// <summary>Resolved.</summary>
    None,

    /// <summary>Ororo rejected the login (401).</summary>
    AuthFailed,

    /// <summary>Free plan or quota (402).</summary>
    Quota,

    /// <summary>Unknown title (404), or no playable URL.</summary>
    NotFound,

    /// <summary>Anything else.</summary>
    Unavailable,
}

/// <summary>Result of <see cref="StreamResolver.ResolveAsync"/>.</summary>
/// <param name="Url">The signed Ororo URL. A secret: never log it unredacted.</param>
/// <param name="Error">The error, if any.</param>
public sealed record ResolveResult(Uri? Url, ResolveError Error)
{
    /// <summary>Gets a value indicating whether a URL was resolved.</summary>
    public bool Ok => Error == ResolveError.None && Url is not null;
}

/// <summary>Turns a (kind, id) into a fresh signed Ororo stream URL at the configured quality (§7.6.4).</summary>
public sealed partial class StreamResolver
{
    private readonly PlaybackCache _cache;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StreamResolver"/> class.</summary>
    /// <param name="cache">The playback cache.</param>
    /// <param name="logger">Logger.</param>
    public StreamResolver(PlaybackCache cache, ILogger<StreamResolver> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    /// <summary>Resolves the stream URL.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The id.</param>
    /// <param name="quality">The quality setting.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public Task<ResolveResult> ResolveAsync(string kind, int id, PlaybackQuality quality, CancellationToken cancellationToken) =>
        ResolveAsync(kind, id, quality, progressiveOnly: false, cancellationToken);

    /// <summary>Resolves the stream URL.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The id.</param>
    /// <param name="quality">The quality setting.</param>
    /// <param name="progressiveOnly">Only an MP4 will do (proxy mode can't rewrite HLS playlists).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<ResolveResult> ResolveAsync(string kind, int id, PlaybackQuality quality, bool progressiveOnly, CancellationToken cancellationToken)
    {
        PlaybackInfo info;
        try
        {
            info = await _cache.GetAsync(kind, id, cancellationToken).ConfigureAwait(false);
        }
        catch (OroroAuthException)
        {
            _logger.LogWarning("Ororo login failed while resolving {Kind} {Id}.", kind, id);
            return new ResolveResult(null, ResolveError.AuthFailed);
        }
        catch (OroroQuotaException)
        {
            _logger.LogWarning("Ororo quota/plan: HTTP 402 while resolving {Kind} {Id}.", kind, id);
            return new ResolveResult(null, ResolveError.Quota);
        }
        catch (OroroNotFoundException)
        {
            return new ResolveResult(null, ResolveError.NotFound);
        }
        catch (OroroUnavailableException ex)
        {
            _logger.LogWarning("Ororo unavailable while resolving {Kind} {Id}: {Error}", kind, id, global::Ororo.Client.Redaction.Redact(ex.Message));
            return new ResolveResult(null, ResolveError.Unavailable);
        }

        var url = Choose(info, quality);
        if (progressiveOnly && url is not null && url.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            url = Choose(info, PlaybackQuality.Best);
            url = url is not null && url.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? null : url;
        }

        return url is null ? new ResolveResult(null, ResolveError.NotFound) : new ResolveResult(url, ResolveError.None);
    }

    /// <summary>Picks the URL for a quality setting.</summary>
    /// <param name="info">Playback details.</param>
    /// <param name="quality">The quality setting.</param>
    /// <returns>The URL, or null if none is usable.</returns>
    public static Uri? Choose(PlaybackInfo info, PlaybackQuality quality)
    {
        var mp4 = ParseHttp(info.DownloadUrl);
        var hls = ParseHttp(info.Url);
        switch (quality)
        {
            case PlaybackQuality.Adaptive:
                return hls ?? mp4;
            case PlaybackQuality.Best:
                return mp4 ?? hls;
        }

        var cap = quality switch
        {
            PlaybackQuality.Max1080 => 1080,
            PlaybackQuality.Max720 => 720,
            _ => 480,
        };

        if (mp4 is null)
        {
            return hls;
        }

        var best = ResolutionOf(mp4);
        if (best is null || best <= cap)
        {
            return mp4;
        }

        var available = AvailableResolutions(info).Where(r => r <= cap).OrderDescending().ToList();
        if (available.Count == 0)
        {
            // Nothing at or below the cap is listed: the lowest HLS rendition is the closest we can do.
            return hls ?? mp4;
        }

        if (!TokenCoversSiblingFiles(mp4))
        {
            return hls ?? mp4;
        }

        var swapped = SwapResolution(mp4, best.Value, available[0]);
        return swapped ?? hls ?? mp4;
    }

    /// <summary>The resolution in a progressive file name (<c>…_1080p.mp4</c>).</summary>
    /// <param name="url">The URL.</param>
    /// <returns>The vertical resolution, or null.</returns>
    public static int? ResolutionOf(Uri url)
    {
        var m = ResolutionRegex().Match(url.AbsolutePath);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Whether the WMSAuth token signs only the directory part of the path (its <c>strm_len</c> stops before the
    /// file name), so the same token is valid for the other resolutions in that folder.
    /// </summary>
    /// <param name="url">The signed URL.</param>
    /// <returns>True if sibling files are covered.</returns>
    public static bool TokenCoversSiblingFiles(Uri url)
    {
        var token = HttpUtility.ParseQueryString(url.Query)["wmsAuthSign"];
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        string decoded;
        try
        {
            var padded = token.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
        }
        catch (FormatException)
        {
            return false;
        }

        var parts = HttpUtility.ParseQueryString(decoded);
        if (!int.TryParse(parts["strm_len"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var len) || len <= 0)
        {
            return false;
        }

        var path = url.AbsolutePath;
        var lastSlash = path.LastIndexOf('/');
        // Nimble counts strm_len over the path without the leading slash.
        return len <= lastSlash;
    }

    private static IEnumerable<int> AvailableResolutions(PlaybackInfo info)
    {
        foreach (var key in info.Versions?.Keys ?? Enumerable.Empty<string>())
        {
            var m = VersionKeyRegex().Match(key);
            if (m.Success)
            {
                yield return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            }
        }
    }

    private static Uri? SwapResolution(Uri url, int from, int to)
    {
        var path = url.AbsolutePath;
        var token = "_" + from.ToString(CultureInfo.InvariantCulture) + "p.mp4";
        var idx = path.LastIndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        var newPath = path[..idx] + "_" + to.ToString(CultureInfo.InvariantCulture) + "p.mp4" + path[(idx + token.Length)..];
        var builder = new UriBuilder(url) { Path = newPath };
        return builder.Uri;
    }

    private static Uri? ParseHttp(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u : null;

    [GeneratedRegex(@"_(\d{3,4})p\.mp4$", RegexOptions.IgnoreCase)]
    private static partial Regex ResolutionRegex();

    [GeneratedRegex(@"^(\d{3,4})p$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionKeyRegex();
}
