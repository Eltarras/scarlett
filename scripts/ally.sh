#!/bin/bash
# Dev loop for Scarlett: edit on the Mac, build and run on the ROG Xbox Ally X over SSH.
# Usage: scripts/ally.sh [sync|build|deploy|widget|run|stop|log|all]   (default: all = sync+build+deploy+run)
# Requires the "ally" host in ~/.ssh/config.
set -euo pipefail
HOST=${ALLY_HOST:-ally}
REMOTE_DIR='C:\dev\scarlett-launcher'
PROJ='Scarlett\Scarlett.csproj'
OUT='Scarlett\bin\x64\Debug\net9.0-windows10.0.26100.0\win-x64'
cd "$(dirname "$0")/.."

ps() { ssh "$HOST" "$1"; }

sync() {
  echo "==> sync"
  local tmp list; tmp=$(mktemp -t scarlett).tar; list=$(mktemp -t scarlett).txt
  # tracked + untracked (non-ignored) files, so uncommitted edits are included
  git ls-files -co --exclude-standard | grep -vE '^(\.github|docs)/' | while read -r f; do [ -f "$f" ] && echo "$f"; done > "$list"
  COPYFILE_DISABLE=1 tar -T "$list" -cf "$tmp"
  scp -q "$tmp" "$HOST:scarlett-src.tar"
  scp -q "$list" "$HOST:scarlett-src.txt"
  rm -f "$tmp" "$list"
  # Extract, then delete files that no longer exist locally (build output in bin/obj and release builds in dist are left alone).
  ps "\$d='$REMOTE_DIR'; New-Item -ItemType Directory -Force \$d | Out-Null; tar -xf \"\$env:USERPROFILE\\scarlett-src.tar\" -C \$d;
    \$keep=@{}; Get-Content \"\$env:USERPROFILE\\scarlett-src.txt\" | ForEach-Object { \$keep[(Join-Path \$d (\$_ -replace '/','\\')).ToLower()]=1 };
    Get-ChildItem \$d -Recurse -File | Where-Object { \$_.FullName -notmatch '\\\\(bin|obj|x64|Win32|AppPackages|dist)\\\\' -and -not \$keep.ContainsKey(\$_.FullName.ToLower()) } | ForEach-Object { Remove-Item \$_.FullName; 'removed ' + \$_.FullName.Substring(\$d.Length+1) };
    Remove-Item \"\$env:USERPROFILE\\scarlett-src.tar\",\"\$env:USERPROFILE\\scarlett-src.txt\""
}

build() {
  echo "==> build"
  ps "cd '$REMOTE_DIR'; dotnet build '$PROJ' -c Debug -p:Platform=x64 -nologo -v:minimal -clp:ErrorsOnly; exit \$LASTEXITCODE"
}

stop() {
  ps "Get-Process Scarlett -ErrorAction SilentlyContinue | Stop-Process -Force" || true
}

# Run a PowerShell snippet inside the signed-in desktop session (via a scheduled task) and print its output.
# Needed for anything that touches app packages or shows UI; plain SSH sessions are non-interactive.
interactive() {
  local b64; b64=$(printf '%s' "$1" | iconv -f UTF-8 -t UTF-16LE | base64 | tr -d '\n')
  ps "\$d=\"\$env:TEMP\\scarlett\"; New-Item -ItemType Directory -Force \$d | Out-Null;
    \$code=[Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('$b64'));
    Set-Content -Encoding UTF8 \"\$d\\task.ps1\" ('& { ' + \$code + \" } *>&1 | Out-File -Encoding utf8 '\$d\\task.log'\");
    Remove-Item \"\$d\\task.log\" -ErrorAction SilentlyContinue;
    \$a=New-ScheduledTaskAction -Execute 'conhost.exe' -Argument \"--headless powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \$d\\task.ps1\";
    \$p=New-ScheduledTaskPrincipal -UserId \$env:USERNAME -LogonType Interactive;
    Register-ScheduledTask -TaskName ScarlettTask -Action \$a -Principal \$p -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries) -Force | Out-Null; Start-ScheduledTask -TaskName ScarlettTask;
    Start-Sleep 1; while ((Get-ScheduledTask ScarlettTask).State -eq 'Running') { Start-Sleep -Milliseconds 300 };
    if (Test-Path \"\$d\\task.log\") { Get-Content \"\$d\\task.log\" } else { 'no output from task' }"
}

# Install the newest Command Center widget package (from dist\ or Visual Studio AppPackages\) in the desktop session.
widget() {
  echo "==> widget"
  interactive "& '$REMOTE_DIR\\scripts\\deploy-widget.ps1'"
}

deploy() {
  echo "==> deploy"
  stop
  interactive "$(cat scripts/deploy.ps1)"
  # In Xbox mode Windows may relaunch the old build mid-install; make sure the new one ends up running.
  sleep 5
  if [ -z "$(ps "Get-Process Scarlett -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id")" ]; then run; fi
}

run() {
  echo "==> run (on the Ally's screen)"
  # Apps started directly from SSH are invisible, so launch through an interactive scheduled task.
  ps "\$pfn=(Get-AppxPackage Scarlett).PackageFamilyName; Set-Content \"\$env:LOCALAPPDATA\\Packages\\\$pfn\\LocalState\\dev-skip-fse\" ''; \$a=New-ScheduledTaskAction -Execute 'explorer.exe' -Argument \"shell:AppsFolder\\\$pfn!App\"; \$p=New-ScheduledTaskPrincipal -UserId \$env:USERNAME -LogonType Interactive; Register-ScheduledTask -TaskName ScarlettRun -Action \$a -Principal \$p -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries) -Force | Out-Null; Start-ScheduledTask -TaskName ScarlettRun; 'launched ' + \$pfn"
}

log() {
  ps "Get-ChildItem \"\$env:LOCALAPPDATA\\Packages\\Scarlett_*\" -Recurse -Filter *.log -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1 | ForEach-Object { \$_.FullName; Get-Content \$_.FullName -Tail 60 }"
}

shot() {
  # Screenshot of the Ally's screen -> ./.screens/ally.png (path printed)
  interactive "$(cat scripts/screenshot.ps1)"
  mkdir -p .screens
  scp -q "$HOST:AppData/Local/Temp/scarlett/shot.png" .screens/ally.png
  echo "$PWD/.screens/ally.png"
}

case "${1:-all}" in
  i) interactive "$2" ;;   # run PowerShell in the Ally's desktop session
  sh) ps "$2" ;;           # run PowerShell over plain SSH
  sync) sync ;; build) build ;; deploy) deploy ;; widget) widget ;; run) run ;; stop) stop ;; log) log ;; shot) shot ;;
  all) sync; stop; build; deploy; run ;;
  *) echo "usage: $0 [sync|build|deploy|widget|run|stop|log|shot|all|i <ps>|sh <ps>]"; exit 1 ;;
esac
