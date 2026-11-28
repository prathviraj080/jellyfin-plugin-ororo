# Security policy

## Reporting a vulnerability
Please **don't open a public issue** for security problems. Use GitHub's private
[security advisory form](https://github.com/prathviraj080/jellyfin-plugin-ororo/security/advisories/new).
You'll get an answer within a week.

## What the plugin protects
- **Your Ororo login** is stored only in Jellyfin's plugin configuration, is never sent back to the settings page and never logged.
- **Ororo stream links** are account-bound. They live only in memory (6 h cache) and are redacted from logs.
- **The play endpoint** (`/Ororo/Play/...`) is anonymous by necessity (players fetch `.strm` links without Jellyfin auth), but every link carries an HMAC-SHA256 signature
  (128 bits, constant-time comparison) made with a per-server secret. Unsigned or altered links get `403`. It's rate-limited per client IP.
- **File safety**: the plugin only writes inside its marked library folder and only deletes `.strm`/`.nfo`/`.tmp` files there. It doesn't follow symlinks.

## Sharing logs
The plugin never logs secrets, but Jellyfin itself writes the `.strm` play links (with their `sig=`) into its own ffmpeg
command lines when it probes or transcodes a title. Before posting Jellyfin logs publicly, replace `sig=…` values with `sig=***`.

## Scope notes
Anyone who can read a `.strm` file (i.e. has access to your Jellyfin library folder) can play that title through your server. Treat the library folder like the rest of your Jellyfin data. Rotating the signing secret (delete `SigningSecret` from the plugin XML and restart) invalidates every old link; the next sync rewrites them.
