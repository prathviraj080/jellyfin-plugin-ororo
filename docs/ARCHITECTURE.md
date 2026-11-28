# Architecture (short version)

The full design is in [`IMPLEMENTATION_PLAN.md`](IMPLEMENTATION_PLAN.md) §6–§8. This is the map.

```
Ororo API ◄── Ororo.Client ◄── SyncEngine ──► LibraryWriter ──► <root>/Movies, <root>/Shows (.strm + .nfo)
 (Basic)        │  ▲   (daily task)    │                              │ scan of the Ororo libraries only
                │  │            SyncState.json                         ▼
                │  └── StreamResolver ◄── PlayController ◄── GET /Ororo/Play/{kind}/{id}?v=1&sig=…  (HMAC)
Ororo CDN ◄─────┘      (302 to a fresh signed MP4/HLS URL)
                └── OroroSubtitleProvider (search → fetch .vtt)
Settings page (configPage.html/js) ◄─► OroroAdminController (/Ororo/Admin/*, admin only)
```

## Projects
- **`src/Ororo.Client`**: the Ororo API v2 client. No Jellyfin references, no third-party packages. Domain failover,
  throttling (2 in flight, 250 ms between starts, backoff with jitter and `Retry-After`), typed errors, lenient JSON,
  `Redaction`.
- **`src/Jellyfin.Plugin.Ororo`**:
  - `Catalog/`: selection (filters, sort, limit with 110 % hysteresis, overrides, presets) and the in-memory catalogue cache.
  - `Sync/`: `SyncEngine`, `LibraryWriter` (atomic, idempotent), `Naming`, `NfoWriter`, `SafetyGuard`, state.
  - `Playback/`: `UrlSigner`, `StreamResolver`, `PlaybackCache`, `PlayController`, rate limiter.
  - `Subtitles/`, `Admin/`, `Tasks/`, `Configuration/` (incl. the settings page).
  - `JellyfinApi/`: **every** call into Jellyfin internals (libraries, server URL, favourites, task queue, external id).

## Upgrade strategy
Most behaviour lives in plain files (`.strm`, `.nfo`) whose formats have been stable for years. Jellyfin types are
confined to `JellyfinApi/` plus the entry points, so a Jellyfin API change touches a handful of files. Dependabot bumps
`Jellyfin.*`; CI runs the e2e test against the target Jellyfin image; a nightly canary runs it against
`jellyfin/jellyfin:unstable` and opens an issue when it breaks. Config and state carry a `SchemaVersion` and migrate
forward, keeping a `.bak` and any fields they don't know.

## Things learned against Jellyfin 12.4 (e2e)
- `ISubtitleProvider` must be registered in DI (`PluginServiceRegistrator`); it isn't discovered. Subtitle providers are
  built before plugin instances exist, so nothing they depend on may touch `Plugin.Instance` at construction.
- `CollectionFolder.ValidateChildren` is a no-op. To scan only our libraries: validate the root non-recursively, refresh
  the collection folders, then `ValidateChildren` on the physical folders (`LibraryGateway.RefreshOroroLibrariesAsync`).
- NFO `<uniqueid type="ororo">` lands in `ProviderIds` under the key `ororo` (look it up case-insensitively).
- Remote `.strm` items: Jellyfin probes the stream on first `PlaybackInfo` (h264/aac found), not on scan, and its
  `/Videos/{id}/stream?static=true` pass-through follows our 302 and honours `Range` (206).
