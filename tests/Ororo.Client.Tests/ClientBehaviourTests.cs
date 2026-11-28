using System.Net;
using System.Net.Http.Headers;
using Ororo.Client.Errors;

namespace Ororo.Client.Tests;

public class ClientBehaviourTests
{
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, typeof(OroroAuthException))]
    [InlineData(HttpStatusCode.PaymentRequired, typeof(OroroQuotaException))]
    [InlineData(HttpStatusCode.NotFound, typeof(OroroNotFoundException))]
    [InlineData(HttpStatusCode.InternalServerError, typeof(OroroUnavailableException))]
    [InlineData(HttpStatusCode.BadGateway, typeof(OroroUnavailableException))]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(OroroUnavailableException))]
    [InlineData(HttpStatusCode.Forbidden, typeof(OroroUnavailableException))]
    public async Task Maps_status_codes(HttpStatusCode status, Type expected)
    {
        var handler = new FakeHandler(_ => FakeHandler.Status(status));
        var client = Fixtures.Client(handler);
        var ex = await Assert.ThrowsAnyAsync<OroroException>(() => client.GetShowAsync(1, CancellationToken.None));
        Assert.IsType(expected, ex);
        Assert.DoesNotContain("hunter2", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retries_5xx_three_times_then_gives_up()
    {
        var handler = new FakeHandler(_ => FakeHandler.Status(HttpStatusCode.ServiceUnavailable));
        var client = Fixtures.Client(handler);
        await Assert.ThrowsAsync<OroroUnavailableException>(() => client.GetMovieAsync(1, CancellationToken.None));
        Assert.Equal(3, handler.Calls); // an HTTP error counts as "reachable": no failover to the mirror
        Assert.All(handler.Requests, r => Assert.Equal("front.ororo.tv", r.RequestUri!.Host));
    }

    [Fact]
    public async Task Recovers_after_a_transient_error()
    {
        var n = 0;
        var handler = new FakeHandler(r => Interlocked.Increment(ref n) == 1 ? FakeHandler.Status(HttpStatusCode.TooManyRequests) : Fixtures.Route(r));
        var client = Fixtures.Client(handler);
        var movie = await client.GetMovieAsync(7578, CancellationToken.None);
        Assert.Equal(7578, movie.Id);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Does_not_retry_401_402_404()
    {
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.PaymentRequired, HttpStatusCode.NotFound })
        {
            var handler = new FakeHandler(_ => FakeHandler.Status(status));
            await Assert.ThrowsAnyAsync<OroroException>(() => Fixtures.Client(handler).GetShowAsync(1, CancellationToken.None));
            Assert.Equal(1, handler.Calls);
        }
    }

    [Fact]
    public async Task Sends_basic_auth_user_agent_and_accept()
    {
        var handler = new FakeHandler(Fixtures.Route);
        await Fixtures.Client(handler).GetShowAsync(1713, CancellationToken.None);
        var r = handler.Requests.Single();
        Assert.Equal("Basic", r.Headers.Authorization!.Scheme);
        Assert.Equal(Convert.ToBase64String("user@example.com:hunter2-secret"u8.ToArray()), r.Headers.Authorization.Parameter);
        Assert.Contains("Jellyfin-Plugin-Ororo/", r.Headers.UserAgent.ToString(), StringComparison.Ordinal);
        Assert.Contains("github.com/prathviraj080/jellyfin-plugin-ororo", r.Headers.UserAgent.ToString(), StringComparison.Ordinal);
        Assert.Contains(r.Headers.Accept, a => a.MediaType == "application/json");
        Assert.Equal("https://front.ororo.tv/api/v2/shows/1713", r.RequestUri!.ToString());
    }

    [Fact]
    public async Task Fails_over_to_mirror_on_network_error_and_remembers_it()
    {
        var handler = new FakeHandler(r => r.RequestUri!.Host == "front.ororo.tv"
            ? throw new HttpRequestException("Connection refused")
            : Fixtures.Route(r));
        var options = new OroroClientOptions();
        var domains = new DomainSelector(options.BaseUrls);
        string? remembered = null;
        domains.ActiveChanged += (_, host) => remembered = host;
        var client = Fixtures.Client(handler, domains: domains, options: options);

        await client.GetShowAsync(1713, CancellationToken.None);
        Assert.Equal("front.ororo-mirror.tv", remembered);
        Assert.Equal("front.ororo-mirror.tv", domains.Active.Host);

        handler.Requests.Clear();
        await client.GetShowAsync(1713, CancellationToken.None);
        Assert.Equal("front.ororo-mirror.tv", handler.Requests.Single().RequestUri!.Host); // goes straight to the mirror
    }

    [Fact]
    public async Task All_domains_down_is_unavailable()
    {
        var handler = new FakeHandler((Func<HttpRequestMessage, HttpResponseMessage>)(_ => throw new HttpRequestException("No route to host")));
        var ex = await Assert.ThrowsAsync<OroroUnavailableException>(() => Fixtures.Client(handler).GetShowsAsync(CancellationToken.None));
        Assert.Equal(2, handler.Calls);
        Assert.Contains("could not be reached", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Timeouts_are_retried_then_fail_over()
    {
        var handler = new FakeHandler(async r =>
        {
            if (r.RequestUri!.Host == "front.ororo.tv")
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
            }

            return Fixtures.Route(r);
        });
        var options = new OroroClientOptions { DefaultTimeout = TimeSpan.FromMilliseconds(50) };
        var client = Fixtures.Client(handler, options: options);
        var show = await client.GetShowAsync(1713, CancellationToken.None);
        Assert.Equal(1713, show.Id);
        Assert.Equal(3, handler.Requests.Count(r => r.RequestUri!.Host == "front.ororo.tv"));
    }

    [Fact]
    public async Task Missing_login_is_an_auth_error_without_any_request()
    {
        var handler = new FakeHandler(Fixtures.Route);
        var client = Fixtures.Client(handler, creds: new OroroCredentials("", ""));
        await Assert.ThrowsAsync<OroroAuthException>(() => client.GetMoviesAsync(CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Test_login_statuses()
    {
        Assert.Equal(LoginTestStatus.Ok, (await Fixtures.Client(new FakeHandler(Fixtures.Route)).TestLoginAsync(null, default)).Status);
        Assert.Equal(LoginTestStatus.AuthFailed, (await Fixtures.Client(new FakeHandler(_ => FakeHandler.Status(HttpStatusCode.Unauthorized))).TestLoginAsync(null, default)).Status);
        Assert.Equal(LoginTestStatus.QuotaOrFreePlan, (await Fixtures.Client(new FakeHandler(_ => FakeHandler.Status(HttpStatusCode.PaymentRequired))).TestLoginAsync(null, default)).Status);
        Assert.Equal(LoginTestStatus.NotConfigured, (await Fixtures.Client(new FakeHandler(Fixtures.Route)).TestLoginAsync(new OroroCredentials("a", ""), default)).Status);
        Assert.Equal(LoginTestStatus.Ok, (await Fixtures.Client(new FakeHandler(_ => FakeHandler.Status(HttpStatusCode.NotFound))).TestLoginAsync(null, default)).Status);
    }

    [Fact]
    public async Task Download_only_sends_login_to_ororo_hosts()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("WEBVTT\n"u8.ToArray()) });
        var client = Fixtures.Client(handler);
        var bytes = await client.DownloadAsync(new Uri("https://front.ororo.tv/uploads/subtitle/file/1/en.vtt"), default);
        Assert.Equal("WEBVTT\n"u8.ToArray(), bytes);
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadAsync(new Uri("https://evil.example.com/x.vtt"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadAsync(new Uri("https://ororo.tv.evil.example.com/x.vtt"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadAsync(new Uri("http://front.ororo.tv/x.vtt"), default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Retry_after_is_honoured()
    {
        var n = 0;
        var handler = new FakeHandler(r =>
        {
            if (Interlocked.Increment(ref n) == 1)
            {
                var resp = FakeHandler.Status(HttpStatusCode.TooManyRequests);
                resp.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMilliseconds(300));
                return resp;
            }

            return Fixtures.Route(r);
        });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Fixtures.Client(handler).GetMovieAsync(7578, default);
        Assert.True(sw.ElapsedMilliseconds >= 250, $"waited {sw.ElapsedMilliseconds} ms");
    }
}
