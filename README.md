<div align="center">

# Ororo.tv for Jellyfin

**Unofficial plugin.** Watch Ororo.tv movies and TV shows in Jellyfin, on every Jellyfin app, with your own Ororo subscription.

[![CI](https://github.com/prathviraj080/jellyfin-plugin-ororo/actions/workflows/ci.yml/badge.svg)](https://github.com/prathviraj080/jellyfin-plugin-ororo/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/prathviraj080/jellyfin-plugin-ororo?include_prereleases)](https://github.com/prathviraj080/jellyfin-plugin-ororo/releases)
![Jellyfin 12.4+](https://img.shields.io/badge/Jellyfin-12.4%2B-00a4dc)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)

[Install](#install) · [Quick start](#quick-start) · [User guide](docs/user-guide.md) · [Settings](docs/configuration.md) · [Troubleshooting](docs/troubleshooting.md)

<img src="docs/images/wholphin-home-rows.png" alt="Wholphin home screen with an Ororo Movies row; each poster carries a small ORORO badge" width="760">

</div>

## What you get

- **Ororo Movies** and **Ororo Shows** appear as normal Jellyfin libraries.
- **Nothing is downloaded.** Video streams from Ororo when you press play.
- **1080p direct play** on every common device, so your server doesn't transcode.
- Continue Watching, Next Up, watched status, favourites and search work as they do for the rest of your library.
- **Ororo's subtitles** (about 10 languages) in your preferred language, ready on the first play.
- **Choose what to sync:** everything, the newest N titles, or filter by genre, country, year, rating and more.
- **No telemetry.** The plugin only talks to Ororo's own servers. [Details](docs/how-it-works.md#privacy).

> [!IMPORTANT]
> This project is **not affiliated with Ororo.tv**. It uses the same API as Ororo's own Kodi addon and needs a **paid** Ororo.tv account. Free plans stop after 30 minutes a day. Please respect Ororo's terms of service.

## Requirements

| | |
|---|---|
| Jellyfin | **12.4 or newer**, with an admin account |
| Ororo.tv | A **paid** account (email and password) |
| Network | Your server can reach `front.ororo.tv` and Ororo's streaming servers |

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories**, press **+** and add:
   ```
   https://prathviraj080.github.io/jellyfin-plugin-ororo/manifest.json
   ```
2. Open **Catalog**, find **Ororo.tv (unofficial)** and press **Install**.
3. **Restart Jellyfin.**

To install from a zip instead, see [Manual install](docs/user-guide.md#option-2-manual-install-zip).

## Quick start

Open **Dashboard → Plugins → Ororo.tv**, then:

1. **Account:** enter your Ororo email and password and press **Test login**. You should see *Login OK*.
2. **What to sync:** keep the defaults, or pick a preset. On a small NAS, choose **Small NAS**.
3. **Libraries:** press **Create libraries**.
4. **Status:** press **Sync now**.

Titles appear as Jellyfin scans them. **Restart your Jellyfin apps once** so the new libraries show up in their menus.

The [user guide](docs/user-guide.md) walks through each step with screenshots, plus setup for Wholphin on Android TV.

## How it works

```mermaid
flowchart LR
    O[(Ororo.tv API)] -- "1 · nightly sync:<br/>catalogue" --> P[Ororo plugin<br/>in Jellyfin]
    P -- "2 · writes tiny<br/>.strm + .nfo files" --> L[Ororo Movies<br/>Ororo Shows]
    A[Any Jellyfin app] -- "3 · press play" --> P
    P -- "4 · fresh stream link" --> C[(Ororo CDN)]
    C -- "5 · 1080p video" --> A
```

Each title becomes a small `.strm` link file and an `.nfo` details file, so Jellyfin treats it like any other video. When you press play, the plugin fetches a fresh stream link from Ororo, and the video then plays from Ororo's servers. The play links are signed, so only links that the plugin wrote will work.

[Read the full explanation, with diagrams →](docs/how-it-works.md)

## Documentation

| I want to… | Read |
|---|---|
| Set it up step by step, including Wholphin on Android TV | [User guide](docs/user-guide.md) |
| Understand every setting | [Configuration reference](docs/configuration.md) |
| Fix a problem, or check the FAQ | [Troubleshooting & FAQ](docs/troubleshooting.md) |
| Know what it does with my data and network | [How it works](docs/how-it-works.md) · [Security](SECURITY.md) |
| Hack on the code | [Architecture](docs/ARCHITECTURE.md) · [Contributing](CONTRIBUTING.md) |
| See what changed | [Changelog](CHANGELOG.md) |

## FAQ in 30 seconds

- **Free Ororo plan?** It works until Ororo's 30-minute daily limit. After that Ororo refuses, and the plugin tells you so.
- **Quality?** The best Ororo offers: 1080p H.264 with stereo AAC. Ororo has no 4K, HDR or 5.1.
- **Skip intro?** Install [Intro Skipper](https://github.com/intro-skipper/intro-skipper) and enable it for *Ororo Shows*.
- **Hide Ororo from a user?** Go to **Dashboard → Users → Parental control → Block items with tags** and add `Ororo.tv`.
- **Uninstall?** See [Uninstall](docs/user-guide.md#uninstall). It leaves nothing behind.

More in the [FAQ](docs/troubleshooting.md#faq).

## Status

**0.1.x, pre-release.** CI runs an end-to-end test against Jellyfin 12.4 for every change. The plugin has also been tested on a real NAS with Wholphin on an NVIDIA Shield. See the [changelog](CHANGELOG.md).

## License

[GPL-3.0](LICENSE), the same licence as Jellyfin and Ororo's Kodi addon. The name "Ororo.tv" appears here only to say which service the plugin works with. The Ororo.tv service and its content belong to their owners.
