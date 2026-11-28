using System.Diagnostics;
using System.Globalization;
using System.Text;
using Jellyfin.Plugin.Ororo.Catalog;
using Jellyfin.Plugin.Ororo.Configuration;
using Jellyfin.Plugin.Ororo.Playback;
using Microsoft.Extensions.Logging;
using Ororo.Client;
using Ororo.Client.Errors;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>The sync algorithm of §7.4.2.</summary>
public sealed class SyncEngine : IDisposable
{
    /// <summary>State is saved after this many titles.</summary>
    public const int SaveEvery = 50;

    private readonly IOroroClient _client;
    private readonly ISyncStateStore _store;
    private readonly IPluginContext _context;
    private readonly IServerUrlProvider _urls;
    private readonly UrlSigner _signer;
    private readonly ILibraryGateway _libraries;
    private readonly IFavoritesSource _favorites;
    private readonly CatalogCache _catalog;
    private readonly IOwnedTitlesSource? _owned;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2213:Disposable fields should be disposed", Justification = "Disposing it at shutdown made an unwinding sync throw; see Dispose.")]
    private readonly SemaphoreSlim _running = new(1, 1);
    private readonly Lock _scanLock = new();
    private bool _scanAgain;

    /// <summary>Initializes a new instance of the <see cref="SyncEngine"/> class.</summary>
    /// <param name="client">Ororo client.</param>
    /// <param name="store">State store.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="urls">Base URL provider.</param>
    /// <param name="signer">URL signer.</param>
    /// <param name="libraries">Library gateway.</param>
    /// <param name="favorites">Favourites source.</param>
    /// <param name="catalog">Catalogue cache.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="time">Time source.</param>
    /// <param name="owned">Owned-titles source (null: never skip).</param>
    public SyncEngine(
        IOroroClient client,
        ISyncStateStore store,
        IPluginContext context,
        IServerUrlProvider urls,
        UrlSigner signer,
        ILibraryGateway libraries,
        IFavoritesSource favorites,
        CatalogCache catalog,
        ILogger<SyncEngine> logger,
        TimeProvider? time = null,
        IOwnedTitlesSource? owned = null)
    {
        _owned = owned;
        _client = client;
        _store = store;
        _context = context;
        _urls = urls;
        _signer = signer;
        _libraries = libraries;
        _favorites = favorites;
        _catalog = catalog;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Gets a value indicating whether a run is in progress.</summary>
    public bool IsRunning => _running.CurrentCount == 0;

    /// <summary>Gets a value indicating whether Jellyfin is still scanning the Ororo libraries after a run.</summary>
    public bool ScanInProgress => !ScanTask.IsCompleted;

    /// <summary>Gets the current (or last) background library scan.</summary>
    public Task ScanTask { get; private set; } = Task.CompletedTask;

    /// <summary>Runs one sync.</summary>
    /// <param name="progress">Progress 0–100.</param>
    /// <param name="cancellationToken">Cancellation. A cancelled run makes no deletions.</param>
    /// <returns>The report.</returns>
    public async Task<SyncReport> RunAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!await _running.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new SyncReport { StartedUtc = _time.GetUtcNow().UtcDateTime, Status = "A sync is already running." };
        }

        try
        {
            return await RunCoreAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _running.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The run gate is deliberately not disposed: Jellyfin disposes singletons at shutdown while a sync may still be
    /// unwinding, and releasing a disposed SemaphoreSlim throws (seen on the live server). It holds no OS handle.
    /// </remarks>
    public void Dispose()
    {
    }

    private void StartScan(string root)
    {
        lock (_scanLock)
        {
            if (!ScanTask.IsCompleted)
            {
                _scanAgain = true; // coalesce: one more pass after the current one
                return;
            }

            ScanTask = Task.Run(async () =>
            {
                do
                {
                    lock (_scanLock)
                    {
                        _scanAgain = false;
                    }

                    try
                    {
                        await _libraries.RefreshOroroLibrariesAsync(root, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning("Ororo: library scan failed: {Error}", ex.Message);
                    }
                }
                while (Volatile.Read(ref _scanAgain));
            });
        }
    }

    private static string StrmPath(string folder, string fileBase) => folder + "/" + fileBase + ".strm";

    private static string NfoPath(string folder, string fileBase) => folder + "/" + fileBase + ".nfo";

    private static string Key(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static int ParseKey(string key) => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static string FolderName(string? relPath) =>
        string.IsNullOrEmpty(relPath) ? string.Empty : relPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;

    private static (int Movies, int Shows) SplitBudget(int budget, int newMovies, int newShows)
    {
        if (budget <= 0)
        {
            return (int.MaxValue, int.MaxValue);
        }

        var total = newMovies + newShows;
        if (total <= budget)
        {
            return (newMovies, newShows);
        }

        var movies = (int)Math.Round(budget * (double)newMovies / total, MidpointRounding.AwayFromZero);
        movies = Math.Clamp(movies, newShows == 0 ? budget : 0, newMovies);
        var shows = Math.Min(newShows, budget - movies);
        return (movies, shows);
    }

    private async Task<SyncReport> RunCoreAsync(IProgress<double> progress, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var now = _time.GetUtcNow().UtcDateTime;
        var report = new SyncReport { StartedUtc = now };
        var config = _context.Configuration;
        var state = _store.Load();

        if (!_context.Credentials().IsComplete)
        {
            return Finish(report, state, stopwatch, "Not configured: enter your Ororo login in the plugin settings.", completed: false);
        }

        if (!config.EnableMovies && !config.EnableShows && state.ManagedTitles == 0)
        {
            return Finish(report, state, stopwatch, "Nothing to do: movies and shows are both switched off.", completed: true);
        }

        var writer = new LibraryWriter(_context.EffectiveRootPath(), _logger);
        try
        {
            writer.EnsureRoot();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            report.Errors++;
            return Finish(report, state, stopwatch, "Library folder problem: " + ex.Message, completed: false);
        }

        progress.Report(0);

        // 1. Catalogue. If it fails, make no changes at all.
        IReadOnlyList<Movie>? movies = null;
        IReadOnlyList<Show>? shows = null;
        try
        {
            if (config.EnableMovies)
            {
                movies = await _catalog.GetMoviesAsync(refresh: true, ct).ConfigureAwait(false);
            }

            progress.Report(5);
            if (config.EnableShows)
            {
                shows = await _catalog.GetShowsAsync(refresh: true, ct).ConfigureAwait(false);
            }

            progress.Report(10);
        }
        catch (OroroAuthException)
        {
            return Finish(report, state, stopwatch, "Ororo login failed. Check the email and password in the plugin settings.", completed: false, error: true);
        }
        catch (OroroQuotaException)
        {
            return Finish(report, state, stopwatch, "Ororo refused (HTTP 402): the account looks like a free plan or its quota is used up. This plugin needs a paid Ororo plan.", completed: false, error: true);
        }
        catch (OroroException ex)
        {
            if (ex.InnerException is not null)
            {
                _logger.LogWarning("Ororo catalogue fetch failed: {Error} ({Inner}: {InnerMessage})", Redaction.Redact(ex.Message), ex.InnerException.GetType().Name, Redaction.Redact(ex.InnerException.Message));
            }

            return Finish(report, state, stopwatch, "Ororo unavailable, nothing changed: " + Redaction.Redact(ex.Message), completed: false, error: true);
        }

        var counts = new CatalogCounts { Movies = movies?.Count, Shows = shows?.Count };
        UpdateFacets(state, movies, shows);

        var baseUrl = _urls.GetBaseUrl();
        var fingerprint = _signer.Fingerprint();
        var strmChanged = !string.Equals(state.BaseUrl, baseUrl, StringComparison.Ordinal)
                          || !string.Equals(state.SignerFingerprint, fingerprint, StringComparison.Ordinal);
        if (strmChanged && state.ManagedTitles > 0)
        {
            _logger.LogInformation("Ororo: play URL base or signing key changed; rewriting .strm files.");
        }

        // NFO render version: when the template or an NFO-affecting setting changes, every NFO is rewritten once
        // (including shows that didn't change on Ororo, and titles in their grace period), and NFOs that this plugin
        // didn't write (e.g. Jellyfin's own movie.nfo, which shadows ours) are removed from the managed folders.
        var renderVersion = string.Create(CultureInfo.InvariantCulture, $"{NfoWriter.TemplateVersion}|mark={config.MarkOroroTitles}|art={config.WriteOroroArtwork}");
        var renderChanged = state.ManagedTitles > 0 && !string.Equals(state.RenderVersion, renderVersion, StringComparison.Ordinal);
        if (renderChanged)
        {
            _logger.LogInformation("Ororo: NFO format or settings changed; rewriting all NFO files once.");
            report.AddMessage("NFO format or settings changed: all NFO files are rewritten in this run.");
            RemoveForeignNfos(state, writer);
        }

        // 2. Selection.
        var favorites = config.KeepJellyfinFavorites ? _favorites.GetFavoriteOroroIds() : (IReadOnlyCollection<string>)[];
        var owned = OwnedTitles.None;
        if (config.SkipOwnedTitles && _owned is not null)
        {
            try
            {
                owned = _owned.GetOwnedTitles(writer.Root);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Ororo: could not read your other libraries to skip owned titles: {Error}", ex.Message);
            }
        }

        var movieSelection = Select(TitleKind.Movie, movies, config, state.Movies.ToDictionary(kv => ParseKey(kv.Key), kv => kv.Value.FirstUnselectedUtc), favorites, now, owned);
        var showSelection = Select(TitleKind.Show, shows, config, state.Shows.ToDictionary(kv => ParseKey(kv.Key), kv => kv.Value.FirstUnselectedUtc), favorites, now, owned);
        if (movieSelection.OwnedCount + showSelection.OwnedCount > 0)
        {
            _logger.LogInformation("Ororo: skipping {Movies} movies and {Shows} shows you already have in other libraries.", movieSelection.OwnedCount, showSelection.OwnedCount);
        }

        var newMovies = movieSelection.Desired.Count(m => !state.Movies.ContainsKey(Key(m.Id)));
        var newShows = showSelection.Desired.Count(s => !state.Shows.ContainsKey(Key(s.Id)));
        var (movieBudget, showBudget) = SplitBudget(config.MaxTitlesPerRun, newMovies, newShows);

        var totalWork = Math.Max(1, movieSelection.Desired.Count + showSelection.Desired.Count);
        var done = 0;
        void Step()
        {
            done++;
            progress.Report(10 + (85.0 * done / totalWork));
            if (done % SaveEvery == 0)
            {
                _store.Save(state);
            }
        }

        var aborted = false;
        try
        {
            // 3. Movies.
            SyncMovies(movieSelection, movies ?? [], state, writer, baseUrl, strmChanged, renderChanged, config.WriteOroroArtwork, ref movieBudget, report, Step, ct);

            // 4. Shows.
            await SyncShowsAsync(showSelection, shows ?? [], state, writer, baseUrl, strmChanged, renderChanged, showBudget, report, Step, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _store.Save(state);
            report.FilesWritten = writer.FilesWritten;
            Finish(report, state, stopwatch, "Cancelled; no removals were made. The next run continues where this one stopped.", completed: false);
            throw;
        }
        catch (OroroAuthException)
        {
            aborted = true;
            report.Status = "Ororo login failed during the sync; stopped without removing anything.";
        }
        catch (OroroQuotaException)
        {
            aborted = true;
            report.Status = "Ororo refused (HTTP 402) during the sync; stopped without removing anything. This plugin needs a paid Ororo plan.";
        }

        if (aborted)
        {
            report.Errors++;
            report.FilesWritten = writer.FilesWritten;
            return Finish(report, state, stopwatch, report.Status, completed: false);
        }

        // Retained titles: remember when they fell out of the selection.
        foreach (var (id, since) in movieSelection.FirstUnselected)
        {
            if (state.Movies.TryGetValue(Key(id), out var ms))
            {
                ms.FirstUnselectedUtc = since;
            }
        }

        foreach (var (id, since) in showSelection.FirstUnselected)
        {
            if (state.Shows.TryGetValue(Key(id), out var ss))
            {
                ss.FirstUnselectedUtc = since;
            }
        }

        // 5. Removals, if the guard allows.
        ct.ThrowIfCancellationRequested();
        var decision = SafetyGuard.Evaluate(new GuardInput
        {
            Current = counts,
            Previous = state.LastCatalogCounts,
            CatalogErrors = false,
            Cancelled = ct.IsCancellationRequested,
            PlannedRemovals = movieSelection.Remove.Count + showSelection.Remove.Count,
            ManagedTitles = state.ManagedTitles,
            ThresholdPercent = config.DeleteThresholdPercent,
        });

        if (decision.Allowed)
        {
            foreach (var id in movieSelection.Remove)
            {
                if (state.Movies.Remove(Key(id), out var ms))
                {
                    writer.DeleteFolder(ms.Path);
                    report.Removed++;
                    report.RemovedTitles.Add("movie " + Key(id) + " " + ms.Name);
                    _logger.LogDebug("Ororo: removed movie {Id} ({Name})", id, ms.Name);
                }
            }

            foreach (var id in showSelection.Remove)
            {
                if (state.Shows.Remove(Key(id), out var ss))
                {
                    writer.DeleteFolder(ss.Path);
                    report.Removed++;
                    report.RemovedTitles.Add("show " + Key(id) + " " + ss.Name);
                    _logger.LogDebug("Ororo: removed show {Id} ({Name})", id, ss.Name);
                }
            }

            state.LastCatalogCounts = new CatalogCounts
            {
                Movies = counts.Movies ?? state.LastCatalogCounts?.Movies,
                Shows = counts.Shows ?? state.LastCatalogCounts?.Shows,
            };
            state.LastGuardBlock = null;
        }
        else if (movieSelection.Remove.Count + showSelection.Remove.Count > 0 || decision.Reason?.Contains("shrank", StringComparison.Ordinal) == true)
        {
            report.GuardBlock = decision.Reason;
            state.LastGuardBlock = decision.Reason;
            _logger.LogWarning("Ororo: removals blocked by the safety guard: {Reason}", decision.Reason);
        }

        state.BaseUrl = baseUrl;
        state.SignerFingerprint = fingerprint;
        state.RenderVersion = renderVersion;
        state.LastSuccessUtc = _time.GetUtcNow().UtcDateTime;
        report.FilesWritten = writer.FilesWritten;
        _store.Save(state);
        progress.Report(95);

        // 6. Scan only the Ororo libraries, in the background: the run is done once the files are written. Jellyfin's
        // scan of a first batch can take 20 minutes on a small NAS (seen live), and the sync shouldn't sit at 95%.
        if (report.Changed)
        {
            StartScan(writer.Root);
        }

        progress.Report(100);

        var status = new StringBuilder(report.Errors == 0 ? "OK" : string.Create(CultureInfo.InvariantCulture, $"Completed with {report.Errors} errors"));
        if (report.Pending > 0)
        {
            status.Append(CultureInfo.InvariantCulture, $"; {report.Pending} new titles wait for the next runs (max {config.MaxTitlesPerRun} per run)");
        }

        if (report.GuardBlock is not null)
        {
            status.Append("; removals blocked: ").Append(report.GuardBlock);
        }

        return Finish(report, state, stopwatch, status.ToString(), completed: true);
    }

    private SelectionResult Select(
        TitleKind kind,
        IReadOnlyList<CatalogItem>? catalog,
        PluginConfiguration config,
        Dictionary<int, DateTime?> synced,
        IReadOnlyCollection<string> favorites,
        DateTime now,
        OwnedTitles owned)
    {
        var prefix = kind == TitleKind.Movie ? "movie-" : "show-";
        var keep = favorites
            .Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(f => ParseKey(f[prefix.Length..]))
            .Where(id => id > 0)
            .ToHashSet();
        return CatalogSelector.Select(new SelectionInput
        {
            Catalog = config.IsEnabled(kind) ? catalog ?? [] : [],
            Options = config.For(kind),
            AlwaysInclude = (config.AlwaysInclude ?? []).Where(t => t.Kind == kind).Select(t => t.Id).ToHashSet(),
            AlwaysExclude = (config.AlwaysExclude ?? []).Where(t => t.Kind == kind).Select(t => t.Id).ToHashSet(),
            KeepIfSynced = keep,
            Owned = owned,
            Synced = synced,
            NowUtc = now,
            GraceDays = config.RemovalGraceDays,
        });
    }

    private void SyncMovies(
        SelectionResult selection,
        IReadOnlyList<Movie> catalog,
        SyncState state,
        LibraryWriter writer,
        string baseUrl,
        bool strmChanged,
        bool renderChanged,
        bool artwork,
        ref int budget,
        SyncReport report,
        Action step,
        CancellationToken ct)
    {
        var existing = state.Movies.ToDictionary(kv => ParseKey(kv.Key), kv => FolderName(kv.Value.Path));
        var names = Naming.AllocateNames(selection.Desired.Select(m => (m.Id, Naming.MovieFolder(m))), existing);

        foreach (var movie in selection.Desired)
        {
            ct.ThrowIfCancellationRequested();
            var key = Key(movie.Id);
            state.Movies.TryGetValue(key, out var old);
            if (old is null)
            {
                if (budget <= 0)
                {
                    report.Pending++;
                    step();
                    continue;
                }

                budget--;
            }

            try
            {
                var folder = Naming.MoviesFolder + "/" + names[movie.Id];
                var sameFolder = old is not null && string.Equals(old.Path, folder, StringComparison.Ordinal);
                var fileBase = sameFolder && !string.IsNullOrEmpty(old!.File) && old.File == Naming.MovieFileBase(movie)
                    ? old.File!
                    : Naming.MovieFileBase(movie);
                var strm = Encoding.UTF8.GetBytes(_signer.BuildPlayUrl(baseUrl, PlayKind.Movie, movie.Id));
                var nfo = NfoWriter.Movie(movie, artwork, _context.Configuration.MarkOroroTitles);
                var hash = LibraryWriter.Hash(strm, nfo);

                var upToDate = sameFolder && old!.Hash == hash && old.File == fileBase
                               && writer.Exists(StrmPath(folder, fileBase)) && writer.Exists(NfoPath(folder, fileBase));
                if (!upToDate)
                {
                    var wrote = writer.Write(StrmPath(folder, fileBase), strm) == WriteOutcome.Written;
                    wrote |= writer.Write(NfoPath(folder, fileBase), nfo) == WriteOutcome.Written;

                    if (old is not null && !sameFolder && !string.IsNullOrEmpty(old.Path))
                    {
                        writer.DeleteFolder(old.Path);
                        wrote = true;
                    }
                    else if (old is not null && sameFolder && !string.IsNullOrEmpty(old.File) && old.File != fileBase)
                    {
                        writer.DeleteFile(StrmPath(folder, old.File));
                        writer.DeleteFile(NfoPath(folder, old.File));
                        wrote = true;
                    }

                    if (old is null)
                    {
                        report.Added++;
                        report.AddedTitles.Add("movie " + movie.Id.ToString(CultureInfo.InvariantCulture) + " " + movie.Name);
                    }
                    else if (wrote)
                    {
                        report.Updated++;
                    }

                    _logger.LogDebug("Ororo: {Action} movie {Id} ({Name})", old is null ? "added" : "updated", movie.Id, movie.Name);
                }

                state.Movies[key] = new MovieState
                {
                    Hash = hash,
                    UpdatedAt = movie.UpdatedAt,
                    Path = folder,
                    File = fileBase,
                    Name = movie.Name,
                    FirstUnselectedUtc = null,
                    Extra = old?.Extra,
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                report.Errors++;
                report.AddMessage($"Movie {movie.Id}: {ex.Message}");
                _logger.LogWarning("Ororo: could not write movie {Id}: {Error}", movie.Id, ex.Message);
            }

            step();
        }

        // Retained titles keep their files, but their play URLs follow a base-URL or key change, and their NFOs a
        // render-version change.
        if (strmChanged || renderChanged)
        {
            var byId = renderChanged ? catalog.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First()) : [];
            foreach (var id in selection.Retained)
            {
                if (!state.Movies.TryGetValue(Key(id), out var ms) || string.IsNullOrEmpty(ms.File))
                {
                    continue;
                }

                if (strmChanged)
                {
                    writer.Write(StrmPath(ms.Path, ms.File), Encoding.UTF8.GetBytes(_signer.BuildPlayUrl(baseUrl, PlayKind.Movie, id)));
                }

                if (renderChanged && byId.TryGetValue(id, out var movie))
                {
                    writer.Write(NfoPath(ms.Path, ms.File), NfoWriter.Movie(movie, artwork, _context.Configuration.MarkOroroTitles));
                }

                ms.Hash = string.Empty;
            }
        }
    }

    private void RemoveForeignNfos(SyncState state, LibraryWriter writer)
    {
        var removed = 0;
        var folders = state.Movies.Values.Select(m => m.Path).Concat(state.Shows.Values.Select(s => s.Path)).Where(p => !string.IsNullOrEmpty(p));
        foreach (var folder in folders)
        {
            string full;
            try
            {
                full = writer.Resolve(folder);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (!Directory.Exists(full))
            {
                continue;
            }

            foreach (var nfo in Directory.EnumerateFiles(full, "*.nfo", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                if (!NfoWriter.IsOurs(nfo) && writer.DeleteFile(Path.GetRelativePath(writer.Root, nfo)))
                {
                    removed++;
                }
            }
        }

        if (removed > 0)
        {
            _logger.LogInformation("Ororo: removed {Count} NFO files in the Ororo folders that this plugin didn't write (e.g. Jellyfin's movie.nfo).", removed);
        }
    }

    private async Task SyncShowsAsync(
        SelectionResult selection,
        IReadOnlyList<Show> catalog,
        SyncState state,
        LibraryWriter writer,
        string baseUrl,
        bool strmChanged,
        bool renderChanged,
        int budget,
        SyncReport report,
        Action step,
        CancellationToken ct)
    {
        var existing = state.Shows.ToDictionary(kv => ParseKey(kv.Key), kv => FolderName(kv.Value.Path));
        var desired = selection.Desired.OfType<Show>().ToList();
        var names = Naming.AllocateNames(desired.Select(s => (s.Id, Naming.ShowFolder(s))), existing);
        var gate = new Lock();
        var work = new List<(Show Show, ShowState? Old, string Folder, bool Fetch)>();

        foreach (var show in desired)
        {
            state.Shows.TryGetValue(Key(show.Id), out var old);
            if (old is null)
            {
                if (budget <= 0)
                {
                    report.Pending++;
                    step();
                    continue;
                }

                budget--;
            }

            var folder = Naming.ShowsFolder + "/" + names[show.Id];
            var fetch = old is null
                        || renderChanged
                        || old.NewestVideo != show.NewestVideo
                        || old.UpdatedAt != show.UpdatedAt
                        || !string.Equals(old.Path, folder, StringComparison.Ordinal)
                        || string.IsNullOrEmpty(old.Hash)
                        || !writer.Exists(folder + "/tvshow.nfo");
            work.Add((show, old, folder, fetch));
        }

        await Parallel.ForEachAsync(
            work,
            new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct },
            async (item, token) =>
            {
                if (!item.Fetch)
                {
                    lock (gate)
                    {
                        if (strmChanged)
                        {
                            RewriteEpisodeStrms(item.Old!, writer, baseUrl);
                        }

                        item.Old!.FirstUnselectedUtc = null;
                        step();
                    }

                    return;
                }

                ShowDetail detail;
                try
                {
                    detail = await _client.GetShowAsync(item.Show.Id, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OroroNotFoundException or OroroUnavailableException)
                {
                    lock (gate)
                    {
                        report.Errors++;
                        report.AddMessage($"Show {item.Show.Id} ({item.Show.Name}): {Redaction.Redact(ex.Message)}");
                        _logger.LogWarning("Ororo: show {Id} failed, will retry next run: {Error}", item.Show.Id, Redaction.Redact(ex.Message));
                        if (strmChanged && item.Old is not null)
                        {
                            RewriteEpisodeStrms(item.Old, writer, baseUrl);
                        }

                        step();
                    }

                    return;
                }

                lock (gate)
                {
                    try
                    {
                        WriteShow(item.Show, detail, item.Old, item.Folder, state, writer, baseUrl, report);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        report.Errors++;
                        report.AddMessage($"Show {item.Show.Id}: {ex.Message}");
                        _logger.LogWarning("Ororo: could not write show {Id}: {Error}", item.Show.Id, ex.Message);
                    }

                    step();
                }
            }).ConfigureAwait(false);

        if (strmChanged || renderChanged)
        {
            var byId = renderChanged ? catalog.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First()) : [];
            foreach (var id in selection.Retained)
            {
                if (!state.Shows.TryGetValue(Key(id), out var ss))
                {
                    continue;
                }

                if (strmChanged)
                {
                    RewriteEpisodeStrms(ss, writer, baseUrl);
                }

                if (renderChanged && byId.TryGetValue(id, out var show))
                {
                    writer.Write(ss.Path + "/tvshow.nfo", NfoWriter.Show(show, _context.Configuration.WriteOroroArtwork, _context.Configuration.MarkOroroTitles));
                    ss.Hash = string.Empty;
                }
            }
        }
    }

    private void RewriteEpisodeStrms(ShowState show, LibraryWriter writer, string baseUrl)
    {
        foreach (var (key, episode) in show.Episodes)
        {
            var id = ParseKey(key);
            if (id <= 0 || string.IsNullOrEmpty(episode.Path))
            {
                continue;
            }

            var strm = Encoding.UTF8.GetBytes(_signer.BuildPlayUrl(baseUrl, PlayKind.Episode, id));
            writer.Write(show.Path + "/" + episode.Path + ".strm", strm);
            episode.Hash = string.Empty;
        }
    }

    private void WriteShow(Show listItem, ShowDetail detail, ShowState? old, string folder, SyncState state, LibraryWriter writer, string baseUrl, SyncReport report)
    {
        // The list item is authoritative for the fields the selection used; the detail adds episodes.
        detail.Name ??= listItem.Name;
        detail.Year ??= listItem.Year;
        detail.TmdbId ??= listItem.TmdbId;
        detail.ImdbId ??= listItem.ImdbId;
        detail.PosterThumb ??= listItem.PosterThumb;
        detail.BackdropUrl ??= listItem.BackdropUrl;
        detail.Ended ??= listItem.Ended;

        var artwork = _context.Configuration.WriteOroroArtwork;
        var wrote = false;
        var sameFolder = old is not null && string.Equals(old.Path, folder, StringComparison.Ordinal);

        var showNfo = NfoWriter.Show(detail, artwork, _context.Configuration.MarkOroroTitles);
        wrote |= writer.Write(folder + "/tvshow.nfo", showNfo) == WriteOutcome.Written;

        var showTitle = detail.Name ?? listItem.Name ?? string.Empty;
        var slots = Naming.AssignSlots(detail.Episodes ?? []);
        var oldEpisodes = sameFolder ? old!.Episodes : [];
        var existingNames = oldEpisodes.ToDictionary(kv => ParseKey(kv.Key), kv => kv.Value.Path);
        var episodeNames = Naming.AllocateNames(
            slots.Select(s => (s.Episode.Id, Naming.SeasonFolder(s.Slot.Season) + "/" + Naming.EpisodeFileBase(showTitle, s.Slot))),
            existingNames);

        var episodes = new Dictionary<string, EpisodeState>();
        foreach (var (episode, slot) in slots)
        {
            var key = Key(episode.Id);
            var rel = episodeNames[episode.Id];
            var strm = Encoding.UTF8.GetBytes(_signer.BuildPlayUrl(baseUrl, PlayKind.Episode, episode.Id));
            var nfo = NfoWriter.Episode(episode, slot, showTitle, listItem.Length ?? detail.Length);
            var hash = LibraryWriter.Hash(strm, nfo);
            oldEpisodes.TryGetValue(key, out var oldEpisode);

            var upToDate = oldEpisode is not null && oldEpisode.Hash == hash && oldEpisode.Path == rel
                           && writer.Exists(folder + "/" + rel + ".strm") && writer.Exists(folder + "/" + rel + ".nfo");
            if (!upToDate)
            {
                wrote |= writer.Write(folder + "/" + rel + ".strm", strm) == WriteOutcome.Written;
                wrote |= writer.Write(folder + "/" + rel + ".nfo", nfo) == WriteOutcome.Written;
                if (oldEpisode is not null && !string.IsNullOrEmpty(oldEpisode.Path) && oldEpisode.Path != rel)
                {
                    writer.DeleteFile(folder + "/" + oldEpisode.Path + ".strm");
                    writer.DeleteFile(folder + "/" + oldEpisode.Path + ".nfo");
                    wrote = true;
                }
            }

            episodes[key] = new EpisodeState { Hash = hash, Path = rel, Extra = oldEpisode?.Extra };
        }

        // Episodes Ororo no longer lists. Guarded: an empty or halved list looks like an API glitch.
        var gone = oldEpisodes.Keys.Where(k => !episodes.ContainsKey(k)).ToList();
        if (gone.Count > 0)
        {
            var suspicious = episodes.Count == 0 || (gone.Count > 2 && gone.Count * 2 > oldEpisodes.Count);
            if (suspicious)
            {
                report.AddMessage($"Show {listItem.Id} ({listItem.Name}): {gone.Count} episodes disappeared from Ororo; kept them for now.");
                _logger.LogWarning("Ororo: show {Id}: {Count} of {Total} episodes disappeared; not removing them (safety guard).", listItem.Id, gone.Count, oldEpisodes.Count);
                foreach (var k in gone)
                {
                    episodes[k] = oldEpisodes[k];
                }
            }
            else
            {
                foreach (var k in gone)
                {
                    var path = oldEpisodes[k].Path;
                    if (!string.IsNullOrEmpty(path))
                    {
                        writer.DeleteFile(folder + "/" + path + ".strm");
                        writer.DeleteFile(folder + "/" + path + ".nfo");
                        writer.RemoveEmptyDirectories(Path.GetDirectoryName(writer.Resolve(folder + "/" + path + ".strm"))!);
                    }
                }

                wrote = true;
            }
        }

        if (old is not null && !sameFolder && !string.IsNullOrEmpty(old.Path))
        {
            writer.DeleteFolder(old.Path);
            wrote = true;
        }

        if (old is null)
        {
            report.Added++;
            report.AddedTitles.Add("show " + listItem.Id.ToString(CultureInfo.InvariantCulture) + " " + listItem.Name);
        }
        else if (wrote)
        {
            report.Updated++;
        }

        _logger.LogDebug("Ororo: {Action} show {Id} ({Name}), {Episodes} episodes", old is null ? "added" : wrote ? "updated" : "checked", listItem.Id, listItem.Name, episodes.Count);

        state.Shows[Key(listItem.Id)] = new ShowState
        {
            NewestVideo = listItem.NewestVideo,
            UpdatedAt = listItem.UpdatedAt,
            Path = folder,
            Hash = LibraryWriter.Hash(showNfo),
            Name = listItem.Name,
            Episodes = episodes,
            FirstUnselectedUtc = null,
            Extra = old?.Extra,
        };
    }

    private void UpdateFacets(SyncState state, IReadOnlyList<Movie>? movies, IReadOnlyList<Show>? shows)
    {
        var items = (movies ?? []).Cast<CatalogItem>().Concat(shows ?? []).ToList();
        if (items.Count == 0)
        {
            return;
        }

        state.Genres = items.SelectMany(i => i.ArrayGenres ?? []).Where(g => !string.IsNullOrWhiteSpace(g))
            .Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        state.Countries = items.SelectMany(i => i.ArrayCountries ?? []).Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    private SyncReport Finish(SyncReport report, SyncState state, Stopwatch stopwatch, string status, bool completed, bool error = false)
    {
        if (error)
        {
            report.Errors++;
        }

        report.Status = status;
        report.Completed = completed;
        report.Duration = stopwatch.Elapsed;
        state.LastStatus = status;
        state.AddHistory(report.ToRecord());
        _store.Save(state);

        if (completed)
        {
            _logger.LogInformation("{Summary}", report.Summary());
            if (report.AddedTitles.Count > 0)
            {
                _logger.LogInformation("Ororo sync added: {Titles}{More}", string.Join("; ", report.AddedTitles.Take(20)), report.AddedTitles.Count > 20 ? " …" : string.Empty);
            }

            if (report.RemovedTitles.Count > 0)
            {
                _logger.LogInformation("Ororo sync removed: {Titles}{More}", string.Join("; ", report.RemovedTitles.Take(20)), report.RemovedTitles.Count > 20 ? " …" : string.Empty);
            }

            if (report.Pending > 0)
            {
                _logger.LogInformation("Ororo sync: {Pending} new titles wait for the next runs.", report.Pending);
            }
        }
        else
        {
            _logger.LogWarning("{Summary}: {Status}", report.Summary(), status);
        }

        return report;
    }
}
