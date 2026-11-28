using System.Collections.Concurrent;
using System.Net;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>
/// Fixed-window rate limit per remote IP: 30 requests a minute by default. Loopback is exempt: those requests come from
/// Jellyfin itself (its stream pass-through and ffprobe, for every user and every seek), and still need a valid signature.
/// </summary>
public sealed class PlayRateLimiter
{
    private readonly int _limit;
    private readonly TimeSpan _window;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="PlayRateLimiter"/> class.</summary>
    /// <param name="limit">Requests per window.</param>
    /// <param name="window">Window length.</param>
    /// <param name="time">Time source.</param>
    public PlayRateLimiter(int limit = 30, TimeSpan? window = null, TimeProvider? time = null)
    {
        _limit = limit;
        _window = window ?? TimeSpan.FromMinutes(1);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Counts a request; returns false when the IP is over its limit.</summary>
    /// <param name="remote">The remote address (null counts as one shared "unknown" client).</param>
    /// <returns>True if allowed.</returns>
    public bool TryAcquire(IPAddress? remote)
    {
        if (remote is not null && IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
        {
            return true;
        }

        var key = remote is null ? "unknown" : (remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote).ToString();
        var now = _time.GetUtcNow();
        var allowed = false;
        _windows.AddOrUpdate(
            key,
            _ =>
            {
                allowed = true;
                return new Window(now, 1);
            },
            (_, w) =>
            {
                if (now - w.Start >= _window)
                {
                    allowed = true;
                    return new Window(now, 1);
                }

                allowed = w.Count < _limit;
                return allowed ? w with { Count = w.Count + 1 } : w;
            });

        if (_windows.Count > 10_000)
        {
            foreach (var kv in _windows)
            {
                if (now - kv.Value.Start >= _window)
                {
                    _windows.TryRemove(kv);
                }
            }
        }

        return allowed;
    }

    private sealed record Window(DateTimeOffset Start, int Count);
}
