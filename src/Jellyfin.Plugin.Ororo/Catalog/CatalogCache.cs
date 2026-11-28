using Ororo.Client;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Catalog;

/// <summary>
/// Holds the last fetched catalogue in memory for an hour so the settings page (preview, genres, search) doesn't
/// download 5 MB each time. The sync always fetches fresh.
/// </summary>
public sealed class CatalogCache : IDisposable
{
    /// <summary>How long a fetched catalogue is reused by the settings page.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    private readonly IOroroClient _client;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private (IReadOnlyList<Movie> Items, DateTimeOffset At)? _movies;
    private (IReadOnlyList<Show> Items, DateTimeOffset At)? _shows;

    /// <summary>Initializes a new instance of the <see cref="CatalogCache"/> class.</summary>
    /// <param name="client">The client.</param>
    /// <param name="time">Time source.</param>
    public CatalogCache(IOroroClient client, TimeProvider? time = null)
    {
        _client = client;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Gets the movie catalogue.</summary>
    /// <param name="refresh">Fetch even if cached.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The movies.</returns>
    public async Task<IReadOnlyList<Movie>> GetMoviesAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && _movies is { } m && _time.GetUtcNow() - m.At < MaxAge)
            {
                return m.Items;
            }

            var items = await _client.GetMoviesAsync(cancellationToken).ConfigureAwait(false);
            _movies = (items, _time.GetUtcNow());
            return items;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Gets the show catalogue.</summary>
    /// <param name="refresh">Fetch even if cached.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The shows.</returns>
    public async Task<IReadOnlyList<Show>> GetShowsAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && _shows is { } s && _time.GetUtcNow() - s.At < MaxAge)
            {
                return s.Items;
            }

            var items = await _client.GetShowsAsync(cancellationToken).ConfigureAwait(false);
            _shows = (items, _time.GetUtcNow());
            return items;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Forgets the cached catalogue (e.g. after a login change).</summary>
    public void Clear()
    {
        _movies = null;
        _shows = null;
    }

    /// <inheritdoc />
    public void Dispose() => _lock.Dispose();
}
