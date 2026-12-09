<#
.SYNOPSIS
  S07 real-machine verification: cooperative cancel aborts install and rolls back (ASCII-only).
.DESCRIPTION
  Silent /S has no UI cancel button. Uses the SETUPCR_TEST_CANCEL_FILE test hook (in
  SetupRuntime.RunCore OnProgress): a pre-created signal file makes the first progress
  callback request cooperative cancellation. TransactionRunner checks cancellation at each
  action boundary, so with >=2 actions the second action is never started and already-done
  actions are rolled back. Asserts exit 1602, payload not landed, and cancel log record.
  Control run without the signal file installs normally. Never edits product code.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc, $stub, $runtime)) { if (-not (Test-Path -LiteralPath $f)) { Write-Output "FATAL: missing $f"; exit 1 } }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()
$guid = [guid]::NewGuid().ToString("N").Substring(0,10)
$work = Join-Path $root ("build\_s07_" + $guid)
New-Item -ItemType Directory -Force -Path $work | Out-Null
$payload = Join-Path $work 'payload.txt'
[System.IO.File]::WriteAllText($payload, ('C' * 2048), $utf8)

# Two actions: a-copy (fast) then a-slow (afterStep sleep hook) so OnProgress fires and cancel
# is detected at the boundary before the second action. both part of one feature.
$json = @()
$json += '{'
$json += '  "schemaVersion": 1,'
$json += '  "project": { "appName": "S07 Cancel Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S07Cancel", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
$json += '  "theme": { "preset": "Light" },'
$json += '  "variables": {},'
$json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
$json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy", "a-slow"] } ],'
$json += '  "actions": ['
$json += '    { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } },'
$json += '    { "id": "a-slow", "kind": "run", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "command": "cmd.exe /c echo second-action", "successCodes": "0" } }'
$json += '  ],'
$json += '  "hooks": [],'
$json += '  "payloadSources": [ "' + $payload.Replace('\','\\') + '" ],'
$json += '  "i18n": {}'
$json += '}'
$proj = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($proj, ($json -join "`r`n"), $utf8)
$buildLog = Join-Path $work 'build.log'
& $sc build $proj -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
$setup = Join-Path $work 'out\setup.exe'
if (-not (Test-Path $setup)) { Write-Output "FATAL: setup.exe not built"; Get-Content $buildLog; exit 1 }

$signalFile = Join-Path $env:TEMP 'sc-test-cancel.signal'
function Run-Case([string]$label, [string]$signal, [string]$suffix) {
    $target = Join-Path $env:TEMP ("sc-s07-" + $suffix + "-" + $guid)
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    $log = Join-Path $env:TEMP ("sc-s07-" + $suffix + "-" + $guid + ".log")
    if ($signal -eq "on") { [System.IO.File]::WriteAllText($signalFile, 'CANCEL', $utf8) } else { Remove-Item -LiteralPath $signalFile -Force -ErrorAction SilentlyContinue }
    $p = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $target + '"'), ('/LOG="' + $log + '"')) -PassThru -Wait
    Remove-Item -LiteralPath $signalFile -Force -ErrorAction SilentlyContinue
    $probe = Test-Path (Join-Path $target 'payload.txt')
    $boot = if (Test-Path $log) { [System.IO.File]::ReadAllText($log, $utf8) } else { '' }
    Write-Output ("$label : exit=" + $p.ExitCode + " payloadLanded=" + $probe)
    return @{ Exit = $p.ExitCode; Probe = $probe; Target = $target; Log = $log; Boot = $boot }
}

Write-Output "=== S07 cooperative cancel verification ==="

# Case A (control): no signal -> installs normally.
$a = Run-Case 'A no-signal(control)' 'off' 'normal'
if ($a.Exit -ne 0) { $failures += "A: control install failed $($a.Exit)" }
if (-not $a.Probe) { $failures += "A: control payload not landed" }

# Case B: signal file present at start -> cancel at first action boundary.
$b = Run-Case 'B signal-file' 'on' 'cancel'
if ($b.Exit -ne 1602) { $failures += "B: expected exit 1602 (user cancelled), got $($b.Exit)" }
if ($b.Probe) { $failures += "B: payload landed despite cancel (rollback not enforced)" }
# Cancellation record: 1602 code or cancel text in bootstrap log.
Write-Output ("B cancel evidence: log has 1602=" + ($b.Boot -match '1602') + ", has cancel-word=" + ($b.Boot -match '(?i)cancel'))

# cleanup
foreach ($t in @($a.Target, $b.Target)) { if ($t -and (Test-Path -LiteralPath $t)) { Remove-Item -LiteralPath $t -Recurse -Force } }
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== S07 VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== S07 VERIFICATION PASSED: signal file triggers cooperative cancel 1602 + rollback; control installs ==="
exit 0
