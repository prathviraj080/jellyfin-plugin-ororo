using System.Text.Json;
using Jellyfin.Plugin.Ororo.Catalog;
using Jellyfin.Plugin.Ororo.Configuration;
using Jellyfin.Plugin.Ororo.Playback;
using Jellyfin.Plugin.Ororo.Sync;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ororo.Client;
using global::Ororo.Client.Errors;
using global::Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Tests;

public sealed class FakeOroro : IOroroClient
{
    public List<Movie> Movies { get; set; } = [];

    public List<Show> Shows { get; set; } = [];

    public Dictionary<int, ShowDetail> Details { get; } = [];

    public Dictionary<(string, int), PlaybackInfo> Playback { get; } = [];

    public Exception? CatalogError { get; set; }

    public Exception? DetailError { get; set; }

    public HashSet<int> FailingShows { get; } = [];

    public int ShowDetailCalls;

    public int PlaybackCalls;

    public static T Load<T>(string fixture) =>
        JsonSerializer.Deserialize<T>(global::Ororo.Client.Tests.Fixtures.Read(fixture), OroroClient.JsonOptions)!;

    public static FakeOroro FromFixtures()
    {
        var f = new FakeOroro
        {
            Movies = Load<JsonElement>("movies").GetProperty("movies").EnumerateArray()
                .Select(e => e.Deserialize<Movie>(OroroClient.JsonOptions)!).Where(m => m.Id > 0).ToList(),
            Shows = Load<JsonElement>("shows").GetProperty("shows").EnumerateArray()
                .Select(e => e.Deserialize<Show>(OroroClient.JsonOptions)!).ToList(),
        };
        var detail = Load<ShowDetail>("show_detail");
        detail.Episodes = detail.Episodes!.Where(e => e.Id > 0).ToList();
        f.Details[1713] = detail;
        foreach (var s in f.Shows.Where(s => s.Id != 1713))
        {
            f.Details[s.Id] = new ShowDetail
            {
                Id = s.Id,
                Name = s.Name,
                Episodes = [new Episode { Id = (s.Id * 1000) + 1, Name = "One", Season = 1, Number = "1" }, new Episode { Id = (s.Id * 1000) + 2, Name = "Two", Season = 1, Number = "2" }],
            };
        }

        f.Playback[("movie", 7578)] = Load<PlaybackInfo>("movie_detail");
        f.Playback[("episode", 51816)] = Load<PlaybackInfo>("episode_detail");
        return f;
    }

    public Task<IReadOnlyList<Movie>> GetMoviesAsync(CancellationToken cancellationToken) =>
        CatalogError is not null ? Task.FromException<IReadOnlyList<Movie>>(CatalogError) : Task.FromResult<IReadOnlyList<Movie>>(Movies.ToList());

    public Task<IReadOnlyList<Show>> GetShowsAsync(CancellationToken cancellationToken) =>
        CatalogError is not null ? Task.FromException<IReadOnlyList<Show>>(CatalogError) : Task.FromResult<IReadOnlyList<Show>>(Shows.ToList());

    public Task<ShowDetail> GetShowAsync(int id, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref ShowDetailCalls);
        if (DetailError is not null)
        {
            return Task.FromException<ShowDetail>(DetailError);
        }

        if (FailingShows.Contains(id))
        {
            return Task.FromException<ShowDetail>(new OroroUnavailableException("boom"));
        }

        if (!Details.TryGetValue(id, out var d))
        {
            return Task.FromException<ShowDetail>(new OroroNotFoundException("/shows/" + id));
        }

        // Return a copy, like a real API call would.
        return Task.FromResult(JsonSerializer.Deserialize<ShowDetail>(JsonSerializer.Serialize(d, OroroClient.JsonOptions), OroroClient.JsonOptions)!);
    }

    public Task<PlaybackInfo> GetMovieAsync(int id, CancellationToken cancellationToken) => Get("movie", id);

    public Task<PlaybackInfo> GetEpisodeAsync(int id, CancellationToken cancellationToken) => Get("episode", id);

    public Task<byte[]> DownloadAsync(Uri url, CancellationToken cancellationToken) =>
        Task.FromResult(System.Text.Encoding.UTF8.GetBytes("WEBVTT\n\n00:00.000 --> 00:01.000\n" + url.AbsolutePath + "\n"));

    public Task<LoginTestResult> TestLoginAsync(OroroCredentials? credentials, CancellationToken cancellationToken) =>
        Task.FromResult(new LoginTestResult(LoginTestStatus.Ok, "Login OK."));

    private Task<PlaybackInfo> Get(string kind, int id)
    {
        Interlocked.Increment(ref PlaybackCalls);
        return Playback.TryGetValue((kind, id), out var p)
            ? Task.FromResult(p)
            : Task.FromException<PlaybackInfo>(new OroroNotFoundException("/" + kind + "s/" + id));
    }
}

public sealed class FakeContext : IPluginContext
{
    public FakeContext(string dir)
    {
        DataFolderPath = Path.Combine(dir, "data");
        DefaultRootPath = Path.Combine(dir, "ororo");
        Configuration = new PluginConfiguration { Username = "user@example.com", Password = "hunter2-secret" };
        ConfigMigrator.Migrate(Configuration);
    }

    public PluginConfiguration Configuration { get; set; }

    public string DataFolderPath { get; }

    public string DefaultRootPath { get; }

    public string Version => "0.1.0";

    public int Saves { get; private set; }

    public void SaveConfiguration(PluginConfiguration configuration)
    {
        Configuration = configuration;
        Saves++;
    }
}

public sealed class FakeUrls : IServerUrlProvider
{
    public string Url { get; set; } = "http://localhost:8096";

    public string GetBaseUrl() => Url;

    public string GetAutoBaseUrl() => Url;

    public string? DetectFromRequest(HttpRequest request) => null;
}

public sealed class FakeLibraries : ILibraryGateway
{
    public int Refreshes;

    public IReadOnlyList<OroroLibrary> GetOroroLibraries(string root) => [];

    public Task<CreateLibrariesResult> CreateLibrariesAsync(string root, bool createMovies, bool createShows) =>
        Task.FromResult(new CreateLibrariesResult([], []));

    public Task ApplyBadgesAsync(string root, CancellationToken cancellationToken) => Task.CompletedTask;

    public long BadgeDiskUsage() => 0;

    public Task RefreshOroroLibrariesAsync(string root, CancellationToken cancellationToken)
    {
        Refreshes++;
        return Task.CompletedTask;
    }
}

public sealed class FakeFavorites : IFavoritesSource
{
    public List<string> Ids { get; } = [];

    public IReadOnlyCollection<string> GetFavoriteOroroIds() => Ids;
}

public sealed class FakeOwned : IOwnedTitlesSource
{
    public Catalog.OwnedTitles Owned { get; } = new();

    public Catalog.OwnedTitles GetOwnedTitles(string root) => Owned;
}

public sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 28, 3, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Captures every log line, to check nothing secret is logged.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines)
        {
            Lines.Add(logLevel + ": " + formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
        }
    }
}

/// <summary>A temp folder with a full sync engine wired to fakes.</summary>
public sealed class SyncHarness : IDisposable
{
    public SyncHarness(FakeOroro? ororo = null)
    {
        Dir = Directory.CreateTempSubdirectory("ororo-test-").FullName;
        Ororo = ororo ?? FakeOroro.FromFixtures();
        Context = new FakeContext(Dir);
        Store = new SyncStateStore(Context.DataFolderPath, NullLogger<SyncStateStore>.Instance);
        Signer = new UrlSigner(() => Context.Configuration.SigningSecret);
        Engine = new SyncEngine(Ororo, Store, Context, Urls, Signer, Libraries, Favorites, new CatalogCache(Ororo), Logger, Time, Owned);
    }

    public string Dir { get; }

    public FakeOroro Ororo { get; }

    public FakeContext Context { get; }

    public SyncStateStore Store { get; }

    public UrlSigner Signer { get; }

    public FakeUrls Urls { get; } = new();

    public FakeLibraries Libraries { get; } = new();

    public FakeFavorites Favorites { get; } = new();

    public FakeOwned Owned { get; } = new();

    public ManualTime Time { get; } = new();

    public CapturingLogger<SyncEngine> Logger { get; } = new();

    public SyncEngine Engine { get; }

    public string Root => Context.DefaultRootPath;

    public async Task<SyncReport> RunAsync(CancellationToken ct = default)
    {
        var report = await Engine.RunAsync(new Progress<double>(), ct);
        await Engine.ScanTask; // the library scan runs in the background
        return report;
    }

    public List<string> Files() =>
        Directory.Exists(Root)
            ? Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList()
            : [];

    public void Dispose()
    {
        Engine.Dispose();
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
