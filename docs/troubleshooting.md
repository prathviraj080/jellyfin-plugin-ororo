# Troubleshooting & FAQ

- [Quick checks](#quick-checks)
- [Problems and fixes](#problems-and-fixes)
- [Reading the logs](#reading-the-logs)
- [Asking for help](#asking-for-help)
- [FAQ](#faq)

## Quick checks

Try these five things first. They fix most problems.

1. The **Account** section on the settings page says *Login OK* when you press **Test login**.
2. Your Ororo plan is **paid**.
3. You **restarted the app** (Wholphin: *Force stop*) after *Create libraries*.
4. The user has **library access** to *Ororo Movies* and *Ororo Shows*.
5. **Play links use:** on the settings page shows an address that your TV or phone can open.

## Problems and fixes

### Setup and sync

| Symptom | Cause | Fix |
|---|---|---|
| *Ororo login failed (HTTP 401)* | Wrong email or password. | Re-enter them, press **Test login**, then **Save**. |
| *HTTP 402*, "quota/plan" | A free plan, or today's 30 free minutes are used up. | Use a paid Ororo plan. The plugin doesn't get around this limit. |
| *Ororo returned a response this plugin couldn't read* | Ororo changed its API, or returned an error page. | Check [the logs](#reading-the-logs) and [report it](#asking-for-help). |
| Sync finished, but the libraries are empty | Jellyfin is still scanning. | Wait. *Status* shows *Jellyfin is scanning the Ororo libraries*. Shows appear one by one. |
| Only some titles arrived | *New titles per sync run* is spreading the first sync over several nights. | That's intended. *Status* shows how many are waiting. Raise the cap or press **Sync now** again. |
| A film appears twice | You own it in another library, and *Skip titles I already have* is off. | Turn that setting on. The Ororo copy is removed after the grace period. |
| *Removals blocked by the safety guard* | Ororo's catalogue shrank sharply, or the sync had errors. | If the shrink is real, press **Accept the smaller catalogue** under *Status*. |
| *The folder … isn't empty and has no .ororo-managed marker* | The folder you chose already contains other files. | Leave **Library folder** empty, or pick an empty folder. |

### Playback

| Symptom | Cause | Fix |
|---|---|---|
| Nothing plays on one device, or it plays everywhere except outside your home | That device can't reach the **Play URL base**. | Set **Play URL base: Custom** to an address every app can reach (your reverse proxy or VPN address). The next sync rewrites the links. |
| It **transcodes** instead of direct-playing (slow start, high server CPU) | *Delivery* is *Redirect* on an `http` server, and the app uses ExoPlayer (Wholphin, Android TV, Findroid). | Set **Delivery** to *Auto* or *Through Jellyfin*. |
| `403` in the logs for `/Ororo/Play/…` | The link's signature doesn't match. Usually the signing secret was rotated and the `.strm` files are stale. | Run **Sync now**. It rewrites every link. |
| `429` for `/Ororo/Play/…` | One IP address started more than 30 new plays in a minute. Seeks and cached plays don't count. | Wait a minute. Plays from Jellyfin itself are never limited. |
| `502` when playing | Ororo rejected the saved login. | Press **Test login**. |
| The player closes after a long pause | Wholphin closes paused players after about 5 minutes. | Press play again to resume. |
| The audio line says *None* before the first play | Jellyfin only probes a streamed title when it's first played. | Normal. It fills in after the first play. |

### Subtitles and appearance

| Symptom | Cause | Fix |
|---|---|---|
| Subtitles don't switch on | The user has no preferred subtitle language. | User menu → **Settings → Subtitles**: set *Subtitle mode* and *Preferred subtitle language*. Open the title's page a few seconds before you press play. |
| Libraries don't appear in an app | The app cached the library list. | Restart the app once. |
| Badges don't show | The first pass is still running, or the app cached the old images. | Wait for the pass to finish (see *Status*), then restart the app. |
| *Poster badges are unavailable on this server* in the logs | Jellyfin's image library (SkiaSharp) couldn't load. | The badge switches itself off. Everything else still works. |

## Reading the logs

Open **Dashboard → Logs** and look for lines from `Jellyfin.Plugin.Ororo`. Each sync writes one summary line:

```text
Ororo sync: +12 ~3 -0 (0 errors) in 41s
            │    │  │   └ titles that failed (retried next run)
            │    │  └ removed
            │    └ updated
            └ added
```

The details for each title are logged at *Debug* level.

## Asking for help

1. Check the [open issues](https://github.com/prathviraj080/jellyfin-plugin-ororo/issues) first.
2. Open a new issue with your plugin version, your Jellyfin version, how Jellyfin is installed (for example Docker or a Linux package), the app and device you play on, and the relevant log lines.

> [!WARNING]
> **Before you post logs, replace every `sig=…` value with `sig=***`.** The plugin never logs secrets, but Jellyfin itself writes play links into its own ffmpeg lines.

To report a security issue, use the private process in [SECURITY.md](../SECURITY.md), not a public issue.

## FAQ

**Is this official?**
No. The plugin isn't affiliated with, endorsed by or supported by Ororo.tv. It uses the same API as Ororo's own Kodi addon, with your own login.

**Does it work with a free Ororo plan?**
Only until Ororo's limit of 30 minutes a day. After that Ororo answers *402*, and the plugin reports it.

**Does it download videos?**
No. It writes two small text files per title. Video streams only while you watch.

**What quality do I get?**
The best Ororo offers: 1080p H.264 with stereo AAC. Ororo has no 4K, HDR or 5.1. It direct-plays on every common device.

**Can I get more than 1080p?**
Only by upscaling on the device. On an NVIDIA Shield, go to **Settings → Device Preferences → Display & Sound → AI-enhanced upscaling**. It works for content up to 30 fps, which includes Ororo's 23.976 fps films.

**How much server bandwidth does it use?**
With *Redirect*, almost none. With *Through Jellyfin*, about 6 Mbit/s per 1080p stream.

**Does it work outside my home?**
Yes, if your apps can reach the **Play URL base** from where they are. Set it to your public or VPN address (*Custom*).

**Skip intro?**
Install the [Intro Skipper](https://github.com/intro-skipper/intro-skipper) plugin (repository `https://intro-skipper.org/manifest.json`) and enable it for the *Ororo Shows* library.

**Will Ororo crowd my home screen?**
They're normal libraries. To keep them off a user's home screen, open that user's **Settings → Home** and untick them. In Wholphin, home rows are opt-in (see the [user guide](user-guide.md#add-home-rows)).

**Can I hide Ororo from some users, such as kids?**
Yes. Either remove their library access, or go to **Dashboard → Users → (user) → Parental control → Block items with tags** and add `Ororo.tv`.

**Are my watch history and favourites synced to Ororo?**
No. Ororo's API has no endpoint for that. Favourites and watch history stay in Jellyfin.

**Does it phone home?**
No. There's no telemetry of any kind. See [Privacy](how-it-works.md#privacy).

**How much disk space does it use?**
A few KB per title, so roughly tens of MB for the whole catalogue. Jellyfin's own metadata and images take more. The optional poster badge adds about 270 MB per 2,000 images.

**How do I remove everything?**
See [Uninstall](user-guide.md#uninstall).
