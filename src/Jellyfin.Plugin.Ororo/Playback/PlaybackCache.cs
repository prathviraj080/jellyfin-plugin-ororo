using System.Collections.Concurrent;
using Ororo.Client;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>
/// Caches movie/episode playback details for 6 hours (Ororo's tokens last 32 h), with one in-flight fetch per
/// key. Holds signed URLs, so it lives only in memory.
/// </summary>
public sealed class PlaybackCache
{
    /// <summary>How long entries stay valid.</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromHours(6);

    private const int MaxEntries = 2000;

    private readonly IOroroClient _client;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<(string Kind, int Id), Entry> _entries = new();

    /// <summary>Initializes a new instance of the <see cref="PlaybackCache"/> class.</summary>
    /// <param name="client">The Ororo client.</param>
    /// <param name="time">Time source.</param>
    public PlaybackCache(IOroroClient client, TimeProvider? time = null)
    {
        _client = client;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Gets the number of cached entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Gets playback details, from cache when fresh.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The details.</returns>
    public async Task<PlaybackInfo> GetAsync(string kind, int id, CancellationToken cancellationToken)
    {
        var key = (kind, id);
        var now = _time.GetUtcNow();
        var entry = _entries.GetOrAdd(key, k => new Entry(Fetch(k), now + Ttl));
        if (entry.Expires <= now)
        {
            _entries.TryRemove(KeyValuePair.Create(key, entry));
            entry = _entries.GetOrAdd(key, k => new Entry(Fetch(k), now + Ttl));
        }

        Trim();
        try
        {
            return await entry.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never cache failures: the next request fetches again.
            _entries.TryRemove(KeyValuePair.Create(key, entry));
            throw;
        }
    }

    /// <summary>Whether a successful, unexpired entry is cached (a request would not reach Ororo).</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="id">The id.</param>
    /// <returns>True if cached.</returns>
    public bool IsCached(string kind, int id) =>
        _entries.TryGetValue((kind, id), out var e) && e.Expires > _time.GetUtcNow() && e.Task.IsCompletedSuccessfully;

    /// <summary>Drops a cached entry (e.g. after Ororo rejected its URL).</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="id">The id.</param>
    public void Invalidate(string kind, int id) => _entries.TryRemove((kind, id), out _);

    /// <summary>Drops everything (e.g. after the login changed).</summary>
    public void Clear() => _entries.Clear();

    private Task<PlaybackInfo> Fetch((string Kind, int Id) key) =>
        key.Kind == PlayKind.Movie
            ? _client.GetMovieAsync(key.Id, CancellationToken.None)
            : _client.GetEpisodeAsync(key.Id, CancellationToken.None);

    private void Trim()
    {
        if (_entries.Count <= MaxEntries)
        {
            return;
        }

        var now = _time.GetUtcNow();
        foreach (var kv in _entries)
        {
            if (kv.Value.Expires <= now || kv.Value.Task.IsFaulted)
            {
                _entries.TryRemove(kv);
            }
        }

        if (_entries.Count > MaxEntries)
        {
            foreach (var kv in _entries.OrderBy(e => e.Value.Expires).Take(_entries.Count - MaxEntries))
            {
                _entries.TryRemove(kv);
            }
        }
    }

    private sealed record Entry(Task<PlaybackInfo> Task, DateTimeOffset Expires);
}
