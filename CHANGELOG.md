# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow the plugin's `MAJOR.MINOR.PATCH`.

## [Unreleased]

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
