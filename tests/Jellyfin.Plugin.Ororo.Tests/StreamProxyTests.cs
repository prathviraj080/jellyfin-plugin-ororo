using System.Net;
using Jellyfin.Plugin.Ororo.Playback;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Ororo.Client;
using Ororo.Client.Tests;

namespace Jellyfin.Plugin.Ororo.Tests;

public class StreamProxyTests
{
    private static readonly Uri Cdn = new("https://static-de3.ororo.tv/uploads/movie/file/1/x_1080p.mp4?attachment=true&wmsAuthSign=abc");

    private static (StreamProxy Proxy, FakeHandler Handler) Make(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHandler(respond);
        return (new StreamProxy(new Factory(handler), new OroroClientOptions(), NullLogger<StreamProxy>.Instance), handler);
    }

    private static DefaultHttpContext Context(string method = "GET", string? range = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = method;
        if (range is not null)
        {
            ctx.Request.Headers.Range = range;
        }

        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    [Fact]
    public async Task Passes_range_through_and_copies_the_partial_response()
    {
        var (proxy, handler) = Make(r =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(new byte[100]) };
            resp.Content.Headers.ContentType = new("video/mp4");
            resp.Content.Headers.ContentRange = new(1000, 1099, 5000);
            resp.Content.Headers.Add("Content-Disposition", "attachment; filename=x.mp4");
            return resp;
        });
        var ctx = Context(range: "bytes=1000-1099");
        var result = await proxy.ProxyAsync(Cdn, ctx, default);

        Assert.True(result.Started);
        Assert.Equal("bytes=1000-1099", handler.Requests.Single().Headers.GetValues("Range").Single());
        Assert.Null(handler.Requests.Single().Headers.Authorization); // the CDN gets no account login
        Assert.Equal(206, ctx.Response.StatusCode);
        Assert.Equal("bytes 1000-1099/5000", ctx.Response.Headers.ContentRange.ToString());
        Assert.Equal("video/mp4", ctx.Response.Headers.ContentType.ToString());
        Assert.False(ctx.Response.Headers.ContainsKey("Content-Disposition"));
        Assert.Equal(100, ((MemoryStream)ctx.Response.Body).Length);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task Stale_token_is_reported_before_anything_is_sent(HttpStatusCode status)
    {
        var (proxy, _) = Make(_ => new HttpResponseMessage(status));
        var ctx = Context();
        var result = await proxy.ProxyAsync(Cdn, ctx, default);
        Assert.False(result.Started);
        Assert.True(result.TokenRejected);
        Assert.Equal(0, ((MemoryStream)ctx.Response.Body).Length);
    }

    [Fact]
    public async Task Refuses_non_ororo_hosts()
    {
        var (proxy, handler) = Make(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var result = await proxy.ProxyAsync(new Uri("http://169.254.169.254/latest/meta-data"), Context(), default);
        Assert.False(result.Started);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Head_sends_headers_only()
    {
        var (proxy, handler) = Make(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[10]) });
        var ctx = Context("HEAD");
        var result = await proxy.ProxyAsync(Cdn, ctx, default);
        Assert.True(result.Started);
        Assert.Equal(HttpMethod.Head, handler.Requests.Single().Method);
        Assert.Equal(0, ((MemoryStream)ctx.Response.Body).Length);
    }

    private sealed class Factory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public Factory(HttpMessageHandler handler) => _client = new HttpClient(handler);

        public HttpClient CreateClient(string name) => _client;
    }
}
