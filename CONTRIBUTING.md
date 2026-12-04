# Contributing to Scarlett

Thanks for helping. Scarlett is a hobby project with a single maintainer, so outside help goes a long way,
especially with hardware the maintainer doesn't own.

- **Bugs:** open an issue with the steps to reproduce it and your log (Settings → About → Open log folder →
  `Local\Scarlett\LaunchTrace.log`). Say which device and Windows build you're on.
- **Small fixes** (typos, clear bugs): open a pull request directly.
- **Anything larger:** open an issue first so we can agree on the approach before you spend time on it.

See [Build from source](README.md#build-from-source) in the README to get Scarlett running.

## Where to start in the code

| Area | Entry points |
|---|---|
| Launcher screens and controller navigation | [ShellPage.xaml.cs](Scarlett/Pages/ShellPage.xaml.cs) wires up the launcher. The `ShellPage.*.cs` partial files handle individual screens and input. |
| Library and store data | [LibraryService](Scarlett/Services/Library/LibraryService.cs) loads the cache and scans installations. [StoreCatalog](Scarlett/Services/Library/StoreCatalog.cs) fetches ownership and Game Pass data. [LibraryCatalog](Scarlett/Services/Library/LibraryCatalog.cs) groups, filters, and sorts the results for the Library. |
| Launch and Quick Resume | [LibraryService.LaunchAsync](Scarlett/Services/Library/LibraryService.cs) starts a game. [LaunchMonitor](Scarlett/Services/LaunchMonitor.cs) watches startup, [GameSession](Scarlett/Services/GameSession.cs) manages the running game's window, and [QuickResume](Scarlett/Services/QuickResume.cs) manages suspended processes. |
| Device controls and Command Center | [PowerService](Scarlett/Services/Power/PowerService.cs) applies device power settings. [CommandCenterBridge](Scarlett/Services/CommandCenterBridge.cs) connects the launcher and the [Game Bar widget](ScarlettWidget/). |
| Installer and releases | [Installer](Installer/) contains the setup app. [package.ps1](scripts/package.ps1) builds the signed packages and embeds them in the installer. |

## Verifying changes

From the repository root, run the tests on Windows, macOS, or Linux with the .NET 9 SDK.

```sh
dotnet test Scarlett.Tests/Scarlett.Tests.csproj --configuration Release
```

The test project compiles the launcher's platform-independent Library code directly from `Scarlett/`.
It covers cross-store grouping, renamed and hidden games, search, store filters, and sorting. The
[Build workflow](.github/workflows/build.yml) runs these tests and the translation checker, then
builds the launcher and widget on Windows.

In your pull request, explain the behavior affected, how you verified it, and any relevant cases
you couldn't test. Review the full diff and be ready to explain implementation choices, including
for AI-assisted changes. If you change navigation, Xbox mode integration, or device-specific behavior,
include the Windows build and hardware you tested on, or say where device verification is still needed.

## Translating Scarlett

1. Copy [the English resource file](Scarlett/Strings/en-US/Resources.resw) to
   `Scarlett/Strings/<language-tag>/Resources.resw`. Use a BCP 47 tag such as `nl-NL` or `fr-FR`.
2. Translate the `<value>` entries. Keep the resource names, comments, and numbered placeholders such as
   `{0}` and `{1:0.0}`. Move placeholders within the sentence as needed. Untranslated entries can be left
   out of your language file and Scarlett will show the English text for them.
3. Run `python3 scripts/check-translations.py`, build Scarlett, and restart it with your language first in
   **Windows Settings → Time & language → Language & region → Preferred languages**. Check longer labels,
   artwork dialogs, and controller navigation on the handheld before opening a pull request.

The launcher uses `x:Uid` in XAML with keys like `ShellPageOptions.Text`. In C#, use `L10n.Get` for plain
strings and `L10n.Format` for text with values. Add the English entry and a short comment when the
context or meaning of a placeholder could be unclear. The installer and Command Center widget have their
own interfaces. This catalog covers the launcher.

## Help wanted

### Setup and onboarding for your device

**If you own a handheld that Scarlett doesn't have a setup for yet, please add it.** It doesn't matter which
device it is: Lenovo Legion Go, MSI Claw, Steam Deck running Windows, an AYANEO, a GPD, a OneXPlayer, or anything
else that runs Windows 11 with Xbox mode. If you have it in your hands and it isn't listed below, it's wanted.

Devices with a setup today:

| Device | Detected as |
|---|---|
| ROG Xbox Ally X | `RC73X` |
| ROG Xbox Ally | `RC73Y` |
| ROG Ally X | `RC72L` |
| ROG Ally | `RC71L` |

Scarlett also recognizes the Lenovo Legion Go, Go S and Go 2, and selected ONEXPLAYER and MSI Claw models
as experimental. These profiles use standard Windows gamepad input. Other devices use the generic
"Another handheld" setup and can run Scarlett as a launcher.

You need the device itself: most of this work is measuring and testing on real hardware, and it can't be done
from photos or spec sheets.

#### What a device setup includes

Start with the first three. The rest are optional, and each is useful on its own.

1. **Detection.** Recognize the device reliably, for example from its BIOS manufacturer and product name
   (`HKLM\HARDWARE\DESCRIPTION\System\BIOS`), and name the model variants correctly. Experimental detection
   lives in `Scarlett/Services/ExperimentalHandheld.cs` and feeds the setup profile in
   `Scarlett/Models/DeviceProfile.cs`. Include the source for any new firmware IDs and confirm the match
   on the device.
2. **The device in setup.** Setup's first step shows the device with its name and a short description.
   Device pictures are listed in `Scarlett/Assets/ControllerMapping/photo-highlights.json`: where to download
   the image, how to crop it, where the screen is, and where each button sits. `Scarlett/Services/DevicePhotos.cs`
   downloads them on the user's device at runtime.
   **Don't commit manufacturer photos or renders to the repo**: we have no license to redistribute them. Link to
   the manufacturer's own image server, as the Ally entries do, or contribute a drawing you made yourself.
3. **Guided tour pointers.** The tour points at the physical Menu, View and Command Center (or equivalent)
   buttons when the device is recognized and Scarlett is on its built-in screen. These positions come from the
   same `photo-highlights.json` entry. Also add the device's wording for where its Command Center-style button is
   (`CommandCenterWhere()` in `Scarlett/Pages/ShellPage.Onboarding.cs`).
4. **Extra buttons.** Handhelds usually have buttons beyond a standard Xbox controller (Command Center, Library,
   Legion, Quick Access and so on). Map them to Scarlett's actions. For the Ally this is
   `Scarlett/Services/AllyButtons.cs`.
5. **Controller remapping** (optional). If the device's controller can be remapped in firmware, as the Ally's can
   (`Scarlett/Services/AllyController.cs`), Settings → Controller can offer it.
6. **Power control** (optional, and handled with care). Setting power limits writes to firmware. Only use
   documented or well-established interfaces, stay within the manufacturer's own limits for that exact model, and
   say in the pull request how you verified the limits. If in doubt, leave power control out: Scarlett works
   without it.

#### What to include in the pull request

- The device's exact name and model numbers, and the Windows build you tested on.
- A screenshot of each setup step and of the tour pointers on the device.
- What you tested and what you didn't. Partial support is welcome as long as it says what's missing.

### Other things that would help

- **Square theme art for Xbox games.** The Square Home theme uses SteamGridDB's square art when a key is set, and
  otherwise builds a tile from the game's background and logo. Xbox and Game Pass games often have official
  square box art in Microsoft's store data that Scarlett could use instead (`ArtKind.Square` in
  `Scarlett/Services/Library/ArtworkService.cs`).
- **Square theme without a SteamGridDB key.** Screenshots of how the built tiles look on your library, and fixes
  where they look wrong.
- **Quick Resume reports.** If a game reliably crashes or closes while suspended, open an issue with the game,
  the store it's from, how long it was suspended, and your log.

## Code style

- Follow the style of the code around your change. Keep user-facing text short and plain.
- Every screen must work with a controller alone. Touch and mouse are extras.
