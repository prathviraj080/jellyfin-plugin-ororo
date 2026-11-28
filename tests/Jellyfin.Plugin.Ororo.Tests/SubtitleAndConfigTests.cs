using Jellyfin.Plugin.Ororo.Configuration;
using Jellyfin.Plugin.Ororo.Playback;
using Jellyfin.Plugin.Ororo.Subtitles;
using MediaBrowser.Controller.Subtitles;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Ororo.Tests;

public sealed class SubtitleProviderTests : IDisposable
{
    private readonly SyncHarness _h = new();

    public void Dispose() => _h.Dispose();

    private OroroSubtitleProvider Provider() =>
        new(new PlaybackCache(_h.Ororo), _h.Ororo, _h.Context, NullLogger<OroroSubtitleProvider>.Instance);

    [Fact]
    public void Finds_the_id_from_provider_ids()
    {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Ororo"] = "movie-7578" };
        Assert.Equal(("movie", 7578), OroroSubtitleProvider.FindOroroId(ids, null, _h.Root));
        ids["Ororo"] = "Episode-51816";
        Assert.Equal(("episode", 51816), OroroSubtitleProvider.FindOroroId(ids, null, _h.Root));
        var lower = new Dictionary<string, string> { ["ororo"] = "movie-5" }; // case-sensitive dict, lower-case key (P0.6)
        Assert.Equal(("movie", 5), OroroSubtitleProvider.FindOroroId(lower, null, _h.Root));
        Assert.Equal(("episode", 9), OroroSubtitleProvider.FindOroroId(null, "http://localhost:8096/Ororo/Play/episode/9?v=1&sig=x", _h.Root));
        ids["Ororo"] = "show-1";
        Assert.Null(OroroSubtitleProvider.FindOroroId(ids, null, _h.Root));
    }

    [Fact]
    public void Finds_the_id_from_a_managed_strm_only()
    {
        Directory.CreateDirectory(Path.Combine(_h.Root, "Movies/A"));
        var strm = Path.Combine(_h.Root, "Movies/A/a.strm");
        File.WriteAllText(strm, "http://localhost:8096/Ororo/Play/episode/51816?v=1&sig=x");
        Assert.Equal(("episode", 51816), OroroSubtitleProvider.FindOroroId(null, strm, _h.Root));

        var outside = Path.Combine(_h.Dir, "outside.strm");
        File.WriteAllText(outside, "http://localhost:8096/Ororo/Play/movie/1?v=1&sig=x");
        Assert.Null(OroroSubtitleProvider.FindOroroId(null, outside, _h.Root));
        Assert.Null(OroroSubtitleProvider.FindOroroId(null, Path.Combine(_h.Root, "Movies/A/a.mkv"), _h.Root));
    }

    [Theory]
    [InlineData("en", "eng")]
    [InlineData("cs", "ces")]
    [InlineData("pt", "por")]
    [InlineData("de", "deu")]
    [InlineData("pt-BR", "por")]
    public void Three_letter_codes(string two, string three) => Assert.Equal(three, LanguageCodes.ToThreeLetter(two));

    [Theory]
    [InlineData("cs", "cze", true)]
    [InlineData("cs", "ces", true)]
    [InlineData("de", "ger", true)]
    [InlineData("en", "eng", true)]
    [InlineData("en", "en", true)]
    [InlineData("en", "spa", false)]
    [InlineData("es", null, true)]
    public void Language_matching(string ororo, string? requested, bool expected) => Assert.Equal(expected, LanguageCodes.Matches(ororo, requested));

    [Fact]
    public async Task Search_filters_by_language_and_numbers_duplicates()
    {
        var request = new SubtitleSearchRequest { Language = "eng" };
        request.ProviderIds["Ororo"] = "movie-7578";
        var results = (await Provider().Search(request, default)).ToList();
        Assert.Equal(["movie-7578-en", "movie-7578-en-1"], results.Select(r => r.Id));
        Assert.All(results, r => Assert.Equal("vtt", r.Format));
        Assert.All(results, r => Assert.Equal("Ororo.tv", r.ProviderName));
        Assert.All(results, r => Assert.Equal("eng", r.ThreeLetterISOLanguageName));

        var cze = new SubtitleSearchRequest { Language = "cze" };
        cze.ProviderIds["Ororo"] = "movie-7578";
        Assert.Equal("movie-7578-cs", Assert.Single(await Provider().Search(cze, default)).Id);
    }

    [Fact]
    public async Task Search_without_an_ororo_id_returns_nothing_and_fetches_nothing()
    {
        var results = await Provider().Search(new SubtitleSearchRequest { Language = "eng", MediaPath = "/media/movie.mkv" }, default);
        Assert.Empty(results);
        Assert.Equal(0, _h.Ororo.PlaybackCalls);
    }

    [Fact]
    public async Task Get_subtitles_downloads_the_track()
    {
        var response = await Provider().GetSubtitles("movie-7578-en-1", default);
        Assert.Equal("vtt", response.Format);
        Assert.Equal("eng", response.Language);
        using var reader = new StreamReader(response.Stream);
        var text = await reader.ReadToEndAsync();
        Assert.StartsWith("WEBVTT", text, StringComparison.Ordinal);
        Assert.Contains("en2.vtt", text, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() => Provider().GetSubtitles("bogus", default));
    }

    [Fact]
    public void Jellyfin_subtitle_id_matches_what_12_4_returns()
    {
        // Observed from GET /Items/{id}/RemoteSearch/Subtitles/eng on jellyfin/jellyfin:12.4.
        Assert.Equal("3d77f97150c65bafcd08c9131c90fac1_movie-1006-en", Jellyfin.Plugin.Ororo.JellyfinApi.PlaybackSubtitleFilter.JellyfinSubtitleId("movie-1006-en"));
    }

    [Fact]
    public void Subtitle_ids_round_trip()
    {
        Assert.Equal(("episode", 5, "pt-BR", 2), OroroSubtitleProvider.ParseSubtitleId(OroroSubtitleProvider.BuildSubtitleId("episode", 5, "pt-BR", 2)));
        Assert.Equal(("movie", 1, "en", 0), OroroSubtitleProvider.ParseSubtitleId("movie-1-en"));
        Assert.Null(OroroSubtitleProvider.ParseSubtitleId("movie-x-en"));
    }
}

public class ConfigTests
{
    [Fact]
    public void Defaults_match_the_plan()
    {
        var c = new PluginConfiguration();
        Assert.Equal(1, c.SchemaVersion);
        Assert.True(c.EnableMovies && c.EnableShows);
        Assert.Equal(SortOrder.Newest, c.Movies.Sort);
        Assert.True(c.Movies.SortDescending && c.Shows.SortDescending);
        Assert.Null(c.Movies.Limit);
        Assert.Equal(500, c.MaxTitlesPerRun);
        Assert.Equal(PlaybackQuality.Best, c.Quality);
        Assert.Equal(BaseUrlMode.Auto, c.BaseUrlMode);
        Assert.Equal(10, c.DeleteThresholdPercent);
        Assert.Equal(7, c.RemovalGraceDays);
        Assert.True(c.WriteOroroArtwork);
    }

    [Fact]
    public void Migrator_generates_a_secret_once_and_repairs_nulls()
    {
        var c = new PluginConfiguration { SchemaVersion = 0, Movies = null!, AlwaysInclude = null!, DeleteThresholdPercent = 500 };
        Assert.True(ConfigMigrator.Migrate(c));
        Assert.Equal(1, c.SchemaVersion);
        Assert.True(ConfigMigrator.IsValidSecret(c.SigningSecret));
        Assert.NotNull(c.Movies);
        Assert.Empty(c.AlwaysInclude);
        Assert.Equal(10, c.DeleteThresholdPercent);
        var secret = c.SigningSecret;
        Assert.False(ConfigMigrator.Migrate(c));
        Assert.Equal(secret, c.SigningSecret);
    }

    [Fact]
    public void Config_round_trips_through_xml()
    {
        // Jellyfin stores plugin config with XmlSerializer.
        var c = new PluginConfiguration
        {
            Movies = new SelectionOptions { Limit = 1000, Filters = new CatalogFilters { IncludeGenres = ["Drama"], YearFrom = 2000, AddedSinceUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) } },
            AlwaysInclude = [new TitleRef { Kind = TitleKind.Show, Id = 5, Name = "X" }],
        };
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        using var ms = new MemoryStream();
        serializer.Serialize(ms, c);
        ms.Position = 0;
        var back = (PluginConfiguration)serializer.Deserialize(ms)!;
        Assert.Equal(1000, back.Movies.Limit);
        Assert.Null(back.Shows.Limit);
        Assert.Equal(["Drama"], back.Movies.Filters.IncludeGenres);
        Assert.Equal(2000, back.Movies.Filters.YearFrom);
        Assert.Equal(TitleKind.Show, back.AlwaysInclude[0].Kind);
    }
}
