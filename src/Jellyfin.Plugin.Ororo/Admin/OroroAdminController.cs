using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.Ororo.Catalog;
using Jellyfin.Plugin.Ororo.Configuration;
using Jellyfin.Plugin.Ororo.Playback;
using Jellyfin.Plugin.Ororo.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Ororo.Client;
using Ororo.Client.Errors;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Admin;

/// <summary>Admin-only API behind the settings page (§7.10). Never returns the password or signing secret.</summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("Ororo/Admin")]
public sealed class OroroAdminController : ControllerBase
{
    /// <summary>Placeholder sent instead of a stored password.</summary>
    public const string PasswordPlaceholder = "***";

    private static readonly JsonSerializerOptions Json = CreateJson();

    private readonly IPluginContext _context;
    private readonly IOroroClient _client;
    private readonly CatalogCache _catalog;
    private readonly PlaybackCache _playback;
    private readonly ISyncStateStore _store;
    private readonly ILibraryGateway _libraries;
    private readonly ISyncTrigger _trigger;
    private readonly IServerUrlProvider _urls;
    private readonly SyncEngine _engine;
    private readonly IOwnedTitlesSource _owned;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="OroroAdminController"/> class.</summary>
    /// <param name="context">Plugin context.</param>
    /// <param name="client">Ororo client.</param>
    /// <param name="catalog">Catalogue cache.</param>
    /// <param name="playback">Playback cache.</param>
    /// <param name="store">State store.</param>
    /// <param name="libraries">Library gateway.</param>
    /// <param name="trigger">Sync trigger.</param>
    /// <param name="urls">Base URL provider.</param>
    /// <param name="engine">Sync engine.</param>
    /// <param name="owned">Owned-titles source.</param>
    /// <param name="logger">Logger.</param>
    public OroroAdminController(
        IPluginContext context,
        IOroroClient client,
        CatalogCache catalog,
        PlaybackCache playback,
        ISyncStateStore store,
        ILibraryGateway libraries,
        ISyncTrigger trigger,
        IServerUrlProvider urls,
        SyncEngine engine,
        IOwnedTitlesSource owned,
        ILogger<OroroAdminController> logger)
    {
        _context = context;
        _client = client;
        _catalog = catalog;
        _playback = playback;
        _store = store;
        _libraries = libraries;
        _trigger = trigger;
        _urls = urls;
        _engine = engine;
        _owned = owned;
        _logger = logger;
    }

    /// <summary>Gets the settings (password masked, no secret).</summary>
    /// <returns>The settings.</returns>
    [HttpGet("Config")]
    public IActionResult GetConfig()
    {
        RecordDetectedBaseUrl();
        return JsonResult(ToDto(_context.Configuration));
    }

    /// <summary>Saves the settings. A password of "***" or "" keeps the stored one.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The saved settings.</returns>
    [HttpPost("Config")]
    public async Task<IActionResult> SaveConfig(CancellationToken cancellationToken)
    {
        var incoming = await ReadBodyAsync<PluginConfiguration>(cancellationToken).ConfigureAwait(false);
        if (incoming is null)
        {
            return BadRequest(new { message = "Invalid settings." });
        }

        var current = _context.Configuration;
        if (string.IsNullOrEmpty(incoming.Password) || incoming.Password == PasswordPlaceholder)
        {
            incoming.Password = current.Password;
        }

        incoming.Username = incoming.Username?.Trim() ?? string.Empty;
        incoming.SigningSecret = current.SigningSecret;
        incoming.SchemaVersion = current.SchemaVersion;
        incoming.DetectedBaseUrl = current.DetectedBaseUrl;

        if (!string.IsNullOrWhiteSpace(incoming.RootPath) && !Path.IsPathFullyQualified(incoming.RootPath.Trim()))
        {
            return BadRequest(new { message = "The library folder must be an absolute path." });
        }

        if (incoming.BaseUrlMode == BaseUrlMode.Custom
            && !(Uri.TryCreate(incoming.CustomBaseUrl?.Trim(), UriKind.Absolute, out var custom) && (custom.Scheme == Uri.UriSchemeHttp || custom.Scheme == Uri.UriSchemeHttps)))
        {
            return BadRequest(new { message = "The custom base URL must start with http:// or https://." });
        }

        ConfigMigrator.Migrate(incoming);
        var loginChanged = incoming.Username != current.Username || incoming.Password != current.Password;
        _context.SaveConfiguration(incoming);
        if (loginChanged)
        {
            _playback.Clear();
            _catalog.Clear();
        }

        RecordDetectedBaseUrl();
        // Always run a badge pass: cheap when every badge is current, and it picks up a new badge format after an upgrade.
        var badgeRoot = _context.EffectiveRootPath();
        _ = Task.Run(() => _libraries.ApplyBadgesAsync(badgeRoot, CancellationToken.None), CancellationToken.None);

        _logger.LogInformation(
            "Ororo settings saved: movies={Movies} (limit {MovieLimit}), shows={Shows} (limit {ShowLimit}), quality={Quality}, max per run={PerRun}, login {Login}.",
            incoming.EnableMovies,
            incoming.Movies.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "all",
            incoming.EnableShows,
            incoming.Shows.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "all",
            incoming.Quality,
            incoming.MaxTitlesPerRun,
            loginChanged ? "changed" : "unchanged");
        return JsonResult(ToDto(_context.Configuration));
    }

    /// <summary>Applies a named preset to "What to sync" and saves.</summary>
    /// <param name="name">The preset.</param>
    /// <returns>The saved settings.</returns>
    [HttpPost("ApplyPreset")]
    public IActionResult ApplyPreset([FromQuery] string name)
    {
        var config = _context.Configuration;
        if (!Presets.Apply(config, name))
        {
            return BadRequest(new { message = "Unknown preset." });
        }

        _context.SaveConfiguration(config);
        return JsonResult(ToDto(config));
    }

    /// <summary>Tests a login. Without a body, tests the stored one.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns><c>{ok, message}</c>.</returns>
    [HttpPost("TestLogin")]
    public async Task<IActionResult> TestLogin(CancellationToken cancellationToken)
    {
        var body = await ReadBodyAsync<LoginBody>(cancellationToken).ConfigureAwait(false);
        var stored = _context.Credentials();
        OroroCredentials creds = stored;
        if (body is not null && (!string.IsNullOrWhiteSpace(body.Username) || !string.IsNullOrEmpty(body.Password)))
        {
            var password = string.IsNullOrEmpty(body.Password) || body.Password == PasswordPlaceholder ? stored.Password : body.Password;
            creds = new OroroCredentials(body.Username?.Trim() ?? stored.Username, password);
        }

        var result = await _client.TestLoginAsync(creds, cancellationToken).ConfigureAwait(false);
        return JsonResult(new { ok = result.Ok, status = result.Status.ToString(), message = result.Message });
    }

    /// <summary>Counts what the current settings would select.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Counts per kind.</returns>
    [HttpGet("Preview")]
    public async Task<IActionResult> Preview(CancellationToken cancellationToken)
    {
        if (!_context.Credentials().IsComplete)
        {
            return JsonResult(new { ok = false, message = "Enter your Ororo login first." });
        }

        var config = _context.Configuration;
        var state = _store.Load();
        var owned = config.SkipOwnedTitles ? _owned.GetOwnedTitles(_context.EffectiveRootPath()) : OwnedTitles.None;
        try
        {
            object? movies = null;
            object? shows = null;
            if (config.EnableMovies)
            {
                var catalog = await _catalog.GetMoviesAsync(false, cancellationToken).ConfigureAwait(false);
                var selected = CatalogSelector.Preview(Input(TitleKind.Movie, catalog, config, owned), out var matching);
                movies = new
                {
                    catalog = catalog.Count,
                    owned = owned.Count == 0 ? 0 : catalog.Count(owned.Contains),
                    matching,
                    selected = selected.Count,
                    synced = state.Movies.Count,
                    toAdd = selected.Count(m => !state.Movies.ContainsKey(m.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                };
            }

            if (config.EnableShows)
            {
                var catalog = await _catalog.GetShowsAsync(false, cancellationToken).ConfigureAwait(false);
                var selected = CatalogSelector.Preview(Input(TitleKind.Show, catalog, config, owned), out var matching);
                var known = state.Shows.Values.Where(s => s.Episodes.Count > 0).ToList();
                var average = known.Count > 0 ? known.Average(s => s.Episodes.Count) : 0;
                var episodes = selected.Sum(s =>
                    state.Shows.TryGetValue(s.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var ss) && ss.Episodes.Count > 0
                        ? ss.Episodes.Count
                        : average);
                shows = new
                {
                    catalog = catalog.Count,
                    owned = owned.Count == 0 ? 0 : catalog.Count(owned.Contains),
                    matching,
                    selected = selected.Count,
                    synced = state.Shows.Count,
                    toAdd = selected.Count(s => !state.Shows.ContainsKey(s.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    episodeEstimate = known.Count > 0 ? (int?)Math.Round(episodes) : null,
                };
            }

            var perRun = config.MaxTitlesPerRun;
            return JsonResult(new { ok = true, movies, shows, maxTitlesPerRun = perRun });
        }
        catch (OroroException ex)
        {
            LogFailure("Preview", ex);
            return JsonResult(new { ok = false, message = Redaction.Redact(ex.Message) });
        }
    }

    /// <summary>Sync status: last runs, errors and guard blocks.</summary>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    public IActionResult Status()
    {
        var state = _store.Load();
        var root = _context.EffectiveRootPath();
        return JsonResult(new
        {
            running = _engine.IsRunning,
            scanning = _engine.ScanInProgress,
            lastStatus = state.LastStatus,
            lastSuccessUtc = state.LastSuccessUtc,
            lastGuardBlock = state.LastGuardBlock,
            lastCatalogCounts = state.LastCatalogCounts,
            movies = state.Movies.Count,
            shows = state.Shows.Count,
            episodes = state.Shows.Values.Sum(s => s.Episodes.Count),
            history = state.History,
            root,
            rootManaged = SafetyGuard.IsManagedRoot(root),
            libraries = SafeLibraries(root),
            baseUrl = _urls.GetBaseUrl(),
            autoBaseUrl = _urls.GetAutoBaseUrl(),
            version = _context.Version,
            badgeBytes = SafeBadgeBytes(),
        });
    }

    /// <summary>Creates "Ororo Movies" and "Ororo Shows".</summary>
    /// <returns>What was created.</returns>
    [HttpPost("CreateLibraries")]
    public async Task<IActionResult> CreateLibraries()
    {
        var root = _context.EffectiveRootPath();
        try
        {
            new LibraryWriter(root, _logger).EnsureRoot();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return BadRequest(new { message = ex.Message });
        }

        var config = _context.Configuration;
        var result = await _libraries.CreateLibrariesAsync(root, config.EnableMovies, config.EnableShows).ConfigureAwait(false);
        return JsonResult(new { created = result.Created, existing = result.Existing, root });
    }

    /// <summary>Queues a sync now.</summary>
    /// <returns>202.</returns>
    [HttpPost("SyncNow")]
    public IActionResult SyncNow()
    {
        RecordDetectedBaseUrl();
        _trigger.QueueSync();
        return StatusCode(StatusCodes.Status202Accepted, new { queued = true });
    }

    /// <summary>Accepts a smaller Ororo catalogue, so the next run may remove titles again.</summary>
    /// <returns><c>{ok}</c>.</returns>
    [HttpPost("AcceptCatalog")]
    public IActionResult AcceptCatalog()
    {
        var state = _store.Load();
        state.LastCatalogCounts = null;
        state.LastGuardBlock = null;
        _store.Save(state);
        _logger.LogInformation("Ororo: admin accepted the current catalogue size; removals are allowed again.");
        return JsonResult(new { ok = true });
    }

    /// <summary>Distinct genres and countries in the catalogue, for the filter pickers.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Genres and countries.</returns>
    [HttpGet("Genres")]
    public async Task<IActionResult> Genres(CancellationToken cancellationToken)
    {
        var state = _store.Load();
        if (state.Genres.Count == 0 && _context.Credentials().IsComplete)
        {
            try
            {
                var items = new List<CatalogItem>();
                items.AddRange(await _catalog.GetMoviesAsync(false, cancellationToken).ConfigureAwait(false));
                items.AddRange(await _catalog.GetShowsAsync(false, cancellationToken).ConfigureAwait(false));
                return JsonResult(new
                {
                    genres = items.SelectMany(i => i.ArrayGenres ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
                    countries = items.SelectMany(i => i.ArrayCountries ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal),
                });
            }
            catch (OroroException ex)
            {
                LogFailure("Genres", ex);
                return JsonResult(new { genres = Array.Empty<string>(), countries = Array.Empty<string>(), message = Redaction.Redact(ex.Message) });
            }
        }

        return JsonResult(new { genres = state.Genres, countries = state.Countries });
    }

    /// <summary>Searches the catalogue by title, for the overrides box.</summary>
    /// <param name="q">Query text.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Up to 25 matches.</returns>
    [HttpGet("Search")]
    public async Task<IActionResult> Search([FromQuery] string? q, CancellationToken cancellationToken)
    {
        q = q?.Trim();
        if (string.IsNullOrEmpty(q) || q.Length < 2 || !_context.Credentials().IsComplete)
        {
            return JsonResult(Array.Empty<object>());
        }

        try
        {
            var movies = await _catalog.GetMoviesAsync(false, cancellationToken).ConfigureAwait(false);
            var shows = await _catalog.GetShowsAsync(false, cancellationToken).ConfigureAwait(false);
            var hits = movies.Select(m => (Kind: TitleKind.Movie, Item: (CatalogItem)m))
                .Concat(shows.Select(s => (Kind: TitleKind.Show, Item: (CatalogItem)s)))
                .Where(x => x.Item.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) == true)
                .OrderBy(x => x.Item.Name!.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenByDescending(x => CatalogQuery.NewestKey(x.Item))
                .Take(25)
                .Select(x => new { kind = x.Kind.ToString(), id = x.Item.Id, name = x.Item.Name, year = x.Item.Year });
            return JsonResult(hits.ToList());
        }
        catch (OroroException ex)
        {
            LogFailure("Search", ex);
            return JsonResult(new { message = Redaction.Redact(ex.Message) });
        }
    }

    private static JsonSerializerOptions CreateJson()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    private static PluginConfiguration ToDto(PluginConfiguration config)
    {
        var copy = JsonSerializer.Deserialize<PluginConfiguration>(JsonSerializer.Serialize(config, Json), Json)!;
        copy.Password = string.IsNullOrEmpty(config.Password) ? string.Empty : PasswordPlaceholder;
        copy.SigningSecret = string.Empty;
        return copy;
    }

    private long SafeBadgeBytes()
    {
        try
        {
            return _libraries.BadgeDiskUsage();
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private void LogFailure(string action, Exception ex)
    {
        var inner = ex.InnerException is null ? string.Empty : " (" + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message + ")";
        _logger.LogWarning("Ororo {Action} failed: {Error}{Inner}", action, Redaction.Redact(ex.Message), Redaction.Redact(inner));
    }

    private static SelectionInput Input(TitleKind kind, IReadOnlyList<CatalogItem> catalog, PluginConfiguration config, OwnedTitles owned) => new()
    {
        Catalog = catalog,
        Owned = owned,
        Options = config.For(kind),
        AlwaysInclude = config.AlwaysInclude.Where(t => t.Kind == kind).Select(t => t.Id).ToHashSet(),
        AlwaysExclude = config.AlwaysExclude.Where(t => t.Kind == kind).Select(t => t.Id).ToHashSet(),
    };

    private object SafeLibraries(string root)
    {
        try
        {
            return _libraries.GetOroroLibraries(root);
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Ororo: could not list libraries: {Error}", ex.Message);
            return Array.Empty<object>();
        }
    }

    private void RecordDetectedBaseUrl()
    {
        try
        {
            var url = _urls.DetectFromRequest(Request);
            var config = _context.Configuration;
            if (!string.IsNullOrEmpty(url) && !string.Equals(url, config.DetectedBaseUrl, StringComparison.Ordinal))
            {
                config.DetectedBaseUrl = url;
                _context.SaveConfiguration(config);
                _logger.LogInformation("Ororo: detected server URL {Url} for play links (Auto mode).", url);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Ororo: could not detect the server URL: {Error}", ex.Message);
        }
    }

    private async Task<T?> ReadBodyAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        if (Request.ContentLength is 0)
        {
            return null;
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(Request.Body, Json, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ContentResult JsonResult(object? value) => Content(JsonSerializer.Serialize(value, Json), "application/json");

    private sealed class LoginBody
    {
        public string? Username { get; set; }

        public string? Password { get; set; }
    }
}
