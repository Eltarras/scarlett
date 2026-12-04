# Third-party notices

Scarlett's own code is MIT licensed (see [LICENSE](LICENSE)). It ships with, downloads, or talks to the
following third-party software and services, which keep their own licenses and terms.

## Bundled

| Component | Use | License |
|---|---|---|
| [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel) | FPS counter | MIT, see `Scarlett/Tools/PresentMon/LICENSE.txt` |

## Downloaded on your device

First-run setup and Controller settings show ASUS's product images of the ROG Ally models, taken from the
galleries on [rog.asus.com](https://rog.asus.com). They are not included in Scarlett's source or installer: the first
time one is needed, Scarlett downloads it from ASUS's image server (dlcdnwebimgs.asus.com) and keeps a cropped copy in
its local cache. The images belong to ASUSTeK.

## NuGet packages (fetched at build time)

| Package | License |
|---|---|
| Microsoft.WindowsAppSDK, Microsoft.Windows.SDK.BuildTools | Microsoft Software License Terms |
| System.Management, System.ServiceProcess.ServiceController, System.Diagnostics.PerformanceCounter, System.Drawing.Common | MIT (.NET Foundation) |
| Microsoft.Gaming.XboxGameBar (Command Center widget) | Microsoft Software License Terms |
| Microsoft.NETCore.UniversalWindowsPlatform (Command Center widget) | MIT |
| [QRCoder](https://github.com/Shane32/QRCoder) (phone links) | MIT |

## Downloaded at runtime, only if you use the feature

| Component | Use | License |
|---|---|---|
| [Legendary](https://github.com/legendary-gl/legendary) | Installing and launching Epic Games Store games | GPL-3.0. Downloaded from its official GitHub releases as a separate program; Scarlett only runs it, it is not linked into or distributed with Scarlett. |

## Online services

Scarlett reads public data from these services to build your library and store pages. It is not affiliated with or endorsed by any of them.

- Steam store, community and CDN (Valve)
- Epic Games Store
- Microsoft Store / Xbox catalog and Game Pass catalog
- GOG
- [SteamGridDB](https://www.steamgriddb.com) for artwork (with your own API key)
- [CheapShark](https://www.cheapshark.com) and [IsThereAnyDeal](https://isthereanydeal.com) for prices

## Trademarks

Xbox, Windows and Game Bar are trademarks of Microsoft. ROG and Armoury Crate are trademarks of ASUSTeK.
Steam is a trademark of Valve. Epic Games Store is a trademark of Epic Games. Scarlett is an independent
project and is not affiliated with, endorsed by, or sponsored by any of these companies.
