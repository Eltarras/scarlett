# Quick Resume in Scarlett

Use a test Windows account or VM with a packaged development build. Keep real games closed.
These tools never deploy packages, modify launcher settings, send keys, terminate a process or call
the Windows suspend APIs. Scarlett performs every suspension and resume.

## Setup

1. From the repository root in PowerShell 7.2+ on Windows, run
   `./tools/qr-inapp/Prepare.ps1`. This builds Scarlett Release x64 and a small .NET 9 desktop
   program. The last line is its executable path. Use `-SkipLauncher` to rebuild only the probe.
2. Run the matching packaged Scarlett build in your test environment. The observer checks the
   running Scarlett.dll against this checkout's Release output. Avoid deploying over a personal installation.
3. Finish the launcher setup and open the library. On desktop choose **Use as a living-room PC**.
   Wait for the library scan, then add the printed ScarlettResumeProbe.exe to Scarlett's Library **as a game**. Launch the probe
   through Scarlett. A random session number and an unsaved counter appear on its window.
4. Run a command below from the same Windows session. The observer identifies the registered test package by its install directory.
   An optional `-JournalDir` must match that package.
   Run `./tools/qr-inapp/Watch.ps1 -SelfTest` to check the observer without launching any app.

## Manual actions and automated checks

- `./tools/qr-inapp/Watch.ps1 -Cycles 5` — suspend the probe from Scarlett. Wait for **Held**, then
  resume it from its card. Wait for **PASS** before the next cycle. Each cycle requires a matching
  Held journal with a valid checksum, suspended threads and a stationary counter, followed by journal
  cleanup and continued progress in the same process. Hold longer to exercise background checks.
- `./tools/qr-inapp/Watch.ps1 -Mode Restart` — after **Held**, exit and reopen only the launcher.
  Resume the same card. The observer requires a new matching Scarlett instance and the same probe.
  This checks launcher restart only. Do not restart Windows or force-close the probe.
- `./tools/qr-inapp/Watch.ps1 -Mode Exclusion` — first turn Quick Resume off for the probe in
  Game Options. During the 30-second observation window, try to suspend it. Verify the action
  is unavailable or refused. The observer cannot tell whether you attempted the action.
  Re-enable Quick Resume after the check.

A cycle report in %LOCALAPPDATA%/Scarlett-QR-Tests/Probe/<pid>/<session>/report-<run>.csv records
working sets in bytes and the counter. The synthetic checkpoint is a random file whose SHA-256
must stay unchanged. No real saves are accessed. A timeout (default 300 seconds) leaves the app
and journal alone. Resume the probe in Scarlett before closing it normally.

The probe does not test GPU drivers, anti-cheat, networking, controllers, audio or real save formats.
Its small working set is unsuitable for measuring memory-pressure thresholds.

## Optional manual gameplay check

Use an offline title and a disposable save slot. Back up the saves first. Load a level and
wait for all autosave activity to finish. Move to a distinctive spot without triggering
a checkpoint and note position, inventory and health. Suspend using Scarlett for 60 seconds,
resume and compare the same scene, controls, sound and frame updates. Repeat after switching
to another title. Save to a separate test slot and reload that slot. Record each result
separately. A menu-only run does not cover these steps. Watch.ps1 observes the probe only.

## Three-game batch on the isolated test package

Use PowerShell 7.2+ from the repository root with Steam signed in. Close other games and
the main Scarlett installation first. The dedicated package must be registered as
`Scarlett.ResumeTest`, with setup complete, a scanned library and the same Release DLL.
Leave the PC idle during process tests. The shared widget command targets the current game,
so do not switch titles or start another launcher during a cycle.

- `./tools/qr-inapp/Test-Games.ps1 -SelfTest` checks selection and safety rules offline.
- `./tools/qr-inapp/Test-Games.ps1 -Plan` lists the first three supported games in library cache order.
- `./tools/qr-inapp/Test-Games.ps1` starts Steam titles one by one and requests suspend and
  resume via Scarlett's widget command channel. Default is one 15-second hold per title.
  Use `-Count 1` or `-Count 2` for shorter runs. Only Evil West, Gotham Knights and Wild Woods
  have explicit executable and local save profiles. Adding a profile requires verifying both paths.
- `./tools/qr-inapp/Test-Games.ps1 -Mode Gameplay -HoldSeconds 60` waits for READY after
  loading a disposable offline slot and asks for PASS after each resume. Check actual controls,
  position, audio and image before answering. Exit the game yourself between titles.

Each batch writes backups and results.json under %LOCALAPPDATA%/Scarlett-QR-Tests/Batch-*.
PROCESS_OK covers process identity, the journal, stopped threads, CPU time and window response.
It cannot distinguish a game menu from a playable scene. Observed resume time includes polling.
A changed save set requires review even when the process passed. The tool does not overwrite
saves, control cloud sync, click through exit prompts or force-quit games. If a timeout occurs,
check the Quick Resume card and return to the game manually before closing it.
