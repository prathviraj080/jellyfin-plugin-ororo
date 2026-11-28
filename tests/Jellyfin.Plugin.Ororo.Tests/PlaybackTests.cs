using System.Text;
using Jellyfin.Plugin.Ororo.Configuration;
using Jellyfin.Plugin.Ororo.Playback;
using Microsoft.Extensions.Logging.Abstractions;
using global::Ororo.Client.Errors;
using global::Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Tests;

public class UrlSignerTests
{
    private static readonly string Secret = ConfigMigrator.NewSecret();

    [Fact]
    public void Round_trip()
    {
        var s = new UrlSigner(() => Secret);
        var sig = s.Sign("movie", 7578);
        Assert.Equal(22, sig.Length);
        Assert.Matches("^[A-Za-z0-9_-]{22}$", sig);
        Assert.True(s.Verify("movie", 7578, "1", sig));
        Assert.Equal("http://h:8096/Ororo/Play/movie/7578?v=1&sig=" + sig, s.BuildPlayUrl("http://h:8096/", "movie", 7578));
    }

    [Fact]
    public void Rejects_tampering()
    {
        var s = new UrlSigner(() => Secret);
        var sig = s.Sign("movie", 7578);
        Assert.False(s.Verify("movie", 7579, "1", sig));
        Assert.False(s.Verify("episode", 7578, "1", sig));
        Assert.False(s.Verify("movie", 7578, "2", sig));
        Assert.False(s.Verify("movie", 7578, null, sig));
        Assert.False(s.Verify("movie", 7578, "1", null));
        Assert.False(s.Verify("movie", 7578, "1", ""));
        Assert.False(s.Verify("movie", 7578, "1", sig[..21]));
        Assert.False(s.Verify("movie", 7578, "1", sig + "A"));
        Assert.False(s.Verify("show", 7578, "1", sig));
        var flipped = (sig[0] == 'A' ? 'B' : 'A') + sig[1..];
        Assert.False(s.Verify("movie", 7578, "1", flipped));
        Assert.False(new UrlSigner(ConfigMigrator.NewSecret).Verify("movie", 7578, "1", sig));
    }

    [Fact]
    public void Uses_constant_time_comparison()
    {
        // Guard against a refactor to string equality.
        var source = File.ReadAllText(FindRepoFile("src/Jellyfin.Plugin.Ororo/Playback/UrlSigner.cs"));
        Assert.Contains("CryptographicOperations.FixedTimeEquals", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Fingerprint_changes_with_the_secret_and_hides_it()
    {
        var a = new UrlSigner(() => Secret).Fingerprint();
        Assert.Equal(a, new UrlSigner(() => Secret).Fingerprint());
        Assert.NotEqual(a, new UrlSigner(ConfigMigrator.NewSecret).Fingerprint());
        Assert.DoesNotContain(Secret, a, StringComparison.Ordinal);
    }

    internal static string FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative)))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new FileNotFoundException(relative), relative);
    }
}

public class StreamResolverTests
{
    private static PlaybackInfo MovieInfo() => FakeOroro.Load<PlaybackInfo>("movie_detail");

    [Fact]
    public void Best_is_the_progressive_mp4()
    {
        var url = StreamResolver.Choose(MovieInfo(), PlaybackQuality.Best)!;
        Assert.EndsWith("_1080p.mp4", url.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Adaptive_is_hls()
    {
        var url = StreamResolver.Choose(MovieInfo(), PlaybackQuality.Adaptive)!;
        Assert.EndsWith(".m3u8", url.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Cap_swaps_resolution_when_the_token_covers_the_folder()
    {
        var info = MovieInfo();
        Assert.True(StreamResolver.TokenCoversSiblingFiles(new Uri(info.DownloadUrl!)));
        var url = StreamResolver.Choose(info, PlaybackQuality.Max720)!;
        Assert.EndsWith("_720p.mp4", url.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("wmsAuthSign=", url.Query, StringComparison.Ordinal);
        Assert.EndsWith("_480p.mp4", StreamResolver.Choose(info, PlaybackQuality.Max480)!.AbsolutePath, StringComparison.Ordinal);
        Assert.EndsWith("_1080p.mp4", StreamResolver.Choose(info, PlaybackQuality.Max1080)!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Cap_falls_back_to_hls_when_the_token_covers_only_the_file()
    {
        var info = FakeOroro.Load<PlaybackInfo>("episode_detail"); // 720p best, strm_len covers the whole path
        Assert.False(StreamResolver.TokenCoversSiblingFiles(new Uri(info.DownloadUrl!)));
        Assert.EndsWith("_720p.mp4", StreamResolver.Choose(info, PlaybackQuality.Max720)!.AbsolutePath, StringComparison.Ordinal);
        Assert.EndsWith(".m3u8", StreamResolver.Choose(info, PlaybackQuality.Max480)!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_urls()
    {
        Assert.Null(StreamResolver.Choose(new PlaybackInfo(), PlaybackQuality.Best));
        var hlsOnly = new PlaybackInfo { Url = "https://x.ororo.tv/a.m3u8?wmsAuthSign=x" };
        Assert.Equal(hlsOnly.Url, StreamResolver.Choose(hlsOnly, PlaybackQuality.Best)!.OriginalString);
        Assert.Null(StreamResolver.Choose(new PlaybackInfo { DownloadUrl = "javascript:alert(1)" }, PlaybackQuality.Best));
    }

    [Fact]
    public async Task Resolve_caches_for_six_hours()
    {
        var ororo = FakeOroro.FromFixtures();
        var time = new ManualTime();
        var resolver = new StreamResolver(new PlaybackCache(ororo, time), NullLogger<StreamResolver>.Instance);
        Assert.True((await resolver.ResolveAsync("movie", 7578, PlaybackQuality.Best, default)).Ok);
        Assert.True((await resolver.ResolveAsync("movie", 7578, PlaybackQuality.Best, default)).Ok);
        Assert.Equal(1, ororo.PlaybackCalls);
        time.Now += TimeSpan.FromHours(6.1);
        await resolver.ResolveAsync("movie", 7578, PlaybackQuality.Best, default);
        Assert.Equal(2, ororo.PlaybackCalls);
    }

    [Fact]
    public async Task Resolve_maps_errors_and_does_not_cache_them()
    {
        var ororo = FakeOroro.FromFixtures();
        var resolver = new StreamResolver(new PlaybackCache(ororo), NullLogger<StreamResolver>.Instance);
        Assert.Equal(ResolveError.NotFound, (await resolver.ResolveAsync("movie", 1, PlaybackQuality.Best, default)).Error);
        Assert.Equal(ResolveError.NotFound, (await resolver.ResolveAsync("movie", 1, PlaybackQuality.Best, default)).Error);
        Assert.Equal(2, ororo.PlaybackCalls);

        foreach (var (ex, expected) in new (Exception, ResolveError)[]
                 {
                     (new OroroAuthException(), ResolveError.AuthFailed),
                     (new OroroQuotaException(), ResolveError.Quota),
                     (new OroroUnavailableException("x"), ResolveError.Unavailable),
                 })
        {
            var failing = new ThrowingOroro(ex);
            var r = new StreamResolver(new PlaybackCache(failing), NullLogger<StreamResolver>.Instance);
            Assert.Equal(expected, (await r.ResolveAsync("episode", 5, PlaybackQuality.Best, default)).Error);
        }
    }

    [Fact]
    public void Rate_limiter_allows_30_per_minute_per_ip()
    {
        var time = new ManualTime();
        var limiter = new PlayRateLimiter(30, TimeSpan.FromMinutes(1), time);
        var a = System.Net.IPAddress.Parse("192.168.1.10");
        var b = System.Net.IPAddress.Parse("192.168.1.11");
        for (var i = 0; i < 30; i++)
        {
            Assert.True(limiter.TryAcquire(a));
        }

        Assert.False(limiter.TryAcquire(a));
        Assert.True(limiter.TryAcquire(b));
        time.Now += TimeSpan.FromSeconds(61);
        Assert.True(limiter.TryAcquire(a));
        for (var i = 0; i < 100; i++)
        {
            Assert.True(limiter.TryAcquire(System.Net.IPAddress.Loopback)); // Jellyfin's own pass-through
        }
    }

    private sealed class ThrowingOroro : global::Ororo.Client.IOroroClient
    {
        private readonly Exception _ex;

        public ThrowingOroro(Exception ex) => _ex = ex;

        public Task<IReadOnlyList<Movie>> GetMoviesAsync(CancellationToken cancellationToken) => throw _ex;

        public Task<IReadOnlyList<Show>> GetShowsAsync(CancellationToken cancellationToken) => throw _ex;

        public Task<ShowDetail> GetShowAsync(int id, CancellationToken cancellationToken) => throw _ex;

        public Task<PlaybackInfo> GetMovieAsync(int id, CancellationToken cancellationToken) => Task.FromException<PlaybackInfo>(_ex);

        public Task<PlaybackInfo> GetEpisodeAsync(int id, CancellationToken cancellationToken) => Task.FromException<PlaybackInfo>(_ex);

        public Task<byte[]> DownloadAsync(Uri url, CancellationToken cancellationToken) => throw _ex;

        public Task<global::Ororo.Client.LoginTestResult> TestLoginAsync(global::Ororo.Client.OroroCredentials? credentials, CancellationToken cancellationToken) => throw _ex;
    }
}

public sealed class PlayControllerTests : IDisposable
{
    private readonly SyncHarness _h = new();

    public void Dispose() => _h.Dispose();

    private PlayController Controller(string ip = "192.168.1.20")
    {
        var resolver = new StreamResolver(new PlaybackCache(_h.Ororo), NullLogger<StreamResolver>.Instance);
        var c = new PlayController(_h.Signer, resolver, new PlaybackCache(_h.Ororo), null, new PlayRateLimiter(), _h.Context, null);
        c.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        c.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
        return c;
    }

    [Fact]
    public async Task Unsigned_or_wrong_is_403()
    {
        var r = await Controller().Play("movie", "7578", "1", null, default);
        Assert.Equal(403, ((Microsoft.AspNetCore.Mvc.StatusCodeResult)r).StatusCode);
        r = await Controller().Play("movie", "7578", "1", "AAAAAAAAAAAAAAAAAAAAAA", default);
        Assert.Equal(403, ((Microsoft.AspNetCore.Mvc.StatusCodeResult)r).StatusCode);
        r = await Controller().Play("movie", "-1", "1", _h.Signer.Sign("movie", 7578), default);
        Assert.Equal(403, ((Microsoft.AspNetCore.Mvc.StatusCodeResult)r).StatusCode);
        Assert.Equal(0, _h.Ororo.PlaybackCalls); // nothing reaches Ororo
    }

    [Fact]
    public async Task Signed_is_302_to_the_stream_with_no_store()
    {
        var c = Controller();
        var r = await c.Play("movie", "7578", "1", _h.Signer.Sign("movie", 7578), default);
        var redirect = Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectResult>(r);
        Assert.False(redirect.Permanent);
        Assert.Contains("_1080p.mp4", redirect.Url, StringComparison.Ordinal);
        Assert.Equal("no-store", c.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Unknown_title_is_404_and_rate_limit_is_429()
    {
        var c = Controller("10.0.0.9");
        var r = await c.Play("episode", "99", "1", _h.Signer.Sign("episode", 99), default);
        Assert.Equal(404, ((Microsoft.AspNetCore.Mvc.StatusCodeResult)r).StatusCode);
        Microsoft.AspNetCore.Mvc.IActionResult last = r;
        var limiter = new PlayRateLimiter();
        var resolver = new StreamResolver(new PlaybackCache(_h.Ororo), NullLogger<StreamResolver>.Instance);
        for (var i = 0; i < 31; i++)
        {
            var ctl = new PlayController(_h.Signer, resolver, new PlaybackCache(_h.Ororo), null, limiter, _h.Context, null)
            {
                ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
            };
            ctl.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.0.0.10");
            last = await ctl.Play("movie", "7578", "1", _h.Signer.Sign("movie", 7578), default);
        }

        Assert.Equal(429, ((Microsoft.AspNetCore.Mvc.StatusCodeResult)last).StatusCode);
        _ = Encoding.UTF8;
    }
}
