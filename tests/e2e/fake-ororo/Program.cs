// Fake Ororo API v2 for the e2e test. Deterministic data, Basic auth, a sample MP4 with byte ranges,
// WebVTT subtitles, and a control endpoint that shrinks the catalogue (to test the safety guard).
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

const string User = "e2e@example.com";
const string Pass = "e2e-pass-DO-NOT-LOG";
const string FakeToken = "RkFLRS1UT0tFTi1ET05PVC1MT0c="; // "FAKE-TOKEN-DONOT-LOG"
var mediaPath = Environment.GetEnvironmentVariable("SAMPLE_MP4") ?? "/media/sample.mp4";
var publicBase = (Environment.GetEnvironmentVariable("PUBLIC_BASE") ?? "http://fake-ororo:8080").TrimEnd('/');
var keepPercent = 100;
var requests = 0;

var Padding = new string('p', 20_000);
const int MovieCount = 12;
const int ShowCount = 3;
const int EpisodesPerShow = 3;

object Movie(int i) => new
{
    id = 1000 + i,
    name = $"E2E Movie {i}",
    imdb_id = (1000000 + i).ToString(),
    imdb_rating = 5 + (i % 5),
    year = (2000 + i).ToString(),
    desc = $"Fake movie number {i}.",
    array_genres = new[] { i % 2 == 0 ? "Drama" : "Comedy" },
    array_countries = new[] { "US" },
    resolution = "HD",
    length = 90 + i,
    updated_at = 1_790_000_000 + i,
    poster_thumb = $"{publicBase}/posters/movie-{i}.jpg",
    backdrop_url = i == 12 ? null : $"{publicBase}/posters/backdrop-{i}.jpg", // the real API has some nulls here
    myshows_id = (int?)null,
    padding = Padding, // makes the catalogue bigger than the serializer's buffer, like the real 5 MB one
};

object Show(int i) => new
{
    id = 2000 + i,
    name = $"E2E Show {i}",
    slug = $"e2e-show-{i}",
    ended = i % 2 == 0,
    user_popularity = i,
    tmdb_id = "",
    imdb_id = (2000000 + i).ToString(),
    year = (2010 + i).ToString(),
    desc = $"Fake show number {i}.",
    array_genres = new[] { "Drama" },
    array_countries = new[] { "GB" },
    resolution = "HD",
    length = 45,
    updated_at = 1_780_000_000 + i,
    newest_video = 1_790_000_000 + i,
    backdrop_url = (string?)null,
    kinopoisk_id = (string?)null,
    padding = Padding,
};

int EpisodeId(int show, int ep) => 30000 + (show * 100) + ep;

object Playback(string kind, int id) => new
{
    id,
    name = $"{kind} {id}",
    url = $"{publicBase}/media/{kind}/{id}/playlist.m3u8?wmsAuthSign={FakeToken}",
    download_url = $"{publicBase}/media/{kind}/{id}/video_1080p.mp4?attachment=true&wmsAuthSign={FakeToken}",
    subtitles = new[]
    {
        new { lang = "en", url = $"{publicBase}/uploads/subtitle/{kind}-{id}-en.vtt" },
        new { lang = "es", url = $"{publicBase}/uploads/subtitle/{kind}-{id}-es.vtt" },
    },
    versions = new Dictionary<string, string> { ["720p"] = "/x_720p.mp4", ["1080p"] = "/x_1080p.mp4" },
};

app.Use(async (ctx, next) =>
{
    Interlocked.Increment(ref requests);
    if (ctx.Request.Path.StartsWithSegments("/control") || ctx.Request.Path.StartsWithSegments("/media") || ctx.Request.Path.StartsWithSegments("/posters") || ctx.Request.Path == "/health")
    {
        await next();
        return;
    }

    var header = ctx.Request.Headers.Authorization.ToString();
    var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{Pass}"));
    if (header != expected)
    {
        ctx.Response.StatusCode = 401;
        await ctx.Response.WriteAsync("{\"error\":\"Unauthorized\"}");
        return;
    }

    await next();
});

app.MapGet("/health", () => "ok");
app.MapGet("/api/v2/movies", () => Results.Json(new { movies = Enumerable.Range(1, MovieCount * keepPercent / 100).Select(Movie) }));
app.MapGet("/api/v2/shows", () => Results.Json(new { shows = Enumerable.Range(1, Math.Max(1, ShowCount * keepPercent / 100)).Select(Show) }));
app.MapGet("/api/v2/shows/{id:int}", (int id) =>
{
    var i = id - 2000;
    if (i < 1 || i > ShowCount)
    {
        return Results.Json(new { error = "Not found" }, statusCode: 404);
    }

    var episodes = Enumerable.Range(1, EpisodesPerShow).Select(e => new
    {
        id = EpisodeId(i, e),
        name = $"Episode {e}",
        plot = $"Show {i} episode {e}.",
        season = 1,
        number = e.ToString(),
        airdate = $"2020-01-0{e}",
        updated_at = 1_790_000_000,
        info = new { smil = "/never/use.smil", original = "/never/use/original.mkv" },
    });
    return Results.Json(new { id, name = $"E2E Show {i}", seasons = 1, ended = false, newest_video = 1_790_000_000 + i, episodes });
});
app.MapGet("/api/v2/movies/{id:int}", (int id) => id is > 1000 and <= 1000 + MovieCount ? Results.Json(Playback("movie", id)) : Results.Json(new { error = "Not found" }, statusCode: 404));
app.MapGet("/api/v2/episodes/{id:int}", (int id) => Results.Json(Playback("video", id)));
app.MapGet("/uploads/subtitle/{name}", (string name) =>
    Results.Text($"WEBVTT\n\n00:00:01.000 --> 00:00:04.000\nHello from {name}\n", "text/vtt"));
app.MapMethods("/media/{kind}/{id}/{file}", ["GET", "HEAD"], (HttpContext ctx) =>
{
    if (ctx.Request.Query["wmsAuthSign"] != FakeToken)
    {
        return Results.StatusCode(403);
    }

    return Results.File(mediaPath, "video/mp4", enableRangeProcessing: true);
});
app.MapGet("/posters/{name}", (string name) =>
    Results.File(Path.Combine(Path.GetDirectoryName(mediaPath)!, name.StartsWith("backdrop", StringComparison.Ordinal) ? "backdrop.jpg" : "poster.jpg"), "image/jpeg"));
app.MapPost("/control/shrink", (int percent) =>
{
    keepPercent = Math.Clamp(percent, 0, 100);
    return Results.Ok(new { keepPercent });
});
app.MapGet("/control/stats", () => Results.Ok(new { requests, keepPercent }));

app.Run();
