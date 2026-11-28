using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ororo.Client.Errors;
using Ororo.Client.Models;

namespace Ororo.Client;

/// <summary>
/// Ororo API v2 client: Basic login, domain failover, throttling and retries, lenient JSON.
/// </summary>
public sealed class OroroClient : IOroroClient
{
    /// <summary>A show id used for the login test (any small show works; a 404 falls back to a movie).</summary>
    internal const int LoginProbeShowId = 1713;

    /// <summary>A movie id used as the login-test fallback.</summary>
    internal const int LoginProbeMovieId = 7578;

    private static readonly JsonSerializerOptions Json = CreateJsonOptions();

    private readonly Func<HttpClient> _httpFactory;
    private readonly Func<OroroCredentials> _credentials;
    private readonly OroroClientOptions _options;
    private readonly DomainSelector _domains;
    private readonly RequestThrottle _throttle;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="OroroClient"/> class.</summary>
    /// <param name="httpFactory">Creates the HttpClient (normally <c>IHttpClientFactory.CreateClient("Ororo")</c>).</param>
    /// <param name="credentials">Reads the current login.</param>
    /// <param name="options">Options.</param>
    /// <param name="domains">Domain selector.</param>
    /// <param name="throttle">Request throttle.</param>
    /// <param name="logger">Logger.</param>
    public OroroClient(
        Func<HttpClient> httpFactory,
        Func<OroroCredentials> credentials,
        OroroClientOptions options,
        DomainSelector domains,
        RequestThrottle throttle,
        ILogger<OroroClient> logger)
    {
        _httpFactory = httpFactory;
        _credentials = credentials;
        _options = options;
        _domains = domains;
        _throttle = throttle;
        _logger = logger;
    }

    /// <summary>Gets the JSON options used for API responses.</summary>
    public static JsonSerializerOptions JsonOptions => Json;

    /// <inheritdoc />
    public async Task<IReadOnlyList<Movie>> GetMoviesAsync(CancellationToken cancellationToken)
    {
        var list = await GetJsonAsync<MovieList>("movies", _options.CatalogTimeout, null, cancellationToken).ConfigureAwait(false);
        return (list.Movies ?? []).Where(m => m is not null && m.Id > 0).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Show>> GetShowsAsync(CancellationToken cancellationToken)
    {
        var list = await GetJsonAsync<ShowList>("shows", _options.CatalogTimeout, null, cancellationToken).ConfigureAwait(false);
        return (list.Shows ?? []).Where(s => s is not null && s.Id > 0).ToList();
    }

    /// <inheritdoc />
    public async Task<ShowDetail> GetShowAsync(int id, CancellationToken cancellationToken)
    {
        var show = await GetJsonAsync<ShowDetail>(Path("shows", id), _options.DefaultTimeout, null, cancellationToken).ConfigureAwait(false);
        show.Episodes = (show.Episodes ?? []).Where(e => e is not null && e.Id > 0).ToList();
        return show;
    }

    /// <inheritdoc />
    public Task<PlaybackInfo> GetMovieAsync(int id, CancellationToken cancellationToken) =>
        GetJsonAsync<PlaybackInfo>(Path("movies", id), _options.DefaultTimeout, null, cancellationToken);

    /// <inheritdoc />
    public Task<PlaybackInfo> GetEpisodeAsync(int id, CancellationToken cancellationToken) =>
        GetJsonAsync<PlaybackInfo>(Path("episodes", id), _options.DefaultTimeout, null, cancellationToken);

    /// <inheritdoc />
    public Task<byte[]> DownloadAsync(Uri url, CancellationToken cancellationToken)
    {
        if (!url.IsAbsoluteUri || !_options.IsTrustedHost(url))
        {
            throw new ArgumentException("Only Ororo hosts may be fetched with the account login.", nameof(url));
        }

        return SendAsync(
            [url],
            url.AbsolutePath,
            _options.DefaultTimeout,
            null,
            static async (response, ct) => await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false),
            failover: false,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<LoginTestResult> TestLoginAsync(OroroCredentials? credentials, CancellationToken cancellationToken)
    {
        var creds = credentials ?? _credentials();
        if (!creds.IsComplete)
        {
            return new LoginTestResult(LoginTestStatus.NotConfigured, "Enter your Ororo email and password first.");
        }

        try
        {
            try
            {
                await GetJsonAsync<JsonElement>(Path("shows", LoginProbeShowId), _options.DefaultTimeout, creds, cancellationToken).ConfigureAwait(false);
            }
            catch (OroroNotFoundException)
            {
                try
                {
                    await GetJsonAsync<JsonElement>(Path("movies", LoginProbeMovieId), _options.DefaultTimeout, creds, cancellationToken).ConfigureAwait(false);
                }
                catch (OroroNotFoundException)
                {
                    // Both probe titles are gone, but Ororo answers 401 before 404 when the login is wrong.
                }
            }

            return new LoginTestResult(LoginTestStatus.Ok, "Login OK.");
        }
        catch (OroroAuthException ex)
        {
            return new LoginTestResult(LoginTestStatus.AuthFailed, ex.Message);
        }
        catch (OroroQuotaException ex)
        {
            return new LoginTestResult(LoginTestStatus.QuotaOrFreePlan, ex.Message);
        }
        catch (OroroUnavailableException ex)
        {
            return new LoginTestResult(LoginTestStatus.Unavailable, ex.Message);
        }
    }

    private static string Path(string kind, int id) => kind + "/" + id.ToString(CultureInfo.InvariantCulture);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };

        // Every string field: "" becomes null, numbers and booleans become strings.
        o.Converters.Add(new LenientStringConverter());
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    private static TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var ra = response.Headers.RetryAfter;
        if (ra is null)
        {
            return null;
        }

        if (ra.Delta is { } delta)
        {
            return delta;
        }

        if (ra.Date is { } date)
        {
            var d = date - DateTimeOffset.UtcNow;
            return d > TimeSpan.Zero ? d : TimeSpan.Zero;
        }

        return null;
    }

    private Task<T> GetJsonAsync<T>(string path, TimeSpan timeout, OroroCredentials? credentials, CancellationToken cancellationToken)
    {
        var candidates = _domains.GetCandidates();
        var urls = candidates.Select(b => new Uri(b, path)).ToList();
        return SendAsync(
            urls,
            "/" + path,
            timeout,
            credentials,
            static async (response, ct) =>
            {
                var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    try
                    {
                        var value = await JsonSerializer.DeserializeAsync<T>(stream, Json, ct).ConfigureAwait(false);
                        return value ?? throw new OroroUnavailableException("Ororo returned an empty response.");
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
                    {
                        // The JSON path (e.g. $.movies[11].backdrop_url) says where; values are never included.
                        var where = (ex as JsonException ?? ex.InnerException as JsonException)?.Path;
                        throw new OroroUnavailableException(
                            "Ororo returned a response this plugin couldn't read" + (where is null ? "." : " at " + where + "."), ex);
                    }
                }
            },
            failover: true,
            cancellationToken,
            candidates);
    }

    private async Task<T> SendAsync<T>(
        IReadOnlyList<Uri> urls,
        string logPath,
        TimeSpan timeout,
        OroroCredentials? credentials,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read,
        bool failover,
        CancellationToken cancellationToken,
        IReadOnlyList<Uri>? baseUrls = null)
    {
        var creds = credentials ?? _credentials();
        if (!creds.IsComplete)
        {
            throw new OroroAuthException();
        }

        var auth = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(creds.Username + ":" + creds.Password)));

        Exception? lastError = null;
        for (var u = 0; u < urls.Count; u++)
        {
            var url = urls[u];
            var baseUrl = baseUrls is not null && u < baseUrls.Count ? baseUrls[u] : null;
            for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TimeSpan? retryAfter = null;
                string? retryReason = null;
                try
                {
                    var outcome = await _throttle.RunAsync(
                        async ct =>
                        {
                            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            timeoutCts.CancelAfter(timeout);
                            using var request = new HttpRequestMessage(HttpMethod.Get, url);
                            request.Headers.Authorization = auth;
                            request.Headers.Accept.ParseAdd("application/json");
                            request.Headers.UserAgent.ParseAdd(_options.UserAgent);
                            var http = _httpFactory();
                            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
                            if (baseUrl is not null)
                            {
                                _domains.MarkGood(baseUrl);
                            }

                            var status = (int)response.StatusCode;
                            _logger.LogDebug("Ororo GET {Path} -> {Status}", logPath, status);
                            if (response.IsSuccessStatusCode)
                            {
                                return (Ok: true, Value: await read(response, timeoutCts.Token).ConfigureAwait(false), Status: status, RetryAfter: (TimeSpan?)null);
                            }

                            return response.StatusCode switch
                            {
                                HttpStatusCode.Unauthorized => throw new OroroAuthException(),
                                HttpStatusCode.PaymentRequired => throw new OroroQuotaException(),
                                HttpStatusCode.NotFound => throw new OroroNotFoundException(logPath),
                                _ => (Ok: false, Value: default(T)!, Status: status, RetryAfter: GetRetryAfter(response)),
                            };
                        },
                        cancellationToken).ConfigureAwait(false);

                    if (outcome.Ok)
                    {
                        return outcome.Value;
                    }

                    if (outcome.Status != 429 && outcome.Status < 500)
                    {
                        throw new OroroUnavailableException($"Ororo returned HTTP {outcome.Status} for {logPath}.");
                    }

                    retryReason = "HTTP " + outcome.Status.ToString(CultureInfo.InvariantCulture);
                    retryAfter = outcome.RetryAfter;
                    lastError = new OroroUnavailableException($"Ororo returned {retryReason} for {logPath}.");
                }
                catch (HttpRequestException ex) when (ex.StatusCode is null)
                {
                    // Network failure: this domain is unreachable. Fail over to the next one.
                    _logger.LogDebug("Ororo GET {Path}: network error on {Host}: {Error}", logPath, url.Host, Redaction.Redact(ex.Message));
                    lastError = ex;
                    if (baseUrl is not null)
                    {
                        _domains.MarkBad(baseUrl);
                    }

                    break;
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    retryReason = "timeout";
                    lastError = ex;
                }
                catch (JsonException ex)
                {
                    throw new OroroUnavailableException("Ororo returned a response that isn't valid JSON.", ex);
                }

                if (attempt < _options.MaxAttempts)
                {
                    var delay = _throttle.GetBackoff(attempt, retryAfter);
                    _logger.LogDebug("Ororo GET {Path}: {Reason}, retrying in {Delay} ms", logPath, retryReason, (int)delay.TotalMilliseconds);
                    await _throttle.DelayAsync(delay, cancellationToken).ConfigureAwait(false);
                }
                else if (retryReason == "timeout" && baseUrl is not null)
                {
                    // Repeated timeouts: treat the domain as unreachable and try the next one.
                    _domains.MarkBad(baseUrl);
                    break;
                }
                else
                {
                    throw new OroroUnavailableException($"Ororo is unavailable ({retryReason}) for {logPath} after {_options.MaxAttempts} attempts.", lastError);
                }
            }

            if (!failover)
            {
                break;
            }
        }

        throw new OroroUnavailableException(
            $"Ororo could not be reached for {logPath}: {Redaction.Redact(lastError?.Message ?? "no domain answered")}",
            lastError);
    }
}
