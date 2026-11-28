# Contributing

Thanks for helping! Bug reports, docs fixes and code are all welcome.

## Before you start

- Read [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) (10 minutes). For design work, also read [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) §1–§5.
- For anything bigger than a small fix, open an issue first so we can agree on the approach.

## Ground rules

These keep the plugin trustworthy and upgrade-proof. A pull request that breaks one won't be merged.

1. **No telemetry, ever.** The only outbound hosts are Ororo's API, stream and image servers.
2. **No secrets in logs or test data.** Log URLs only through `Redaction.Redact`. Fixtures must be anonymised.
3. **Only touch our own files**, under the `.ororo-managed` root, through `LibraryWriter` and `SafetyGuard`.
4. **Jellyfin types only in `src/Jellyfin.Plugin.Ororo/JellyfinApi/`** and the allowed entry points. `ArchitectureTests` enforces this.
5. **No third-party runtime NuGet packages.** Test-only packages are fine.
6. **Be polite to Ororo.** Don't raise the throttle limits, and don't use API fields the plan rules out (for example `info.original`).

## Set up

You need the **.NET SDK 10.0.404**. It's pinned in `global.json`, which rolls forward to the latest feature band. The end-to-end test also needs Docker, `curl` and `python3`.

```bash
git clone https://github.com/prathviraj080/jellyfin-plugin-ororo.git
cd jellyfin-plugin-ororo
dotnet build -c Release          # warnings are errors (AnalysisMode=All)
dotnet test -c Release           # unit tests, including the architecture rules
tests/e2e/run-e2e.sh             # Jellyfin 12.4 + a fake Ororo in Docker (~33 checks); --keep leaves it running
scripts/build-plugin.sh          # artifacts/Ororo.tv_<version>/ for a manual install
```

To try a build on a real server, stop Jellyfin, copy `artifacts/Ororo.tv_<version>/` into its plugins folder, then start it again.

## Pull requests

- **Commit messages** follow [Conventional Commits](https://www.conventionalcommits.org/): `feat:`, `fix:`, `docs:`, `chore:` and so on.
- **Changelog:** add a line under *Unreleased* in [`CHANGELOG.md`](CHANGELOG.md) for anything a user would notice.
- **Tests:** add or update tests with the change. Behaviour that touches Jellyfin should get an e2e check.
- **Docs:** if you change a setting or the behaviour, update [`docs/configuration.md`](docs/configuration.md) or [`docs/user-guide.md`](docs/user-guide.md).
- CI must pass. It runs the build, the unit tests and the e2e test.

## Releases (maintainers)

To release, push a tag `vX.Y.Z`, with `build.yaml`'s `version` already bumped. `release.yml` builds the plugin with `jprm`, attaches the zip to a GitHub release and updates `manifest.json` on `gh-pages`.

## Security

Please don't open public issues for vulnerabilities. See [`SECURITY.md`](SECURITY.md).
