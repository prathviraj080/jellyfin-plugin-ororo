# Ororo.tv for Jellyfin (unofficial)

Watch the [Ororo.tv](https://ororo.tv) catalogue of movies and TV shows in Jellyfin and in any Jellyfin app (Wholphin, Jellyfin for Android TV, web, mobile), using **your own Ororo.tv subscription**.

Titles appear as normal Jellyfin libraries and stream on demand from Ororo. **Nothing is downloaded.** Continue Watching, Next Up, watched status, favourites, subtitles and intro skipping work as they do for the rest of your library.

> **Status: in development.** Nothing is released yet. The design and roadmap are in [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md).

> **Unofficial.** This project is not affiliated with, endorsed by or supported by Ororo.tv. It uses the same API as Ororo's own Kodi addon and needs a paid Ororo.tv account. Please respect Ororo's terms of service.

## Planned features
- One-click setup: sign in, create the libraries, done.
- Syncs Ororo's listing **newest first**, the same as Ororo's default, with optional filters (genre, country, year, rating, resolution, length, show status) and limits.
- Plays Ororo's best quality (1080p) directly, without transcoding.
- Subtitles from Ororo, fetched only when you ask for them, in every language Ororo offers.
- Works with Jellyfin favourites, and with the [Intro Skipper](https://github.com/intro-skipper/intro-skipper) plugin for skipping intros and credits.
- Built to keep working across Jellyfin upgrades: installs and updates from a plugin repository.

## Privacy & transparency
- **No telemetry. No analytics. No crash reporting. No third-party services.**
- The plugin only contacts **Ororo.tv's own servers**: the API (`front.ororo.tv`, `front.ororo-mirror.tv`) and Ororo's streaming and image servers. It does this to list titles, get stream links when you press play, and fetch subtitles you ask for. Your Jellyfin server's usual metadata providers (e.g. TMDB) keep working as you've configured them.
- **What is stored, and where:**
  - your Ororo email and password, in Jellyfin's plugin settings on your own server;
  - a sync-state file;
  - small `.strm`/`.nfo` placeholder files in Jellyfin's data folder.

  Nothing is sent anywhere else.
- Passwords and stream tokens are never written to logs.
- The source is open under GPL-3.0, so you can check all of this yourself.

## License
[GPL-3.0](LICENSE)
