# User guide

This guide takes you from nothing to watching Ororo.tv in Jellyfin, on the web and on Android TV with Wholphin. You don't need to be a developer. Each step says where to click and what you should see.

**Time:** about 10 minutes, plus the first library scan, which runs on its own.

1. [Before you start](#1-before-you-start)
2. [Install the plugin](#2-install-the-plugin)
3. [Set it up](#3-set-it-up)
4. [The first sync](#4-the-first-sync)
5. [Wholphin on Android TV / NVIDIA Shield](#5-wholphin-on-android-tv--nvidia-shield)
6. [Other Jellyfin apps](#6-other-jellyfin-apps)
7. [Updating](#updating) · [Uninstall](#uninstall)

```mermaid
flowchart LR
    A[Install plugin] --> B[Restart Jellyfin] --> C[Enter Ororo login] --> D[Create libraries] --> E[Sync now] --> F[Restart apps] --> G[Watch]
```

---

## 1. Before you start

You need:

- **A paid Ororo.tv account.** Free plans stop after 30 minutes a day. The plugin reports this; it doesn't get around it.
- **Jellyfin 12.4 or newer**, and an admin login for it.

Good to know:

- **Nothing is downloaded.** Each title is two small text files: a `.strm` link and an `.nfo` with its details.
- **Private.** There's no telemetry. Your Ororo login stays in Jellyfin's settings on your own server and never appears in logs.

## 2. Install the plugin

### Option 1: from the plugin repository (recommended)

1. Sign in to Jellyfin in a browser as an admin.
2. Go to **Dashboard → Plugins → Repositories** and press **+**.
3. Name: `Ororo.tv (unofficial)`. URL: `https://prathviraj080.github.io/jellyfin-plugin-ororo/manifest.json`. Save.
4. Open the **Catalog** tab, find **Ororo.tv (unofficial)** and press **Install**.
5. **Restart Jellyfin** (Dashboard → *Restart*, or restart the container).
6. Back in **Dashboard → Plugins**, *Ororo.tv (unofficial)* should show as **Active**.

Jellyfin will now offer updates automatically.

### Option 2: manual install (zip)

1. Download `ororo-tv-unofficial_<version>.zip` from the [Releases page](https://github.com/prathviraj080/jellyfin-plugin-ororo/releases).
2. **Stop Jellyfin first.** Replacing the plugin's files while Jellyfin runs can crash it when it shuts down.
3. Unzip the file into a new folder named `Ororo.tv_<version>` inside Jellyfin's plugins folder:

   | Install type | Plugins folder |
   |---|---|
   | Official Docker image | `/config/plugins/` |
   | linuxserver.io image | `/config/data/plugins/` |
   | Linux package | `/var/lib/jellyfin/plugins/` |
   | Windows | `%ProgramData%\Jellyfin\Server\plugins\` |

4. Delete any older `Ororo.tv_…` folder.
5. Start Jellyfin.

> [!NOTE]
> The plugin keeps its sync state in a separate folder, `plugins/Jellyfin.Plugin.Ororo/`. Leave that folder in place when you update.

## 3. Set it up

Open **Dashboard → Plugins → Ororo.tv**. The page has six numbered sections. **Press Save at the bottom after you change anything.**

### 3.1 Account

![Account section](images/settings-account.png)

1. Enter your **Ororo email** and **password**.
2. Press **Test login**. You should see *Login OK.*
   - *HTTP 401* means the email or password is wrong.
   - *HTTP 402* means the account is on a free plan, or today's free quota is used up.
3. Press **Save**. The password box then shows `***`. Leave it like that to keep the saved password.

### 3.2 What to sync

![What to sync section](images/settings-what-to-sync.png)

The easiest way is to pick a **preset**:

| Preset | What you get | Good for |
|---|---|---|
| **Sampler** | The newest 100 movies and 25 shows | Trying it out |
| **Small NAS** | The newest 1,000 movies and 200 shows, adding 250 new titles a night | Low-power servers, such as a 2-core NAS |
| **Everything** (default) | Ororo's whole catalogue, newest first, adding 500 new titles a night | Big servers |

Press **Preview counts** to see how many titles your choice selects and how many nights the first sync will take.

You can also adjust sorting, limits, filters and per-title overrides yourself. Each one is explained in the [configuration reference](configuration.md#what-to-sync).

### 3.3 Playback

![Playback section](images/settings-playback.png)

For almost everyone, the defaults are right:

- **Quality: Best**: Ororo's 1080p, played directly, so the server doesn't convert anything.
- **Delivery: Auto**: works with every app, including Wholphin.
- **Play URL base: Auto**: the line *Play links use: …* shows the address the plugin picked. **Every app must be able to reach that address.** If your apps reach Jellyfin through another address (a reverse proxy or VPN), choose **Custom** and enter that address.

Optional: type `ORORO` into **Poster badge** and press Save. A small label then appears on every Ororo poster, in every app. [More about the badge](configuration.md#poster-badge).

### 3.4 Libraries

1. Leave **Library folder** empty. The plugin then uses its own folder inside Jellyfin's data folder.
2. Press **Create libraries**. This creates **Ororo Movies** and **Ororo Shows**.

**User access.** If a Jellyfin user doesn't have *Enable access to all libraries*, tick *Ororo Movies* and *Ororo Shows* for them under **Dashboard → Users → (user) → Library access**.

**Subtitles.** Ororo's subtitles switch on by themselves when the user has a preferred subtitle language. To set one, open the user menu → **Settings → Subtitles**, then set *Subtitle mode* (for example *Always* or *Default*) and *Preferred subtitle language* (for example English).

### 3.5 Status

![Status section](images/settings-status.png)

Press **Sync now**. After this, a sync runs every night at 03:00. To change the time, go to **Dashboard → Scheduled Tasks → Ororo.tv**.

The table lists recent runs: **+** added, **~** updated, **−** removed, errors, files written, seconds and result.

### 3.6 About

This section shows the version, the "unofficial" note and the privacy statement.

## 4. The first sync

```mermaid
flowchart LR
    S[Sync now] -->|seconds to a minute| W[Files written<br/>shown in Status]
    W -->|"~15–20 min per 100 movies + 25 shows on a small NAS"| J[Jellyfin scans<br/>and fetches posters]
    J --> M[Movies appear]
    J --> SH[Shows appear one by one]
    SH -.->|with a limit per run| N[The rest arrives<br/>over the next nights]
```

- The plugin writes the files quickly. Most of the waiting is Jellyfin reading them in and fetching artwork.
- **Shows appear one at a time** as Jellyfin finishes each one. Until a show is finished, you may only find it through search.
- *Status* shows *Jellyfin is scanning the Ororo libraries* while Jellyfin is still working, and how many titles are waiting for the next night.
- Later syncs only add what's new, so they're quick.

To follow progress, look at **Dashboard → Scheduled Tasks** and **Dashboard → Logs**. The plugin's log lines start with `Jellyfin.Plugin.Ororo`. Each sync ends with one summary line, for example `Ororo sync: +5 ~0 -0 (0 errors) in 7s`.

## 5. Wholphin on Android TV / NVIDIA Shield

### Make the libraries show up

Wholphin reads the list of libraries when it starts, so **restart it once** after *Create libraries*: go to Android **Settings → Apps → Wholphin → Force stop**, then open Wholphin again. **Ororo Movies** and **Ororo Shows** now appear in the side menu.

To reorder or hide entries, open Wholphin **Settings → Customize Navigation Drawer Items**.

<img src="images/wholphin-side-menu.png" alt="Wholphin side menu with Ororo Movies and Ororo Shows" width="220"> <img src="images/wholphin-nav-drawer-items.png" alt="Customize Navigation Drawer Items screen" width="520">

### Add home rows

Wholphin stores home rows on the device:

1. Open Wholphin **Settings → Customize home page → Add row**.
2. Choose **Ororo Movies**, then **Recently added** (or *Recently released*, *Genres* or *Suggestions*).
3. Do the same for **Ororo Shows**.
4. Use **▲** to move the rows where you want them. Press **Back**, then choose **Save only to this device** or **Save to server user profile**.

<img src="images/wholphin-add-row.png" alt="Add row: choose Ororo Movies" width="300"> <img src="images/wholphin-save-dialog.png" alt="Save dialog" width="420">

### Recognising Ororo titles

On a show's page, the studio line starts with **Ororo.tv**:

![Show page with Ororo.tv as the first studio](images/wholphin-show-studio.png)

Wholphin doesn't show studios on movie pages. To get a label you can see everywhere (movies, home rows, search, Continue Watching and Next Up), turn on the **Poster badge**:

<img src="images/wholphin-continue-watching.png" alt="Continue Watching card with the ORORO badge" width="420">

### Playing

- Titles start in about **5 seconds** and play **directly** at 1080p. Seeking works.
- **Subtitles:** open a title's page, and within a few seconds its subtitle in your preferred language is ready. It's selected automatically on the first play.

  ![Movie page with the English subtitle ready](images/wholphin-movie-subtitle-ready.png)

  The audio line may say *None* until the first play. That's normal for streamed titles.
- **Continue Watching** and **Next Up** work as usual. The next episode plays automatically, with its subtitle.

  ![Next Up row](images/wholphin-next-up.png)
- If you pause for more than about 5 minutes, Wholphin closes the player by itself. Press play again to resume.

> [!TIP]
> **Want more than 1080p?** On an NVIDIA Shield, turn on **Settings → Device Preferences → Display & Sound → AI-enhanced upscaling**. It upscales Ororo's 1080p to 4K.

## 6. Other Jellyfin apps

Jellyfin's web app and the official Android, Android TV and iOS apps show *Ororo Movies* and *Ororo Shows* like any other library. If the libraries don't appear, restart the app once. With **Delivery: Auto**, playback works whether your server uses `http://` or `https://`.

In the web app you can also filter by the tag *Ororo.tv*.

---

## Updating

If you installed from the repository, Jellyfin shows the update under **Dashboard → Plugins**. Install it, then restart Jellyfin. Your settings and sync state are kept. If the update changes the file format, the next sync migrates or rewrites the files by itself.

## Uninstall

1. **Dashboard → Libraries:** delete *Ororo Movies* and *Ororo Shows*.
2. **Dashboard → Plugins:** uninstall *Ororo.tv (unofficial)*, then restart Jellyfin.
3. Delete these leftover folders in Jellyfin's data folder:
   - `plugins/Jellyfin.Plugin.Ororo/`: the sync state and poster badges;
   - `ororo/`: the `.strm`/`.nfo` files. It contains a `.ororo-managed` marker file.
4. Restart Jellyfin.

Something not working? See [Troubleshooting](troubleshooting.md).
