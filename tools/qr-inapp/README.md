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
3. Add the printed ScarlettResumeProbe.exe to Scarlett's Library **as a game**. Launch the probe
   through Scarlett. A random session number and an unsaved counter appear on its window.
4. Run a command below from the same Windows session. If the Windows package cannot be resolved,
   pass `-JournalDir` pointing to the test package's LocalState/QuickResume folder.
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

A cycle report in %LOCALAPPDATA%/Scarlett-QR-Tests/Probe/<pid>/<session>/report.csv records
working sets in bytes and the counter. The synthetic checkpoint is a random file whose SHA-256
must stay unchanged. No real saves are accessed. A timeout (default 300 seconds) leaves the app
and journal alone. Resume the probe in Scarlett before closing it normally.

The probe does not test GPU drivers, anti-cheat, networking, controllers, audio or real save formats.
Its small working set is unsuitable for measuring memory-pressure thresholds.
