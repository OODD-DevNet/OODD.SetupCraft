<#
.SYNOPSIS
  S08 crash + resume real-machine verification (ASCII-only, PowerShell 5 safe).
.DESCRIPTION
  Builds a 2-copy-action project. An afterStep hook on action a-copy-1 kills the
  parent SetupCraft.exe launcher FROM INSIDE the hook (the hook process inherits
  the launcher's elevation token), leaving a journal with DONE(a-copy-1) but no
  COMMIT. Re-running setup.exe must detect the interrupted journal, write RESUME,
  skip the already-completed action, finish the second action, and write COMMIT.

  This design deliberately avoids the three blockers recorded in the old script:
    1) non-elevated caller cannot kill an elevated launcher -> the hook self-kills
       with inherited elevation (taskkill /IM SetupCraft.exe /F).
    2) LastWriteTime-based journal lookup grabbed stale files -> a unique GUID
       build path plus a before/after snapshot diff pins the exact journal.
    3) payloadSources not materialized -> reuse the sc build flow already proven
       by verify-rollback.ps1 (source "payload" + payloadSources array).

  Kill window rationale: TransactionRunner writes journal.Done AFTER the afterStep
  hook of the SAME action, so killing inside a-copy-1's afterStep would leave no
  DONE. Instead we kill in a-copy-2's beforeStep hook: a-copy-1 is then already
  DONE while no COMMIT exists -- exactly what ResumeJournalPolicy needs. A marker
  file makes the self-kill fire only once, so the resume run does not re-kill.
#>
param(
    [int]$TimeoutSec = 120
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc, $stub, $runtime)) {
    if (-not (Test-Path -LiteralPath $f)) { Write-Output "FATAL: missing $f"; exit 1 }
}

$guid = [guid]::NewGuid().ToString("N").Substring(0, 10)
$work = Join-Path $root ("build\_s08_" + $guid)
$payloadSrc = Join-Path $work 'payload-src'
New-Item -ItemType Directory -Force -Path $payloadSrc | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $payloadSrc 's08-probe.txt'), 'S08-RESUME-PROBE', $utf8)

# self-kill helper bat: fires only once (marker), so the resume run is not re-killed.
$killFlag = Join-Path $env:TEMP ("sc-s08-kill-" + $guid + ".flag")
if (Test-Path -LiteralPath $killFlag) { Remove-Item -LiteralPath $killFlag -Force }
$killBat = Join-Path $work 'kill-launcher.bat'
$bat = @()
$bat += '@echo off'
$bat += 'if exist "' + $killFlag + '" exit /b 0'
$bat += 'type nul > "' + $killFlag + '"'
$bat += 'taskkill /IM SetupCraft.exe /F'
$bat += 'exit /b 0'
[System.IO.File]::WriteAllText($killBat, ($bat -join "`r`n"), $utf8)

# --- journal snapshot BEFORE any install (snapshot diff pins our journal) ---
$journalDir = Join-Path $env:APPDATA 'OODDStudio\SetupCraft\journals'
$beforeJournals = @()
if (Test-Path -LiteralPath $journalDir) {
    $beforeJournals = @(Get-ChildItem -LiteralPath $journalDir -Filter 'sc-*-install.journal.log' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
}

# --- project: two copy actions with DIFFERENT targets (idempotency key = action:target) ---
$json = @()
$json += '{'
$json += '  "schemaVersion": 1,'
$json += '  "project": { "appName": "S08 Resume Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S08Resume", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
$json += '  "theme": { "preset": "Light" },'
$json += '  "variables": {},'
$json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
$json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy-1", "a-copy-2"] } ],'
$json += '  "actions": ['
$json += '    { "id": "a-copy-1", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}\\part1" } },'
$json += '    { "id": "a-copy-2", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}\\part2" } }'
$json += '  ],'
$killCmd = 'cmd.exe /c "' + $killBat + '"'
$json += '  "hooks": ['
$json += '    { "id": "h-kill", "point": "beforeStep", "command": "' + $killCmd.Replace('\','\\').Replace('"','\"') + '", "continueOnError": true, "actionFilter": "a-copy-2", "when": "" }'
$json += '  ],'
$json += '  "payloadSources": [ "' + $payloadSrc.Replace('\','\\') + '" ],'
$json += '  "i18n": {}'
$json += '}'
$projPath = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($projPath, ($json -join "`r`n"), $utf8)

Write-Output "=== S08 crash + resume verification ==="
Write-Output ("work : " + $work)
Write-Output ("setup: " + (Join-Path $work 'out\setup.exe'))

# --- build the package ---
& $sc build $projPath -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force 2>&1 | ForEach-Object { Write-Output ("BUILD| " + $_) }
$setup = Join-Path $work 'out\setup.exe'
if (-not (Test-Path -LiteralPath $setup)) { Write-Output "FAIL: setup.exe not built"; exit 1 }

# confirm PAYLOAD actually materialized (guard against blocker #3)
& $sc inspect $setup 2>&1 | ForEach-Object { Write-Output ("INSPECT| " + $_) }

$targetDir = Join-Path $env:TEMP ("sc-s08-" + $guid)
if (Test-Path -LiteralPath $targetDir) { Remove-Item -LiteralPath $targetDir -Recurse -Force }
$log1 = Join-Path $env:TEMP ("sc-s08-boot1-" + $guid + ".log")

# --- install #1: hook self-kills launcher mid-install ---
Write-Output "=== install#1 (beforeStep hook on a-copy-2 self-kills launcher) ==="
$p1 = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $targetDir + '"'), ('/LOG="' + $log1 + '"')) -PassThru -Wait
Write-Output ("install#1 bootstrap exit = " + $p1.ExitCode)
Start-Sleep -Seconds 2

# --- locate our journal via snapshot diff (not timestamp) ---
$journal = ""
if (Test-Path -LiteralPath $journalDir) {
    $afterJournals = @(Get-ChildItem -LiteralPath $journalDir -Filter 'sc-*-install.journal.log' -ErrorAction SilentlyContinue)
    foreach ($f in $afterJournals) { if ($beforeJournals -notcontains $f.Name) { $journal = $f.FullName; break } }
}
if ([string]::IsNullOrEmpty($journal)) { Write-Output "FAIL: journal not found after install#1"; exit 1 }
Write-Output ("journal: " + $journal)

$txt1 = [System.IO.File]::ReadAllText($journal)
Write-Output ("journal#1: DONE=" + ($txt1 -match '\|DONE\|') + " COMMIT=" + ($txt1 -match '\|COMMIT\|') + " RESUME=" + ($txt1 -match '\|RESUME\|'))
$part1Files = @(Get-ChildItem -LiteralPath (Join-Path $targetDir 'part1') -Recurse -File -ErrorAction SilentlyContinue).Count
Write-Output ("part1 files after crash: " + $part1Files)

$failures = @()
if ($txt1 -match '\|COMMIT\|') { $failures += "install#1 unexpectedly COMMITted (hook did not kill launcher)" }
if ($txt1 -notmatch '\|DONE\|') { $failures += "journal#1 has no DONE (no completed action to resume from)" }
if ($part1Files -lt 1) { $failures += "part1 payload missing after crash (count=$part1Files)" }

# --- install #2: re-run setup.exe -> auto-resume ---
Write-Output "=== install#2 (re-run -> auto-resume) ==="
$log2 = Join-Path $env:TEMP ("sc-s08-boot2-" + $guid + ".log")
$p2 = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $targetDir + '"'), ('/LOG="' + $log2 + '"')) -PassThru -Wait
Write-Output ("install#2 bootstrap exit = " + $p2.ExitCode)
if ($p2.ExitCode -ne 0) { $failures += "resume bootstrap exit $($p2.ExitCode)" }

$txt2 = [System.IO.File]::ReadAllText($journal)
Write-Output ("journal#2: RESUME=" + ($txt2 -match '\|RESUME\|') + " COMMIT=" + ($txt2 -match '\|COMMIT\|'))
if ($txt2 -notmatch '\|RESUME\|') { $failures += "journal missing RESUME line" }
if ($txt2 -notmatch '\|COMMIT\|') { $failures += "journal missing COMMIT after resume" }

$part2Files = @(Get-ChildItem -LiteralPath (Join-Path $targetDir 'part2') -Recurse -File -ErrorAction SilentlyContinue).Count
Write-Output ("part2 files after resume: " + $part2Files)
if ($part2Files -lt 1) { $failures += "part2 payload missing after resume (count=$part2Files)" }

# dump install #2 log tail for diagnosis on failure
if ($failures.Count -gt 0 -and (Test-Path $log2)) {
    Write-Output "--- boot2 log tail ---"
    Get-Content -LiteralPath $log2 -Tail 20 -ErrorAction SilentlyContinue | ForEach-Object { Write-Output ("LOG2| " + $_) }
}

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== S08 FAILED ==="
    foreach ($f in $failures) { Write-Output ("  - " + $f) }
    exit 1
}
Write-Output "=== S08 PASSED: crash(DONE no COMMIT) + auto-resume + COMMIT + both payloads intact ==="
exit 0
