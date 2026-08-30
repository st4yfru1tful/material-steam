# Contributing to Material Steam

Thanks for helping improve Material Steam. Contributions should preserve the project's core boundaries: a polished local front end, supported Steam integration, no credential collection, and no attempts to bypass authentication, DRM, VAC, Steam Guard, or purchase protections.

## Before you start

- Search existing issues and pull requests before beginning larger work.
- Open an issue or discussion for a substantial UX change, new external service, database migration, or architecture change.
- Report vulnerabilities privately as described in [SECURITY.md](SECURITY.md).
- Do not include Steam credentials, session tokens, personal library files, private profile data, or proprietary game assets in fixtures or screenshots.

## Development setup

Install the .NET 9 SDK on Windows, then run:

```powershell
dotnet restore .\MaterialSteam.sln
dotnet build .\MaterialSteam.sln --configuration Debug --no-restore
dotnet test .\MaterialSteam.sln --configuration Debug --no-build
dotnet run --project .\src\MaterialSteam.App\MaterialSteam.App.csproj
```

Inno Setup 6 is needed only for installer work. To exercise the complete release path:

```powershell
.\scripts\build-release.ps1 -Version 1.0.0
```

## Project expectations

- Keep nullable reference types enabled and treat warnings as errors.
- Prefer small services behind interfaces, constructor injection, cancellation-aware asynchronous APIs, and immutable models where practical.
- Keep Steam parsing and process/protocol integration out of views and view models.
- Never block the UI thread on filesystem scans, database operations, image decoding, or network access.
- Add or update tests for parsing, path handling, persistence, metadata merging, and other non-UI behavior.
- Use real data only when a supported local or remote source exists. Empty and unavailable states are better than fabricated functionality.
- Preserve keyboard navigation, screen-reader labels, visible focus, contrast, and reduced-motion behavior in UI changes.

## Working with Steam fixtures

Use minimal synthetic Valve KeyValues samples in tests. Remove usernames, Steam IDs, install paths, access tokens, and account-specific fields from any captured fixture. Do not commit files copied directly from a personal `userdata` directory.

## Pull requests

Before opening a pull request:

1. Build the full solution in Release configuration.
2. Run the full automated test suite.
3. Exercise affected flows against missing Steam, malformed data, offline mode, and unavailable drives when relevant.
4. Check both light and dark themes for UI changes.
5. Update documentation when behavior or limitations change.

Include a concise summary, test evidence, and before/after screenshots for visual changes. Keep unrelated refactors out of the same pull request.

## Commit hygiene

Write focused commits with imperative subjects, for example `Add debounced library watcher`. Never commit build output, caches, logs, private Steam data, or signing material.

By contributing, you agree that your contribution is licensed under the repository's [MIT License](LICENSE).
