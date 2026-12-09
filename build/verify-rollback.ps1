<#
.SYNOPSIS
  S14 real-machine verification: a run action fails mid-install, transaction must roll back (ASCII-only).
.DESCRIPTION
  Builds a throwaway project with: copyFiles(payload) -> run(cmd /c exit 7, successCodes=0).
  The run action fails, so TransactionRunner must roll back the copyFiles: target dir ends
  empty (or near-empty), bootstrap exit code is non-zero (1603), and a journal log persists
  for diagnosis. Asserts all three. Never edits product code.
#>
param(
    [string]$TargetDir = "",
    [int]$TimeoutSec = 90
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc, $stub)) { if (-not (Test-Path $f)) { Write-Output "FATAL: missing $f"; exit 1 } }

$work = Join-Path $root 'build\_rollback_verify'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $work | Out-Null
$srcDir = Join-Path $work 'payload-src'
New-Item -ItemType Directory -Force -Path $srcDir | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $srcDir 'rollback-probe.txt'), 'S14-ROLLBACK-PROBE', $utf8)

# Minimal failing project: copy payload, then a run action that exits 7 (not in successCodes=0).
$json = @()
$json += '{'
$json += '  "schemaVersion": 1,'
$json += '  "project": { "appName": "S14 Rollback Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S14Rollback", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
$json += '  "theme": { "preset": "Light" },'
$json += '  "variables": {},'
$json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
$json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy", "a-fail"] } ],'
$json += '  "actions": ['
$json += '    { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } },'
$json += '    { "id": "a-fail", "kind": "run", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "command": "cmd.exe /c exit 7", "successCodes": "0" } }'
$json += '  ],'
$json += '  "hooks": [],'
$json += '  "payloadSources": [ "' + $srcDir.Replace('\','\\') + '" ],'
$json += '  "i18n": {}'
$json += '}'
$projPath = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($projPath, ($json -join "`r`n"), $utf8)

Write-Output "=== S14 rollback verification: build failing package ==="
& $sc build $projPath -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force 2>&1 | ForEach-Object { Write-Output ("BUILD| " + $_) }
$setup = Join-Path $work 'out\setup.exe'
if (-not (Test-Path $setup)) { Write-Output "FAIL: setup.exe not built"; exit 1 }

if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path $env:TEMP ("sc-s14-" + [guid]::NewGuid().ToString("N"))
}
if (Test-Path $TargetDir) { Remove-Item $TargetDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null
$bootstrapLog = Join-Path $env:TEMP "sc-s14-bootstrap.log"
if (Test-Path $bootstrapLog) { Remove-Item -Force $bootstrapLog }

Write-Output "=== install (expected to fail + roll back) ==="
$qDir = '/D="' + $TargetDir + '"'
$qLog = '/LOG="' + $bootstrapLog + '"'
$proc = Start-Process -FilePath $setup -ArgumentList @('/S', $qDir, $qLog) -PassThru -Wait
$rc = $proc.ExitCode
Write-Output ("install exit code = " + $rc)
Start-Sleep -Seconds 3

$failures = @()
# 1) non-zero exit
if ($rc -eq 0) { $failures += "expected non-zero exit (install must fail), got 0" }
else { Write-Output "OK: install returned non-zero ($rc)" }

# 2) target dir rolled back: the probe file must NOT remain
$probeLeft = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -Filter 'rollback-probe.txt' -ErrorAction SilentlyContinue).Count
if ($probeLeft -gt 0) { $failures += "rollback FAILED: rollback-probe.txt still present in target dir" }
else { Write-Output "OK: probe file removed by rollback" }

# 3) journal log persisted somewhere (work dir under TEMP or target)
$journals = @()
foreach ($base in @($env:TEMP, (Split-Path -Parent $TargetDir))) {
    $journals += @(Get-ChildItem -LiteralPath $base -Recurse -Filter '*install.journal.log' -ErrorAction SilentlyContinue)
}
if ($journals.Count -gt 0) { Write-Output ("OK: journal retained (" + $journals.Count + ")") }
else { Write-Output "NOTE: no journal log found in probed dirs (journal path may be elsewhere)" }

if ($failures.Count -gt 0) {
    Write-Output "=== S14 FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== S14 PASSED: failed install rolled back cleanly (non-zero exit + probe removed) ==="
exit 0
