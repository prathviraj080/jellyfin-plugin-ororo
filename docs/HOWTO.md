# How-to: Ororo.tv in Jellyfin and Wholphin, step by step

This guide takes you from nothing to watching Ororo.tv in Jellyfin, on the web and on an Android TV with Wholphin. It's
written for people who aren't developers. Each step says where to click and what you should see.

**Contents**
- [A. Before you start](#a-before-you-start)
- [B. Install the plugin](#b-install-the-plugin)
- [C. Set it up in Jellyfin](#c-set-it-up-in-jellyfin)
- [D. The first sync: what to expect](#d-the-first-sync-what-to-expect)
- [E. Wholphin on Android TV / NVIDIA Shield](#e-wholphin-on-android-tv--nvidia-shield)
- [F. Other Jellyfin apps](#f-other-jellyfin-apps)
- [G. Troubleshooting](#g-troubleshooting)
- [H. Uninstall](#h-uninstall)

---

## A. Before you start

You need:
- **A paid Ororo.tv account.** Free plans are limited to 30 minutes a day by Ororo. The plugin reports it, but doesn't get around it.
- **Jellyfin 12.4 or newer**, and an admin login for it.

Good to know:
- **Unofficial.** This plugin isn't made or supported by Ororo.tv. It uses the same service as Ororo's own Kodi addon,
  with your own login.
- **Nothing is downloaded.** For each title the plugin writes two tiny text files (a `.strm` link and an `.nfo` with
  the title's details). Video streams from Ororo when you press play.
- **Private.** No telemetry, no analytics, no third-party services. Your Ororo login stays in Jellyfin's settings on
  your own server and is never written to logs.

## B. Install the plugin

### Option 1: from the plugin repository (recommended)
1. Open Jellyfin in a browser and sign in as an admin.
2. Go to **Dashboard → Plugins → Repositories** (in Jellyfin 12: *Plugins*, then the *Repositories* tab) and press **+**.
3. Name: `Ororo.tv (unofficial)`. URL:
   `https://prathviraj080.github.io/jellyfin-plugin-ororo/manifest.json`. Save.
4. Open the **Catalog** tab, find **Ororo.tv (unofficial)** and press **Install**.
5. **Restart Jellyfin** (Dashboard → *Restart*, or restart the container).
6. Back in **Dashboard → Plugins**, *Ororo.tv (unofficial)* shows as **Active**.

### Option 2: by hand (zip)
1. Download `ororo-tv-unofficial_<version>.zip` from the
   [Releases page](https://github.com/prathviraj080/jellyfin-plugin-ororo/releases).
2. **Stop Jellyfin first.** Replacing the files while it runs can crash it when it shuts down.
3. Unzip into a new folder `Ororo.tv_<version>` inside Jellyfin's plugins folder:
   - official Docker image: `/config/plugins/`
   - linuxserver.io image: `/config/data/plugins/`
   - Windows: `%ProgramData%\Jellyfin\Server\plugins\`; Linux packages: `/var/lib/jellyfin/plugins/`
4. If an older `Ororo.tv_…` folder is there, delete it.
5. Start Jellyfin.

The plugin keeps its sync state in a separate folder next to it, `plugins/Jellyfin.Plugin.Ororo/` (a file
`SyncState.json`). Leave it in place when you update.

## C. Set it up in Jellyfin

Open **Dashboard → Plugins → Ororo.tv**. The page has six numbered sections. Press **Save** at the bottom after changing
anything.

### 1. Account
![Account section](images/settings-account.png)

1. Enter your **Ororo email** and **password**.
2. Press **Test login**. You should see *Login OK.*
   - *Ororo login failed (HTTP 401)*: the email or password is wrong.
   - *HTTP 402*: the account is a free plan, or its daily quota is used up.
3. Press **Save**. The password is never shown again; the box shows `***`. Leave it like that to keep the saved password.

### 2. What to sync
![What to sync section](images/settings-what-to-sync.png)

The easiest way is a **preset**:

| Preset | What you get | Good for |
|---|---|---|
| **Sampler** | newest 100 movies + 25 shows | trying it out |
| **Small NAS** | newest 1,000 movies + 200 shows, 250 new titles per night | low-power servers (e.g. a 2-core NAS) |
| **Everything** (default) | Ororo's whole catalogue, newest first, 500 new titles per night | big servers |

You can also set it yourself:
- **Sort by / Direction**: *Newest* is Ororo's own order (newest first).
- **Limit**: keep only that many titles (empty = all). A title you already have stays while it's close to the limit,
  so your library doesn't flicker.
- **Movie filters / Show filters**: genres, countries, years, minimum IMDb rating, HD/SD, length, running/ended, added since.
- **New titles per sync run**: spreads a big first sync over several nights.
- **Skip titles I already have** (on): titles already in your other Jellyfin libraries aren't added again.
- **Keep titles a Jellyfin user has favourited**: favourites stay even when they fall outside the limit.
- **Per-title overrides**: search a title, then *Always include* or *Never include*.

Press **Preview counts** to see how many titles your settings select, and how many runs the first sync will take.

### 3. Playback
![Playback section](images/settings-playback.png)

- **Quality**: *Best* (Ororo's 1080p) is right for almost everyone. It plays directly, so your server doesn't convert anything.
- **Delivery**: leave it on **Auto**.
  - Auto streams through Jellyfin when your server is reached over `http://`, which is needed for Wholphin and the
    Android TV app. It redirects straight to Ororo when your server uses `https://`.
  - Streaming through Jellyfin uses about 6 Mbit/s of your server's bandwidth per 1080p film.
- **Play URL base**: leave it on **Auto**. The line *Play links use: …* shows the address the plugin worked out. Every
  app must be able to reach that address. If your apps use a different one (reverse proxy, VPN), choose **Custom** and enter it.
- **Mark Ororo titles** (on): Ororo titles get the studio and tag *Ororo.tv*, so you can tell them apart
  (see [E](#recognising-ororo-titles)).
- **Poster badge** (empty = off): type a short label such as `ORORO` and press **Save**. A small label appears in the
  top-left corner of every Ororo poster and episode image, in all apps (home rows, grids, search, Continue Watching,
  Next Up). The first pass takes a few minutes on a small server; apps may need a restart to drop their cached images.
  The badged images use some disk space (shown under *Status*). Clear the box and save to get the original images back.

### 4. Libraries
- Leave **Library folder** empty. The plugin then uses its own folder inside Jellyfin's data folder.
- **Block removals if the catalogue shrinks by more than (%)** and **Keep unselected titles for (days)** are safety
  nets. If Ororo suddenly lists far fewer titles, nothing is deleted until you confirm. A title that drops out of your
  selection stays for 7 days first.
- Press **Create libraries**. You get **Ororo Movies** and **Ororo Shows**.

**User access.** If a Jellyfin user doesn't have "Enable access to all libraries", tick *Ororo Movies* and *Ororo
Shows* for them under **Dashboard → Users → (user) → Library access**.

**Subtitles.** Ororo's subtitles switch on automatically when the user has a **preferred subtitle language**: the user
menu → *Settings → Subtitles* → *Subtitle mode* (e.g. *Always* or *Default*) and *Preferred subtitle language*
(e.g. English). The plugin fetches that language when the title's page is opened, so it's there on the first play.

### 5. Status
![Status section](images/settings-status.png)

- **Sync now** starts a sync immediately. Otherwise it runs every night at 03:00
  (Dashboard → *Scheduled Tasks* → *Ororo.tv* to change the time).
- The table lists recent runs: **+** added, **~** updated, **−** removed, errors, files written, seconds, result.
- *Jellyfin is scanning the Ororo libraries*: the files are written, and Jellyfin is still reading them in.

### 6. About
The version, the "unofficial" note and the privacy statement.

## D. The first sync: what to expect

1. After **Sync now**, the plugin writes the files within seconds to a minute. The run appears in *Status*.
2. Jellyfin then scans the new titles and fetches posters and details. On a small NAS this takes a while: roughly
   15–20 minutes for 100 movies and 25 shows. Movies appear quickly. **Shows appear one by one** as Jellyfin finishes each
   one; until then a show may only be found through search.
3. With a limit and *New titles per sync run*, the rest arrives over the next nights. *Status* says how many are waiting.

You can follow Jellyfin's scan under **Dashboard → Scheduled Tasks** and **Dashboard → Logs** (lines starting with
`Jellyfin.Plugin.Ororo`). Each sync logs one summary line, e.g. `Ororo sync: +5 ~0 -0 (0 errors) in 7s`.

## E. Wholphin on Android TV / NVIDIA Shield

### Make the libraries show up
Wholphin reads the list of libraries when it starts, so **restart it once** after *Create libraries*:
Android **Settings → Apps → Wholphin → Force stop**, then open Wholphin again. **Ororo Movies** and **Ororo Shows** now
appear in the side menu. To reorder or hide entries: Wholphin **Settings → Customize Navigation Drawer Items**.

<img src="images/wholphin-side-menu.png" alt="Wholphin side menu with Ororo Movies and Ororo Shows" width="220"> <img src="images/wholphin-nav-drawer-items.png" alt="Customize Navigation Drawer Items" width="520">

### Add home rows
Wholphin's home rows are set on the device:
1. Wholphin **Settings → Customize home page → Add row**.
2. Choose **Ororo Movies**, then **Recently added** (or *Recently released*, *Genres*, *Suggestions*).
3. Do the same for **Ororo Shows**.
4. Use **▲** to move the rows where you want them. Press **Back** and pick **Save only to this device** or **Save to
   server user profile**.

<img src="images/wholphin-add-row.png" alt="Add row: choose Ororo Movies" width="300"> <img src="images/wholphin-save-dialog.png" alt="Save dialog" width="420">

The result, here with the **Poster badge** turned on:

![Wholphin home with the Ororo Movies row and ORORO badges](images/wholphin-home-rows.png)

### Recognising Ororo titles
On a show's page the studio line starts with **Ororo.tv**:

![Show page with the Ororo.tv studio](images/wholphin-show-studio.png)

Wholphin doesn't show studios on movie pages. For a label you can see everywhere, including on movies, home rows,
search, Continue Watching and Next Up, turn on the **Poster badge** (see [Playback](#3-playback)):

<img src="images/wholphin-continue-watching.png" alt="Continue Watching card with the ORORO badge" width="420"> In Jellyfin's web app you can
also filter by the tag *Ororo.tv*, and hide Ororo from a user with **Dashboard → Users → (user) → Parental control →
Block items with tags → Ororo.tv**.

### Playing
- Titles start in about **5 seconds** and play **directly** at 1080p (no conversion on your server). Seeking works.
- Subtitles: open a title's page and the subtitle in your preferred language is ready within a few seconds
  (here *English WEBVTT*). It's selected automatically on the first play.

  ![Movie page with the English subtitle ready](images/wholphin-movie-subtitle-ready.png)
  The audio line may say *None* until the first play; that's normal for streamed titles.
- **Continue Watching** and **Next Up** work as usual. The next episode plays automatically, with its subtitle.

  ![Next Up](images/wholphin-next-up.png)
- If you pause for more than about 5 minutes, Wholphin closes the player by itself. Press play again on the title to resume.

**More than 1080p?** On an NVIDIA Shield, turn on **Settings → Device Preferences → Display & Sound → AI-enhanced
upscaling**. It upscales Ororo's 1080p to 4K.

## F. Other Jellyfin apps

Jellyfin's web app and the official Android, Android TV and iOS apps show *Ororo Movies* and *Ororo Shows* like any
other library. Restart an app once if the libraries don't appear. With **Delivery: Auto**, playback works whether your
server is reached over http or https.

## G. Troubleshooting

| Problem | What to do |
|---|---|
| *Ororo login failed* | Check the email and password, then press **Test login**. *HTTP 402* means a free plan or a used-up quota. |
| *Ororo returned a response this plugin couldn't read* / catalogue errors | Look in **Dashboard → Logs** for `Jellyfin.Plugin.Ororo` warnings and report them (see the last row). |
| A title transcodes instead of playing directly | Check **Delivery** (Auto or *Stream through Jellyfin*) and that **Play links use:** is an address your TV can reach. |
| Titles missing for one user | Check **Library access** for that user. Or the first scan is still running (see [D](#d-the-first-sync-what-to-expect)). |
| A film shows up twice | Turn on **Skip titles I already have**. The Ororo copy leaves after the grace period. |
| Subtitles don't switch on | Set the user's **subtitle mode** and **preferred language** (see [Libraries](#4-libraries)). Open the title's page a few seconds before pressing play. |
| *Removals blocked by the safety guard* | Ororo's catalogue shrank sharply. If that's expected, press **Accept the smaller catalogue** under *Status*. |
| Sharing logs for help | Replace every `sig=…` in the log with `sig=***` before posting it. Jellyfin writes play links into its own ffmpeg lines. |

Report problems at <https://github.com/prathviraj080/jellyfin-plugin-ororo/issues>.

## H. Uninstall

1. **Dashboard → Libraries**: delete *Ororo Movies* and *Ororo Shows*.
2. **Dashboard → Plugins**: uninstall *Ororo.tv (unofficial)*, then restart Jellyfin.
3. Delete the leftover folders in Jellyfin's data folder:
   - `plugins/Jellyfin.Plugin.Ororo/` (the sync state),
   - `ororo/` (the `.strm`/`.nfo` files; it contains a `.ororo-managed` marker).
4. Restart Jellyfin.
