# Ororo.tv for Jellyfin (unofficial)

Watch the [Ororo.tv](https://ororo.tv) catalogue of movies and TV shows in Jellyfin and in any Jellyfin app (Wholphin, Jellyfin for Android TV, web, mobile), using **your own Ororo.tv subscription**.

Titles appear as normal Jellyfin libraries and stream on demand from Ororo. **Nothing is downloaded.** Continue Watching, Next Up, watched status, favourites, subtitles and intro skipping work as they do for the rest of your library.

> **Unofficial.** This project is not affiliated with, endorsed by or supported by Ororo.tv. It uses the same API as Ororo's own Kodi addon and needs a **paid** Ororo.tv account. Please respect Ororo's terms of service.

> **Status: 0.1 (pre-release).** Tested end to end against Jellyfin 12.4 in CI. See [`CHANGELOG.md`](CHANGELOG.md).

> 📖 **New here? Follow the [step-by-step How-to guide](docs/HOWTO.md)**: installing, configuring Jellyfin, and
> setting up Wholphin on Android TV, with screenshots.

## Requirements
- Jellyfin **12.4** or newer (the plugin targets ABI 12.4.0.0).
- A paid Ororo.tv account. Free plans are limited to 30 minutes a day by Ororo; the plugin tells you when Ororo refuses with "quota/plan".
- Your Jellyfin server must be able to reach `front.ororo.tv` (or its mirror) and Ororo's streaming servers.

## Install (about 2 minutes)
1. Jellyfin → **Dashboard → Plugins → Repositories → +** and add
   `https://prathviraj080.github.io/jellyfin-plugin-ororo/manifest.json`
2. **Catalog → Ororo.tv (unofficial) → Install**, then restart Jellyfin.

Manual install: download the zip from [Releases](https://github.com/prathviraj080/jellyfin-plugin-ororo/releases). **Stop Jellyfin first** (replacing DLLs under a running server can crash it on shutdown), unzip into `<Jellyfin data>/plugins/Ororo.tv_<version>/` (for Docker images that's usually `/config/plugins/` or `/config/data/plugins/`), then start Jellyfin.

## Quick start
1. **Dashboard → Plugins → Ororo.tv** (the settings page).
2. **Account:** enter your Ororo email and password, press **Test login**. You should see *Login OK*.
3. **What to sync:** the defaults are fine: everything, newest first (Ororo's own default order), added in batches of 500 titles per night. Press **Preview counts** to see what that means.
4. **Libraries:** press **Create libraries**. You get *Ororo Movies* and *Ororo Shows*.
5. **Status:** press **Sync now** (or wait for the nightly sync at 03:00). Titles appear as the libraries scan.

That's it. Play anything from the Ororo libraries in any Jellyfin app.

> **Restart your apps once** after *Create libraries* (e.g. Wholphin: force stop and reopen) so the new libraries appear in their menus.
>
> **The first scan takes a while on a small server.** Jellyfin fills in each show's metadata one by one; until a show is done it may only appear in search. Later syncs only add what's new.

### Wholphin tips (Android TV)
- *Ororo Movies* and *Ororo Shows* appear in the side menu after an app restart. Settings → Navigation lets you reorder them or move them under *More*.
- Home rows are set on the device: Settings → Home → add *Recently added in Ororo Movies* / *Ororo Shows*.
- Ororo titles show **Ororo.tv** as the first studio on their detail page.

## How it works
For each selected title the plugin writes a tiny `.strm` file (a link) and an `.nfo` file (title, year, plot, IDs) into its own folder. Jellyfin treats them as normal library items. The link points back at your own Jellyfin server (`/Ororo/Play/movie/123?sig=…`). When you press play, the plugin asks Ororo for a fresh stream link and redirects the player to it. Links are signed, so only links the plugin wrote work.

Metadata comes from the NFO files plus your normal providers (TMDB/IMDb IDs are included, so matching is exact).

## Settings reference
| Setting | Default | What it does |
|---|---|---|
| Sync movies / shows | on / on | Which kinds to sync. Switching one off removes its titles after the grace period. |
| Sort, direction | Newest ↓ | Ororo's default listing order. Also: release year, IMDb rating, popularity, title. |
| Limit | empty (all) | Keep only the first N titles of the sorted, filtered list. A title already synced stays while it's within 110 % of the limit, so the library doesn't churn. |
| Filters | none | Genres (only/never), countries, year range, minimum IMDb rating, HD/SD, length range, show status, added since. |
| Per-title overrides | none | *Always include* / *Never include*, applied after filters and outside the limit. |
| Skip titles I already have | on | Titles already in your other Jellyfin libraries (same IMDb or TMDB id) aren't synced, so nothing shows up twice. *Always include* still wins. |
| Keep Jellyfin favourites | off | Titles any Jellyfin user has favourited stay synced even outside the limit. |
| New titles per sync run | 500 | Spreads the first sync over several nights (updates don't count). 0 = unlimited. |
| Quality | Best | *Best* = Ororo's 1080p MP4 (direct play everywhere). *Adaptive* = HLS. *At most 1080p/720p/480p* = a cap. |
| Delivery | Auto | How a play reaches Ororo. *Stream through Jellyfin* works with every app (Jellyfin relays the video, about 6 Mbit/s per 1080p stream). *Redirect* sends the app straight to Ororo (least server load), but ExoPlayer-based apps (Wholphin, Jellyfin for Android TV, Findroid) refuse a redirect from an http server to Ororo's https servers. *Auto* streams through Jellyfin when the play links are http and redirects when they're https. |
| Play URL base | Auto | The server address written into the links. Auto uses the address you opened the settings page with (or Jellyfin's published server URL). Use *Custom* if your apps reach Jellyfin on a different address. |
| Mark Ororo titles | on | Adds the studio and tag **Ororo.tv**: detail pages read "Ororo.tv, …", you can filter by the tag, and you can hide Ororo from a user with *Dashboard → Users → Parental control → Block items with tags: Ororo.tv*. |
| Poster badge | empty (off) | A small label (e.g. `ORORO`) drawn on the posters of Ororo titles, so you can spot them in every app's rows, grids and search. Empty = no badge; clearing it restores the original posters. |
| Ororo artwork in NFO | on | Use Ororo's poster and backdrop (TMDB images still apply if enabled). |
| Library folder | `<Jellyfin data>/ororo` | Where the `.strm`/`.nfo` files go. Must be empty or already managed by the plugin. |
| Block removals if the catalogue shrinks by more than | 10 % | Safety guard: if Ororo suddenly lists far fewer titles, nothing is removed until you confirm on the settings page. |
| Keep unselected titles for | 7 days | Grace period before a title that fell out of your selection is removed. |

The sync schedule is a normal Jellyfin scheduled task (**Dashboard → Scheduled Tasks → Ororo.tv → Sync Ororo.tv catalogue**), daily at 03:00 by default.

### Recommended setup for a small NAS
For a low-power box (e.g. a 2-core Celeron with a few GB of RAM), use the **Small NAS** preset: movies newest 1,000, shows newest 200, 250 new titles per night (the first sync takes about 5 nights). In both Ororo libraries keep real-time monitoring off (the plugin does this) and enable the NFO reader and TMDB. Raise the limits once you've seen CPU, RAM and scan times are comfortable.

## Privacy & transparency
- **No telemetry. No analytics. No crash reporting. No third-party services.**
- The plugin only contacts **Ororo.tv's own servers**: the API (`front.ororo.tv`, `front.ororo-mirror.tv`) and Ororo's streaming and image servers. It does this to list titles, get stream links when you press play, and fetch subtitles you ask for. Your Jellyfin server's usual metadata providers (e.g. TMDB) keep working as you've configured them. The User-Agent identifies the plugin and links to this repository.
- It's polite: at most 2 requests to Ororo at a time, with backoff when Ororo is busy.
- **What is stored, and where:**
  - your Ororo email and password, in Jellyfin's plugin settings on your own server (never shown again on the settings page, never logged);
  - a sync-state file (`SyncState.json`) in the plugin's data folder;
  - small `.strm`/`.nfo` placeholder files in the library folder.

  Nothing is sent anywhere else.
- Passwords, Ororo stream tokens and signed links are never written to logs.
- The plugin only ever deletes `.strm`/`.nfo` files it created, inside a folder marked `.ororo-managed`.
- The source is open under GPL-3.0, so you can check all of this yourself.

## FAQ
**Does it work with a free Ororo plan?** Ororo limits free plans to 30 minutes a day and the API answers *402* after that. The plugin reports it but doesn't get around it. Use a paid plan.

**What quality do I get?** Ororo's best: 1080p H.264 with stereo AAC (no 4K, HDR or 5.1 on Ororo). It direct-plays on every common device; no transcoding on your server.

**Can I get more than 1080p?** Upscale on the device. On an **NVIDIA Shield**: Settings → Device Preferences → Display & Sound → **AI-enhanced upscaling**. It upscales 720p/1080p to 4K for content up to 30 fps, which covers Ororo's 23.976 fps films.

**Skip intro?** Install the [Intro Skipper](https://github.com/intro-skipper/intro-skipper) plugin (repository `https://intro-skipper.org/manifest.json`) and enable it for the *Ororo Shows* library.

**Subtitles?** When you open an Ororo title's page (or play it, or play the episode before it), the plugin fetches Ororo's subtitle in your preferred language (your user's *Settings → Subtitles → preferred language*; not when the subtitle mode is *None*), so it's there and selected on the very first play. Nothing is downloaded during library scans, and other subtitle providers (and their quotas) aren't used for Ororo titles. All of Ororo's languages (about 10 for movies, 7 for episodes) are also in the normal subtitle search, as *Ororo.tv*.

**Will the Ororo titles crowd my home screen?** They're normal libraries. To keep them off the home screen, open your user's **Settings → Home** and untick *Show on home screen* for the Ororo libraries, or hide their *Latest* rows.

**Troubleshooting**
- *Ororo login failed*: check email/password and press Test login.
- *Nothing plays, or plays only on some devices*: look at **Play URL base** on the settings page. Every app must be able to reach that address. If your apps reach Jellyfin on a different address (reverse proxy, VPN), set it to **Custom**. Changing it rewrites all links on the next sync.
- *Removals blocked by the safety guard*: Ororo's catalogue shrank sharply. If that's real, press **Accept the smaller catalogue** on the settings page.
- Logs: Dashboard → Logs, lines from `Jellyfin.Plugin.Ororo`. One summary per sync: `Ororo sync: +added ~updated -removed (errors) in Ns`.

**Uninstall:** delete the two Ororo libraries, uninstall the plugin, and delete the library folder (`<Jellyfin data>/ororo`) and the plugin's data folder (`<Jellyfin data>/plugins/Jellyfin.Plugin.Ororo/`, which holds `SyncState.json`).

## Development
See [`CONTRIBUTING.md`](CONTRIBUTING.md) and [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md). Build with `dotnet build -c Release`, test with `dotnet test`, run the end-to-end test with `tests/e2e/run-e2e.sh` (needs Docker).

## License
[GPL-3.0](LICENSE)
