# Contributing

Thanks for helping! A few ground rules keep this plugin trustworthy and upgrade-proof:

1. **No telemetry, ever.** The only outbound hosts are Ororo's API, stream and image servers.
2. **No secrets in logs or test data.** Log URLs only through `Redaction.Redact`. Fixtures are anonymised.
3. **Only touch our own files**, under the `.ororo-managed` root, through `LibraryWriter`/`SafetyGuard`.
4. **Jellyfin types only in `src/Jellyfin.Plugin.Ororo/JellyfinApi/`** and the standard entry points (`Plugin.cs`,
   `PluginServiceRegistrator.cs`, the config class, the task and the subtitle provider). `ArchitectureTests` enforces this.
5. **No third-party runtime NuGet packages.** Test-only packages are fine.

## Build and test
```bash
dotnet build -c Release          # warnings are errors
dotnet test -c Release           # unit tests
tests/e2e/run-e2e.sh             # Jellyfin 12.4 + fake Ororo in Docker
scripts/build-plugin.sh          # artifacts/ororo_<version>.zip for manual install
```
The SDK is pinned in `global.json` (10.0.404, roll forward to the latest feature band).

## Commits and releases
- Conventional Commits (`feat:`, `fix:`, `docs:`, `chore:` …).
- Update `CHANGELOG.md` under *Unreleased*.
- A release is a tag `vX.Y.Z`: CI builds with `jprm`, attaches the zip to a GitHub release and updates `manifest.json` on `gh-pages`.
