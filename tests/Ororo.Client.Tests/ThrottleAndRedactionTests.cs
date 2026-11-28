namespace Ororo.Client.Tests;

public class ThrottleTests
{
    [Fact]
    public async Task Never_more_than_two_in_flight()
    {
        using var throttle = new RequestThrottle(2, TimeSpan.Zero);
        var current = 0;
        var max = 0;
        var tasks = Enumerable.Range(0, 10).Select(_ => throttle.RunAsync(
            async ct =>
            {
                var now = Interlocked.Increment(ref current);
                InterlockedMax(ref max, now);
                await Task.Delay(30, ct);
                Interlocked.Decrement(ref current);
                return 0;
            },
            CancellationToken.None));
        await Task.WhenAll(tasks);
        Assert.Equal(2, max);
    }

    [Fact]
    public async Task Spaces_request_starts()
    {
        using var throttle = new RequestThrottle(4, TimeSpan.FromMilliseconds(100));
        var starts = new List<DateTime>();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => throttle.RunAsync(
            ct =>
            {
                lock (starts)
                {
                    starts.Add(DateTime.UtcNow);
                }

                return Task.FromResult(0);
            },
            CancellationToken.None)));
        starts.Sort();
        for (var i = 1; i < starts.Count; i++)
        {
            Assert.True((starts[i] - starts[i - 1]).TotalMilliseconds >= 85, $"gap {(starts[i] - starts[i - 1]).TotalMilliseconds} ms");
        }
    }

    [Fact]
    public void Backoff_grows_and_honours_retry_after()
    {
        using var throttle = new RequestThrottle(2, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        var b1 = throttle.GetBackoff(1, null);
        var b3 = throttle.GetBackoff(3, null);
        Assert.InRange(b1.TotalSeconds, 1, 2);
        Assert.InRange(b3.TotalSeconds, 4, 5);
        Assert.Equal(TimeSpan.FromSeconds(7), throttle.GetBackoff(1, TimeSpan.FromSeconds(7)));
        Assert.Equal(RequestThrottle.MaxRetryAfter, throttle.GetBackoff(1, TimeSpan.FromHours(1)));
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }
}

public class DomainSelectorTests
{
    [Fact]
    public void Starts_from_last_good_host()
    {
        var d = new DomainSelector(OroroClientOptions.DefaultBaseUrls, lastGoodHost: "front.ororo-mirror.tv");
        Assert.Equal("front.ororo-mirror.tv", d.GetCandidates()[0].Host);
    }

    [Fact]
    public void Bad_domains_go_last_for_ten_minutes()
    {
        var time = new ManualTime();
        var d = new DomainSelector(OroroClientOptions.DefaultBaseUrls, time);
        d.MarkBad(OroroClientOptions.DefaultBaseUrls[0]);
        Assert.Equal("front.ororo-mirror.tv", d.GetCandidates()[0].Host);
        time.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal("front.ororo.tv", d.GetCandidates()[0].Host);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}

public class RedactionTests
{
    [Theory]
    [InlineData("https://static-de3.ororo.tv/uploads/movie/file/1/x_1080p.mp4?attachment=true&wmsAuthSign=c2VydmVyX3RpbWU9MTEvMjgvMjAyNg==", "wmsAuthSign=***")]
    [InlineData("segment.m4s?nimblesessionid=123456789&wmsAuthSign=abc", "nimblesessionid=***")]
    [InlineData("Authorization: Basic dXNlckBleGFtcGxlLmNvbTpodW50ZXIy", "Authorization: Basic ***")]
    [InlineData("header was Basic dXNlckBleGFtcGxlLmNvbTpodW50ZXIy here", "Basic ***")]
    [InlineData("https://user%40example.com:hunter2@front.ororo.tv/api/v2/movies", "https://***:***@front.ororo.tv")]
    [InlineData("http://localhost:8096/Ororo/Play/movie/1?v=1&sig=AbCdEfGhIjKlMnOpQrStUv", "sig=***")]
    [InlineData("Authorization: MediaBrowser Token=\"abcdef0123456789\"", "MediaBrowser ***")]
    public void Masks_secrets(string input, string expectedFragment)
    {
        var output = Redaction.Redact(input);
        Assert.Contains(expectedFragment, output, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", output, StringComparison.Ordinal);
        Assert.DoesNotContain("dXNlckBleGFtcGxlLmNvbTpodW50ZXIy", output, StringComparison.Ordinal);
        Assert.DoesNotContain("c2VydmVyX3RpbWU9MTEvMjgvMjAyNg", output, StringComparison.Ordinal);
        Assert.DoesNotContain("123456789", output, StringComparison.Ordinal);
        Assert.DoesNotContain("AbCdEfGhIjKlMnOpQrStUv", output, StringComparison.Ordinal);
        Assert.DoesNotContain("abcdef0123456789", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Leaves_harmless_text_alone()
    {
        const string text = "Ororo GET /shows/1713 -> 200 from front.ororo.tv";
        Assert.Equal(text, Redaction.Redact(text));
        Assert.Equal(string.Empty, Redaction.Redact((string?)null));
    }

    [Fact]
    public void Credentials_to_string_hides_password()
    {
        Assert.DoesNotContain("hunter2", new OroroCredentials("a@b.c", "hunter2").ToString(), StringComparison.Ordinal);
    }
}
