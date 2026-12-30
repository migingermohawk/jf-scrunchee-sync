# Agent instructions

For coding agents working on a local clone of [Scrunchee Sync](https://github.com/migingermohawk/jf-scrunchee-sync).

## About this repository

Scrunchee Sync (`Jellyfin.Plugin.ScrunchSync`) is an optional Jellyfin **10.11** plugin (`net9.0`) that acts as the server-side companion to the [Scrunchee](https://github.com/migingermohawk/scrunchee) app.  An administrator configures shared services (TMDB, Seerr, Scrob, Trakt, Simkl), server-wide defaults and per-person overrides once; the plugin proxies TMDB and Seerr so admin API keys stay on the server, caches TMDB artwork, and issues per-user keys for Send to & Remote.  See [README.md](README.md) and [docs/details.md](docs/details.md).

- **Issues are open** for bug reports and ideas, with no guarantee they will be answered or acted on.
- **Pull requests are not accepted.**
- **Licence**: GPL-3.0 (`LICENSE`).

## Build and test

Requires the .NET 9.0 SDK.

```sh
dotnet build --configuration Release -warnaserror
dotnet test tests --configuration Release
```

- Built against `Jellyfin.Controller` and `Jellyfin.Model` **10.11.11** (`targetAbi` `10.11.0.0`).  Keep `<PathMap>` in `Jellyfin.Plugin.ScrunchSync.csproj` so build paths are not embedded in the assembly.
- Version numbers (`X.Y.Z.0`) must match across `Jellyfin.Plugin.ScrunchSync.csproj` (`Version` and `AssemblyVersion`), `build.yaml` and `manifest.json`.

## Code layout

| Path | Purpose |
|---|---|
| `Plugin.cs` | Plugin entry point and configuration registration |
| `Api/` | REST controllers (`/ScrunchSync/v1/...`), policy checks (`ChoicePolicy`), service proxies and disk cache |
| `Configuration/` | `PluginConfiguration` model and the Jellyfin dashboard admin page (`syncpage.js`, HTML/CSS) |
| `tests/` | xUnit test suite, including `PageCoverageTests` and the recorded permission matrix in `tests/policy-matrix.txt` |

## Conventions and security

- **Admin page escaping**: escape every server or user value before inserting it into `innerHTML` in `Configuration/syncpage.js`, and never log secrets or keys to the browser console.
- **Configuration coverage**: every setting on `PluginConfiguration` must appear on the admin page or be explicitly listed in `DERIVED` / `NOT_EDITED` (`PageCoverageTests` enforces this).
- **Permissions and proxies**: every controller endpoint must check caller permissions; admin keys (TMDB, Seerr, update tokens, Trakt secret) are write-only on the admin page and are never returned to non-admin clients.  Outbound calls to Seerr and Radarr/Sonarr do not follow redirects and enforce response size limits and timeouts.
- **No hardcoded addresses or keys**: use `example.com` or `192.0.2.x` in tests and examples.  Use British spelling in user-facing text, and say "server" rather than "household".
