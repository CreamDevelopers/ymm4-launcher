# YMM4 Launcher

[日本語](README.md)

A Windows desktop app for managing multiple installations of YMM4 (YukkuriMovieMaker4). It registers and launches YMM4 installations, searches for, installs and updates plugins, and exports and restores environments.

This is an unofficial tool. It is not affiliated with the author of YMM4. Please report problems with YMM4 or its plugins to their respective authors, not to this repository.

The user interface is in Japanese only.

## Features

- **Manage YMM4 installations**: register several installations, give them names and notes, and launch them. Scan folders for installations. Copy an existing installation to a new location and register the copy.
- **Install YMM4**: pick a version from the [YMM4 GitHub releases](https://github.com/manju-summoner/YukkuriMovieMaker4/releases), download it and register it (standard and Lite editions).
- **Find and install plugins**: browse a list of plugins published on GitHub and install them into one or more installations. Downloads are verified with SHA-256. You can also install from a GitHub URL or a local file.
- **Adopt existing plugins**: bring manually installed plugins under management by telling the app where they came from.
- **Updates**: update one plugin or all of them, check on startup, optionally update automatically, pin a version, and roll back to the previous version. Running installations are skipped, and you are asked before installing a version outside the plugin's declared compatible range.
- **Enable and disable** plugins without deleting them.
- **Export and restore environments**: pack the `user` folder and the plugin list into a `.ymm4env` file and restore it into another installation. Plugins from GitHub are downloaded again on restore instead of being stored in the file.

## Requirements

- Windows 10 1809 or later, or Windows 11 (x64 / ARM64)
- No separate .NET or Windows App SDK installation is needed.

## Installation

Download one of the following from [Releases](https://github.com/CreamDevelopers/ymm4-launcher/releases):

- `YMM4Launcher-<version>-x64-setup.exe`: installer. Administrator rights are not required.
- `YMM4Launcher-<version>-x64.zip`: extract anywhere and run `YMM4Launcher.exe`.

Use the `arm64` files on ARM64 PCs. SHA-256 checksums are in `SHA256SUMS-*.txt`.

## Notes on exporting environments

- `user\setting` may contain API keys you entered in YMM4, stored encrypted. Leave `setting` out before giving the file to someone else.
- Do not share files that contain paid or non-redistributable plugins.
- Files overwritten during a restore are first copied to `<YMM4>\.ymm4launcher-restore-backup\`.

## App updates

On startup the app checks this repository's GitHub releases and shows a notice in the top-right corner when a newer version is available. You can also check from the Help menu.

## Data locations

- Settings and the list of installations: `%LOCALAPPDATA%\YMM4Launcher`
- Logs: `%LOCALAPPDATA%\YMM4Launcher\logs`
- GitHub access token (optional): Windows Credential Manager. It is never written to the settings file.
- Plugins: `<YMM4>\user\plugin\<id>\`, with the install record in `<YMM4>\user\plugin\.ymm4launcher.json`

Without a token, the GitHub API allows 60 requests per hour. A token with no scopes is enough to raise that limit.

## Plugin index

The index is rebuilt every 6 hours by GitHub Actions and published on GitHub Pages at `https://creamdevelopers.github.io/ymm4-launcher/index.json`. It is based on the YMM4 plugin portal list (`https://manjubox.net/ymm4plugins.yml`) and only includes plugins with files in their GitHub releases. Corrections go in `index/overrides.yml`.

## Building

Requires the .NET 10 SDK (see `global.json`) on Windows.

```powershell
dotnet build YMM4Launcher.slnx -p:Platform=x64
```

```powershell
dotnet test --project tests/YMM4Launcher.Core.Tests
```

```powershell
dotnet test --project tests/IndexBuilder.Tests
```

The installer is built with [Inno Setup 6](https://jrsoftware.org/isinfo.php) from `installer/YMM4Launcher.iss`. Pushing a tag that starts with `v` runs `.github/workflows/release.yml`, which builds the x64 and ARM64 zips and installers and creates a release.

## License

[MIT](LICENSE). Icons use [Material Symbols](https://fonts.google.com/icons) (Apache License 2.0).
