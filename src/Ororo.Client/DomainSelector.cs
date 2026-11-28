namespace Ororo.Client;

/// <summary>
/// Chooses the API base URL: last good first, then the others. A domain with a network failure is
/// tried last for 10 minutes. Thread-safe.
/// </summary>
public sealed class DomainSelector
{
    private static readonly TimeSpan BadFor = TimeSpan.FromMinutes(10);

    private readonly IReadOnlyList<Uri> _baseUrls;
    private readonly TimeProvider _time;
    private readonly Dictionary<Uri, DateTimeOffset> _badUntil = new();
    private readonly Lock _lock = new();
    private Uri _active;
    private Func<string?>? _lastGoodHost;

    /// <summary>Initializes a new instance of the <see cref="DomainSelector"/> class.</summary>
    /// <param name="baseUrls">Base URLs in preference order.</param>
    /// <param name="time">Time source.</param>
    /// <param name="lastGoodHost">The host that last worked (persisted by the caller), or null.</param>
    public DomainSelector(IReadOnlyList<Uri> baseUrls, TimeProvider? time = null, string? lastGoodHost = null)
        : this(baseUrls, time, lastGoodHost is null ? null : () => lastGoodHost)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DomainSelector"/> class.</summary>
    /// <param name="baseUrls">Base URLs in preference order.</param>
    /// <param name="time">Time source.</param>
    /// <param name="lastGoodHost">Returns the host that last worked; called once, on first use.</param>
    public DomainSelector(IReadOnlyList<Uri> baseUrls, TimeProvider? time, Func<string?>? lastGoodHost)
    {
        if (baseUrls is null || baseUrls.Count == 0)
        {
            throw new ArgumentException("At least one base URL is required.", nameof(baseUrls));
        }

        _baseUrls = baseUrls;
        _time = time ?? TimeProvider.System;
        _active = baseUrls[0];
        _lastGoodHost = lastGoodHost;
    }

    /// <summary>Raised when a different domain becomes the last good one. The argument is the host name.</summary>
    public event EventHandler<string>? ActiveChanged;

    /// <summary>Gets the current preferred base URL.</summary>
    public Uri Active
    {
        get
        {
            lock (_lock)
            {
                ApplyLastGood();
                return _active;
            }
        }
    }

    /// <summary>Gets the base URLs in the order to try them now.</summary>
    /// <returns>Ordered base URLs: healthy ones (active first), then recently failed ones.</returns>
    public IReadOnlyList<Uri> GetCandidates()
    {
        lock (_lock)
        {
            ApplyLastGood();
            var now = _time.GetUtcNow();
            var ordered = new List<Uri> { _active };
            ordered.AddRange(_baseUrls.Where(u => u != _active));
            return ordered
                .OrderBy(u => _badUntil.TryGetValue(u, out var until) && until > now ? 1 : 0)
                .ToList();
        }
    }

    /// <summary>Records a network failure for <paramref name="baseUrl"/>.</summary>
    /// <param name="baseUrl">The base URL that failed.</param>
    public void MarkBad(Uri baseUrl)
    {
        lock (_lock)
        {
            _badUntil[baseUrl] = _time.GetUtcNow() + BadFor;
        }
    }

    /// <summary>Records that <paramref name="baseUrl"/> answered (any HTTP status counts).</summary>
    /// <param name="baseUrl">The base URL that answered.</param>
    public void MarkGood(Uri baseUrl)
    {
        bool changed;
        lock (_lock)
        {
            ApplyLastGood();
            _badUntil.Remove(baseUrl);
            changed = _active != baseUrl;
            _active = baseUrl;
        }

        if (changed)
        {
            ActiveChanged?.Invoke(this, baseUrl.Host);
        }
    }

    private void ApplyLastGood()
    {
        if (_lastGoodHost is null)
        {
            return;
        }

        string? host;
        try
        {
            host = _lastGoodHost();
        }
        catch (InvalidOperationException)
        {
            return; // not available yet (plugin still loading): try again next time
        }

        _lastGoodHost = null;

        _active = _baseUrls.FirstOrDefault(u => string.Equals(u.Host, host, StringComparison.OrdinalIgnoreCase)) ?? _active;
    }
}
