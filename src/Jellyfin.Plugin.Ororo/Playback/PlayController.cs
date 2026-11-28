using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>
/// <c>GET|HEAD /Ororo/Play/{kind}/{id}?v=1&amp;sig=…</c>: checks the signature and 302-redirects to a fresh
/// signed Ororo stream URL (§7.6.4). Anonymous, because players fetch .strm URLs without Jellyfin auth.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("Ororo/Play")]
public sealed class PlayController : ControllerBase
{
    private readonly UrlSigner _signer;
    private readonly StreamResolver _resolver;
    private readonly PlayRateLimiter _limiter;
    private readonly IPluginContext _context;

    /// <summary>Initializes a new instance of the <see cref="PlayController"/> class.</summary>
    /// <param name="signer">URL signer.</param>
    /// <param name="resolver">Stream resolver.</param>
    /// <param name="limiter">Rate limiter.</param>
    /// <param name="context">Plugin context.</param>
    public PlayController(UrlSigner signer, StreamResolver resolver, PlayRateLimiter limiter, IPluginContext context)
    {
        _signer = signer;
        _resolver = resolver;
        _limiter = limiter;
        _context = context;
    }

    /// <summary>Redirects to the stream.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The Ororo id.</param>
    /// <param name="v">Signature scheme version.</param>
    /// <param name="sig">Signature.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>302, or an error status with an empty body.</returns>
    [HttpGet("{kind}/{id}")]
    [HttpHead("{kind}/{id}")]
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

        if (!_limiter.TryAcquire(HttpContext.Connection.RemoteIpAddress))
        {
            Response.Headers.RetryAfter = "60";
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var result = await _resolver.ResolveAsync(kind, numericId, _context.Configuration.Quality, cancellationToken).ConfigureAwait(false);
        if (result.Ok)
        {
            // OriginalString keeps Ororo's token byte-for-byte (AbsoluteUri may re-escape it).
            return Redirect(result.Url!.OriginalString);
        }

        return StatusCode(result.Error switch
        {
            ResolveError.AuthFailed => StatusCodes.Status502BadGateway,
            ResolveError.Quota => StatusCodes.Status402PaymentRequired,
            ResolveError.NotFound => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status503ServiceUnavailable,
        });
    }
}
