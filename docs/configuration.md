# Configuration reference

This page lists every setting on **Dashboard → Plugins → Ororo.tv**, in the order it appears. The defaults give a good result, so change a setting only when you have a reason.

Press **Save** after any change. Most settings take effect on the next sync. Badge changes take effect as soon as you save.

- [Account](#account)
- [What to sync](#what-to-sync)
- [Playback](#playback)
- [Libraries and safety](#libraries-and-safety)
- [Schedule](#schedule)
- [Recommended setups](#recommended-setups)
- [Files and data the plugin keeps](#files-and-data-the-plugin-keeps)

---

## Account

| Setting | Default | Notes |
|---|---|---|
| Ororo email | — | Your Ororo.tv login. |
| Ororo password | — | It's saved on your server and never shown again (the box shows `***`). Leave `***` in place to keep the saved password. |
| **Test login** | — | Checks the login against Ororo. *401* means the login is wrong. *402* means a free plan, or the daily quota is used up. |

## What to sync

### How titles are selected

Each sync builds the list of titles to keep in this order:

```mermaid
flowchart LR
    A[Ororo catalogue<br/>~8k movies, ~4k shows] --> B[Filters +<br/>skip titles I have] --> C[Sort] --> D["Limit<br/>+10 % for titles you have"] --> E[Add: always include,<br/>synced favourites] --> F[Remove:<br/>never include] --> H[Desired set]
    H --> I{"New titles this run<br/>≤ per-run cap?"}
    I -->|yes| W[Written now]
    I -->|no| N[Queued for<br/>the next run]
```

### Presets

**Start from a preset** fills in the settings below. Applying a preset changes only the selection settings, so your account, playback and library settings stay as they are.

| Preset | Movies | Shows | New titles per run |
|---|---|---|---|
| **Everything, newest first** (default) | all | all | 500 |
| **Small NAS** | newest 1,000 | newest 200 | 250 |
| **Sampler** | newest 100 | newest 25 | 500 |

### Selection settings

Movies and shows each have their own copy of these settings.

| Setting | Default | What it does |
|---|---|---|
| Sync movies / Sync TV shows | on / on | Which kinds to sync. If you turn one off, its titles are removed after the grace period. Shows always include all their episodes. |
| Sort by | Newest | *Newest* (Ororo's own order), *Release year*, *IMDb rating*, *Popularity* or *Title*. For shows, *Newest* means "newest episode". |
| Direction | Descending ↓ | |
| Limit | empty (all) | Keep only the first N titles of the sorted, filtered list. A title you already have stays while it's within **110 %** of the limit, so the library doesn't churn when Ororo reorders things. |
| Filters | none | Include or exclude genres; countries; year range; minimum IMDb rating; HD/SD; length range; show status (running or ended); added since. |

### Shared selection settings

| Setting | Default | What it does |
|---|---|---|
| New titles per sync run | 500 | Spreads a big first sync over several nights. Updates to titles you already have don't count. `0` means unlimited. The first unlimited *Sync now* asks you to confirm. |
| Keep titles a Jellyfin user has favourited | off | A synced title that any Jellyfin user has favourited stays, even when it falls outside the limit. |
| Skip titles I already have | **on** | Titles that are already in your other Jellyfin libraries (same IMDb or TMDB ID) aren't synced, so nothing appears twice. |
| Search Ororo titles (overrides) | none | Search for a title, then choose **Always include** or **Never include**. *Always include* ignores the filters, the limit and *Skip titles I already have*. *Never include* wins over everything, and the title is removed straight away. |
| **Preview counts** | — | Shows how many titles your settings select and how many runs the first sync will take. It doesn't change anything. |

## Playback

| Setting | Default | What it does |
|---|---|---|
| Quality | **Best (1080p)** | *Best* is Ororo's 1080p MP4, which every common app plays directly. *Adaptive (HLS)* adjusts to your bandwidth. *At most 1080p / 720p / 480p* caps the resolution. |
| Delivery | **Auto** | How a play reaches Ororo. See [Delivery modes](#delivery-modes) below. |
| Play URL base | **Auto** | The server address that goes into the play links. *Auto* uses the address you opened the settings page with, or Jellyfin's published server URL. The page shows *Play links use: …*. |
| Custom base URL | — | Used when *Play URL base* is *Custom*, for example `http://192.168.1.10:8096`. Every app must be able to reach it. Changing it rewrites all links on the next sync. |
| Use Ororo's posters and backdrops in NFO files | on | Uses Ororo's artwork. TMDB images still apply if they're enabled for the library. |
| Mark Ororo titles | **on** | Adds the studio and tag **Ororo.tv**. Detail pages then read "Ororo.tv, …", and you can filter by the tag or hide Ororo from a user (see the [FAQ](troubleshooting.md#faq)). |
| Poster badge | empty (off) | See [Poster badge](#poster-badge). |

### Delivery modes

```mermaid
flowchart TD
    P[App presses play] --> Q{Delivery}
    Q -->|Auto + http server| X[Through Jellyfin]
    Q -->|Auto + https server| R[Redirect]
    Q -->|Through Jellyfin| X
    Q -->|Redirect| R
    X --> X1["Jellyfin relays the video<br/>✔ works with every app<br/>✖ ~6 Mbit/s of server bandwidth per 1080p stream"]
    R --> R1["App goes straight to Ororo<br/>✔ lowest server load<br/>✖ ExoPlayer apps refuse http→https redirects"]
```

**Why Auto?** Apps built on ExoPlayer (Wholphin, Jellyfin for Android TV, Findroid) refuse to follow a redirect from an `http://` server to Ororo's `https://` servers. When that happens, Jellyfin falls back to transcoding. *Auto* avoids this: it relays the video through Jellyfin when your play links are `http`, and redirects when they're `https`.

### Poster badge

Type a short label, such as `ORORO`, and press **Save**. A small label is then drawn in the top-left corner of every Ororo poster and episode image. It shows in every app: home rows, grids, search, Continue Watching and Next Up.

- Jellyfin keeps the original images. Clear the box and save to get them back.
- The first pass renders each image once. On a small NAS (about 2,000 images) this takes 15–20 minutes in the background and uses about 270 MB of disk. *Status* shows the disk use.
- Apps cache images, so you may need to restart them before the badges show.
- The badge is a neutral text label. It doesn't use Ororo's logo.

## Libraries and safety

| Setting | Default | What it does |
|---|---|---|
| Library folder | empty = `<Jellyfin data>/ororo` | Where the `.strm`/`.nfo` files go. The folder must be empty or already managed by the plugin (marked with `.ororo-managed`). |
| **Create libraries** | — | Creates **Ororo Movies** and **Ororo Shows**, with real-time monitoring off, the NFO reader on and Ororo first among subtitle providers. Running it again repairs these settings. |
| Block removals if the catalogue shrinks by more than (%) | 10 | **Safety guard.** If Ororo suddenly lists far fewer titles, nothing is removed until you press **Accept the smaller catalogue** under *Status*. |
| Keep unselected titles for (days) | 7 | **Grace period.** A title that drops out of your selection stays this long before it's removed. |

The safety guard also blocks every removal in a run when the catalogue failed to load, when the run was cancelled, or when the run would remove more than `max(50, 10 %)` of your titles.

## Schedule

The sync is a normal Jellyfin scheduled task: **Dashboard → Scheduled Tasks → Ororo.tv → Sync Ororo.tv catalogue**. It runs daily at **03:00** by default. You can change the time or add triggers there.

**Sync now** on the settings page runs the same task immediately.

## Recommended setups

| Server | Suggested setup |
|---|---|
| Low-power NAS (2-core Celeron, a few GB of RAM) | The **Small NAS** preset. The first sync takes about 5 nights. Enable the NFO reader and TMDB in both Ororo libraries. Raise the limits once CPU, RAM and scan times look comfortable. |
| Desktop-class server | The defaults (everything, 500 new titles a night). |
| Just trying it | **Sampler**. |
| Server reached over a reverse proxy or VPN | **Play URL base: Custom**, set to the address your apps actually use. |

**Keeping the home screen tidy:** Ororo libraries are normal libraries. To keep them off a user's home screen, open that user's **Settings → Home** and untick them, or hide their *Latest* rows.

## Files and data the plugin keeps

| What | Where |
|---|---|
| Settings, including the Ororo login and the play-link signing secret | Jellyfin's plugin configuration (an XML file under `<Jellyfin data>/plugins/configurations/`) |
| Sync state (`SyncState.json`) and poster badges (`badges/`) | `<Jellyfin data>/plugins/Jellyfin.Plugin.Ororo/` |
| `.strm` / `.nfo` files, plus the `.ororo-managed` marker | The library folder (`<Jellyfin data>/ororo/` by default) |

The settings and the state both carry a schema version. When either one is upgraded, the plugin keeps a `.bak` copy first.
