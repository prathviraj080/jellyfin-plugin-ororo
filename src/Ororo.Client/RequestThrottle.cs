namespace Ororo.Client;

/// <summary>
/// Keeps the plugin polite to Ororo: at most <see cref="MaxConcurrency"/> requests in flight, a minimum gap
/// between request starts, and exponential backoff with jitter (honouring <c>Retry-After</c>).
/// </summary>
public sealed class RequestThrottle : IDisposable
{
    private readonly SemaphoreSlim _gate;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private readonly TimeProvider _time;
    private DateTimeOffset _lastStart = DateTimeOffset.MinValue;

    /// <summary>Initializes a new instance of the <see cref="RequestThrottle"/> class.</summary>
    /// <param name="maxConcurrency">Maximum requests in flight.</param>
    /// <param name="minInterval">Minimum time between request starts.</param>
    /// <param name="baseBackoff">Backoff for the first retry; doubles per attempt.</param>
    /// <param name="time">Time source.</param>
    public RequestThrottle(int maxConcurrency = 2, TimeSpan? minInterval = null, TimeSpan? baseBackoff = null, TimeProvider? time = null)
    {
        if (maxConcurrency < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrency));
        }

        MaxConcurrency = maxConcurrency;
        MinInterval = minInterval ?? TimeSpan.FromMilliseconds(250);
        BaseBackoff = baseBackoff ?? TimeSpan.FromSeconds(1);
        _time = time ?? TimeProvider.System;
        _gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
    }

    /// <summary>Gets the maximum number of requests in flight.</summary>
    public int MaxConcurrency { get; }

    /// <summary>Gets the minimum interval between request starts.</summary>
    public TimeSpan MinInterval { get; }

    /// <summary>Gets the base backoff.</summary>
    public TimeSpan BaseBackoff { get; }

    /// <summary>Gets the longest wait honoured from a <c>Retry-After</c> header.</summary>
    public static TimeSpan MaxRetryAfter { get; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets the number of requests currently in flight (for tests and diagnostics).</summary>
    public int InFlight => MaxConcurrency - _gate.CurrentCount;

    /// <summary>Runs <paramref name="operation"/> inside the concurrency gate, after the minimum interval.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="operation">The request.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WaitForStartSlotAsync(cancellationToken).ConfigureAwait(false);
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Computes the wait before retry number <paramref name="attempt"/> (1-based).</summary>
    /// <param name="attempt">The attempt that just failed, starting at 1.</param>
    /// <param name="retryAfter">The server's Retry-After, if any.</param>
    /// <returns>How long to wait.</returns>
    public TimeSpan GetBackoff(int attempt, TimeSpan? retryAfter)
    {
        if (retryAfter is { } ra && ra > TimeSpan.Zero)
        {
            return ra > MaxRetryAfter ? MaxRetryAfter : ra;
        }

        var exp = BaseBackoff.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1));
        var jitter = Random.Shared.NextDouble() * BaseBackoff.TotalMilliseconds;
        return TimeSpan.FromMilliseconds(exp + jitter);
    }

    /// <summary>Waits for <paramref name="delay"/> using the throttle's time source.</summary>
    /// <param name="delay">The delay.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, _time, cancellationToken);

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
        _startLock.Dispose();
    }

    private async Task WaitForStartSlotAsync(CancellationToken cancellationToken)
    {
        await _startLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            var next = _lastStart == DateTimeOffset.MinValue ? now : _lastStart + MinInterval;
            if (next > now)
            {
                await Task.Delay(next - now, _time, cancellationToken).ConfigureAwait(false);
            }

            _lastStart = _time.GetUtcNow();
        }
        finally
        {
            _startLock.Release();
        }
    }
}
