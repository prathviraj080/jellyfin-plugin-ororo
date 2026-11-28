# Architecture

This page is for contributors and for AI agents working on the code. It's the map. The full design, the Ororo API reference and the decision log are in [`IMPLEMENTATION_PLAN.md`](IMPLEMENTATION_PLAN.md); start with its §1–§5. For a user-level explanation, see [How it works](how-it-works.md).

## Components

```mermaid
flowchart LR
    subgraph client["src/Ororo.Client · no Jellyfin refs"]
        OC[OroroClient]
        DS[DomainSelector<br/>failover]
        RT[RequestThrottle<br/>2 in flight · backoff]
        RD[Redaction]
        OC --> DS & RT
    end

    subgraph plugin["src/Jellyfin.Plugin.Ororo"]
        direction TB
        TASK["Tasks/OroroSyncTask"] --> SE["Sync/SyncEngine"]
        SE --> CS["Catalog/CatalogSelector"]
        SE --> LW["Sync/LibraryWriter<br/>Naming · NfoWriter"]
        SE --> SG["Sync/SafetyGuard"]
        SE --> ST[(SyncState.json)]
        PC["Playback/PlayController"] --> US[UrlSigner]
        PC --> SR[StreamResolver] --> PB[PlaybackCache 6 h]
        PC --> SP[StreamProxy]
        SUB["Subtitles/OroroSubtitleProvider"]
        ADM["Admin/OroroAdminController"] --> SE
        CFG["Configuration/<br/>configPage.html + js"] <--> ADM
        JA["JellyfinApi/*<br/>the only Jellyfin-internal calls"]
    end

    SE & SR & SUB --> OC
    LW --> FS[/"&lt;root&gt;/Movies · Shows<br/>.strm + .nfo"/]
    SE & ADM --> JA
    OC --> API[(Ororo API)]
    SP --> CDN[(Ororo CDN)]
```

## Projects and folders

| Path | What's in it |
|---|---|
| `src/Ororo.Client/` | The Ororo API v2 client. Uses only the BCL: no Jellyfin references and no third-party packages. Domain failover, throttling (2 in flight, 250 ms between starts, backoff with jitter, `Retry-After`), typed errors (`Errors/`), lenient JSON (`Models/LenientConverters.cs`) and `Redaction`. |
| `src/Jellyfin.Plugin.Ororo/Catalog/` | Selection: filters, sort orders, limits with 110 % hysteresis, overrides, presets, owned-title matching and the in-memory catalogue cache. |
| `…/Sync/` | `SyncEngine` (orchestration), `LibraryWriter` (atomic, idempotent writes; only inside the marked root), `Naming`, `NfoWriter`, `SafetyGuard`, and the state and its store. |
| `…/Playback/` | `PlayController` (`GET`/`HEAD /Ororo/Play/{kind}/{id}`), `UrlSigner` (HMAC), `StreamResolver` (quality), `PlaybackCache`, `StreamProxy` (Range pass-through) and `PlayRateLimiter`. |
| `…/Subtitles/` | `OroroSubtitleProvider` (`ISubtitleProvider`) and ISO 639 mapping. |
| `…/Badges/` | `PosterBadge`: renders the optional label with the SkiaSharp that Jellyfin ships. |
| `…/Admin/` | `OroroAdminController`: the settings page's API (admin only). |
| `…/JellyfinApi/` | **Every** call into Jellyfin internals: libraries, server URL, favourites, the task queue, the external ID, the subtitle prefetch filter and badge application. |
| `…/Configuration/` | `PluginConfiguration`, `ConfigMigrator`, and the settings page (plain HTML/JS, no build step). |
| `tests/Ororo.Client.Tests/` | Parsing (anonymised fixtures), failover, throttle, error mapping and redaction. |
| `tests/Jellyfin.Plugin.Ororo.Tests/` | Selection, naming, NFO golden files, writer idempotence, the guard, the signer, the resolver, subtitles and **architecture rules**. |
| `tests/e2e/` | `run-e2e.sh`: real Jellyfin 12.4 plus a fake Ororo (ASP.NET minimal API) in Docker Compose, with about 33 checks. |

## HTTP endpoints

| Route | Auth | Purpose |
|---|---|---|
| `GET`/`HEAD /Ororo/Play/{movie\|episode}/{id}?v=1&sig=…` | Anonymous, but HMAC-checked (403 if the signature is wrong) | Resolves and redirects to, or proxies, the stream. Rate-limited at 30 new plays a minute per IP; loopback is exempt. |
| `GET`/`POST /Ororo/Admin/Config` | Admin | Reads and writes the settings. The password is masked and the secret is never returned. |
| `POST /Ororo/Admin/TestLogin` | Admin | Checks the Ororo login. |
| `POST /Ororo/Admin/ApplyPreset` | Admin | Applies `default`, `small-nas` or `sampler`. |
| `GET /Ororo/Admin/Preview` | Admin | Selection counts and the number of runs estimated. |
| `GET /Ororo/Admin/Status` | Admin | Recent runs, guard blocks, scan and badge state. |
| `POST /Ororo/Admin/CreateLibraries` | Admin | Creates or repairs the two libraries. |
| `POST /Ororo/Admin/SyncNow` | Admin | Queues the sync task. |
| `POST /Ororo/Admin/AcceptCatalog` | Admin | Accepts a smaller catalogue after a guard block. |
| `GET /Ororo/Admin/Genres`, `GET /Ororo/Admin/Search` | Admin | Values for the filter pickers, and the override search. |

## Rules the code must keep

These come from the plan's §2. Some are enforced by tests.

1. **No telemetry.** Outbound traffic goes only to Ororo's API, stream and image hosts.
2. **No secrets in logs or test data.** Every URL that's logged goes through `Redaction.Redact`.
3. **Only touch our own files:** paths under the root marked `.ororo-managed`, with the extensions `.strm`, `.nfo` or `.tmp`, through `LibraryWriter` and `SafetyGuard`.
4. **Removals pass `SafetyGuard`.**
5. **Play URLs are signed** and checked in constant time.
6. **Polite to Ororo:** at most 2 requests in flight, and backoff on 429/5xx.
7. **Jellyfin types only in `JellyfinApi/`** and the standard entry points (`Plugin.cs`, `PluginServiceRegistrator.cs`, `Configuration/PluginConfiguration.cs`, `Tasks/OroroSyncTask.cs` and `Subtitles/OroroSubtitleProvider.cs`). `ArchitectureTests` enforces this list.
8. **No third-party runtime NuGet packages.** Jellyfin packages are referenced with `ExcludeAssets=runtime`.

## Upgrade strategy

Most of the behaviour lives in plain files (`.strm` and `.nfo`), whose formats have been stable for years. Jellyfin types are confined to `JellyfinApi/` and the entry points, so a Jellyfin API change touches only a handful of files.

```mermaid
flowchart LR
    DB[Dependabot<br/>weekly] -->|"bumps Jellyfin.*"| CI[ci.yml<br/>build · unit · e2e on 12.4]
    CAN["canary.yml<br/>nightly vs jellyfin:unstable"] -->|fails| ISS[auto-opened issue]
    TAG[tag vX.Y.Z] --> REL["release.yml<br/>jprm build → GitHub Release → gh-pages manifest.json"]
```

Config and state both carry a `SchemaVersion` and migrate forward on load. Migration keeps a `.bak` copy and preserves any fields it doesn't recognise. `build.yaml`'s `targetAbi` is the lowest Jellyfin version supported.

## Things learned against Jellyfin 12.4

- `ISubtitleProvider` must be **registered in DI** (`PluginServiceRegistrator`); Jellyfin doesn't discover it. Subtitle providers are built before plugin instances exist, so nothing they depend on may touch `Plugin.Instance` at construction.
- `CollectionFolder.ValidateChildren` is a no-op. To scan only our libraries: validate the root non-recursively, refresh the collection folders, then call `ValidateChildren` on the physical folders (`LibraryGateway.RefreshOroroLibrariesAsync`).
- NFO `<uniqueid type="ororo">` lands in `ProviderIds` under the key `ororo`. Look it up case-insensitively.
- Jellyfin probes remote `.strm` items on the first `PlaybackInfo`, not on scan. Kodi `<streamdetails>` in the NFO doesn't change that.
- ExoPlayer apps open the `.strm` URL themselves and refuse http→https redirects, which is why *Through Jellyfin* delivery exists.
- `Utf8JsonReader.Skip()` throws on partial buffers when `DeserializeAsync` streams a large body, so the lenient converters use `TrySkip`.
- After `ISubtitleManager.DownloadSubtitles`, a metadata refresh is needed before the stream appears on the item.
- In the official Jellyfin 12.4 images, the plugin's ABI is `12.4.0.0` but the Docker tag is `jellyfin/jellyfin:12.4`; there is no `12.4.0` tag.

The full reasoning is in the plan's §14, the decision log.
