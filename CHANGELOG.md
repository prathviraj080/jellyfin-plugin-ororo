# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow the plugin's `MAJOR.MINOR.PATCH`.

## [Unreleased]
### Changed
- Documentation rewritten: a shorter README; a user guide (replaces `docs/HOWTO.md`); new configuration, troubleshooting & FAQ
  and how-it-works pages with diagrams; a docs index; and `llms.txt` for AI assistants.

## [0.1.2] - 2026-11-28
### Added
- **Poster badge** (Settings → Playback → *Poster badge*, off by default): a small label such as `ORORO` on the posters
  of Ororo movies and shows, so they stand out in every app's rows, grids, search and Continue Watching. Drawn with the
  SkiaSharp that Jellyfin already ships; the original posters are kept and restored when the badge is switched off.
  Episode images get it too, and movies and series without a landscape *Thumb* get a badged one made from their backdrop
  (the backdrop itself stays clean), so Ororo titles stand out in Continue Watching and Next Up as well.
  Badges are stored downscaled (posters ≤1000 px high, landscape ≤1280 px wide); the Status section shows their disk use.
  A badge pass also runs shortly after Jellyfin starts and on every Save, so upgrades apply without waiting for a sync.
  Note: the first start with the badge on renders every image once; on a small NAS (~2,000 images) that takes
  about 15–20 minutes in the background, using ~270 MB.
### Changed
- Shorter Quality/Delivery option labels on the settings page (the details moved to the description).

## [0.1.1] - 2026-11-28
### Known untested
Not yet tried on a real server: *Quality* = *At most 720p* / *Adaptive*, remote viewing over a VPN (e.g. Tailscale),
Intro Skipper on Ororo shows. Reports welcome.

### Fixed
- Upgrading from 0.1.0: NFO files that Jellyfin wrote into the Ororo folders (e.g. `movie.nfo`, which shadowed the
  plugin's NFO) are removed once, and every NFO is rewritten once when the NFO format or an NFO setting changes.
  Every NFO the plugin writes now carries a `<!-- written by jellyfin-plugin-ororo -->` marker.
- "Ororo.tv" stays the first studio after Jellyfin merges TMDB data.
- An `ObjectDisposedException` when Jellyfin shut down during a sync.
- The live Ororo catalogue (5 MB, with null fields) failed to parse: the JSON converters no longer call `Utf8JsonReader.Skip()`.
- Jellyfin no longer writes its own `movie.nfo` into the Ororo folders, and library scans no longer download subtitles
  (which made one Ororo request per item and could use up other providers' quotas). Existing Ororo libraries are repaired on the next sync.
### Changed
- **Direct play on ExoPlayer apps (Wholphin, Jellyfin for Android TV, Findroid):** the play endpoint now streams through
  Jellyfin by default when the play links are http (those apps refuse a redirect from http to Ororo's https servers and
  fell back to transcoding). New *Delivery* setting: Auto / Stream through Jellyfin / Redirect.
- NFOs include stream details (H.264, 1080p/480p, AAC stereo, runtime) so apps show them before the first play.
- Subtitles are prefetched when a title's page is opened (for a series: its next-up episode) and for the next episode while one plays,
  so the track is there and selected on the first play. Never fetched twice; the playback-start fetch stays as a fallback.
- New: *Skip titles I already have* (on by default) and *Mark Ororo titles* (studio and tag "Ororo.tv", on by default).
- The sync no longer waits for Jellyfin's library scan; the status page shows when Jellyfin is still scanning.
- Subtitles are fetched when playback starts, in the user's preferred language, so they show on the first play.
- Clearer parse errors, warnings logged for settings-page failures, case-insensitive preset names, a confirmation before a first unlimited sync.
- Play requests from Jellyfin itself (loopback) are no longer rate-limited.

## [0.1.0] - 2026-11-28
### Added
- Ororo movies and shows as Jellyfin libraries (`.strm` + `.nfo`), newest first by default.
- Filters (genres, countries, year, IMDb rating, HD/SD, length, show status, added since), sort orders, limits with
  stable membership, per-title overrides, presets, "keep Jellyfin favourites".
- Signed play endpoint that redirects to a fresh Ororo stream (Best 1080p MP4, Adaptive HLS, quality caps).
- Ororo subtitles in Jellyfin's subtitle search.
- Safety guard for removals, atomic and idempotent writes, daily sync task at 03:00.
- Settings page: account, what to sync, playback, libraries, status, about.
- No telemetry; secrets are redacted from logs.
