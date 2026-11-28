using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ororo.Client.Tests;

/// <summary>Programmable HttpMessageHandler.</summary>
public sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;

    public FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) => _respond = respond;

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = r => Task.FromResult(respond(r));

    public List<HttpRequestMessage> Requests { get; } = [];

    public int Calls => Requests.Count;

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status) { Content = new StringContent("{\"error\":\"x\"}") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await _respond(request).WaitAsync(cancellationToken);
    }
}

public static class Fixtures
{
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json"));

    /// <summary>Routes requests by API path to fixture files.</summary>
    public static HttpResponseMessage Route(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        return path switch
        {
            _ when path.EndsWith("/movies", StringComparison.Ordinal) => FakeHandler.Json(Read("movies")),
            _ when path.EndsWith("/shows", StringComparison.Ordinal) => FakeHandler.Json(Read("shows")),
            _ when path.EndsWith("/shows/1713", StringComparison.Ordinal) => FakeHandler.Json(Read("show_detail")),
            _ when path.EndsWith("/movies/7578", StringComparison.Ordinal) => FakeHandler.Json(Read("movie_detail")),
            _ when path.EndsWith("/episodes/51816", StringComparison.Ordinal) => FakeHandler.Json(Read("episode_detail")),
            _ => FakeHandler.Json("{\"error\":\"not found\"}", HttpStatusCode.NotFound),
        };
    }

    public static OroroClient Client(
        FakeHandler handler,
        OroroCredentials? creds = null,
        DomainSelector? domains = null,
        RequestThrottle? throttle = null,
        OroroClientOptions? options = null)
    {
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        options ??= new OroroClientOptions();
        return new OroroClient(
            () => http,
            () => creds ?? new OroroCredentials("user@example.com", "hunter2-secret"),
            options,
            domains ?? new DomainSelector(options.BaseUrls),
            throttle ?? new RequestThrottle(2, TimeSpan.Zero, TimeSpan.FromMilliseconds(1)),
            NullLogger<OroroClient>.Instance);
    }
}
