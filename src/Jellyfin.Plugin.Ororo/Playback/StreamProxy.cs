using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Ororo.Client;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>Outcome of <see cref="StreamProxy.ProxyAsync"/>.</summary>
/// <param name="Started">Whether a response was started (headers sent): nothing else may be written then.</param>
/// <param name="UpstreamStatus">Ororo's status code, or 0 on a network failure.</param>
public sealed record ProxyResult(bool Started, int UpstreamStatus)
{
    /// <summary>Gets a value indicating whether Ororo rejected the signed URL (expired or revoked token).</summary>
    public bool TokenRejected => !Started && UpstreamStatus is 401 or 403 or 404 or 410;
}

/// <summary>
/// Streams an Ororo media URL through Jellyfin (§7.6.4 proxy mode). Range and If-Range pass through, the body is copied
/// in 80 KB chunks and never buffered. Needed because ExoPlayer clients (Wholphin, Jellyfin Android TV, Findroid) open the
/// .strm URL themselves and refuse a redirect from http (a home LAN) to Ororo's https CDN.
/// </summary>
public sealed class StreamProxy
{
    /// <summary>Name of the HttpClient used for streams (no Basic auth: the URL carries Ororo's token).</summary>
    public const string HttpClientName = "OroroStream";

    private static readonly string[] CopiedHeaders = ["Content-Type", "Content-Length", "Content-Range", "Accept-Ranges", "Last-Modified", "ETag"];

    private readonly IHttpClientFactory _factory;
    private readonly OroroClientOptions _options;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="StreamProxy"/> class.</summary>
    /// <param name="factory">HttpClient factory.</param>
    /// <param name="options">Client options (User-Agent, trusted hosts).</param>
    /// <param name="logger">Logger.</param>
    public StreamProxy(IHttpClientFactory factory, OroroClientOptions options, ILogger<StreamProxy> logger)
    {
        _factory = factory;
        _options = options;
        _logger = logger;
    }

    /// <summary>Proxies <paramref name="upstream"/> into the response of <paramref name="context"/>.</summary>
    /// <param name="upstream">The signed Ororo URL (a secret).</param>
    /// <param name="context">The player's request.</param>
    /// <param name="cancellationToken">Cancellation (the player going away).</param>
    /// <returns>The result.</returns>
    public async Task<ProxyResult> ProxyAsync(Uri upstream, HttpContext context, CancellationToken cancellationToken)
    {
        if (!_options.IsTrustedHost(upstream))
        {
            // Only ever fetch Ororo's own hosts: the endpoint must not become an open proxy.
            _logger.LogWarning("Ororo: refusing to proxy a stream from an unexpected host {Host}.", upstream.Host);
            return new ProxyResult(false, 0);
        }

        var isHead = HttpMethods.IsHead(context.Request.Method);
        using var request = new HttpRequestMessage(isHead ? HttpMethod.Head : HttpMethod.Get, upstream);
        foreach (var name in new[] { "Range", "If-Range" })
        {
            if (context.Request.Headers.TryGetValue(name, out var value) && value.Count > 0)
            {
                request.Headers.TryAddWithoutValidation(name, value.ToString());
            }
        }

        request.Headers.UserAgent.ParseAdd(_options.UserAgent);

        HttpResponseMessage response;
        try
        {
            response = await _factory.CreateClient(HttpClientName)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Ororo: stream request failed: {Error}", Redaction.Redact(ex.Message));
            return new ProxyResult(false, 0);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status is 401 or 403 or 404 or 410 || status >= 500)
            {
                _logger.LogDebug("Ororo: stream answered HTTP {Status}.", status);
                return new ProxyResult(false, status);
            }

            var outgoing = context.Response;
            outgoing.StatusCode = status;
            foreach (var name in CopiedHeaders)
            {
                if (response.Headers.TryGetValues(name, out var v) || response.Content.Headers.TryGetValues(name, out v))
                {
                    outgoing.Headers[name] = string.Join(", ", v);
                }
            }

            if (!outgoing.Headers.ContainsKey("Accept-Ranges"))
            {
                outgoing.Headers["Accept-Ranges"] = "bytes";
            }

            outgoing.Headers.CacheControl = "no-store";
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

            if (!isHead)
            {
                try
                {
                    var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await using (body.ConfigureAwait(false))
                    {
                        await body.CopyToAsync(outgoing.Body, 81920, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException)
                {
                    // The player stopped or seeked (it closes the connection): normal, not an error.
                    _logger.LogDebug("Ororo: stream copy ended early: {Error}", Redaction.Redact(ex.Message));
                }
            }
            else
            {
                await outgoing.StartAsync(cancellationToken).ConfigureAwait(false);
            }

            return new ProxyResult(true, status);
        }
    }
}
