<p align="center">
  <img src="Scarlett/Assets/Square150x150Logo.scale-200.png" alt="Scarlett" width="96">
</p>

<h1 align="center">Scarlett</h1>

<p align="center">
  A console-style home screen for Windows handhelds in Xbox mode.<br>
  Built for the ROG Xbox Ally. Free and open source (MIT).
</p>

---

Scarlett replaces the home screen of Windows 11's **Xbox mode** (the full screen experience) with one
launcher for all your games, whichever store they come from. It is built to be used with a controller
from the moment you turn the device on.

> **Status: early preview (0.1).** Scarlett is tested on the ROG Xbox Ally X. Expect rough edges,
> and see [Requirements](#requirements) before installing.

## Features

**One library for every store**
- Steam, Epic Games Store, Xbox / Microsoft Store and Game Pass games in one place, plus any game or app you add yourself.
- Install and uninstall Steam, Epic and Xbox games without leaving Scarlett. Epic games are handled by [Legendary](https://github.com/legendary-gl/legendary), so the Epic launcher isn't needed.
- Cover art from each store, with optional [SteamGridDB](https://www.steamgriddb.com) artwork.

**Home**
- Your last game up front, ready to play or resume, with a "Jump back in" row.
- **Quick Resume**: suspend games and pick up exactly where you left off, with several games suspended at once.
- Choice of layouts, backgrounds and clock.

**Store and Game Pass**
- Browse Game Pass and the stores in one place, with prices compared across stores ([CheapShark](https://www.cheapshark.com), optional [IsThereAnyDeal](https://isthereanydeal.com) key).

**In game**
- A full-screen in-game menu on the Command Center button that can pause the game while it's open.
- Quick Resume shows a short clip of where you left each suspended game (optional).
- FPS counter.

**ROG Xbox Ally**
- Custom power limits per game, or keep Armoury Crate's performance modes. Your choice in Settings → Performance.
- **Scarlett Command Center**, a Game Bar widget for performance, metrics, display, controller and system controls.
- Controller remapping, including the back buttons.

## Requirements

- **Windows 11** build 26100.7019 or later.
- **The full handheld edition of Xbox mode.**
  - ROG Xbox Ally and Ally X: already included.
  - Other PCs and handhelds: Microsoft ships a limited edition that doesn't allow a custom home screen. Switch to the full edition with [Xbox Full Screen Experience Tool](https://github.com/8bit2qubit/XboxFullScreenExperienceTool).
- **Developer Mode** turned on (Settings → System → Advanced). Scarlett isn't in the Microsoft Store, so it is installed as a sideloaded app.
- An Xbox-compatible controller.

The ROG Xbox Ally features (power limits, the Command Center button, back buttons) only work on the Ally. On other devices Scarlett works as a launcher without them.

## Install

1. Download `Scarlett_<version>_x64.zip` from the [latest release](https://github.com/Eltarras/scarlett/releases/latest) and extract it.
2. Double-click **Install.bat** and allow it to run as administrator. It:
   - turns on Developer Mode if it's off (it asks first);
   - trusts Scarlett's signing certificate (`Scarlett.cer`);
   - installs the Windows App Runtime and other framework packages if they're missing;
   - installs Scarlett and the Scarlett Command Center widget.

To update, download the new release and run **Install.bat** again. Scarlett tells you when a new version
is out (Settings → About → Updates).

After installing:

1. Open **Settings → Gaming → Xbox mode** and pick **Scarlett** under **Choose home app**.
2. Open Scarlett. It switches to Xbox mode and starts as your home screen.
3. Optional: in Game Bar, open the widget menu and pin **Scarlett Command Center**.

If something isn't set up yet, Scarlett shows what's missing and how to fix it.

## Build from source

You need Windows 11, the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0), and, for the
Command Center widget, Visual Studio with the **Universal Windows Platform** workload.

```powershell
git clone <this repository>
cd scarlett

# App
dotnet build Scarlett\Scarlett.csproj -c Debug -p:Platform=x64
powershell -File scripts\deploy.ps1      # registers the build as an installed app (Developer Mode)
```

The paths in `scripts/deploy.ps1` assume the repository is at `C:\dev\scarlett-launcher`; adjust them if yours is elsewhere.

**Widget:** open `ScarlettWidget\ScarlettWidget.csproj` in Visual Studio, choose **Publish → Create App Packages** (sideloading, x64),
then run `scripts\deploy-widget.ps1`.

**Developing from another machine:** `scripts/ally.sh` syncs the source to a handheld over SSH, builds,
deploys and launches it (`scripts/ally.sh all`), and can fetch logs and screenshots.

### Making a release

1. Set the same version in `Scarlett\Package.appxmanifest` and `ScarlettWidget\Package.appxmanifest` (for example `0.2.0.0`). Add the release to `CHANGELOG.md`.
2. On Windows, run `powershell -ExecutionPolicy Bypass -File scripts\package.ps1`. It builds and signs both packages and
   writes `dist\Scarlett_<version>_x64.zip` with the installer. The first run creates the `CN=ScarlettDev` signing
   certificate in your user certificate store. Back it up (see the top of the script) and never commit the `.pfx`.
3. Create a GitHub release tagged `v<version>` (for example `v0.2.0`) and attach the zip. The in-app update check
   compares that tag with the installed version.

## Troubleshooting

- **Logs:** Scarlett → Settings → About → **Open log folder**, then `Local\Scarlett\LaunchTrace.log` (the previous one is `LaunchTrace.old.log`).
- **Back to the normal Xbox home screen:** Settings → Gaming → Xbox mode → Choose home app → Xbox.
- **Leave Xbox mode:** Scarlett → Settings → System → Switch to desktop mode.

Found a bug? Please open an issue with the steps to reproduce it and your log.

## Contributing

Issues and pull requests are welcome. Scarlett is a hobby project with a single maintainer, so please
open an issue to discuss larger changes before starting on them.

## License and credits

Scarlett is released under the [MIT License](LICENSE). Bundled and downloaded third-party components keep
their own licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Scarlett started as a fork of [OmniConsole](https://github.com/8bit2qubit/OmniConsole) by 8bit2qubit and has
since been rewritten; it no longer contains OmniConsole code. Thanks to 8bit2qubit for OmniConsole and for
the Xbox Full Screen Experience Tool, which makes Xbox mode available on more devices.

Scarlett is an independent project and is not affiliated with Microsoft, Xbox or ASUS. Xbox, Windows and
Game Bar are trademarks of Microsoft; ROG and Armoury Crate are trademarks of ASUSTeK.
