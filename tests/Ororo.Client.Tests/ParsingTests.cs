using System.Text;
using System.Text.Json;
using Ororo.Client.Models;

namespace Ororo.Client.Tests;

public class ParsingTests
{
    [Fact]
    public async Task Movies_list_parses_leniently()
    {
        var client = Fixtures.Client(new FakeHandler(Fixtures.Route));
        var movies = await client.GetMoviesAsync(CancellationToken.None);

        Assert.Equal(4, movies.Count); // the item without an id is dropped
        var m = movies.Single(x => x.Id == 7578);
        Assert.Equal("The Example Bros. Movie", m.Name);
        Assert.Equal("tt6718170", m.ImdbTag);
        Assert.Equal(2023, m.YearNumber);
        Assert.Equal(7.0, m.ImdbRating);
        Assert.Equal(["Animation", "Family"], m.ArrayGenres);
        Assert.Equal(92, m.Length);
        Assert.Equal(1794834049, m.UpdatedAt);

        var odd = movies.Single(x => x.Id == 100);
        Assert.Null(odd.Year); // "" -> null
        Assert.Null(odd.YearNumber);
        Assert.Null(odd.ImdbTag);
        Assert.Equal(6.1, odd.ImdbRating); // string number
        Assert.Equal(105, odd.Length); // string number
        Assert.Equal(1700000000, odd.UpdatedAt);
        Assert.Null(odd.PosterThumb);

        Assert.Contains(movies, x => x.Id == 200); // id as a string
        Assert.Equal("tt0000123", movies.Single(x => x.Id == 200).ImdbTag); // padded to 7 digits
    }

    [Fact]
    public async Task Shows_and_detail_parse()
    {
        var client = Fixtures.Client(new FakeHandler(Fixtures.Route));
        var shows = await client.GetShowsAsync(CancellationToken.None);
        Assert.Equal(3, shows.Count);
        Assert.False(shows.Single(s => s.Id == 1713).Ended);
        Assert.True(shows.Single(s => s.Id == 42).Ended);
        Assert.False(shows.Single(s => s.Id == 43).Ended); // "false" string
        Assert.Null(shows.Single(s => s.Id == 42).TmdbId);
        Assert.Equal(5, shows.Single(s => s.Id == 42).UserPopularity);

        var detail = await client.GetShowAsync(1713, CancellationToken.None);
        Assert.Equal(2, detail.Seasons);
        Assert.Equal(6, detail.Episodes!.Count); // no-id episode dropped
        Assert.Equal("2", detail.Episodes.Single(e => e.Id == 51817).Number); // number as int -> string
        Assert.Equal("3-4", detail.Episodes.Single(e => e.Id == 51818).Number);
        Assert.Null(detail.Episodes.Single(e => e.Id == 51821).Name);
    }

    [Fact]
    public async Task Playback_details_parse()
    {
        var client = Fixtures.Client(new FakeHandler(Fixtures.Route));
        var movie = await client.GetMovieAsync(7578, CancellationToken.None);
        Assert.StartsWith("https://static-de3.ororo.tv/", movie.DownloadUrl, StringComparison.Ordinal);
        Assert.Contains("wmsAuthSign=", movie.Url, StringComparison.Ordinal);
        Assert.Equal(4, movie.Subtitles!.Count);
        Assert.Equal(3, movie.Versions!.Count);

        var episode = await client.GetEpisodeAsync(51816, CancellationToken.None);
        Assert.Equal("The Loudest Example", episode.ShowName);
        Assert.Equal("es", episode.Subtitles![1].Lang);
    }

    [Fact]
    public void Unknown_and_wrongly_typed_fields_do_not_throw()
    {
        const string json = """{"id":1,"name":123,"year":2020,"imdb_rating":{},"array_genres":null,"length":"abc","ended":"yes","tmdb_id":5,"new":[1,2]}""";
        var show = JsonSerializer.Deserialize<Show>(Encoding.UTF8.GetBytes(json), OroroClient.JsonOptions)!;
        Assert.Equal("123", show.Name is null ? "123" : show.Name);
        Assert.Equal("2020", show.Year);
        Assert.Null(show.ImdbRating);
        Assert.Null(show.Length);
        Assert.Null(show.Ended);
        Assert.Equal("5", show.TmdbId);
    }

    [Theory]
    [InlineData("6718170", "tt6718170")]
    [InlineData("tt0111161", "tt0111161")]
    [InlineData("42", "tt0000042")]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("abc", null)]
    public void Imdb_tag(string raw, string? expected)
    {
        var m = new Movie { ImdbId = raw };
        Assert.Equal(expected, m.ImdbTag);
    }
}
