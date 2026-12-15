# Astra Tweak

![Astra Tweak](assets/banner.png)

Astra Tweak is a lightweight Windows optimization app built with .NET 8 and WPF. It focuses on real, reversible system tweaks, a clean dark glass UI, and transparent results instead of fake "boost" claims.

> Turkish-first UI with a built-in English switch.

## Features

- **Smart Optimize** - analyzes the system, asks for confirmation, creates a backup, applies real tweaks, and shows a staged progress screen.
- **Real system tweaks** - power plan, timer/latency settings, network, services, startup apps, cleanup, GPU-related options, and more.
- **Astra Performance power plan** - clones the currently active plan settings and activates it as `Astra Performance`.
- **Backup & restore** - creates a restore point/backup before important changes.
- **Post-optimize verification** - checks that key settings are still in place after reboot.
- **Cleanup** - scans and removes safe temp/update leftovers (files in use are skipped).
- **Startup manager** - lists startup apps with impact labels.
- **No bloat** - no third-party UI libraries, single-file publish, local-only app.
- **Admin-aware** - runs as administrator when system changes are needed.

## What Smart Optimize applies

- Applies the bundled optimization/game-pack settings.
- Sets the highest supported monitor refresh rate (when available).
- Disables fullscreen optimizations (global FSE behavior setting).
- Sets `Win32PrioritySeparation` to `0x26`.
- Creates/activates the `Astra Performance` power plan based on the active plan.
- Removes forced `useplatformclock` when present (TSC timer path).

Some changes require a restart.

## Install

### Installer (recommended)
1. Download the latest `AstraTweak-Setup.exe` from [Releases](../../releases/latest).
2. Run the installer.
3. Launch Astra Tweak from Start Menu or desktop shortcut.

### Portable
1. Download `AstraTweak.exe` from [Releases](../../releases/latest).
2. Run it as administrator.

## Auto update

The app checks GitHub Releases for a newer version. When an update is available, it can open/download the latest release. Releases are published from this repository.

## Build

Requirements:
- Windows 10/11 (64-bit)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# Debug build
dotnet build src/AstraTweak/AstraTweak.csproj -c Debug

# Portable single-file publish
dotnet publish src/AstraTweak/AstraTweak.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

## Build installer

The installer uses [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
# 1) Publish portable exe
dotnet publish src/AstraTweak/AstraTweak.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist

# 2) Build installer (Inno Setup must be installed)
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\AstraTweak.iss
```

Output:
- `dist/AstraTweak.exe` (portable)
- `installer/output/AstraTweak-Setup.exe` (installer)

## Release

Pushing a tag like `v1.0.0` triggers the GitHub Actions workflow and uploads release assets:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

## Project structure

```text
src/AstraTweak/        App source (WPF, .NET 8)
assets/                README/banner assets
installer/             Inno Setup installer script
.github/workflows/     Release automation
dist/                  Portable publish output
```

## Safety

Astra Tweak makes real system changes. It creates backups before applying tweaks, but you should still use it carefully:
- Create/keep a restore point.
- Review what you apply.
- Restart when requested.
- No FPS or performance gain is guaranteed; results depend on hardware and system state.

## License

This project is licensed under the MIT License. See [LICENSE](LICENSE).
