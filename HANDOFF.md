# HANDOFF — DualSense / PlayStation controller support

State of the world as of `4bcd59f` on `main` (tree clean). This document is for an agent
picking up this work cold: what was built, why it looks the way it does, how it was verified,
and the traps that cost time along the way. Delete this file when it stops being true.

## The project

Scarlett — a WinUI 3 game-library shell (`net9.0-windows10.0.26100.0`, ARM64, version 0.2.3).
Dark-only UI (`RequestedTheme="Dark"` everywhere). Repo: `C:\Users\joshw\projects\scarlett`.

```
dotnet build Scarlett.sln -c Debug                          # 0 warnings, 0 errors
dotnet test  Scarlett.Tests/Scarlett.Tests.csproj -c Debug  # 1978 tests, all passing
```

Git identity is set **repo-locally** (Josh Wiles <joshwiles@sbcglobal.net>, taken from history);
the global config is untouched. `AGENTS.md` carries the standing rule: **always commit once a
change is made and verified** — never leave finished work uncommitted.

## The commits, in order

| Commit    | What it did |
|-----------|-------------|
| `9dafc1f` | Read PlayStation pads natively (raw input), open the menu with the PS button. |
| `6154e85` | Build fix for the above: triggers are analog *readings*, not `GamepadButtons` bits. |
| `7dcaeb0` | AGENTS.md: always commit after a change. |
| `4bcd59f` | **This work**: draw a PlayStation pad's own button faces while one is connected. |

## What the feature does

When a PlayStation pad is **connected**, the UI's button prompts draw the pad's own faces:
✕ ○ □ △ for A B X Y, the Create/Options symbols for ≡/⧉, and L1/R1 where text says LB/RB
(L2/R2 for LT/RT). When it disconnects, everything flips back to Xbox faces. **Presentation
only** — the input stack still maps PS buttons onto Xbox names, and remapping and desktop
controls stay Xbox-only (that was a deliberate decision in `9dafc1f`, kept).

Detection is by **presence of a connected PS pad** (not "last used pad") — that matches the
user's wording ("when a PlayStation controller is detected"). Known accepted edge case: with
both an Xbox and a PS pad connected, the UI shows PS faces.

## How it's wired

### Presence (`Scarlett/Services/`)

- **`DualSenseInput.cs`** — raw input on an STA background thread with a message-only window.
  Registers usage page `0x01` usage `0x05` (DualSense) and `0x01`/`0x04` (gamepads) with
  `RIDEV_INPUTSINK | RIDEV_DEVNOTIFY`. Presence is refreshed by `RefreshPresence()` at
  `Start()`, on every `WM_INPUT_DEVICE_CHANGE` (arrival *and* removal), and on a pad's first
  report via `DeviceFor` (covers Bluetooth paths whose device path names no VID/PID).
  `ConnectedPads()` enumerates `GetRawInputDeviceList` for `RIM_TYPEHID` devices whose name
  matches `DualSense.IsDualSensePath` (VID 054C, PID 0CE6 or Edge 0DF2), with a re-size-and-
  retry for the race where a device arrives between the two enumeration calls.
- **`PadFace.cs`** — static `PlayStation` flag (volatile), `Changed` event, and the pure
  `RemapText` (LB→L1, RB→R1, LT→L2, RT→R2, plus the "LB / RB" / "LT / RT" combos; everything
  else passes through). `RemapText` is pure and unconditional so it compiles and tests without
  WinUI; **callers gate on `PadFace.PlayStation`**. `Changed` fires from the input thread —
  UI listeners must marshal via `DispatcherQueue`.
- `DualSense.cs` — VID/PID constants and `IsDualSensePath`. No change needed there.

### Glyphs (`Scarlett/Controls/`, surfaces, pages)

- **`PlayStationGlyphs.cs`** — builds `Image`s from `ms-appx:///Assets/ButtonGlyphs/*.png`.
  `Face(key, size, dark)` for ✕ ○ □ △; `Symbol(key)` for ≡→options, ⧉→create. Returns null for
  anything else so callers fall through to their existing text renderer.
- **`PadPanel.Glyph(string)`** — the central renderer (~40 call sites): remaps text, then tries
  `Face` → `Symbol` → existing text/FontIcon path. Keeps its 22px outline ring; only the inner
  content swaps.
- **`GameMenuSurface.cs`** — `SmallGlyph`/`TabGlyph`/`HintGlyph`/`KeyGlyph` follow the same
  pattern. `KeyGlyph` grew a `dark` flag; `DialogButton` passes `primary && color == null` so
  the mark on a filled primary button uses the pack's black variant.
- **`ShellPage.xaml` / `.xaml.cs`** — static XAML keycaps can't self-render, so they're named
  hosts swapped by `ApplyButtonFaces()`: `PlayGlyphHost` (dark ✕ on accent), `OptionsGlyphHost`,
  `GpBackGlyphHost`, `GpCloseGlyphHost`, `TourSkipGlyphHost`, and text-only `RailLt/Rt` +
  `StoreLt/Rt` (LT→L2, RT→R2). `PadFace.Changed` → `DispatcherQueue.TryEnqueue` →
  `ApplyButtonFaces()` + footer cache invalidation (`_footerKey`/`_footerSlots` cleared,
  `UpdateFooter()`), because the footer caches glyphs by key and PS "A" and Xbox "A" spell the
  same. Most other surfaces rebuild their prompts on navigation, so a stale snapshot there is
  accepted staleness, by design.

### Assets (`Scarlett/Assets/ButtonGlyphs/`)

Ten PNGs, ~11 KB total: `cross/circle/square/triangle.png` + `-dark.png` (71×71, glyph-only)
and `create.png` (60×109), `options.png` (54×109). Included in `Scarlett.csproj` as
`<Content Include="Assets\ButtonGlyphs\*.png" />`.

**Attribution (legally required, CC BY 3.0):** "PS5 Button Icons and Controls" by **Zacksly**
(https://zacksly.itch.io). Credited in `THIRD-PARTY-NOTICES.md` ("Bundled with the app") and
referenced from `Scarlett.csproj` and `PlayStationGlyphs.cs` doc comments. The license also
asks to *note changes*: the marks are **cropped/inverted out of the pack's solid button discs**
(Scarlett draws its own ring); the black marks and the Create/Options symbols are the pack's
unmodified artwork.

The crop, if you ever need to redo it (source pack: `Buttons Solid\{White,Black}\128w\*.png`):
the pack's face icons are an outer ring + a transparent gap ring + a **solid disc with the glyph
knocked out transparent**. Scarlett wants the knockout alone, so inside a window of **r < 28px**
(centre 35.5 of the 71px crop, sampling source offset +28) the conversion is `alpha = 255 − a`.
Wider windows catch the disc's anti-aliased edge and the gap ring inverts into ring artifacts —
that burned an afternoon. The scripts live in
`C:\Users\joshw\AppData\Local\Temp\opencode\ps-glyphs\` (machine-local; `crop3.ps1` is the
working one, `alphamap.ps1` dumps an alpha map as ASCII — invaluable when the PNG lies).

## Verification status

- **Done**: solution builds clean; 1978 tests pass (incl. `PadFaceTests`: remap table,
  pass-through, flag-only-moves-on-change); the **real presence path** was live-verified
  against the user's USB-connected DualSense — a probe compiling the actual
  `DualSenseInput.cs` + `PadFace.cs` saw `PadFace.Changed → PlayStation=True` at `Start()`
  before any button press.
- **Not verified — needs a human or a GUI**: the actual on-screen look (glyphs centred inside
  the rings at 19px?); hot-plug flipping the UI both ways; the Bluetooth path; a
  Steam-wrapped pad (its latches may double-report). The app just needs to be launched with
  the pad plugged in to check the first two.

## Deliberately out of scope (agreed, not done)

ScarlettWidget (separate input stack, can't see PS pads); the remapping editor's device-map
text labels; D-pad arrows and stick labels (universal, read the same on both pads); localized
setting strings like "Xbox button"; an in-app credits page (no About surface exists — the
repo notice is the credit; a follow-up could add one).

## Traps that cost time — read before touching anything here

1. **`RIM_TYPEHID` is 2, not 1.** (`RIM_TYPEMOUSE=0`, `RIM_TYPEKEYBOARD=1`.) A scratch harness
   with `!= 1` reported "no pads" on a machine with a pad plugged in.
2. **DualSense triggers are analog readings** (`Reading.LeftTrigger/RightTrigger`), not bits in
   `Reading.Buttons`. Commit `6154e85` fixed a build error from conflating them.
3. **If live tests see no pad**: replug it so Windows exposes the
   `HID\VID_054C&PID_0CE6&MI_03` "HID-compliant game controller" interface; check with
   `Get-PnpDevice | ? InstanceId -match 'VID_054C'`.
4. **PowerShell mangles inline multi-line commit messages** containing quotes — the `4bcd59f`
   message got truncated mid-sentence. Write the message to a file and use `git commit -F file`.
5. **Scratch .NET harnesses** (pattern in `C:\Users\joshw\AppData\Local\Temp\opencode\`):
   don't set `PlatformTarget` (the produced exe was rejected by the OS), don't add a
   `<Compile Include="Program.cs">` when SDK globbing already includes it, and compile the
   *real* source files via `Link=` (see `padface-probe.csproj`) so you're testing production
   code, not a copy.
6. **`PadFace.Changed` fires on the input thread**, never the UI thread. Anything touching
   XAML must `DispatcherQueue.TryEnqueue`.
7. **`Scarlett.Tests.csproj` uses an explicit `Compile Include` subset** — any new
   dependency-free source file that tests touch must be added there by hand.

## Useful landmarks

- Central glyph renderer: `Scarlett/Controls/PadPanel.cs`, `Glyph(string)`.
- Game-menu glyph builders: `Scarlett/Surfaces/GameMenu/GameMenuSurface.cs` (~line 1682).
- Shell keycap swap: `Scarlett/Pages/ShellPage.xaml.cs`, `ApplyButtonFaces()` /
  `OnPadFaceChanged()`.
- Footer rebuild cache: `ShellPage.xaml.cs`, `UpdateFooter()` + `_footerKey`/`_footerSlots`.
- Input merge point: `Scarlett/Services/ControllerInput.cs` (Xbox + PS readings).
- Live harnesses (machine-local temp): `dualsense-live` (full input decode, 10-min console
  log), `padface-probe` (presence check in ~15 s), `ps-glyphs` (crop + alpha-map scripts).