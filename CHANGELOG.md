# Changelog

All notable changes to Scarlett are listed here. Versions follow [Semantic Versioning](https://semver.org);
release tags are `v<version>` (for example `v0.1.0`), which the in-app update check reads.

## 0.1.2 (2026-12-02)

- New Home theme, **Square**: games in the row show square tiles, and the selected game opens into its wide art as
  it grows. Square art comes from SteamGridDB when you've added a key (or pick your own under Change artwork →
  Square tile); otherwise Scarlett builds a tile from the game's background art and logo. Choose it during setup or
  in Settings → Home → Theme.
- The **Wide** theme (still the default) keeps every tile in its art's 16:9 shape: the selected game just grows,
  instead of switching from a cropped square to a wide card.
- Home settings are split in two: **Theme** (how tiles look) and Quick Resume **Position** (Row, Strip or Panel,
  formerly "Layout"). Setup asks for each separately.
- Button legends (A, B, LB, RB and the rest) are centered vertically in their outlines throughout Scarlett and the
  in-game menu.

## 0.1.1 (2026-12-02)

- In-game menu: the controller works again while the menu is over a game. Windows doesn't always pass controller
  input to apps in the background, and the menu leaves the game in front; Scarlett now reads the controller directly
  (left stick, d-pad, buttons and triggers), the same way it already read the Command Center button.
- Quick Resume: a game that closes while suspended (Windows or the game ended it) leaves Quick Resume within a few
  seconds, instead of staying there until Scarlett restarted.
- If another app switches Armoury Crate back on while Scarlett controls performance (uninstalling another handheld
  tool can do this), Scarlett notices when it comes to the front and offers to switch Armoury Crate off again or hand
  performance back to it. Before, both ran at once: they fought over power limits and the Command Center button
  could open Armoury Crate.
- Switching performance control to Scarlett no longer fails when Armoury Crate's service is slow to stop (for
  example right after switching to Armoury Crate and back).

## 0.1.0 (2026-12-02)

First public preview. Tested on the ROG Xbox Ally X.

### First run
- First-run setup recognizes your ROG Ally model and walks through device control, Quick Resume, the Home layout,
  optional pages, SteamGridDB artwork and accounts.
- A guided tour of the launcher: it highlights each part of the screen and asks you to press the button that uses
  it. On a recognized Ally, an arrow at the edge of the screen points to the Menu, View and Command Center buttons.
  Hold B to skip; Settings → About → Take the tour starts it again.
- Steam sign-in inside Scarlett. Epic: use the Epic Games Launcher's sign-in (recommended), Epic's own sign-in page
  inside Scarlett, or a code from your browser for Google and Apple sign-in.
- Pictures of your Ally in setup and Controller settings are ASUS's product images, downloaded on your device the
  first time they're needed (not included in Scarlett).

### Library
- Steam, Epic Games Store, Xbox / Microsoft Store and Game Pass games in one library, plus games and apps you add yourself.
- Install and uninstall Steam, Epic (through Legendary) and Xbox games from Scarlett.
- Cover art from each store, with optional SteamGridDB artwork and per-game art overrides; without a SteamGridDB key,
  exact Steam title matches still get art.

### Home
- Your last game up front with a "Jump back in" row.
- Quick Resume: suspend several games and resume where you left off, with an optional short clip of each.
- Layout, background and clock options. The default Row layout puts suspended games first in the row, in their own
  Quick Resume group.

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
- Controller remapping, including the back buttons, with a picture of your model showing which button you're changing.
- Scarlett device control can lower the power limit while games are suspended and Scarlett is in front.

### Setup and updates
- One-file installer (`ScarlettSetup-0.1.0-x64.exe`): checks your PC, trusts the signing certificate and installs
  the framework packages, Scarlett and the widget. Developer Mode isn't needed. "Open Scarlett" keeps setup on
  screen until Scarlett has started.
- A setup screen explains what's missing when Xbox mode can't start (unsupported Windows, limited edition,
  Scarlett not chosen as the home app).
- In-app updates: Settings → About → Updates downloads and verifies the latest GitHub installer and runs it
  to update Scarlett and Command Center in place.

### Privacy and diagnostics
- API keys (SteamGridDB, IsThereAnyDeal) are kept in the Windows Credential Locker, not in the settings file.
- A trace log (`LaunchTrace.log`, capped at about 2 MB) for bug reports: Settings → About → Open log folder.

Scarlett started as a fork of [OmniConsole](https://github.com/8bit2qubit/OmniConsole) by 8bit2qubit and has since been rewritten.
