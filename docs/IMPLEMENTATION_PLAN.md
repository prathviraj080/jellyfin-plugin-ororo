# Implementation plan: `jellyfin-plugin-ororo`

> **For the agent implementing this:** this document is the source of truth. Read sections 1–5 in full before writing code. Then work through **§12 Phases** in order and meet every acceptance criterion before you move on. Keep **§15 Progress log** up to date as you go. If reality contradicts this document (an API field, a Jellyfin behaviour), don't silently work around it. Record what you found in §14 Decision log, update the affected section, and then continue.

Status: **Phase 1 accepted on the owner's server; Phase 2 done except going public (owner's decision); v0.1.2 released**. Created 2026-11-28. Target: Jellyfin **12.4.0** (`Jellyfin.Controller` 12.4.0, **net10.0**).

---

## 1. Product

### 1.1 What it is
An open-source, **unofficial** Jellyfin plugin. It makes the Ororo.tv catalogue (movies and TV shows) appear as normal Jellyfin libraries, streamed on demand from Ororo using the user's own Ororo subscription. Nothing is downloaded ahead of time.

Because the items are ordinary library items, every Jellyfin app gets the full experience: browse, search, Continue Watching, Next Up, watched status, favourites, subtitles and intro skipping. The main target app is Wholphin on Android TV.

### 1.2 Goals
1. **Zero-config start:** install, enter the Ororo email and password, press *Test*, press *Create libraries*, done. The default settings must give a good result.
2. **Ororo default behaviour:** the default selection matches Ororo's default listing, **newest first, descending**. Users can narrow or change it with Ororo-style filters.
3. **Upgrade-proof:** a new Jellyfin release should need, at most, a dependency bump that automation does for us.
4. **Scales** to Ororo's whole catalogue (~8k movies, ~4k shows) and still behaves on a small NAS.
5. **Best quality Ororo offers** (1080p), played directly without transcoding.
6. **Trustworthy:** no telemetry, no secrets in logs, never touches files it didn't create, and is polite to Ororo's servers.

### 1.3 Non-goals
- Downloading or caching video.
- Ororo's language-learning features (click-to-translate, dictionary, showing two subtitle tracks at once).
- Accessing anything the Ororo API doesn't hand out for playback. In particular, **never** use the `info.original` source-file paths.
- YouTube "channels" content on Ororo.
- Getting around Ororo's free-tier limits or any other restriction.

### 1.4 Naming and licence
- Repository: `jellyfin-plugin-ororo` (GitHub `prathviraj080/jellyfin-plugin-ororo`, public).
- Plugin display name: **"Ororo.tv (unofficial)"**. The README and settings page must say it's not affiliated with Ororo and needs the user's own subscription.
- Licence: **GPL-3.0** (`LICENSE`), the same as Jellyfin and Ororo's official Kodi addon.
- Plugin GUID (**permanent, never change it**): `e60dfb0e-aca0-441c-a662-c202436bfd22`.

---

## 2. Rules that must never be broken

1. **No telemetry or analytics** of any kind. The only outbound hosts allowed are the Ororo API domains, Ororo's static/stream/upload hosts, and whatever the user's own Jellyfin metadata providers already contact.
2. **Never log, store in test data, or commit** Ororo passwords, Basic-login headers, `wmsAuthSign` tokens, `nimblesessionid` values or full signed URLs. All logging goes through a redaction helper. Test data is anonymised.
3. **Only write inside the plugin's managed root.** Every managed root contains a `.ororo-managed` marker file. Never delete a file or folder that isn't under a marked root, and never delete files the plugin didn't create (check the extension list: `.strm`, `.nfo`, plus the sync state).
4. **Deleting needs the safety guard to pass** (§7.4.5).
5. **Signed play URLs only.** The play endpoint must reject any request whose signature doesn't verify (§7.6).
6. **Polite to Ororo:** at most 2 API requests in flight at once by default, with backoff on 429/5xx and a descriptive User-Agent.
7. Only the folder `src/Jellyfin.Plugin.Ororo/JellyfinApi/` and the standard plugin entry points may reference Jellyfin types (§8.1). The `Ororo.Client` project must not reference any Jellyfin package.

---

## 3. Environment and commands

- **.NET SDK:** 10.0.404. On the owner's Mac it's Homebrew keg-only:
  ```bash
  export DOTNET_ROOT=/opt/homebrew/opt/dotnet@10/libexec
  export PATH="/opt/homebrew/opt/dotnet@10/bin:$PATH"
  dotnet --list-sdks   # expect 10.0.404
  ```
  The shell on that Mac can run under Rosetta. Use `arch -arm64 brew …` for any Homebrew installs.
- Pin the SDK in `global.json`: `{"sdk":{"version":"10.0.404","rollForward":"latestFeature"}}`.
- Build: `dotnet build -c Release`. Test: `dotnet test`. Package: `jprm plugin build .` (see §9.3), or `dotnet publish` plus a zip.
- **Test server, credentials, playback device:** these are specific to the maintainer's home setup and live in **`docs/local/OWNER_ENV.md`**, which is gitignored and never committed. Read it if it exists. It covers: the server URL, how to load the Jellyfin API key and the Ororo login without printing them, where plugins are installed, and the playback device (an NVIDIA Shield running Wholphin).
- Jellyfin 12 API calls need the header `Authorization: MediaBrowser Token="<key>"`; `X-Emby-Token` returns 401.

---

## 4. Ororo API reference (checked against the live API, 2026-11-28)

Ororo's official Kodi addon (`plugin.video.ororotv` 4.0.4, GPLv3, `https://ororo-mirror.tv/kodi/`) uses this same API. Its `ororoAPI.py` is a useful reference implementation. It also writes `.strm` files into the Kodi library (`contextMenu.py: library()`).

### 4.1 Transport
- Base URLs, tried in order with failover: `https://front.ororo.tv/api/v2`, then `https://front.ororo-mirror.tv/api/v2`. Remember the last one that worked.
  - The Kodi addon tries the mirror first; either order is fine.
  - An HTTP error response still counts as "domain reachable"; only network failures trigger failover.
- Auth: HTTP **Basic** with `email:password`.
- Headers: `Accept: application/json`, `User-Agent: Jellyfin-Plugin-Ororo/<version> (+https://github.com/prathviraj080/jellyfin-plugin-ororo)`.
- Errors:
  - `401` = not logged in or wrong login (also what you get with no credentials at all);
  - `402` = free-tier daily limit reached (free plans get 30 minutes a day);
  - `404` = unknown path (the body is 34 bytes);
  - anything else = treat as a temporary failure.
- Timeouts: catalogue calls take up to ~6 s (`/movies` is 5.4 MB). Use a 60 s timeout for catalogue calls and 15 s for the rest.
- The website login (`/en/users/sign_in`) has a **captcha**. The plugin must use only the Basic-login API.

### 4.2 Endpoints

| Call | Returns | Notes |
|---|---|---|
| `GET /movies` | `{"movies":[Movie…]}` | Whole catalogue, not paged. **7,929** items (2026-11-28) |
| `GET /shows` | `{"shows":[Show…]}` | Whole catalogue, not paged. **4,027** items |
| `GET /shows/{id}` | Show + `seasons` + `episodes[]` | Episode list for one show |
| `GET /movies/{id}` | MovieDetail | Includes playback info |
| `GET /episodes/{id}` | EpisodeDetail | Includes playback info |

Tried and **not found** (404): `/user`, `/users/me`, `/me`, `/profile`, `/favorites`, `/favourites`, `/bookmarks`, `/watchlist`, `/subscriptions`, `/genres`, `/countries`, `/history`, `/watched`, `/shows/{id}/favorite`. **There's no favourites, watch-history or account-status endpoint.**

### 4.3 Shapes (anonymised examples; parse leniently: every field optional, unknown fields ignored)

**Movie** (list item):
```json
{"id":7578,"name":"The Super Mario Bros. Movie","imdb_id":"6718170","imdb_rating":7.0,"year":"2023",
 "desc":"…","backdrop_url":"https://uploads.ororo-mirror.tv/uploads/movie/backdrop/7578/….jpg",
 "array_genres":["Animation","Family"],"array_countries":["JP","US"],"resolution":"HD","length":92,
 "updated_at":1794834049,"poster_thumb":"https://front.ororo.tv/uploads/movie/poster/7578/p1-600x900-….jpg"}
```

**Show** (list item). It has the same fields as Movie, plus:
```json
{"slug":"the-loudest-voice","ended":false,"user_popularity":2,"tmdb_id":"80443","kinopoisk_id":"",
 "myshows_id":61513,"newest_video":1565502491}
```

**Show detail** = Show + `"seasons":1` + `"episodes":[Episode…]`:
```json
{"id":51816,"name":"1995","plot":"…","season":1,"number":"1","resolution":"HD","airdate":"2019-07-01",
 "updated_at":1786883298,"watched_media_count":1656,"myshows_id":16858895,
 "info":{"smil":"/uploads/video/file/51816/….smil","thumbs":651,"original":"/uploads/…mkv"},
 "versions":{"240p":"/uploads/…_240p.mp4","360p":"…","480p":"…","720p":"/uploads/…_720p.mp4"}}
```

**MovieDetail and EpisodeDetail** add the playback fields (EpisodeDetail also has `show_name`):
```json
{"url":"https://static-de3.ororo.tv/uploads/movie/file/7578/….smil/playlist_fmp4.m3u8?wmsAuthSign=<token>",
 "download_url":"https://static-de3.ororo.tv/uploads/movie/file/7578/…_1080p.mp4?attachment=true&wmsAuthSign=<token>",
 "subtitles":[{"lang":"en","url":"https://front.ororo.tv/uploads/subtitle/file/695863/….vtt"}, …],
 "trailer":"KydqdKKyGEk", "slug":"the-super-mario-bros-movie", "user_popularity":2}
```

### 4.4 Field notes and gotchas
- `imdb_id` is **digits only, without the `tt` prefix**. Build it as `"tt" + id.PadLeft(7,'0')`. It can be empty.
- `year` is a **string** and can be empty. `tmdb_id` and `kinopoisk_id` are strings and can be `""`.
- Episode `number` is a **string**. Expect non-numeric values (ranges, specials); see §7.5.2. `season` is an int, and `0` means specials.
- `updated_at` and `newest_video` are **Unix seconds**.
- `versions` keys are resolutions (`240p` up to `1080p`). The highest key present is the best quality. **The paths are relative and unsigned. Don't use them directly.** Use `download_url`, which is signed and points at the highest resolution.
- `info.original` and `info.smil` must **never** be used (§1.3).
- Subtitle `lang` is ISO 639-1 (`en`, `es`, `cs`, …). The files are **WebVTT**. Movies have about 10 languages and episodes about 7.
- Image URLs (`poster_thumb`, `backdrop_url`) are on `front.ororo.tv`, `front.ororo-mirror.tv` or `uploads.ororo-mirror.tv`. Phase 0 checks whether they need a login.

### 4.5 Stream facts
- The token is a base64 query parameter, `wmsAuthSign` (Nimble Streamer / WMSAuth). Decoded, it contains `id=<user>++movie+<id>`, `server_time`, `hash_value`, `validminutes=1920` (**32 h**) and `strm_len`. It's tied to the account; treat it as a secret.
- `url` is an **HLS fMP4** master playlist with these renditions (H.264, separate AAC audio groups): 240p 0.4 Mbit/s, 360p 0.8, 480p 1.5, 720p 3.0, 1080p 6.0. The segment URLs inside are **relative** and carry `nimblesessionid` plus the token.
- `download_url` is a **progressive MP4** at the best resolution:
  - Sample: H.264 High 1920×804 at 23.976 fps, ~5.98 Mbit/s; AAC-LC **stereo** 160 kbit/s; plus a `bin_data` stream; 4.26 GB for 92 min.
  - It **supports HTTP range requests** (`206`, `accept-ranges: bytes`), so seeking works.
  - Its `attachment=true` query parameter only sets the download header; players don't care.
- **Highest quality available: 1080p H.264, stereo AAC.** No 4K, no HDR, no 5.1.

---

## 5. Jellyfin integration reference (checked in the 12.4.0 NuGet packages)

| Need | Jellyfin 12.4 type | Package |
|---|---|---|
| Plugin entry, config | `BasePlugin<TConfig>`, `IHasWebPages`, `IHasPluginConfiguration` | Controller / Common / Model |
| Dependency injection | `IPluginServiceRegistrator.RegisterServices(IServiceCollection, IServerApplicationHost)` | Controller |
| Scheduled sync | `MediaBrowser.Model.Tasks.IScheduledTask` (`Name, Key, Description, Category, ExecuteAsync(IProgress<double>, CancellationToken), GetDefaultTriggers()`) | Model |
| Subtitles | `MediaBrowser.Controller.Subtitles.ISubtitleProvider` (`Name, SupportedMediaTypes, Search(SubtitleSearchRequest, ct), GetSubtitles(string id, ct)` → `SubtitleResponse`) | Controller |
| Intro/credits markers | `MediaBrowser.Controller.MediaSegments.IMediaSegmentProvider` (`Name, Supports(BaseItem), GetMediaSegments(MediaSegmentGenerationRequest, ct), CleanupExtractedData(Guid, ct)`) | Controller |
| External ID ("Ororo") | `MediaBrowser.Controller.Providers.IExternalId` | Controller |
| Server URL | `IServerApplicationHost.GetSmartApiUrl(HttpRequest / IPAddress / string)`, `GetApiUrlForLocalAccess(IPAddress, bool)`, `GetLocalApiUrl(…)` | Controller |
| Libraries | `ILibraryManager.AddVirtualFolder(…)`, `GetVirtualFolders()`, item queries | Controller |
| Dynamic media sources (fallback only) | `IMediaSourceProvider.GetMediaSources(BaseItem, ct)`, `OpenMediaSource(…)` | Controller |
| HTTP endpoint | ASP.NET Core `ControllerBase` with `[Route("Ororo")]` | (framework) |
| HTTP client | `IHttpClientFactory` (registered by Jellyfin) | (framework) |

Jellyfin conventions this plugin relies on:
- A `.strm` file holds a URL that Jellyfin treats as the media path (a remote, http media source).
- `.nfo` files next to the media are read by Jellyfin's local metadata readers: `movie.nfo` / `<name>.nfo` for movies, `tvshow.nfo` for shows, `<episode>.nfo` for episodes.
- Folder-name ID hints like `[tmdbid-80443]` and `[imdbid-tt6718170]` make metadata matching exact.
- NFO `<uniqueid type="X">` values become provider IDs **only for types that a registered `IExternalId` provides**. That's why we register `IExternalId` with key `Ororo` (to be confirmed in Phase 0, P0.6).

---

## 6. Architecture

```
                ┌──────────────── Jellyfin server ────────────────────────────────┐
 Ororo API  ◄───┤ Ororo.Client ◄── SyncEngine ──► LibraryWriter ──► <root>/Movies, <root>/Shows
 (Basic login)  │      ▲              ▲  (IScheduledTask)        (.strm + .nfo, atomic writes)
                │      │              │                                │ library scan
                │      │       SyncState.json                          ▼
                │      │                                    Jellyfin library items
                │      ├── StreamResolver ◄── PlayController  ◄── GET /Ororo/Play/{kind}/{id}?sig=…
 Ororo CDN  ◄───┼──────┘ (302 to fresh signed MP4/HLS)       (HMAC-checked, anonymous)
                │      └── OroroSubtitleProvider (ISubtitleProvider: search → fetch .vtt)
                │  Settings page (configPage.html/js) ◄─► OroroAdminController (/Ororo/Admin/*)
                └─────────────────────────────────────────────────────────────────┘
 Client (Wholphin) ── plays the library item; Jellyfin hands it, or proxies, the .strm URL → 302 → Ororo CDN
```

### 6.1 Repository layout
```
jellyfin-plugin-ororo/
  global.json  Directory.Build.props  jellyfin-plugin-ororo.sln  build.yaml
  .editorconfig  .gitignore  LICENSE  README.md  CHANGELOG.md  SECURITY.md  CONTRIBUTING.md  llms.txt
  docs/README.md (index)  docs/user-guide.md  docs/configuration.md  docs/troubleshooting.md  docs/how-it-works.md
  docs/IMPLEMENTATION_PLAN.md  docs/ARCHITECTURE.md  docs/images/
  src/Ororo.Client/
    Ororo.Client.csproj                 # net10.0, zero Jellyfin refs, zero third-party packages
    IOroroClient.cs  OroroClient.cs  OroroClientOptions.cs
    DomainSelector.cs                   # failover + remember the last good domain
    RequestThrottle.cs                  # concurrency gate + min interval + backoff
    Models/  Movie.cs Show.cs ShowDetail.cs Episode.cs PlaybackInfo.cs SubtitleTrack.cs
    Errors/  OroroAuthException.cs OroroQuotaException.cs OroroUnavailableException.cs
    Redaction.cs                        # redacts tokens, auth headers, signed URLs
  src/Jellyfin.Plugin.Ororo/
    Jellyfin.Plugin.Ororo.csproj        # net10.0, refs Jellyfin.Controller 12.4.0 (PrivateAssets/ExcludeAssets runtime)
    Plugin.cs  PluginServiceRegistrator.cs
    Configuration/ PluginConfiguration.cs ConfigMigrator.cs configPage.html configPage.js
    Catalog/   CatalogQuery.cs (filters+sort+limits)  Presets.cs  CatalogSelector.cs
    Sync/      SyncEngine.cs SyncState.cs SyncStateStore.cs LibraryWriter.cs Naming.cs NfoWriter.cs SafetyGuard.cs SyncReport.cs
    Playback/  PlayController.cs UrlSigner.cs StreamResolver.cs PlaybackCache.cs
    Subtitles/ OroroSubtitleProvider.cs
    Admin/     OroroAdminController.cs  # test login, preview counts, sync status, create libraries
    Tasks/     OroroSyncTask.cs
    JellyfinApi/ LibraryGateway.cs ServerUrlProvider.cs ItemLookup.cs OroroExternalId.cs  # ALL Jellyfin-internal calls
  tests/Ororo.Client.Tests/             # xUnit; fixtures in Fixtures/*.json (anonymised)
  tests/Jellyfin.Plugin.Ororo.Tests/
  tests/e2e/ docker-compose.yml fake-ororo/ (tiny ASP.NET minimal API) run-e2e.sh
  .github/workflows/ ci.yml release.yml canary.yml   .github/dependabot.yml
```

### 6.2 Dependencies
- **No third-party NuGet packages at runtime.** Use only the BCL plus what Jellyfin already loads (System.Text.Json, Microsoft.Extensions.*). Every extra DLL is a source of version conflicts on upgrade.
- Test-only packages are fine: xUnit, FluentAssertions or Shouldly, coverlet.
- Reference the Jellyfin packages with `<ExcludeAssets>runtime</ExcludeAssets>` so their DLLs aren't shipped.

---

## 7. Detailed design

### 7.1 `Ororo.Client`
- `IOroroClient`:
  - `GetMoviesAsync`, `GetShowsAsync`, `GetShowAsync(id)`, `GetMovieAsync(id)`, `GetEpisodeAsync(id)`;
  - `TestLoginAsync()`: calls `GET /shows/{knownId}` or the smallest call available, and maps 401 to `AuthFailed`.
- Built on `HttpClient` from `IHttpClientFactory` (named client `"Ororo"`). Uses Basic auth, the headers in §4.1 and `System.Text.Json` with `JsonSerializerDefaults.Web`.
- Lenient converters: string-or-number to string/int, `""` to null, unknown fields ignored. Parse the catalogue as a stream (`DeserializeAsyncEnumerable` over the array) to keep memory flat.
- `DomainSelector`: try the active domain, then the others; on a network failure mark the domain bad for 10 min. Persist the last good domain in plugin data.
- `RequestThrottle`: `SemaphoreSlim(maxConcurrency=2)`, a minimum of 250 ms between request starts, and exponential backoff with jitter on 429/5xx/timeouts (3 attempts). Honour `Retry-After`.
- Typed exceptions: `OroroAuthException` (401), `OroroQuotaException` (402), `OroroUnavailableException` (network/5xx after retries), `OroroNotFoundException` (404).
- `Redaction.Redact(string)`: masks `wmsAuthSign=…`, `nimblesessionid=…`, `Authorization: Basic …` and `user:pass@`. **Every** log line that contains a URL goes through it.

### 7.2 Configuration (`PluginConfiguration`, schema version 1)
| Key | Type | Default | Notes |
|---|---|---|---|
| `SchemaVersion` | int | 1 | `ConfigMigrator` upgrades older versions |
| `Username`, `Password` | string | "" | Password masked in the UI, never logged, never echoed back by the admin API (send `"***"` placeholder; empty update = keep) |
| `EnableMovies`, `EnableShows` | bool | true, true | |
| `Movies.Sort`, `Shows.Sort` | enum | `Newest` | `Newest`, `ReleaseYear`, `ImdbRating`, `Popularity` (shows), `Title` |
| `Movies.SortDescending`, `Shows.SortDescending` | bool | true | default = **newest desc** |
| `Movies.Limit`, `Shows.Limit` | int? | null (= all) | newest-N selection |
| `Movies.Filters`, `Shows.Filters` | object | empty | `IncludeGenres[]`, `ExcludeGenres[]`, `Countries[]`, `YearFrom?`, `YearTo?`, `MinImdbRating?`, `Resolution?` (HD/SD/any), `MinLength?`, `MaxLength?`, `ShowStatus?` (shows: any/running/ended), `AddedSinceUtc?` |
| `AlwaysInclude[]`, `AlwaysExclude[]` | `{kind,id}[]` | [] | per-title overrides; applied after the filters and outside the limit |
| `MaxTitlesPerRun` | int | 500 | spreads the first sync over several runs; 0 = unlimited |
| `Quality` | enum | `Best` | `Best` (progressive MP4, highest), `Adaptive` (HLS), `Max1080`/`Max720`/`Max480` |
| `RootPath` | string | `<DataPath>/ororo` | managed root; contains `Movies/` and `Shows/` |
| `BaseUrlMode` | enum | `Auto` | `Auto` (§7.6.3), `Custom` |
| `CustomBaseUrl` | string | "" | |
| `DeleteThresholdPercent` | int | 10 | safety guard |
| `RemovalGraceDays` | int | 7 | |
| `WriteOroroArtwork` | bool | true | poster/backdrop links in NFO |
| `SigningSecret` | string (base64, 32 bytes) | generated on first load | **never shown in the UI**; rotating it rewrites every `.strm` |

Sync time is set with Jellyfin's own scheduled-task triggers. The default trigger is daily at 03:00, so don't duplicate it in config.

### 7.3 Catalogue selection (`CatalogSelector`)
1. Fetch the lists (movies and shows, separately according to the Enable flags).
2. Apply the filters.
3. Sort:
   - `Newest` → movies by `updated_at`, shows by `newest_video ?? updated_at`;
   - ties are broken by `id`, descending.
4. Take `Limit`.
5. Add `AlwaysInclude` and remove `AlwaysExclude`.
6. **Keep membership stable when there's a limit** (because `updated_at` can change when metadata is edited):
   - a title already synced stays selected while its rank is ≤ `Limit × 1.1`;
   - a title only leaves after it has been unselected for `RemovalGraceDays`.
   Record `firstUnselectedUtc` in the state.
7. Output: the desired set with a priority order (newest first). `SyncEngine` processes it in that order, stopping at `MaxTitlesPerRun` new titles per run; updates to titles already synced don't count towards it.
8. Preview mode (for the settings page) runs steps 1–5 and returns counts. For shows, the episode estimate is `Σ episodes` from cached state where known, and otherwise the average × the count.

### 7.4 Sync engine (`OroroSyncTask` → `SyncEngine`)

#### 7.4.1 State (`SyncState.json` in plugin data, schema version 1, written atomically)
```json
{"schemaVersion":1,"lastSuccessUtc":"…","lastCatalogCounts":{"movies":7929,"shows":4027},
 "movies":{"7578":{"hash":"<content hash of written files>","updatedAt":1794834049,"path":"Movies/…","firstUnselectedUtc":null}},
 "shows":{"1713":{"newestVideo":1565502491,"updatedAt":1791513333,"path":"Shows/…","episodes":{"51816":{"hash":"…","path":"…"}},"firstUnselectedUtc":null}},
 "lastGoodDomain":"front.ororo.tv","history":[{"startedUtc":"…","added":12,"updated":3,"removed":0,"errors":0,"durationSec":41}]}
```
Keep the last 20 history entries. These feed the settings page's status panel.

#### 7.4.2 Algorithm
1. Load the config and state. If there's no login, finish with the status "Not configured".
2. Make sure the managed root exists with `.ororo-managed`. Create it if missing (`RootPath/Movies`, `RootPath/Shows`).
3. Run `CatalogSelector` to get the desired set.
4. **Movies:** for each desired movie, in priority order, write `.strm` + `.nfo` (§7.5) if the content hash changed. No detail API call is needed; the list fields are enough.
5. **Shows:** for each desired show where `newest_video` or `updated_at` changed (or the show is new), call `GET /shows/{id}` (throttled, 2 at a time) and write `tvshow.nfo` plus one `.strm` + `.nfo` per episode. Remove episodes that are no longer listed (guarded).
6. **Removals:** titles that are no longer desired and past their grace period, as long as `SafetyGuard` allows.
7. Save the state after every 50 titles, so an interrupted run resumes cheaply.
8. If anything changed, ask the Ororo libraries to refresh (`LibraryGateway.RefreshOroroLibraries()`). Only those libraries, never a full scan.
9. Report progress to `IProgress<double>`: catalogue 0–10%, titles 10–95%, refresh 95–100%. Honour cancellation; a cancelled run counts as incomplete and makes no deletions.
10. Logs:
    - one summary line per run: `Ororo sync: +A ~U -R (E errors) in Ns`;
    - per-title details at Debug.

#### 7.4.3 Atomic, idempotent writes
- Write to `<file>.tmp`, then `File.Move(tmp, final, overwrite:true)`.
- Skip the write when the bytes are identical, so the file's modified time stays the same and Jellyfin doesn't re-read it.
- Use a stable content hash (SHA-256 of the rendered bytes).

#### 7.4.4 Error handling during sync
- 401 → stop the run and set the status to "Ororo login failed". Make **no deletions**.
- 402 → stop the run; the status says the account looks like a free plan or its quota is used up (this needs a paid plan).
- Unavailable → retry as in §7.1. If the catalogue fetch fails, make no changes at all.
- One show failing doesn't stop the others. It's recorded in the report and retried next run.

#### 7.4.5 `SafetyGuard`
- **Block all removals in a run** if any of these is true:
  - the catalogue count for a type dropped by more than `DeleteThresholdPercent` compared with `lastCatalogCounts`;
  - fetching or parsing the catalogue produced errors;
  - the run was cancelled;
  - the planned removals exceed `max(50, 10% of managed titles)`.
  Log a warning with the reason, and show it on the settings page.
- Only paths that resolve under a root with the `.ororo-managed` marker can be deleted, and only files with the extensions `.strm`, `.nfo` or `.tmp`. Empty folders that are left behind are removed bottom-up.

### 7.5 Library writer: naming and NFO
#### 7.5.1 Naming (`Naming`)
- Clean file names: replace `<>:"/\|?*` and control characters, trim trailing dots and spaces, collapse whitespace, and limit each part to 120 bytes (UTF-8 safe).
- **Movie:** `Movies/{Title} ({Year}) [imdbid-tt{imdb}]/{Title} ({Year}).strm` plus `{Title} ({Year}).nfo`. Leave out `({Year})` if there's no year, and the `[imdbid-…]` hint if there's no IMDb ID.
- **Show:** `Shows/{Title} ({Year}) [tmdbid-{tmdb}]/` (fall back to `[imdbid-tt…]`, then no hint) with `tvshow.nfo`.
- **Episode:** `Season {SS:00}/{Title} S{SS:00}E{EE:00}.strm` plus `.nfo`. Season `0` goes in `Specials/`.
- **Collisions:** if two Ororo titles produce the same folder name, add ` [ororo-{id}]` to the later one, ordered by id. That's deterministic, so names stay stable between runs.
- A path never changes once it's written (it's stored in the state), unless the title itself changes.

#### 7.5.2 Episode numbers
- `number` parses as an int → `E{n}`.
- `"1-2"` style → `S01E01-E02` (Jellyfin's multi-episode convention).
- Anything else → put it in `Specials/` with `E{index}`, ordered by airdate, and keep the original value in the NFO title.

#### 7.5.3 NFO content
- **`movie.nfo`:**
  - `<title>`, `<year>`, `<plot>`, `<rating>` (IMDb), `<genre>`×n, `<country>`×n, `<runtime>`;
  - `<uniqueid type="imdb" default="true">tt…</uniqueid>`, `<uniqueid type="ororo">movie-{id}</uniqueid>`;
  - when `WriteOroroArtwork`: `<thumb aspect="poster">poster_thumb</thumb>` and `<fanart><thumb>backdrop_url</thumb></fanart>`.
- **`tvshow.nfo`:** the same fields, plus `tmdb` and `imdb` uniqueids, `<status>` (Ended or Continuing) and `<uniqueid type="ororo">show-{id}</uniqueid>`.
- **Episode `.nfo`** (`<episodedetails>`): `<title>`, `<season>`, `<episode>`, `<plot>`, `<aired>`, `<uniqueid type="ororo">episode-{id}</uniqueid>`.
- Escape XML with `XmlWriter`; never build it by concatenating strings.
- NFO data is a fallback. Jellyfin's TMDB/IMDb providers may enrich it, depending on each library's settings.

### 7.6 Playback
#### 7.6.1 `.strm` content
`{BaseUrl}/Ororo/Play/{kind}/{id}?v=1&sig={sig}`, where `kind` is `movie` or `episode`. There's one line, with no trailing newline issues; LF is fine.

#### 7.6.2 `UrlSigner`
- `sig = base64url( HMAC-SHA256( SigningSecret, "v1|{kind}|{id}" ) )`, truncated to 22 characters (128 bits).
- Check it with `CryptographicOperations.FixedTimeEquals`.
- The `v` parameter leaves room to rotate the scheme later.
- Rotating the secret means rewriting every `.strm` file, which is cheap.

#### 7.6.3 Base URL (`ServerUrlProvider`)
- In `Auto` mode, the URL depends on what P0.2 finds:
  - (a) If Jellyfin **passes the stream through itself** for every app that matters, use `http://localhost:{port}{baseUrl}` (Jellyfin's own HTTP port and base path). That works for any install and keeps the endpoint on loopback.
  - (b) If apps **get the URL directly**, use `IServerApplicationHost.GetSmartApiUrl(...)` for the server's LAN address, or the first published server URL if one is set.
- `Custom` mode overrides either.
- Changing the effective base URL rewrites every `.strm` file on the next sync.
- The plugin records the base URL it used in the state, so it can detect a change.

#### 7.6.4 `PlayController` (`GET /Ororo/Play/{kind}/{id}`)
- `[AllowAnonymous]`. Check `sig`, and reject with **403** if it's missing or wrong, revealing nothing.
- Rate limit: per remote IP, 30 requests a minute; otherwise **429**.
- `StreamResolver.ResolveAsync(kind, id, quality)`:
  - Fetch `/movies|episodes/{id}`, with the response cached in memory for **6 h** (token TTL is 32 h) under the key `(kind,id)`.
  - `Best` → `download_url`.
  - `MaxNNN`: if the best version is above the cap, swap the resolution part of `download_url` (`_1080p.mp4` → `_720p.mp4`) only if that version is listed in `versions`. **Check that the signed token covers the other resolution** in P0.2; if it doesn't, fall back to HLS `url`.
  - `Adaptive` → `url`.
- Respond with **302** to the resolved URL, with `Cache-Control: no-store`.
- Errors:
  - 401 from Ororo → **502**, and log "Ororo login failed";
  - 402 → **402**, and log "Ororo quota/plan";
  - 404 → **404**;
  - anything else → **503**.
- Jellyfin may probe with HEAD; support `HEAD` the same way.
- Only if P0.2 shows that redirects break playback: proxy the bytes instead. Stream them with range pass-through and don't buffer. **P0.2 showed exactly that (ExoPlayer, http→https): proxy is the default on http, see §14.**

#### 7.6.5 Quality and "enhancement"
- Default `Best` = 1080p progressive MP4 (H.264/AAC). Every common app plays it directly; no transcoding.
- Jellyfin needs to know the codecs to choose direct play. Rely on its probe of the `.strm` target, or let the first play probe it (P0.2). If needed, put `<fileinfo><streamdetails>` in the NFOs from `resolution`.
- Going beyond 1080p happens on the device. The README covers NVIDIA Shield AI upscaling (Settings → Display & Sound → AI-enhanced upscaling: it upscales 720p/1080p to 4K, and works for ≤30 fps content, which includes Ororo's 23.976 fps).

### 7.7 Subtitles (`OroroSubtitleProvider : ISubtitleProvider`)
- `Name = "Ororo.tv"`, `SupportedMediaTypes = { Movie, Episode }`.
- **Finding the Ororo ID:**
  - first `request.ProviderIds["Ororo"]` (`movie-123` / `episode-456`);
  - fallback: if `request.MediaPath` ends in `.strm` and is under the managed root, read it and parse `/Ororo/Play/{kind}/{id}`;
  - otherwise return nothing.
- **`Search`:**
  - fetch the details through `PlaybackCache`;
  - map `subtitles[]` to `RemoteSubtitleInfo`:
    - `Id = "{kind}-{id}-{lang}"`,
    - `ThreeLetterISOLanguageName` from the ISO 639-1 code (use `CultureInfo`, plus a small map for `cs`→`ces` and `pt`→`por`),
    - `Format = "vtt"`, `ProviderName = Name`;
  - filter by `request.Language`.
- **`GetSubtitles(id)`:** split the id, re-resolve the details (the URLs are on `front.ororo.tv` and may need a login, so use the Ororo client with Basic auth), download the `.vtt`, and return `SubtitleResponse { Format="vtt", Language=…, Stream=… }`.
- **Nothing is fetched until a user or Jellyfin's "Download missing subtitles" task asks.**
- **Changed 2026-11-28 (owner):** subtitles are fetched at playback start, not during scans: `JellyfinApi/PlaybackSubtitleFilter` (an MVC action filter on `/Items/{id}/PlaybackInfo`) adds Ororo's track in the user's preferred language through `ISubtitleManager.DownloadSubtitles` before the media sources are built (4 s budget, then it finishes in the background). The Ororo libraries have `SubtitleDownloadLanguages=[]` and `MetadataSavers=[]`, enforced on every sync. See §14.

### 7.8 Favourites
- Jellyfin's own per-user favourites work on these items with no extra code. **Test it** (P1 acceptance).
- The Ororo API has no favourites endpoint (§4.2). So **no sync to Ororo**. The client keeps a `// Future:` interface spot for when Ororo adds one.
- Phase 2: a "Jellyfin favourites" preset that keeps already-synced titles a user has favourited even when they fall outside the limit. Implement it as a list of IDs computed from `IUserDataManager` that is added to `AlwaysInclude` for the selection; it does not change config.

### 7.9 Skip intro and credits
- Ororo has no markers. **Main route:** the community **Intro Skipper** plugin (`https://intro-skipper.org/manifest.json`, 12.0.6 on the owner's server). Make sure our items are analysable (P0.3). The README explains how to enable it for the Ororo Shows library.
- **Fallback (Phase 3, only if P0.3 fails):**
  - `OroroSegmentProvider : IMediaSegmentProvider`;
  - fingerprint the first 10 min and last 5 min of each episode with ffmpeg chromaprint, over the signed play URL;
  - find matching audio between episodes of the same season (the same method Intro Skipper uses);
  - produce `Intro`/`Outro` segments;
  - only for series that someone has started watching (keeps the load down), and throttled.

### 7.10 Admin API and settings page
- Controller `OroroAdminController`, `[Authorize(Policy = "RequiresElevation")]` (admin only):
  - `POST /Ororo/Admin/TestLogin` → `{ok, message}`;
  - `GET /Ororo/Admin/Preview` → counts;
  - `GET /Ororo/Admin/Status` → last runs, errors and guard blocks;
  - `POST /Ororo/Admin/CreateLibraries` → creates "Ororo Movies" (movies) and "Ororo Shows" (tvshows) pointing at the managed root, with sensible `LibraryOptions` (real-time monitoring off, NFO reader on, the user's default metadata/subtitle providers, Ororo subtitle provider first);
  - `POST /Ororo/Admin/SyncNow` → queues the task;
  - `GET /Ororo/Admin/Genres` → distinct genres and countries from the cached catalogue, for the filter pickers.
- `configPage.html/js` is plain Jellyfin dashboard style, with no build step and no outside network calls. Sections:
  1. *Account*: email, password, Test.
  2. *What to sync*: Movies/Shows toggles; sort and direction (default Newest ↓); limit; filters; overrides (search box).
  3. *Playback*: quality, base URL (Auto shows the URL it worked out).
  4. *Libraries*: Create libraries button and the folder paths.
  5. *Status*: last runs, a Sync now button and guard warnings.
  6. *About*: version, the "unofficial" note, privacy statement and links.

### 7.11 Logging and privacy
- Use `ILogger<T>` throughout. Info = run summaries and config changes (with secrets removed). Debug = per-title details. Never log secrets (§2.2).
- Unit tests check that redaction catches every secret pattern.
- README section **"Privacy & transparency"** (it must exist before the first release):
  - which hosts the plugin contacts (Ororo API and CDN only) and why;
  - what it stores (login in Jellyfin's plugin config; sync state and `.strm`/`.nfo` files in Jellyfin's data folder);
  - no telemetry, no analytics, no crash reporting, no third-party services.

---

## 8. Upgrade strategy

### 8.1 Keep the contact surface with Jellyfin small
The only Jellyfin types in use are the ones listed in §5. Everything else sits behind `JellyfinApi/` gateways. When Jellyfin changes an API, only those files change. Most of the behaviour lives in plain files (`.strm` and `.nfo`), whose formats have been stable for years.

### 8.2 Versioning
- Plugin version `MAJOR.MINOR.PATCH.0`.
- `build.yaml` `targetAbi` = the lowest supported Jellyfin version (for example `12.4.0.0`).
- One plugin release line per Jellyfin major ABI. The `manifest.json` repository keeps the older versions, so users on older servers still get a compatible build.

### 8.3 Automation
- **Dependabot** (`.github/dependabot.yml`): NuGet (`Jellyfin.*` grouped) and GitHub Actions, weekly. Dependabot was chosen over Renovate because it needs nothing installed.
- **`ci.yml`** (pull requests and pushes): restore, build with warnings as errors, unit tests, the e2e compose test against `jellyfin/jellyfin:<targetAbi version>`, and upload the plugin zip as a build artifact.
- **`release.yml`** (on a tag `v*`): build with `jprm`, create a GitHub Release with the zip, then update `manifest.json` on the `gh-pages` branch (adding the new version with checksum, `targetAbi`, changelog and timestamp). Users add `https://prathviraj080.github.io/jellyfin-plugin-ororo/manifest.json` under Dashboard → Plugins → Repositories.
- **`canary.yml`** (nightly): build and test against the newest `Jellyfin.Controller` pre-release, or `jellyfin/jellyfin:unstable`. When it fails, open an issue automatically.
- `CHANGELOG.md` follows Keep-a-Changelog, with commits in Conventional Commits style.

### 8.4 Upgrading config and state
`SchemaVersion` lives in both config and state. `ConfigMigrator` and `SyncStateStore` migrate forward on load, keep a `.bak` copy, and never drop fields they don't recognise.

---

## 9. Build and packaging details
1. `Directory.Build.props`:
   - `Nullable=enable`, `TreatWarningsAsErrors=true`, `AnalysisMode=All`, `LangVersion=latest`, `Deterministic=true`;
   - `ContinuousIntegrationBuild` on CI;
   - StyleCop-style rules in `.editorconfig`, with a moderate set of rules switched off.
2. The plugin `.csproj` embeds `configPage.html/js` as `EmbeddedResource`. `Plugin.GetPages()` returns them.
3. `build.yaml` (read by `jprm`):
   ```yaml
   name: "Ororo.tv (unofficial)"
   guid: "e60dfb0e-aca0-441c-a662-c202436bfd22"
   version: "0.1.0.0"
   targetAbi: "12.4.0.0"
   framework: "net10.0"
   owner: "prathviraj080"
   overview: "Stream the Ororo.tv catalogue in Jellyfin with your own Ororo subscription."
   description: "Unofficial. Adds Ororo.tv movies and shows as Jellyfin libraries, streamed on demand (nothing downloaded). Requires a paid Ororo.tv account. No telemetry."
   category: "General"
   artifacts: ["Jellyfin.Plugin.Ororo.dll", "Ororo.Client.dll"]
   changelog: "…"
   ```
4. Install by hand while developing: `scripts/build-plugin.sh` makes `artifacts/Ororo.tv_<version>/` (two DLLs + `meta.json`). Copy that folder into Jellyfin's plugins folder (`/config/plugins/` on the official image, `/config/data/plugins/` on linuxserver images), then restart the Jellyfin container.

---

## 10. Testing
- **`Ororo.Client.Tests`:**
  - parse anonymised fixtures (the list, show detail, movie detail, episode detail, plus odd cases: empty year, string numbers, missing fields, extra fields);
  - domain failover, using a fake `HttpMessageHandler`;
  - throttle and backoff;
  - error mapping for 401, 402, 404 and 5xx;
  - redaction.
- **`Jellyfin.Plugin.Ororo.Tests`:**
  - `CatalogSelector`: each filter; sort orders; default newest desc; limit with hysteresis; overrides;
  - `Naming`: cleaning, collisions, multi-episode numbers, specials;
  - `NfoWriter`: golden files;
  - `LibraryWriter`: idempotence (a second run writes nothing), atomic writes, only deleting what's ours;
  - `SafetyGuard`: every blocking condition;
  - `UrlSigner`: round trip, tampering, constant-time comparison;
  - `StreamResolver`: choosing quality, behaviour when cached, error mapping;
  - `OroroSubtitleProvider`: finding the ID both ways, language mapping.
- **e2e (`tests/e2e`):**
  - `docker compose` runs `jellyfin/jellyfin:12.4` (the official image has no `12.4.0` tag) with the plugin mounted, plus `fake-ororo`, which serves the fixtures and a small sample MP4 with byte ranges;
  - `run-e2e.sh` finishes Jellyfin's setup wizard through the API, sets the plugin config, calls `CreateLibraries` and `SyncNow`, waits for the scan, then checks:
    - the item counts;
    - an unsigned play URL gets 403;
    - the play URL gets a 302 to the fake MP4;
    - subtitle search returns tracks;
    - a second sync writes 0 files;
    - a catalogue with 50% removed gets blocked by the guard;
    - the logs contain no token or password.
- **Manual acceptance test on the owner's server:** §13.

---

## 11. Risks, and what Phase 0 settles
| # | Question | Why it matters | How to settle it |
|---|---|---|---|
| P0.1 | Do the Jellyfin 12.4 interfaces behave as §5 assumes? | Code against the real API | Decompile or inspect `MediaBrowser.Controller.dll` 12.4.0 (e.g. `ilspycmd`); write a stub plugin |
| P0.2 | How does Jellyfin, and then Wholphin, play a `.strm` whose URL 302-redirects to an MP4? Does Jellyfin pass the stream through itself (`/Videos/{id}/stream?static=true` → remote) or give the app the path directly? Does seeking work? Does the 302 to HLS work? Does Jellyfin probe codecs from the `.strm` target on scan or on first play? Does the signed token also cover the `_720p.mp4` file? | Decides §7.6.3 Auto mode, whether we redirect or proxy, and quality caps | A 20-line test endpoint (or Python on the Mac) plus one hand-made `.strm` in a test library on the NAS; play in Wholphin; watch Jellyfin's logs and Dashboard → Activity (Direct Play vs Transcode) |
| P0.3 | Will Intro Skipper analyse `.strm` items? | Decides §7.9 | Put 3 episodes of one season in the test library and run its analysis task |
| P0.4 | Are poster/backdrop/subtitle URLs public, or do they need a login? | NFO artwork; how subtitles are fetched | `curl` without auth |
| P0.5 | Total episode count for all 4,027 shows, and Jellyfin's scan time and database growth per 100 titles on a DS218+ | Owner's limits; the default `MaxTitlesPerRun` | Fetch `/shows/{id}` for a 5% sample and extrapolate; time a scan of 200 titles |
| P0.6 | Is `<uniqueid type="ororo">` imported as a provider ID once `IExternalId` is registered? | Finding the ID for subtitles | Stub `IExternalId` plus one NFO; read the item's `ProviderIds` via the API |
| P0.7 | What is the Ororo web URL format for a title (for an `IExternalId` link)? | A nice-to-have "Open on Ororo" link | Guess `https://ororo.tv/en/movies/{slug}` and `/en/shows/{slug}`, then check |

Write the answers into §14 and adjust §7 before Phase 1.

---

## 12. Phases, tasks and acceptance criteria

### Phase 0: settle the risks (~½ day)
- [ ] P0.1–P0.7 answered and written in §14; §7 updated to match.
- [ ] One `.strm` → 302 → MP4 plays in Wholphin on the Shield with seeking, and the Jellyfin dashboard shows **Direct Play**. (If it can't be done, an alternative is designed and approved by the owner before Phase 1.)
- [ ] The test library and test endpoint are removed afterwards.

### Phase 1: a working plugin, tested on the owner's server
1. [x] Skeleton: solution, `Directory.Build.props`, `global.json`, analyzers, `build.yaml`, an empty plugin that loads in Jellyfin 12.4 (it shows under Dashboard → Plugins).
2. [x] `Ororo.Client` with full unit tests (§10).
3. [x] Config with schema, migrator and settings page sections 1–4 (Account, What to sync with the default preset, Playback, Libraries).
4. [x] `CatalogSelector` with all filters, sort orders, limit and hysteresis, plus tests.
5. [x] `LibraryWriter`, `Naming`, `NfoWriter`, `SafetyGuard` and `SyncEngine`, plus tests; `OroroSyncTask` daily at 03:00.
6. [x] `UrlSigner`, `StreamResolver` and `PlayController`, plus tests.
7. [x] `OroroSubtitleProvider` and `OroroExternalId`, plus tests.
8. [x] `OroroAdminController`: TestLogin, Preview, Status, CreateLibraries, SyncNow.
9. [x] `ci.yml` green: build, unit tests, artifact and the e2e job on GitHub: build, unit tests and the artifact.

**Acceptance:**
- installed on the owner's Jellyfin, a sync with the owner's settings (§13) creates the libraries with the expected counts;
- a movie and an episode play in Wholphin at 1080p as Direct Play, and seeking works;
- English subtitles can be found and shown via Wholphin's subtitle search;
- favourite a title, then see it under Favourites in Wholphin;
- Continue Watching and Next Up work;
- a second sync writes 0 files;
- the logs contain no secrets.

### Phase 2: ready for public release
1. [x] e2e compose test (§10): 33 checks, green locally; wired into `ci.yml`.
2. [x] `release.yml`, the `gh-pages` manifest and tagged releases `v0.1.0`, `v0.1.1`, `v0.1.2`. Installing from the repository URL needs the repo to be public (owner's decision).
3. [x] `canary.yml`, `dependabot.yml` (written; run once pushed).
4. [x] Settings page sections 5–6 (Status, About), preview counts, the override search box, guard warnings.
5. [x] "Jellyfin favourites" preset (§7.8) and the quality cap (cap needs P0.2's token check on the real API).
6. [x] Docs (README, `docs/HOWTO.md` with screenshots, ARCHITECTURE, CONTRIBUTING, SECURITY, CHANGELOG):
   - README: what it is, unofficial note, requirements, install via repository URL, quick start with screenshots, settings reference, **Privacy & transparency**, FAQ (free plans, quality, Shield upscaling, Intro Skipper set-up, troubleshooting), licence;
   - `docs/ARCHITECTURE.md` (a short version of §6–§8);
   - `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`.

**Acceptance:**
- someone who has never seen the project installs it from the README alone in under 5 minutes;
- CI is green on the release tag;
- the canary job runs.

### Phase 3: extras
- [ ] `OroroSegmentProvider` (only if Intro Skipper can't handle `.strm`; §7.9).
- [ ] Trickplay from Ororo's `info.thumbs`, if P0 finds a usable thumbnail sprite in the API. Don't scrape the website.
- [ ] Optional automatic subtitles on first play, for preferred languages.
- [ ] Translations of the settings page.

---

## 13. Reference "small NAS" profile (also the maintainer's own setup)
This profile is for a low-power NAS (e.g. a Synology DS218+ with a dual-core Celeron and 10 GB RAM) running Jellyfin 12.4, with Wholphin on an NVIDIA Shield. It keeps the box responsive, assuming RAM is tight, the library scan runs one at a time with real-time monitoring off, and Intro Skipper's midnight analysis uses about 70% CPU. Document it in the README as the recommended setup for small servers. Details of the maintainer's own install are in `docs/local/OWNER_ENV.md` (gitignored).

| Setting | Value |
|---|---|
| Movies | enabled, **Newest ↓, limit 1,000** |
| Shows | enabled, **Newest ↓, limit 200** (all episodes; P0.5 gives the episode count) |
| MaxTitlesPerRun | **250** (the first sync takes about 5 nights) |
| Sync trigger | daily **03:00**: after Intro Skipper at 00:00, before Jellyfin's 04:00 scan |
| Quality | **Best** (1080p MP4). Wholphin's max bitrate is already 200 Mbit/s |
| Libraries | "Ororo Movies", "Ororo Shows"; NFO reader + **TMDB** enabled (episode images, and the title logos Wholphin is set to show); real-time monitoring off |
| Subtitles | Ororo provider **first** for both Ororo libraries, English. OpenSubtitles stays the fallback, which saves its 20-a-day allowance. The `TV` user's subtitle mode stays *Always / English* |
| Intro Skipper | enable for Ororo Shows (if P0.3 passes) |
| Safety | threshold 10%, grace 7 days |
| Base URL | per P0.2: `http://localhost:8096` (pass-through) or the server's LAN address. Also check remote viewing over a VPN such as Tailscale |
| Home screen | Ororo libraries **not** shown on the Wholphin/Jellyfin home screen by default. Browse them from the library list, so 1,200 extra titles don't crowd out Recently Added rows. Revisit with the owner |

Raise the limits (for example Movies 2,500, Shows 500) once Phase 1 shows CPU, RAM and scan time are comfortable. Record the maintainer's final settings in their private setup notes (see `docs/local/OWNER_ENV.md`).

---

## 14. Decision log
| Date | Decision | Why |
|---|---|---|
| 2026-11-28 | `.strm` + NFO virtual library, resolved through a signed play endpoint | Works in every Jellyfin app, with Continue Watching, Next Up and favourites; relies on file formats that don't change; nothing downloaded |
| 2026-11-28 | Not a Jellyfin "Channel" | Poor support in apps; most library features missing |
| 2026-11-28 | Default selection = Ororo default, **newest first, descending** | Owner's decision |
| 2026-11-28 | Limits configurable for everyone; the public default is unlimited and added in batches | Owner: configurable, easy to adopt |
| 2026-11-28 | Repository `prathviraj080/jellyfin-plugin-ororo`, GPL-3.0, display name "Ororo.tv (unofficial)" | Owner approved the name; licence matches Jellyfin and Ororo's Kodi addon |
| 2026-11-28 | No telemetry, stated in the README | Owner: be transparent |
| 2026-11-28 | Never use `info.original` or other files the API doesn't hand out for playback | Good relations with Ororo; it's their content |
| 2026-11-28 | Favourites = Jellyfin's own; no sync to Ororo | The API has no favourites endpoint; the website login has a captcha |
| 2026-11-28 | Intro skipping through Intro Skipper first, our own provider as a fallback | Reuse what exists; markers come from audio analysis |
| 2026-11-28 | No runtime third-party NuGet packages; Dependabot | Fewer DLL conflicts across Jellyfin upgrades; no setup needed |
| 2026-11-28 | P0.1: the §5 interfaces match the 12.4.0 packages (checked with ilspycmd). **But** `ISubtitleProvider` is not discovered: it must be registered in DI. Subtitle providers are built before plugin instances exist, so their dependencies must not touch `Plugin.Instance` at construction (all reads are lazy) | Found in the local e2e: no subtitle fetchers listed, then a startup crash |
| 2026-11-28 | Library refresh = validate the root non-recursively, refresh our collection folders, then `ValidateChildren` on our physical folders. Not `ProviderManager.QueueRefresh`, not `CollectionFolder.ValidateChildren` (a no-op in 12.4) | e2e: the first two found 0 items; this finds them all and still never runs a full scan |
| 2026-11-28 | P0.6: `<uniqueid type="ororo">` **is** imported, under the key `ororo` (NFO casing, not the `IExternalId` key). Look it up case-insensitively; the subtitle provider also parses the play URL when Jellyfin hands it as `MediaPath` | e2e |
| 2026-11-28 | P0.2 (Jellyfin side, local e2e): for `.strm` items `PlaybackInfo` says `Protocol=Http, IsRemote, SupportsDirectPlay`, `Path` = the `.strm` URL; Jellyfin probes codecs on first `PlaybackInfo` (h264/aac), not on scan; `/Videos/{id}/stream?static=true` pass-through follows our 302 and answers `Range` with 206. So redirect (not proxy) is kept. Whether Wholphin uses the URL directly or the pass-through, Direct Play on the Shield, and seeking: **pending the NAS/Shield test** | Decides §7.6.3 |
| 2026-11-28 | Auto base URL: Jellyfin's smart URL for the admin's request (honours the published server URL), else the host the admin's browser used, else `http://localhost:{port}{base}`. Loopback and Docker-bridge (172.16/12) addresses are never used, because LAN clients can't reach them | e2e showed Auto picking the container's bridge IP; clients may play the `.strm` URL directly, so it must be LAN-reachable |
| 2026-11-28 | Catalogue parsed with `JsonSerializer.DeserializeAsync` straight from the response stream, not `DeserializeAsyncEnumerable` | Selection needs the whole list in memory to sort; streaming the parse already avoids buffering the 5 MB body |
| 2026-11-28 | Quality caps swap `_1080p.mp4` → `_720p.mp4` only when the token's `strm_len` stops before the file name (the signature covers the folder); otherwise HLS. Unverified on the live API | P0.2 token question, answered from the token's own fields until tested |
| 2026-11-28 | The settings page uses `/Ororo/Admin/Config` (password masked, secret omitted, own camelCase JSON). Jellyfin's generic admin-only `/Plugins/{id}/Configuration` still returns the stored values, as for every plugin | Plan §7.2; acceptable because that endpoint is admin-only |
| 2026-11-28 | `MaxTitlesPerRun` is split between movies and shows in proportion to their new titles; `AlwaysExclude` removes at once; a disabled kind is removed after the grace period; while the guard blocks for a catalogue drop the reference counts stay, and the settings page offers "Accept the smaller catalogue" (`POST /Ororo/Admin/AcceptCatalog`) | Plan left these open |
| 2026-11-28 | Lenient JSON converters never call `Utf8JsonReader.Skip()` (it throws on non-final blocks when `DeserializeAsync` streams a large body); nulls return null, objects/arrays use `TrySkip` | Found by the tester on the live 5.4 MB catalogue (null `backdrop_url`); regression tests use a 16-byte buffer and a 2 MB payload; the e2e fake now sends large payloads with nulls |
| 2026-11-28 | Defaults stay "everything, newest first, 500 per run" (owner decision), but the first "Sync now" with no limit asks for confirmation and points to the Small-NAS preset. Preset names are case-insensitive | Tester feedback |
| 2026-11-28 | **P0.2 answered (Shield):** Wholphin's ExoPlayer opens the `.strm` URL itself, and ExoPlayer refuses an http→https redirect (`allowCrossProtocolRedirects=false`), so the 302 to Ororo's https CDN failed and Jellyfin fell back to a QSV transcode (~17 s to first frame). Fix per §7.6.4: **proxy mode** streams the CDN response through Jellyfin (Range/If-Range pass-through, 80 KB copy, no buffering, one retry with a fresh token on 401/403/404/410, only Ororo hosts). `Delivery` setting: Auto = proxy when the play URL is http, redirect when https; Proxy; Redirect. Redirecting to Ororo's plain-http variant was rejected: it would send the token in cleartext. The rate limit now counts only requests that call Ororo (cache misses), so seeks in a long session are free | Tester on the real TV |
| 2026-11-28 | Subtitles are prefetched on the detail-page GET (`/Items/{id}`, `/Users/{u}/Items/{id}`; for a series its next-up episode, max 20 prefetches per user per minute) and for episode N+1 while N plays; PlaybackInfo stays as the fallback. After `DownloadSubtitles` a default metadata refresh is needed for the stream to appear in the item (12.4); a 24 h "done" mark prevents double fetches | TV: Wholphin picks streams before PlaybackInfo returns, so the track existed but wasn't selected on the first play. e2e caught a double-fetch loop |
| 2026-11-28 | Owner: Ororo titles must be recognisable. NFOs get `<studio>Ororo.tv</studio>` (first) and `<tag>Ororo.tv</tag>` (not a genre). *Skip titles I already have* (IMDb/TMDB match against the other libraries) is on by default. Poster badge and a "show on users' home screens" action are deferred | Tester + owner request |
| 2026-11-28 | Every NFO carries `<!-- written by jellyfin-plugin-ororo -->`. A "render version" (template version + NFO-affecting settings) in SyncState: when it changes, all NFOs are rewritten once (shows refetched once, retained titles included) and `.nfo` files without the marker are removed from the managed title folders. After each scan, "Ororo.tv" is kept as the first studio and as a tag (`UpdateToRepositoryAsync`) | Tester: a Jellyfin-written `movie.nfo` (from 0.1.0's MetadataSavers) shadowed ours; shows that didn't change kept old NFOs; TMDB merge put the studio last |
| 2026-11-28 | Kodi `<streamdetails>` in NFOs is ignored by Jellyfin for `.strm` items (audio "None" until first play). Kept, harmless; not a way to show codecs before the first probe | Tester |
| 2026-11-28 | Poster badge (0.1.2): after each scan of the Ororo folders, a badged copy of each Ororo movie/series Primary image is rendered with SkiaSharp (compiled against the 3.119.4 Jellyfin 12.4 ships, runtime excluded; the feature switches itself off if Skia can't load) into `<plugin data>/badges/` and set as the item's Primary image; an index keeps the original, which is restored when the label is cleared; a replaced poster (e.g. TMDB) is re-badged. Default label empty (off); suggested "ORORO": a neutral text pill, no Ororo logo or styling | Owner: "show them in Home with small labels"; Wholphin shows no studio on movie pages |
| 2026-11-28 | Badge coverage: Primary of movies/series/episodes, plus the Thumb of movies/series; without a Thumb a badged one is created from Backdrop[0] (flagged in the index as plugin-created, removed on switch-off). Badges are downscaled (portrait ≤1000 px high, landscape ≤1280 px wide, JPEG 85), carry a version (template + label) and are re-rendered when it changes; a hosted service runs one pass after startup and Save always triggers one | TV: Wholphin's Continue Watching uses the series' landscape image (Thumb, else Backdrop); the first full-size pass used 576 MB for 1,877 images; an upgrade didn't trigger a pass |
| 2026-11-28 | The sync no longer waits for Jellyfin's scan (it ran ~18 min of a 20 min run on the NAS); scans of the Ororo folders run in the background, coalesced, and the status page shows them | Tester |
| 2026-11-28 | NFOs carry Kodi `<fileinfo><streamdetails>` (h264, 1080p for HD / 480p for SD, AAC 2.0, duration) and episodes get the show's `<runtime>` | Apps showed no resolution/audio/runtime before the first play (.strm items aren't probed at scan) |
| 2026-11-28 | `SyncEngine.Dispose` no longer disposes its run gate | `ObjectDisposedException` on shutdown during a sync (live server) |
| 2026-11-28 | Subtitles at playback start, not at scan (owner). Ororo libraries: no `SubtitleDownloadLanguages`, no `MetadataSavers` (Jellyfin had written its own `movie.nfo` beside ours), enforced on every sync and by Create libraries | Tester: the scan fetched one .vtt every ~5 s (≈2.5 h of Ororo requests for 1,747 episodes) and fell back to OpenSubtitles' 20/day quota |
| 2026-11-28 | The play rate limit (30/min per IP) exempts loopback | In pass-through mode every user's plays, seeks and ffprobe come from 127.0.0.1; signatures are still checked |
| 2026-11-28 | Episode NFO uses `<episodenumberend>` for `"1-2"` numbers; Specials fallback numbers start after the highest real special | §7.5.2 |
| 2026-11-28 | Test images: `jellyfin/jellyfin:12.4` (no `12.4.0` tag exists). The fake Ororo for e2e is an ASP.NET minimal API built in Docker | §10 |
| 2026-11-28 | Live testing (owner's NAS, Wholphin on the Shield) is done by a separate tester session; the development session builds, tests locally and fixes. The development session can't use the owner's credentials | Owner's instruction |
| 2026-11-28 | Docs restructured by purpose (tutorial / reference / troubleshooting / explanation): a short README; `docs/user-guide.md` replaces `docs/HOWTO.md`; new `configuration.md`, `troubleshooting.md`, `how-it-works.md`, a `docs/README.md` index and a root `llms.txt` for AI assistants. Diagrams are Mermaid, so GitHub renders them and they stay editable as text | Owner: rewrite the docs for every kind of reader (users and AI), short README, diagrams |

---

## 15. Progress log
| Date | Phase/task | Result | Notes |
|---|---|---|---|
| 2026-11-28 | Research | Done | API mapped (§4), Jellyfin 12.4 interfaces confirmed (§5), plan written, .NET 10.0.404 installed on the owner's Mac |
| 2026-11-28 | P0.1, P0.6, P0.2 (Jellyfin side) | Done locally | See §14. P0.2 (Wholphin side), P0.3, P0.4, P0.5 and P0.7 need the owner's server: handed to the tester session |
| 2026-11-28 | Phase 1 tasks 1–8 | Code complete | 155 unit tests (client 42, plugin 113, incl. architecture rules). Build clean with `AnalysisMode=All` and warnings as errors |
| 2026-11-28 | Phase 2.1 e2e | Green locally | `tests/e2e/run-e2e.sh`: 33/33 against `jellyfin/jellyfin:12.4` + fake Ororo |
| 2026-11-28 | Build 0.1.0.0 (commit 4c0f2c2) | Sent to the tester | Installing on the NAS, testing in Wholphin; Phase 1 acceptance pending its report |
| 2026-11-28 | Phase 2 docs, workflows | Written | README, ARCHITECTURE, CONTRIBUTING, SECURITY, CHANGELOG; ci/release/canary/dependabot. Not pushed yet: the first push and the `v0.1.0` tag wait for the owner's go-ahead |
| 2026-11-28 | Phase 1 acceptance | Passed on the owner's NAS + Shield (tester session) | Sync with real catalogue; Wholphin Direct Play 1080p (~5 s start, server CPU 1–6 %), seeking, subtitles on first play, favourites, Continue Watching/Next Up, second sync 0 files, logs free of secrets |
| 2026-11-28 | Releases | v0.1.0, v0.1.1, v0.1.2 | 0.1.1: live-catalogue parse fix, proxy delivery, subtitle prefetch, owned-title skip, Ororo.tv studio/tag, NFO cleanup/re-render. 0.1.2: optional poster badge incl. Continue Watching thumbs. CI green on every release |
| 2026-11-28 | Docs rewrite | Done | README, user guide, configuration, troubleshooting & FAQ, how it works, architecture, contributing, docs index, `llms.txt`; facts checked against the code (config defaults, routes, guard limits, selection order) |
| 2026-11-28 | Open | Owner | Make the repo public (blocked for the agent), author email in history, Dependabot PRs #2–#6 (merge/rebase blocked for the agent). Untested on the real server: Max720/Adaptive, Tailscale, Intro Skipper. Phase 3 (segment provider, trickplay, auto-subtitles, translations) not started |
