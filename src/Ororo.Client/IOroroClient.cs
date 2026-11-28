using Ororo.Client.Models;

namespace Ororo.Client;

/// <summary>Outcome of <see cref="IOroroClient.TestLoginAsync"/>.</summary>
public enum LoginTestStatus
{
    /// <summary>Login accepted.</summary>
    Ok,

    /// <summary>No login configured.</summary>
    NotConfigured,

    /// <summary>HTTP 401.</summary>
    AuthFailed,

    /// <summary>HTTP 402: free plan or quota used up.</summary>
    QuotaOrFreePlan,

    /// <summary>Ororo couldn't be reached.</summary>
    Unavailable,
}

/// <summary>Result of a login test.</summary>
/// <param name="Status">The status.</param>
/// <param name="Message">A human-readable, secret-free message.</param>
public sealed record LoginTestResult(LoginTestStatus Status, string Message)
{
    /// <summary>Gets a value indicating whether the login works.</summary>
    public bool Ok => Status == LoginTestStatus.Ok;
}

/// <summary>Ororo.tv API v2 client.</summary>
public interface IOroroClient
{
    /// <summary>Gets the whole movie catalogue.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>All movies.</returns>
    Task<IReadOnlyList<Movie>> GetMoviesAsync(CancellationToken cancellationToken);

    /// <summary>Gets the whole show catalogue.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>All shows.</returns>
    Task<IReadOnlyList<Show>> GetShowsAsync(CancellationToken cancellationToken);

    /// <summary>Gets one show with its episodes.</summary>
    /// <param name="id">Show id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The show.</returns>
    Task<ShowDetail> GetShowAsync(int id, CancellationToken cancellationToken);

    /// <summary>Gets a movie's playback details (signed URLs: secrets).</summary>
    /// <param name="id">Movie id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Playback info.</returns>
    Task<PlaybackInfo> GetMovieAsync(int id, CancellationToken cancellationToken);

    /// <summary>Gets an episode's playback details (signed URLs: secrets).</summary>
    /// <param name="id">Episode id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Playback info.</returns>
    Task<PlaybackInfo> GetEpisodeAsync(int id, CancellationToken cancellationToken);

    /// <summary>Downloads a file (e.g. a subtitle) from an Ororo host, with the account login.</summary>
    /// <param name="url">Absolute URL on an Ororo host.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The bytes.</returns>
    Task<byte[]> DownloadAsync(Uri url, CancellationToken cancellationToken);

    /// <summary>Tests a login with the smallest call available.</summary>
    /// <param name="credentials">Credentials to test, or null for the configured ones.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    Task<LoginTestResult> TestLoginAsync(OroroCredentials? credentials, CancellationToken cancellationToken);

    // Future: Ororo's API has no favourites, watch-history or account endpoint (checked 2026-11-28).
    // If one appears, add e.g. GetFavoritesAsync()/SetFavoriteAsync(kind, id, bool) here.
}
