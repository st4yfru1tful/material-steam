# Material Steam

Material Steam is an unofficial, privacy-conscious Windows desktop front end for a local Steam library. It pairs a bespoke Material Design 3-inspired interface with real Steam installation discovery, fast library browsing, artwork, search, local favorites, and safe hand-offs to the official Steam client.

The application never asks for a Steam password, does not replace Steam's authentication or DRM, and does not inject into Steam or games. Actions that require Steam—launching protected games, installing content, purchases, chat, and account security—remain in Steam's supported flows.

> [!IMPORTANT]
> Material Steam is an independent community project. It is not affiliated with, endorsed by, or sponsored by Valve Corporation. Steam and the Steam logo are trademarks of Valve Corporation.

## Screenshots

| Home | Library | Game details |
| --- | --- | --- |
| Screenshot coming soon | Screenshot coming soon | Screenshot coming soon |

## Highlights

- Expressive Material You shell with tonal surfaces, rounded geometry, responsive navigation, keyboard focus states, and light/dark themes.
- Automatic Steam detection through documented Windows registry locations and common install paths.
- Structured Valve KeyValues parsing for `libraryfolders.vdf` and `appmanifest_*.acf` files.
- Multi-library folder discovery across internal, external, and temporarily unavailable drives.
- Searchable library and game details with local artwork caching and offline-friendly behavior.
- Safe game launching through the official `steam://rungameid/<appid>` protocol.
- Local favorites and settings that do not rewrite Steam's own data.
- Graceful official-Steam fallbacks for functionality that has no stable supported API.

## Installation

Download `MaterialSteam-Setup.exe` from the latest GitHub release and run it. The installer is per-user, creates a Start menu shortcut, offers an optional desktop shortcut, and does not require administrator access.

Material Steam targets x64 editions of Windows 10 version 2004 or later and Windows 11. Steam is strongly recommended, but the application should present a useful setup state when Steam is unavailable.

Release builds are self-contained: end users do not need to install the .NET runtime separately.

> [!NOTE]
> Community and local development builds may be unsigned. Windows can show a reputation warning for an unsigned installer. Official distribution should be code-signed with a trusted certificate.

## Build from source

### Requirements

- Windows 10/11 x64
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- PowerShell 7 or Windows PowerShell 5.1
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) to create the installer
- An installed Steam client for real-library integration and launch testing

### Development commands

```powershell
dotnet restore .\MaterialSteam.sln
dotnet build .\MaterialSteam.sln --configuration Release --no-restore
dotnet test .\MaterialSteam.sln --configuration Release --no-build
dotnet run --project .\src\MaterialSteam.App\MaterialSteam.App.csproj
```

Create a self-contained x64 publish and installer:

```powershell
.\scripts\build-release.ps1 -Version 1.0.0
```

The resulting installer is written to:

```text
artifacts\installer\MaterialSteam-Setup.exe
```

Use `-SkipTests` only for a local packaging iteration. Use `-NoInstaller` to produce only the self-contained publish directory.

## Architecture

| Project | Responsibility |
| --- | --- |
| `MaterialSteam.App` | WPF application shell, views, view models, navigation, accessibility, and theme resources |
| `MaterialSteam.Models` | Immutable domain models and shared data contracts |
| `MaterialSteam.Core` | Application interfaces, orchestration contracts, and cross-cutting abstractions |
| `MaterialSteam.Steam` | Steam detection, Valve KeyValues parsing, library scanning, and supported Steam launch links |
| `MaterialSteam.Services` | Local persistence, settings, artwork/cache services, metadata composition, and logging |
| `MaterialSteam.Tests` | Automated tests for parsers, discovery, settings, persistence, and service behavior |

The UI depends on service interfaces instead of Steam file formats directly. Steam-specific behavior is isolated so unsupported or remote capabilities can fall back to official Steam surfaces without leaking into presentation code.

## Privacy and security

Material Steam reads supported files from the detected Steam installation without rewriting them. All writable application data stays under `%LOCALAPPDATA%\MaterialSteam`:

- `settings.json` contains Material Steam appearance and behavior preferences;
- `material-steam.db` contains the local library index, favorites, collection records, and cached metadata indexes;
- `cache\artwork` and `cache\metadata` contain downloaded or cached presentation data;
- `logs` contains local structured diagnostic logs.

The database includes persistence support for local collections, but collection management is not exposed in the 1.0 user interface.

The project does not:

- collect analytics by default;
- store Steam passwords or Steam Guard codes;
- disable TLS verification;
- copy Steam session cookies into its own authentication system;
- modify Steam executables, inject into processes, or bypass VAC/DRM;
- purchase, install, or uninstall content through undocumented private protocols.

For installed games that are missing usable local artwork, Material Steam may automatically request an image using the game's App ID and an artwork filename from:

- `https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/<appid>/...`
- `https://cdn.cloudflare.steamstatic.com/steam/apps/<appid>/...`

When a game-details page needs uncached store metadata, Material Steam requests `https://store.steampowered.com/api/appdetails` with the App ID, country code `us`, and language `english`. User-invoked store, community, workshop, launch, download, profile, achievement, and Friends & Chat actions open official Steam protocol or HTTPS destinations. Material Steam sends no Steam password, Steam Guard code, session cookie, local library path, favorites, or collection data to these services.

Cached artwork and metadata keep installed-library browsing useful when offline. See [SECURITY.md](SECURITY.md) for vulnerability reporting.

## Known limitations

- Steam does not expose every desktop-client feature through a stable public API. Purchases, account authentication, Steam Guard, chat, deep download queue control, verification, and some install/uninstall operations open the official Steam client or website.
- Owned-but-uninstalled games, friends, and achievement records are not currently populated because they are not available from the supported local sources used by this release; those surfaces clearly hand off to Steam. Store metadata and pricing are best-effort and can be unavailable until Steam's store endpoint is reachable or cached data exists.
- Disconnected Steam library folders are shown as unavailable, but this release does not repopulate their game cards from the local cache. Their games return after the drive reconnects and the library is rescanned.
- Local collection records have a tested persistence layer, but collection creation and management UI is not exposed in version 1.0.
- Unsigned local builds can trigger Windows SmartScreen reputation warnings.

## CI and releases

The CI workflow restores, builds, and tests the solution on Windows with .NET 9. Version tags such as `v1.0.0` run the release workflow, create a self-contained `win-x64` publish, compile `MaterialSteam-Setup.exe` with Inno Setup, and attach the installer to a GitHub release.

No signing keys belong in the repository. Configure code signing through protected repository secrets and a trusted release process.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request. For security-sensitive findings, follow [SECURITY.md](SECURITY.md) instead of filing a public issue.

## License

Material Steam is available under the [MIT License](LICENSE).
