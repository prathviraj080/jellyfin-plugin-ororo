# How it works

This page explains what the plugin does behind the scenes, for users who want to know what runs on their server. Developers should also read [Architecture](ARCHITECTURE.md).

- [The big picture](#the-big-picture)
- [Sync: building the libraries](#sync-building-the-libraries)
- [Playback: pressing play](#playback-pressing-play)
- [Subtitles](#subtitles)
- [Safety](#safety)
- [Privacy](#privacy)

## The big picture

The plugin has two separate jobs:

1. **Sync** (nightly): it makes Ororo's catalogue look like a folder of videos.
2. **Play** (whenever someone presses play): it turns a link in that folder into a live Ororo stream.

```mermaid
flowchart TB
    subgraph Ororo["Ororo.tv"]
        API[(API<br/>front.ororo.tv)]
        CDN[(Streaming CDN)]
    end
    subgraph Server["Your Jellyfin server"]
        SYNC[Sync task<br/>daily 03:00]
        FILES[/"Library folder<br/>.strm + .nfo files"/]
        LIB[Ororo Movies<br/>Ororo Shows]
        PLAY["Play endpoint<br/>/Ororo/Play/…"]
    end
    APP[Jellyfin apps<br/>web · Wholphin · Android TV · iOS]

    API -- catalogue --> SYNC
    SYNC -- writes --> FILES
    FILES -- library scan --> LIB
    LIB -- browse --> APP
    APP -- play signed link --> PLAY
    PLAY -- fresh stream link --> API
    CDN -- video --> APP
```

Why files? A `.strm` file is a one-line text file that holds a URL. Jellyfin treats it as a video, and every Jellyfin app already supports these. Because Ororo titles are ordinary library items, all the usual features work: Continue Watching, Next Up, favourites, watched status, parental controls and Intro Skipper.

## Sync: building the libraries

```mermaid
sequenceDiagram
    autonumber
    participant T as Sync task
    participant O as Ororo API
    participant F as Library folder
    participant J as Jellyfin scanner
    T->>O: GET /movies, GET /shows (whole catalogue)
    T->>T: Filter, sort, limit, overrides
    loop each new or changed title (newest first, capped per run)
        opt a show
            T->>O: GET /shows/{id} (episode list)
        end
        T->>F: write .strm + .nfo (only if the content changed)
    end
    T->>F: remove titles past their grace period (if the safety guard allows)
    T-->>J: scan only the Ororo folders (in the background)
```

The folder layout looks like this:

```text
<Jellyfin data>/ororo/
├── .ororo-managed                          ← marks the folder as the plugin's own
├── Movies/
│   └── Some Film (2023) [imdbid-tt1234567]/
│       ├── Some Film (2023).strm           ← one line: the signed play link
│       └── Some Film (2023).nfo            ← title, year, plot, IDs, artwork
└── Shows/
    └── Some Show (2019) [tmdbid-80443]/
        ├── tvshow.nfo
        └── Season 01/
            ├── Some Show S01E01.strm
            └── Some Show S01E01.nfo
```

- **Exact matching.** The IMDb and TMDB IDs in folder names and NFOs let Jellyfin's metadata providers match each title precisely.
- **Cheap reruns.** A file is only rewritten when its bytes change. A sync with nothing new writes 0 files, and Jellyfin re-reads nothing.
- **Resumable.** Progress is saved every 50 titles. An interrupted run picks up where it stopped.
- **Polite to Ororo.** At most 2 requests are in flight at a time, with at least 250 ms between them. The plugin backs off when Ororo is busy and honours `Retry-After`.

## Playback: pressing play

Every `.strm` file contains a link back to **your own server**:

```text
http://your-server:8096/Ororo/Play/movie/7578?v=1&sig=Xy3…
```

The `sig` is an HMAC-SHA256 signature made with a secret that is unique to your server. Requests without a valid signature get `403 Forbidden`.

```mermaid
sequenceDiagram
    autonumber
    participant A as App (e.g. Wholphin)
    participant P as Play endpoint
    participant O as Ororo API
    participant C as Ororo CDN
    A->>P: GET /Ororo/Play/movie/7578?sig=…
    P->>P: check the signature (403 if wrong)
    P->>O: get the stream link (cached for 6 h)
    O-->>P: signed 1080p MP4 URL
    alt Redirect delivery
        P-->>A: 302 to the Ororo URL
        A->>C: fetch the video directly
    else Through Jellyfin
        P->>C: fetch (Range requests passed through)
        C-->>P: video bytes
        P-->>A: video bytes (streamed, not buffered)
    end
```

- **Fresh links.** Ororo's stream links expire, so the plugin asks for a fresh one when you press play. The `.strm` file never contains an Ororo token.
- **Seeking works**, because HTTP range requests are passed through.
- **Direct play.** Ororo serves H.264/AAC MP4, which every common app plays as-is. Your server doesn't transcode.
- To choose between *Redirect* and *Through Jellyfin*, see [Delivery modes](configuration.md#delivery-modes).

## Subtitles

Ororo provides WebVTT subtitles in about 10 languages for movies and about 7 for episodes.

- **Ready on the first play.** When you open a title's page, the plugin fetches the subtitle in your preferred language. It does the same for the next episode while one is playing. Each subtitle is fetched once.
- **Not during scans.** Library scans never download subtitles, so they don't hammer Ororo or use up other subtitle providers' quotas.
- **All languages are searchable.** Every Ororo language appears in Jellyfin's normal subtitle search, under *Ororo.tv*.

## Safety

The plugin is careful about deleting things:

```mermaid
flowchart LR
    R[Title should be removed] --> G1{"Past the<br/>7-day grace?"}
    G1 -->|no| K[Keep]
    G1 -->|yes| G2{"Safety guard OK?<br/>catalogue shrank ≤ 10 %,<br/>no errors, not cancelled,<br/>not a mass removal"}
    G2 -->|no| B[Block all removals,<br/>warn on the settings page]
    G2 -->|yes| G3{"Inside the .ororo-managed<br/>folder, and a .strm / .nfo / .tmp file?"}
    G3 -->|no| K
    G3 -->|yes| D[Delete]
```

- The plugin never touches your other libraries or files, and it doesn't follow symlinks.
- Writes are atomic: each file is written to a `.tmp` file, then moved into place.

## Privacy

- **No telemetry. No analytics. No crash reporting. No third-party services.**
- **Hosts contacted:** only Ororo's own servers, which are the API (`front.ororo.tv`, `front.ororo-mirror.tv`) and Ororo's streaming and image servers. The plugin contacts them to list titles, get stream links when you press play, and fetch subtitles. Your Jellyfin server's usual metadata providers (such as TMDB) keep working as you've configured them.
- **User-Agent:** `Jellyfin-Plugin-Ororo/<version>`, plus a link to this repository.
- **Stored on your server only:** your Ororo login (in Jellyfin's plugin settings), `SyncState.json`, the poster badges, and the `.strm`/`.nfo` files. Nothing is sent anywhere else.
- **Never logged:** passwords, Ororo stream tokens or signed links. Every URL is redacted before it's logged.
- The source is open under GPL-3.0, so you can check all of this yourself.

To learn how the play endpoint is protected, and what to remove from logs before you share them, see [SECURITY.md](../SECURITY.md).
