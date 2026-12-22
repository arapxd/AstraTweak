# Astra Tweak

![Astra Tweak](assets/banner.png)

Astra Tweak is a lightweight Windows optimization app built with .NET 8 and WPF. It focuses on real, reversible system tweaks, a clean dark glass UI, and transparent results instead of fake "boost" claims.

> Turkish-first UI with a built-in English switch.

## Features

- **Smart Optimization page** - animated analysis screen with live progress; checks 6 areas and applies everything in one click.
- **Fine Tuning** - 23 on/off tweaks (game & performance, privacy, appearance). Each toggle applies immediately and turning it off restores the Windows default.
- **Astra Performance power plan** - creates/activates a gaming power plan with every value from the reference preset (CPU 100%, boost aggressive, PCIe/USB/disk never sleep, etc.).
- **One-click Optimize** - restore point, services, registry, BCD, MSI mode, visual effects, OneDrive removal and Windows Update pause exactly as specified; full revert from the saved state file.
- **Fixes page** - one-click repairs for common issues after tweaks (network, update, store, search, audio, printer, explorer, revert all).
- **Auto update** - checks GitHub Releases on startup and downloads + SHA-256 verifies the installer in-app.
- **AMOLED dark theme**, TR/EN language switch, hardware acceleration toggle, backup/restore, cleanup, startup manager, GPU page.

## What Optimize applies

- Creates a restore point (fails soft if System Protection is off).
- Reverts any previous mode first, then disables 50 services and sets 19 to manual.
- Writes the full 84-entry registry set (multimedia, GPU/DirectX, CPU/power, Explorer, NVIDIA, Game DVR/Game Bar, TCP).
- BCD settings (skipped when BitLocker is on/unknown), MSI mode for PCI display/net/USB.
- Visual effects, Explorer restart, OneDrive removal, Windows Update pause.
- Configures the **Astra Performance** power plan.
- Everything is saved to `%ProgramData%\AstraTweak\optimize-state.json` so "Revert" restores the previous state.

Some changes require a restart.

## Install

### Installer
1. Download the latest `AstraTweak-Setup.exe` from [Releases](../../releases/latest).
2. Run the installer.
3. Launch Astra Tweak from Start Menu or desktop shortcut.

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
