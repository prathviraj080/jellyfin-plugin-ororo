using System.Globalization;
using System.Text;
using System.Text.Json;
using Ororo.Client.Models;

namespace Ororo.Client.Tests;

/// <summary>
/// Regression: the lenient converters called Utf8JsonReader.Skip(), which throws on non-final blocks. That only happens
/// when DeserializeAsync streams a payload larger than its buffer, as with Ororo's 5 MB catalogue (found on the live API).
/// </summary>
public class StreamingParseTests
{
    private const string OddValues = """
        {"id":1,"name":null,"imdb_id":{"x":[1,2]},"imdb_rating":null,"year":[2020],"desc":{"a":{"b":1}},
         "backdrop_url":null,"poster_thumb":null,"array_genres":null,"resolution":true,"length":{"m":1},
         "updated_at":[1,2,3],"user_popularity":"n/a","slug":null,"ended":{"x":1},"tmdb_id":null,"newest_video":null}
        """;

    [Fact]
    public async Task Converters_survive_tiny_buffers_with_null_object_and_array_values()
    {
        var options = new JsonSerializerOptions(OroroClient.JsonOptions) { DefaultBufferSize = 16 };
        var json = "{\"shows\":[" + string.Join(",", Enumerable.Repeat(OddValues, 50)) + "]}";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var list = await JsonSerializer.DeserializeAsync<ShowList>(stream, options);
        Assert.Equal(50, list!.Shows!.Count);
        var s = list.Shows[0];
        Assert.Null(s.Name);
        Assert.Null(s.ImdbId);
        Assert.Null(s.ImdbRating);
        Assert.Null(s.Year);
        Assert.Null(s.Desc is null ? null : "x");
        Assert.Null(s.BackdropUrl);
        Assert.Equal("true", s.Resolution);
        Assert.Null(s.Length);
        Assert.Null(s.UpdatedAt);
        Assert.Null(s.UserPopularity);
        Assert.Null(s.Ended);
        Assert.Null(s.TmdbId);
        Assert.Null(s.NewestVideo);
    }

    [Fact]
    public async Task Large_catalogue_with_nulls_parses_through_the_client()
    {
        // ~2 MB, well past the serializer's default buffer, with nulls in every nullable field type.
        var sb = new StringBuilder("{\"movies\":[");
        for (var i = 1; i <= 2000; i++)
        {
            if (i > 1)
            {
                sb.Append(',');
            }

            var odd = i % 7 == 0;
            sb.Append(CultureInfo.InvariantCulture, $$"""
                {"id":{{i}},"name":"Movie {{i}} {{new string('x', 800)}}","imdb_id":{{(odd ? "null" : "\"" + i + "\"")}},
                 "imdb_rating":{{(odd ? "null" : "7.1")}},"year":{{(odd ? "null" : "\"2001\"")}},"desc":null,
                 "backdrop_url":{{(odd ? "null" : "\"https://front.ororo.tv/b.jpg\"")}},"array_genres":["Drama"],
                 "array_countries":null,"resolution":"HD","length":{{(odd ? "null" : "90")}},"updated_at":{{1700000000 + i}},
                 "poster_thumb":null,"myshows_id":null,"kinopoisk_id":null}
                """);
        }

        sb.Append("]}");
        var payload = sb.ToString();
        Assert.True(payload.Length > 1_000_000);

        var handler = new FakeHandler(_ => FakeHandler.Json(payload));
        var movies = await Fixtures.Client(handler).GetMoviesAsync(CancellationToken.None);
        Assert.Equal(2000, movies.Count);
        Assert.Null(movies.Single(m => m.Id == 7).BackdropUrl);
        Assert.Null(movies.Single(m => m.Id == 7).Length);
        Assert.Equal("tt0000008", movies.Single(m => m.Id == 8).ImdbTag);
    }
}
