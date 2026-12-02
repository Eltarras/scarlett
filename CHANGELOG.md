# Changelog

All notable changes to Scarlett are listed here. Versions follow [Semantic Versioning](https://semver.org);
release tags are `v<version>` (for example `v0.1.0`), which the in-app update check reads.

## 0.1.0 (2026-12-02)

First public preview. Tested on the ROG Xbox Ally X.

### Library
- Steam, Epic Games Store, Xbox / Microsoft Store and Game Pass games in one library, plus games and apps you add yourself.
- Install and uninstall Steam, Epic (through Legendary) and Xbox games from Scarlett.
- Cover art from each store, with optional SteamGridDB artwork and per-game art overrides.

### Home
- Your last game up front with a "Jump back in" row.
- Quick Resume: suspend several games and resume where you left off, with an optional short clip of each.
- Layout, background and clock options.

### Store and Game Pass
- Browse Game Pass and the stores in one place, with prices compared across stores (CheapShark, optional IsThereAnyDeal key).

### In game
- Performance overlay in four styles (minimal, row, compact, full), each showing the items you choose
  (Settings → Overlay, or Menu on the Overlay tile).
- Full-screen in-game menu on the Command Center button, which can pause the game while it's open.
- FPS counter.

### ROG Xbox Ally
- Power limits per game, or Armoury Crate's performance modes. Only enabled on recognized Ally models
  (ROG Ally, Ally X, Xbox Ally, Xbox Ally X), each with its own maximum.
- Scarlett Command Center, a Game Bar widget: a power limit slider with a dot for each
  mode (A, then left / right adjusts it 1 W at a time and switches to Manual; the Manual dot follows your last Manual
  watts for the open game), a button per mode with LT / RT to step between them, and quick-setting tiles where A steps to the next value (resolution 720p ↔ 1080p and
  higher on an external display, refresh rate, overlay style, FSR, frame generation) and Menu opens the tile's options.
- AMD graphics: FSR (Radeon Super Resolution) with sharpness, frame generation (AMD Fluid Motion Frames) and
  Radeon Image Sharpening, from the Command Center or Settings → Graphics.
- Controller remapping, including the back buttons.

### Setup and updates
- One-file installer (`ScarlettSetup-0.1.0-x64.exe`): checks your PC, trusts the signing certificate and installs
  the framework packages, Scarlett and the widget. Developer Mode isn't needed.
- A setup screen explains what's missing when Xbox mode can't start (unsupported Windows, limited edition,
  Scarlett not chosen as the home app).
- In-app updates: Settings → About → Updates downloads and verifies the latest GitHub installer and runs it
  to update Scarlett and Command Center in place.

### Privacy and diagnostics
- API keys (SteamGridDB, IsThereAnyDeal) are kept in the Windows Credential Locker, not in the settings file.
- A trace log (`LaunchTrace.log`, capped at about 2 MB) for bug reports: Settings → About → Open log folder.

Scarlett started as a fork of [OmniConsole](https://github.com/8bit2qubit/OmniConsole) by 8bit2qubit and has since been rewritten.
