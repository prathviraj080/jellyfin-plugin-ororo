using Jellyfin.Plugin.Ororo.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>
/// <c>GET|HEAD /Ororo/Play/{kind}/{id}?v=1&amp;sig=…</c>: checks the signature, then either streams the Ororo file through
/// Jellyfin (proxy) or 302-redirects to a fresh signed Ororo URL (§7.6.4). Anonymous, because players fetch .strm URLs
/// without Jellyfin auth.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("Ororo/Play")]
public sealed class PlayController : ControllerBase
{
    private readonly UrlSigner _signer;
    private readonly StreamResolver _resolver;
    private readonly PlaybackCache _cache;
    private readonly StreamProxy? _proxy;
    private readonly PlayRateLimiter _limiter;
    private readonly IPluginContext _context;
    private readonly IServerUrlProvider? _urls;

    /// <summary>Initializes a new instance of the <see cref="PlayController"/> class.</summary>
    /// <param name="signer">URL signer.</param>
    /// <param name="resolver">Stream resolver.</param>
    /// <param name="cache">Playback cache.</param>
    /// <param name="proxy">Stream proxy (null: redirect only).</param>
    /// <param name="limiter">Rate limiter.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="urls">Base URL provider (for Auto delivery).</param>
    public PlayController(UrlSigner signer, StreamResolver resolver, PlaybackCache cache, StreamProxy? proxy, PlayRateLimiter limiter, IPluginContext context, IServerUrlProvider? urls)
    {
        _signer = signer;
        _resolver = resolver;
        _cache = cache;
        _proxy = proxy;
        _limiter = limiter;
        _context = context;
        _urls = urls;
    }

    /// <summary>Delivers the stream.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The Ororo id.</param>
    /// <param name="v">Signature scheme version.</param>
    /// <param name="sig">Signature.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The stream (200/206), a 302, or an error status with an empty body.</returns>
    [HttpGet("{kind}/{id}")]
    [HttpHead("{kind}/{id}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Play(
        [FromRoute] string kind,
        [FromRoute] string id,
        [FromQuery] string? v,
        [FromQuery] string? sig,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        if (!int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var numericId)
            || !_signer.Verify(kind, numericId, v, sig))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // Only requests that would call Ororo count: a proxied film makes many range requests (every seek), all cached.
        if (!_cache.IsCached(kind, numericId) && !_limiter.TryAcquire(HttpContext.Connection.RemoteIpAddress))
        {
            Response.Headers.RetryAfter = "60";
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var config = _context.Configuration;
        var proxy = _proxy is not null && UseProxy(config);
        for (var attempt = 1; ; attempt++)
        {
            var result = await _resolver.ResolveAsync(kind, numericId, config.Quality, proxy, cancellationToken).ConfigureAwait(false);
            if (!result.Ok)
            {
                return StatusCode(ErrorStatus(result.Error));
            }

            if (!proxy)
            {
                // OriginalString keeps Ororo's token byte-for-byte (AbsoluteUri may re-escape it).
                return Redirect(result.Url!.OriginalString);
            }

            var proxied = await _proxy!.ProxyAsync(result.Url!, HttpContext, cancellationToken).ConfigureAwait(false);
            if (proxied.Started)
            {
                return new EmptyResult();
            }

            if (proxied.TokenRejected && attempt == 1)
            {
                // The cached signed URL went stale: get a fresh one once.
                _cache.Invalidate(kind, numericId);
                continue;
            }

            return StatusCode(proxied.UpstreamStatus == 404 ? StatusCodes.Status404NotFound : StatusCodes.Status502BadGateway);
        }
    }

    private static int ErrorStatus(ResolveError error) => error switch
    {
        ResolveError.AuthFailed => StatusCodes.Status502BadGateway,
        ResolveError.Quota => StatusCodes.Status402PaymentRequired,
        ResolveError.NotFound => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status503ServiceUnavailable,
    };

    private bool UseProxy(PluginConfiguration config) => config.Delivery switch
    {
        PlaybackDelivery.Proxy => true,
        PlaybackDelivery.Redirect => false,
        _ => !(_urls?.GetBaseUrl() ?? string.Empty).StartsWith("https://", StringComparison.OrdinalIgnoreCase),
    };
}
