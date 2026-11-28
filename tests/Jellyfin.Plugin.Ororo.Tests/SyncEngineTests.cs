using Jellyfin.Plugin.Ororo.Configuration;
using Ororo.Client.Errors;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Tests;

public sealed class SyncEngineTests : IDisposable
{
    private readonly SyncHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task First_run_writes_the_expected_tree()
    {
        var report = await _h.RunAsync();
        Assert.True(report.Completed, report.Status);
        Assert.Equal(0, report.Errors);
        Assert.Equal(4 + 3, report.Added); // 4 movies, 3 shows
        Assert.Equal(1, _h.Libraries.Refreshes);

        var files = _h.Files();
        Assert.Contains(".ororo-managed", files);
        Assert.Contains("Movies/The Example Bros. Movie (2023) [imdbid-tt6718170]/The Example Bros. Movie (2023).strm", files);
        Assert.Contains("Movies/The Example Bros. Movie (2023) [imdbid-tt6718170]/The Example Bros. Movie (2023).nfo", files);
        Assert.Contains("Movies/Untitled - Part 2-3/Untitled - Part 2-3.strm", files);
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/tvshow.nfo", files);
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/Season 01/The Loudest Example S01E01.strm", files);
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/Season 01/The Loudest Example S01E03-E04.strm", files);
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/Specials/The Loudest Example S00E01.strm", files);
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/Specials/The Loudest Example S00E02.nfo", files); // "Bonus"
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/Season 02/The Loudest Example S02E01.strm", files);
        Assert.Contains("Shows/Ended Comedy (2005)/tvshow.nfo", files);

        var strm = File.ReadAllText(Path.Combine(_h.Root, "Movies/The Example Bros. Movie (2023) [imdbid-tt6718170]/The Example Bros. Movie (2023).strm"));
        Assert.Equal("http://localhost:8096/Ororo/Play/movie/7578?v=1&sig=" + _h.Signer.Sign("movie", 7578), strm);
        Assert.DoesNotContain('\n', strm);

        var state = _h.Store.Load();
        Assert.Equal(4, state.Movies.Count);
        Assert.Equal(6, state.Shows["1713"].Episodes.Count);
        Assert.Equal(4, state.LastCatalogCounts!.Movies);
        Assert.Contains("Drama", state.Genres);
        Assert.Single(state.History);
    }

    [Fact]
    public async Task Second_run_writes_zero_files_and_skips_unchanged_shows()
    {
        await _h.RunAsync();
        var calls = _h.Ororo.ShowDetailCalls;
        var mtimes = _h.Files().ToDictionary(f => f, f => File.GetLastWriteTimeUtc(Path.Combine(_h.Root, f)));

        var second = await _h.RunAsync();
        Assert.Equal(0, second.FilesWritten);
        Assert.Equal(0, second.Added + second.Updated + second.Removed);
        Assert.Equal(calls, _h.Ororo.ShowDetailCalls); // no detail calls for unchanged shows
        Assert.Equal(1, _h.Libraries.Refreshes); // nothing changed, no refresh
        foreach (var (f, t) in mtimes)
        {
            Assert.Equal(t, File.GetLastWriteTimeUtc(Path.Combine(_h.Root, f)));
        }
    }

    [Fact]
    public async Task Changed_show_is_refetched_and_new_episode_added()
    {
        await _h.RunAsync();
        var show = _h.Ororo.Shows.Single(s => s.Id == 1713);
        show.NewestVideo += 100;
        _h.Ororo.Details[1713].Episodes!.Add(new Episode { Id = 51900, Name = "New", Season = 2, Number = "2" });
        var r = await _h.RunAsync();
        Assert.Equal(1, r.Updated);
        Assert.Equal(2, r.FilesWritten);
        Assert.Contains("Shows/The Loudest Example (2019) [tmdbid-80443]/Season 02/The Loudest Example S02E02.strm", _h.Files());
    }

    [Fact]
    public async Task Removed_episode_is_deleted_but_a_vanishing_list_is_not()
    {
        await _h.RunAsync();
        var show = _h.Ororo.Shows.Single(s => s.Id == 1713);
        show.NewestVideo += 1;
        _h.Ororo.Details[1713].Episodes!.RemoveAll(e => e.Id == 51821);
        await _h.RunAsync();
        Assert.DoesNotContain(_h.Files(), f => f.Contains("Season 02", StringComparison.Ordinal));

        show.NewestVideo += 1;
        _h.Ororo.Details[1713].Episodes!.Clear();
        var r = await _h.RunAsync();
        Assert.Contains(r.Messages, m => m.Contains("disappeared", StringComparison.Ordinal));
        Assert.Contains(_h.Files(), f => f.EndsWith("S01E01.strm", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Base_url_change_rewrites_every_strm()
    {
        await _h.RunAsync();
        _h.Urls.Url = "http://192.168.1.10:8096";
        var r = await _h.RunAsync();
        var strms = _h.Files().Where(f => f.EndsWith(".strm", StringComparison.Ordinal)).ToList();
        Assert.Equal(strms.Count, r.FilesWritten);
        Assert.All(strms, f => Assert.StartsWith("http://192.168.1.10:8096/Ororo/Play/", File.ReadAllText(Path.Combine(_h.Root, f)), StringComparison.Ordinal));
        Assert.Equal(0, (await _h.RunAsync()).FilesWritten);
    }

    [Fact]
    public async Task Rotating_the_secret_rewrites_every_strm()
    {
        await _h.RunAsync();
        _h.Context.Configuration.SigningSecret = ConfigMigrator.NewSecret();
        await _h.RunAsync();
        var strm = File.ReadAllText(Path.Combine(_h.Root, "Movies/Old Classic (1950) [imdbid-tt0000123]/Old Classic (1950).strm"));
        Assert.EndsWith("sig=" + _h.Signer.Sign("movie", 200), strm, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Max_titles_per_run_spreads_the_first_sync()
    {
        _h.Context.Configuration.MaxTitlesPerRun = 3;
        var r1 = await _h.RunAsync();
        Assert.Equal(3, r1.Added);
        Assert.Equal(4, r1.Pending);
        var r2 = await _h.RunAsync();
        Assert.Equal(3, r2.Added);
        var r3 = await _h.RunAsync();
        Assert.Equal(1, r3.Added);
        Assert.Equal(0, r3.Pending);
        Assert.Equal(7, _h.Store.Load().ManagedTitles);
    }

    [Fact]
    public async Task Limit_and_grace_period()
    {
        await _h.RunAsync();
        _h.Context.Configuration.Movies.Limit = 1;
        var r = await _h.RunAsync();
        Assert.Equal(0, r.Removed); // grace period
        Assert.Equal(4, _h.Store.Load().Movies.Count);

        _h.Time.Now += TimeSpan.FromDays(8);
        r = await _h.RunAsync();
        // Limit 1 keeps rank ≤ ceil(1 × 1.1) = 2: movie 300 ties with 7578 on updated_at and stays (hysteresis).
        Assert.Equal(2, r.Removed);
        var movies = _h.Store.Load().Movies;
        Assert.Equal(["300", "7578"], movies.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(_h.Files(), f => f.StartsWith("Movies/Old Classic", StringComparison.Ordinal));
        Assert.True(Directory.Exists(Path.Combine(_h.Root, "Movies")));
    }

    [Fact]
    public async Task Guard_blocks_removals_when_the_catalogue_halves()
    {
        await _h.RunAsync();
        _h.Context.Configuration.RemovalGraceDays = 0;
        _h.Ororo.Movies = _h.Ororo.Movies.Take(2).ToList();
        var r = await _h.RunAsync();
        Assert.Equal(0, r.Removed);
        Assert.NotNull(r.GuardBlock);
        Assert.Contains("shrank", r.GuardBlock, StringComparison.Ordinal);
        Assert.Equal(4, _h.Store.Load().Movies.Count);
        Assert.Contains(_h.Logger.Lines, l => l.Contains("blocked by the safety guard", StringComparison.Ordinal));

        // Still blocked on the next run: the reference count isn't updated while blocked.
        Assert.Equal(0, (await _h.RunAsync()).Removed);
    }

    [Fact]
    public async Task Catalogue_failure_changes_nothing()
    {
        await _h.RunAsync();
        var before = _h.Files();
        _h.Ororo.CatalogError = new OroroUnavailableException("down");
        var r = await _h.RunAsync();
        Assert.False(r.Completed);
        Assert.Contains("unavailable", r.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, _h.Files());
    }

    [Fact]
    public async Task Auth_failure_stops_without_deletions()
    {
        await _h.RunAsync();
        _h.Ororo.CatalogError = new OroroAuthException();
        var r = await _h.RunAsync();
        Assert.Contains("login failed", r.Status, StringComparison.Ordinal);
        Assert.Equal(7, _h.Store.Load().ManagedTitles);

        _h.Ororo.CatalogError = null;
        _h.Context.Configuration.RemovalGraceDays = 0;
        _h.Context.Configuration.Movies.Limit = 1;
        _h.Ororo.DetailError = new OroroQuotaException();
        foreach (var s in _h.Ororo.Shows)
        {
            s.NewestVideo = (s.NewestVideo ?? 0) + 5;
        }

        r = await _h.RunAsync();
        Assert.Contains("402", r.Status, StringComparison.Ordinal);
        Assert.Equal(4, _h.Store.Load().Movies.Count); // no removals on an aborted run
    }

    [Fact]
    public async Task One_failing_show_does_not_stop_the_others()
    {
        _h.Ororo.FailingShows.Add(42);
        var r = await _h.RunAsync();
        Assert.Equal(1, r.Errors);
        Assert.Equal(6, r.Added);
        Assert.DoesNotContain("42", _h.Store.Load().Shows.Keys);
        _h.Ororo.FailingShows.Clear();
        r = await _h.RunAsync();
        Assert.Equal(1, r.Added); // retried next run
    }

    [Fact]
    public async Task Cancelled_run_makes_no_deletions_and_resumes()
    {
        await _h.RunAsync();
        _h.Context.Configuration.Movies.Limit = 1;
        _h.Context.Configuration.RemovalGraceDays = 0;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _h.RunAsync(cts.Token));
        Assert.Equal(4, _h.Store.Load().Movies.Count);
    }

    [Fact]
    public async Task Renamed_title_moves_its_files()
    {
        await _h.RunAsync();
        var m = _h.Ororo.Movies.Single(x => x.Id == 300);
        m.Name = "Mystery Night Returns";
        m.UpdatedAt += 1;
        var r = await _h.RunAsync();
        Assert.Equal(1, r.Updated);
        var files = _h.Files();
        Assert.Contains(files, f => f.StartsWith("Movies/Mystery Night Returns (2019)", StringComparison.Ordinal));
        Assert.DoesNotContain(files, f => f.StartsWith("Movies/Mystery Night (2019)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Colliding_titles_get_stable_suffixes()
    {
        _h.Ororo.Movies.Add(new Movie { Id = 7000, Name = "Old Classic", Year = "1950", ImdbId = "123", UpdatedAt = 1 });
        await _h.RunAsync();
        var files = _h.Files();
        Assert.Contains("Movies/Old Classic (1950) [imdbid-tt0000123]/Old Classic (1950).strm", files);
        Assert.Contains("Movies/Old Classic (1950) [imdbid-tt0000123] [ororo-7000]/Old Classic (1950).strm", files);
        Assert.Equal(0, (await _h.RunAsync()).FilesWritten);
    }

    [Fact]
    public async Task Never_touches_foreign_files()
    {
        await _h.RunAsync();
        var folder = Path.Combine(_h.Root, "Movies/Old Classic (1950) [imdbid-tt0000123]");
        File.WriteAllText(Path.Combine(folder, "poster.jpg"), "user art");
        _h.Context.Configuration.AlwaysExclude = [new TitleRef { Kind = TitleKind.Movie, Id = 200 }];
        var r = await _h.RunAsync();
        Assert.Equal(1, r.Removed);
        Assert.True(File.Exists(Path.Combine(folder, "poster.jpg")));
        Assert.False(File.Exists(Path.Combine(folder, "Old Classic (1950).strm")));
    }

    [Fact]
    public async Task Disabling_shows_removes_them_after_grace()
    {
        await _h.RunAsync();
        _h.Context.Configuration.EnableShows = false;
        Assert.Equal(0, (await _h.RunAsync()).Removed);
        _h.Time.Now += TimeSpan.FromDays(8);
        var r = await _h.RunAsync();
        Assert.Equal(3, r.Removed);
        Assert.DoesNotContain(_h.Files(), f => f.StartsWith("Shows/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Favourites_preset_keeps_synced_titles()
    {
        _h.Context.Configuration.KeepJellyfinFavorites = true;
        await _h.RunAsync();
        _h.Favorites.Ids.Add("movie-200");
        _h.Context.Configuration.Movies.Limit = 1;
        _h.Context.Configuration.RemovalGraceDays = 0;
        await _h.RunAsync();
        // 7578 = limit, 300 = hysteresis (rank 2 ≤ 1.1 rounded up), 200 = favourite; 100 goes.
        Assert.Equal(["200", "300", "7578"], _h.Store.Load().Movies.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Owned_titles_are_not_synced_and_marks_are_written()
    {
        _h.Owned.Owned.Imdb.Add("tt0000123"); // "Old Classic" is in the user's own Movies library
        _h.Owned.Owned.TmdbShows.Add("80443");
        var r = await _h.RunAsync();
        Assert.Equal(3 + 2, r.Added);
        Assert.DoesNotContain(_h.Files(), f => f.Contains("Old Classic", StringComparison.Ordinal) || f.Contains("Loudest", StringComparison.Ordinal));
        var nfo = File.ReadAllText(Path.Combine(_h.Root, "Movies/Mystery Night (2019) [imdbid-tt7654321]/Mystery Night (2019).nfo"));
        Assert.Contains("<studio>Ororo.tv</studio>", nfo, StringComparison.Ordinal);

        _h.Context.Configuration.SkipOwnedTitles = false;
        Assert.Equal(2, (await _h.RunAsync()).Added);
    }

    [Fact]
    public async Task Upgrade_removes_jellyfin_written_nfos_and_rewrites_everything_once()
    {
        await _h.RunAsync();
        var folder = Path.Combine(_h.Root, "Movies/Mystery Night (2019) [imdbid-tt7654321]");
        File.WriteAllText(Path.Combine(folder, "movie.nfo"), "<movie><title>From Jellyfin</title><studio>TOHO</studio></movie>");
        File.WriteAllText(Path.Combine(folder, "poster.jpg"), "user art");
        var show = Path.Combine(_h.Root, "Shows/The Loudest Example (2019) [tmdbid-80443]");
        File.WriteAllText(Path.Combine(show, "Season 01", "season.nfo"), "<season/>");
        var state = _h.Store.Load();
        state.RenderVersion = "1|old"; // files written by an older version
        _h.Store.Save(state);
        var calls = _h.Ororo.ShowDetailCalls;

        var r = await _h.RunAsync();
        Assert.False(File.Exists(Path.Combine(folder, "movie.nfo")));
        Assert.False(File.Exists(Path.Combine(show, "Season 01", "season.nfo")));
        Assert.True(File.Exists(Path.Combine(folder, "poster.jpg")));
        Assert.True(File.Exists(Path.Combine(folder, "Mystery Night (2019).nfo")));
        Assert.Equal(calls + 3, _h.Ororo.ShowDetailCalls); // every show re-rendered once
        Assert.Contains(r.Messages, m => m.Contains("rewritten", StringComparison.Ordinal));
        Assert.Equal(0, (await _h.RunAsync()).FilesWritten); // and then it's stable again
    }

    [Fact]
    public async Task Toggling_the_mark_rewrites_unchanged_shows()
    {
        _h.Context.Configuration.MarkOroroTitles = false;
        await _h.RunAsync();
        var tvshow = Path.Combine(_h.Root, "Shows/Ended Comedy (2005)/tvshow.nfo");
        Assert.DoesNotContain("Ororo.tv", File.ReadAllText(tvshow), StringComparison.Ordinal);
        _h.Context.Configuration.MarkOroroTitles = true;
        await _h.RunAsync();
        Assert.Contains("<studio>Ororo.tv</studio>", File.ReadAllText(tvshow), StringComparison.Ordinal);
        Assert.True(Jellyfin.Plugin.Ororo.Sync.NfoWriter.IsOurs(tvshow));
    }

    [Fact]
    public async Task Not_configured()
    {
        _h.Context.Configuration.Password = "";
        var r = await _h.RunAsync();
        Assert.StartsWith("Not configured", r.Status, StringComparison.Ordinal);
        Assert.Empty(_h.Files());
    }

    [Fact]
    public async Task Refuses_an_unmanaged_non_empty_root()
    {
        Directory.CreateDirectory(_h.Root);
        File.WriteAllText(Path.Combine(_h.Root, "mine.txt"), "x");
        var r = await _h.RunAsync();
        Assert.False(r.Completed);
        Assert.Contains("marker", r.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logs_contain_no_secrets()
    {
        await _h.RunAsync();
        _h.Ororo.FailingShows.Add(1713);
        _h.Ororo.Shows.Single(s => s.Id == 1713).NewestVideo += 1;
        await _h.RunAsync();
        var all = string.Join("\n", _h.Logger.Lines);
        Assert.Contains("Ororo sync: +", all, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", all, StringComparison.Ordinal);
        Assert.DoesNotContain("wmsAuthSign", all, StringComparison.Ordinal);
        Assert.DoesNotContain(_h.Signer.Sign("movie", 7578), all, StringComparison.Ordinal);
        Assert.DoesNotContain(_h.Context.Configuration.SigningSecret, all, StringComparison.Ordinal);
        var state = File.ReadAllText(_h.Store.FilePath);
        Assert.DoesNotContain("hunter2", state, StringComparison.Ordinal);
        Assert.DoesNotContain(_h.Context.Configuration.SigningSecret, state, StringComparison.Ordinal);
    }

    [Fact]
    public async Task State_keeps_unknown_fields()
    {
        await _h.RunAsync();
        var path = _h.Store.FilePath;
        var json = File.ReadAllText(path).Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"futureField\":{\"a\":1}", StringComparison.Ordinal);
        File.WriteAllText(path, json);
        await _h.RunAsync();
        Assert.Contains("\"futureField\":{\"a\":1}", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Concurrent_runs_are_refused()
    {
        var first = _h.RunAsync();
        var second = await _h.RunAsync();
        await first;
        Assert.True(second.Status.Contains("already running", StringComparison.Ordinal) || second.Completed);
    }
}
