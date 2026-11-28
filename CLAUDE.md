# Agent notes

- **Private environment** (test server, credentials, playback device): `docs/local/OWNER_ENV.md`. It's gitignored; read it if it exists. Never commit anything from it, never print credentials, and never put home-network details (IPs, hostnames, paths) in tracked files.
- **.NET:** `export DOTNET_ROOT=/opt/homebrew/opt/dotnet@10/libexec PATH="/opt/homebrew/opt/dotnet@10/bin:$PATH"` (SDK 10.0.404). Homebrew on this Mac needs `arch -arm64`.
- **Non-negotiables:** see the rules in `docs/ARCHITECTURE.md` (Rules the code must keep). In short: no telemetry, no secrets in logs or test data, only touch files under the `.ororo-managed` root, signed play URLs, polite to Ororo's API.
