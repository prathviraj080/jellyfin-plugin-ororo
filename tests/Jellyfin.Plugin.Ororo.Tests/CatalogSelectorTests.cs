using Jellyfin.Plugin.Ororo.Catalog;
using Jellyfin.Plugin.Ororo.Configuration;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Tests;

public class CatalogSelectorTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 3, 0, 0, DateTimeKind.Utc);

    private static List<CatalogItem> Movies(int n) =>
        Enumerable.Range(1, n).Select(i => (CatalogItem)new Movie
        {
            Id = i,
            Name = "Movie " + i,
            UpdatedAt = 1_000_000 + i, // higher id = newer
            Year = (1990 + (i % 30)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ImdbRating = i % 10,
            ArrayGenres = [i % 2 == 0 ? "Drama" : "Comedy", i % 3 == 0 ? "Horror" : "Family"],
            ArrayCountries = [i % 2 == 0 ? "US" : "GB"],
            Resolution = i % 4 == 0 ? "SD" : "HD",
            Length = 60 + i,
        }).ToList();

    private static SelectionInput Input(IReadOnlyList<CatalogItem> catalog, SelectionOptions? options = null, Dictionary<int, DateTime?>? synced = null) => new()
    {
        Catalog = catalog,
        Options = options ?? new SelectionOptions(),
        Synced = synced ?? [],
        NowUtc = Now,
        GraceDays = 7,
    };

    [Fact]
    public void Default_is_everything_newest_first()
    {
        var r = CatalogSelector.Select(Input(Movies(20)));
        Assert.Equal(20, r.Desired.Count);
        Assert.Equal(Enumerable.Range(1, 20).Reverse(), r.Desired.Select(d => d.Id));
        Assert.Empty(r.Remove);
    }

    [Fact]
    public void Limit_takes_the_newest()
    {
        var r = CatalogSelector.Select(Input(Movies(20), new SelectionOptions { Limit = 5 }));
        Assert.Equal([20, 19, 18, 17, 16], r.Desired.Select(d => d.Id));
        Assert.Equal(5, r.SelectedCount);
    }

    [Fact]
    public void Shows_sort_by_newest_video_then_updated_at()
    {
        var shows = new List<CatalogItem>
        {
            new Show { Id = 1, UpdatedAt = 500, NewestVideo = 100 },
            new Show { Id = 2, UpdatedAt = 300 },
            new Show { Id = 3, UpdatedAt = 50, NewestVideo = 400 },
        };
        var r = CatalogSelector.Select(Input(shows));
        Assert.Equal([3, 2, 1], r.Desired.Select(d => d.Id));
    }

    [Theory]
    [InlineData(SortOrder.Title, false, new[] { 1, 10, 11, 12 })]
    [InlineData(SortOrder.ImdbRating, true, new[] { 29, 19, 9 })]
    [InlineData(SortOrder.ReleaseYear, false, new[] { 30, 1 })]
    public void Sort_orders(SortOrder sort, bool descending, int[] expectedPrefix)
    {
        var preview = CatalogSelector.Preview(Input(Movies(30), new SelectionOptions { Sort = sort, SortDescending = descending }), out _);
        Assert.Equal(expectedPrefix, preview.Take(expectedPrefix.Length).Select(p => p.Id));
    }

    [Fact]
    public void Ties_break_by_id_descending()
    {
        var items = Enumerable.Range(1, 5).Select(i => (CatalogItem)new Movie { Id = i, UpdatedAt = 10 }).ToList();
        var preview = CatalogSelector.Preview(Input(items), out _);
        Assert.Equal([5, 4, 3, 2, 1], preview.Select(p => p.Id));
        preview = CatalogSelector.Preview(Input(items, new SelectionOptions { SortDescending = false }), out _);
        Assert.Equal([5, 4, 3, 2, 1], preview.Select(p => p.Id));
    }

    [Fact]
    public void Each_filter()
    {
        var all = Movies(40);
        int Count(CatalogFilters f) { CatalogSelector.Preview(Input(all, new SelectionOptions { Filters = f }), out var m); return m; }

        Assert.Equal(20, Count(new CatalogFilters { IncludeGenres = ["drama"] }));
        Assert.Equal(40 - 13, Count(new CatalogFilters { ExcludeGenres = ["Horror"] }));
        Assert.Equal(20, Count(new CatalogFilters { Countries = ["gb"] }));
        Assert.Equal(all.Count(m => m.YearNumber is >= 2000 and <= 2005), Count(new CatalogFilters { YearFrom = 2000, YearTo = 2005 }));
        Assert.Equal(all.Count(m => m.ImdbRating >= 8), Count(new CatalogFilters { MinImdbRating = 8 }));
        Assert.Equal(10, Count(new CatalogFilters { Resolution = ResolutionFilter.SD }));
        Assert.Equal(30, Count(new CatalogFilters { Resolution = ResolutionFilter.HD }));
        Assert.Equal(11, Count(new CatalogFilters { MinLength = 90 }));
        Assert.Equal(10, Count(new CatalogFilters { MaxLength = 70 }));
        Assert.Equal(5, Count(new CatalogFilters { AddedSinceUtc = DateTimeOffset.FromUnixTimeSeconds(1_000_036).UtcDateTime }));

        var shows = new List<CatalogItem> { new Show { Id = 1, Ended = true }, new Show { Id = 2, Ended = false }, new Show { Id = 3 } };
        CatalogSelector.Preview(Input(shows, new SelectionOptions { Filters = new CatalogFilters { ShowStatus = ShowStatusFilter.Ended } }), out var ended);
        CatalogSelector.Preview(Input(shows, new SelectionOptions { Filters = new CatalogFilters { ShowStatus = ShowStatusFilter.Running } }), out var running);
        Assert.Equal(1, ended);
        Assert.Equal(2, running);
    }

    [Fact]
    public void Year_filter_excludes_titles_without_a_year()
    {
        var items = new List<CatalogItem> { new Movie { Id = 1, Year = null }, new Movie { Id = 2, Year = "2001" } };
        CatalogSelector.Preview(Input(items, new SelectionOptions { Filters = new CatalogFilters { YearFrom = 1900 } }), out var m);
        Assert.Equal(1, m);
    }

    [Fact]
    public void Overrides_apply_after_filters_and_outside_the_limit()
    {
        var input = new SelectionInput
        {
            Catalog = Movies(20),
            Options = new SelectionOptions { Limit = 3, Filters = new CatalogFilters { IncludeGenres = ["Drama"] } },
            AlwaysInclude = new HashSet<int> { 1, 999 },
            AlwaysExclude = new HashSet<int> { 20 },
            NowUtc = Now,
        };
        var r = CatalogSelector.Select(input);
        // Drama = even ids; newest 3 = 20, 18, 16; 20 excluded; 1 always included; 999 isn't in the catalogue.
        Assert.Equal([18, 16, 1], r.Desired.Select(d => d.Id));
    }

    [Fact]
    public void Exclude_removes_a_synced_title_immediately()
    {
        var input = Input(Movies(5), synced: new Dictionary<int, DateTime?> { [5] = null });
        input = new SelectionInput { Catalog = input.Catalog, Options = input.Options, Synced = input.Synced, NowUtc = Now, AlwaysExclude = new HashSet<int> { 5 } };
        var r = CatalogSelector.Select(input);
        Assert.Equal([5], r.Remove);
    }

    [Fact]
    public void Hysteresis_keeps_synced_titles_within_110_percent()
    {
        var catalog = Movies(30);
        // Limit 10 → ranks 1..10 are ids 30..21. Ranks 11 = id 20 is within 10 × 1.1 = 11.
        var synced = new Dictionary<int, DateTime?> { [20] = null, [19] = null };
        var r = CatalogSelector.Select(Input(catalog, new SelectionOptions { Limit = 10 }, synced));
        Assert.Contains(r.Desired, d => d.Id == 20); // rank 11: kept
        Assert.DoesNotContain(r.Desired, d => d.Id == 19); // rank 12: out
        Assert.Contains(19, r.Retained); // but inside the grace period
        Assert.Equal(Now, r.FirstUnselected[19]);
        Assert.Null(r.FirstUnselected[20]);
        Assert.Empty(r.Remove);
        Assert.DoesNotContain(r.Desired, d => d.Id == 21 - 10); // never-synced rank-11+ titles aren't added
    }

    [Fact]
    public void Unselected_titles_leave_after_the_grace_period()
    {
        var catalog = Movies(30);
        var synced = new Dictionary<int, DateTime?>
        {
            [1] = Now.AddDays(-8), // past grace
            [2] = Now.AddDays(-6), // inside grace
            [999] = Now.AddDays(-7), // gone from Ororo, exactly at grace
        };
        var r = CatalogSelector.Select(Input(catalog, new SelectionOptions { Limit = 10 }, synced));
        Assert.Equal([1, 999], r.Remove);
        Assert.Equal([2], r.Retained);
        Assert.Equal(Now.AddDays(-6), r.FirstUnselected[2]);
    }

    [Fact]
    public void Reselected_title_clears_first_unselected()
    {
        var r = CatalogSelector.Select(Input(Movies(5), synced: new Dictionary<int, DateTime?> { [3] = Now.AddDays(-3) }));
        Assert.Null(r.FirstUnselected[3]);
    }

    [Fact]
    public void Keep_if_synced_only_applies_to_synced_titles()
    {
        var input = new SelectionInput
        {
            Catalog = Movies(20),
            Options = new SelectionOptions { Limit = 2 },
            KeepIfSynced = new HashSet<int> { 1, 2 },
            Synced = new Dictionary<int, DateTime?> { [1] = null },
            NowUtc = Now,
        };
        var ids = CatalogSelector.Select(input).Desired.Select(d => d.Id).ToList();
        Assert.Contains(1, ids);
        Assert.DoesNotContain(2, ids);
    }

    [Fact]
    public void Owned_titles_are_skipped_but_overrides_win()
    {
        var owned = new OwnedTitles();
        owned.Imdb.Add("tt0000005");
        owned.TmdbShows.Add("777");
        var movies = Enumerable.Range(1, 6).Select(i => (CatalogItem)new Movie { Id = i, ImdbId = i.ToString(System.Globalization.CultureInfo.InvariantCulture), UpdatedAt = i }).ToList();
        var r = CatalogSelector.Select(new SelectionInput { Catalog = movies, Options = new SelectionOptions(), Owned = owned, NowUtc = Now });
        Assert.DoesNotContain(r.Desired, d => d.Id == 5);
        Assert.Equal(1, r.OwnedCount);
        r = CatalogSelector.Select(new SelectionInput { Catalog = movies, Options = new SelectionOptions(), Owned = owned, AlwaysInclude = new HashSet<int> { 5 }, NowUtc = Now });
        Assert.Contains(r.Desired, d => d.Id == 5);
        Assert.True(owned.Contains(new Show { Id = 1, TmdbId = "777" }));
        Assert.False(owned.Contains(new Movie { Id = 1, ImdbId = "777" }));
    }

    [Fact]
    public void Presets_apply()
    {
        var c = new PluginConfiguration();
        Assert.True(Presets.Apply(c, Presets.SmallNas));
        Assert.Equal(1000, c.Movies.Limit);
        Assert.Equal(200, c.Shows.Limit);
        Assert.Equal(250, c.MaxTitlesPerRun);
        Assert.Equal(SortOrder.Newest, c.Movies.Sort);
        Assert.True(c.Movies.SortDescending);
        Assert.False(Presets.Apply(c, "nope"));
        Assert.True(Presets.Apply(c, "Sampler"));
        Assert.Equal(100, c.Movies.Limit);
    }
}
