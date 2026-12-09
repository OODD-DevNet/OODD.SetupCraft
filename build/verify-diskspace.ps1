<#
.SYNOPSIS
  S13 real-machine verification: insufficient disk must block install (ASCII-only).
.DESCRIPTION
  Uses the SETUPCR_TEST_FREE_BYTES test hook (in SetupRuntime.PrepareInstall) to simulate a
  tiny free-space reading, so the "disk insufficient -> FailBeforeInstall -> exit 1603" path
  can be exercised without a small-capacity volume. Injects a far-too-small value (1 MB)
  against a payload of ~3 MB (required = payload x 2), then asserts a control run with a
  normal (huge) free-space value installs fine. Never edits product code.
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
$work = Join-Path $root ("build\_s13_" + $guid)
New-Item -ItemType Directory -Force -Path $work | Out-Null
$payload = Join-Path $work 'payload.txt'
[System.IO.File]::WriteAllText($payload, ('P' * 2048), $utf8)

$json = @()
$json += '{'
$json += '  "schemaVersion": 1,'
$json += '  "project": { "appName": "S13 Disk Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S13Disk", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
$json += '  "theme": { "preset": "Light" },'
$json += '  "variables": {},'
$json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
$json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],'
$json += '  "actions": [ { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } } ],'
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

$probeFile = Join-Path $env:TEMP 'sc-test-freebytes.txt'
function Run-Case([string]$label, [string]$freeBytes, [string]$suffix) {
    $target = Join-Path $env:TEMP ("sc-s13-" + $suffix + "-" + $guid)
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    $log = Join-Path $env:TEMP ("sc-s13-" + $suffix + "-" + $guid + ".log")
    if ($freeBytes -ne 'off') { [System.IO.File]::WriteAllText($probeFile, $freeBytes, $utf8) } else { Remove-Item -LiteralPath $probeFile -Force -ErrorAction SilentlyContinue }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $target + '"'), ('/LOG="' + $log + '"')) -PassThru -Wait
    $sw.Stop()
    Remove-Item -LiteralPath $probeFile -Force -ErrorAction SilentlyContinue
    $probe = Test-Path (Join-Path $target 'payload.txt')
    Write-Output ("$label : exit=" + $p.ExitCode + " elapsed=" + ([math]::Round($sw.Elapsed.TotalSeconds,1)) + "s payloadLanded=" + $probe)
    return @{ Exit = $p.ExitCode; Probe = $probe; Target = $target; Log = $log }
}

Write-Output "=== S13 disk space verification ==="

# Case A: simulate zero free -> must abort before install (exit 1603, no payload).
# Note: _payloadBytes is the PAYLOAD section size (payload.txt ~2KB, NOT the whole setup.exe
# which contains runtime as a separate section), so required = ~4KB -- zero free forces the check.
$a = Run-Case 'A zero-free' '0' 'tiny'
if ($a.Exit -ne 1603) { $failures += "A: expected exit 1603 (insufficient disk), got $($a.Exit)" }
if ($a.Probe) { $failures += "A: payload landed despite insufficient disk (pre-check not enforced)" }
# Error code 1103 should appear in bootstrap log or install log.
$allLogA = if (Test-Path $a.Log) { [System.IO.File]::ReadAllText($a.Log, $utf8) } else { '' }
Write-Output ("A disk evidence: log has 1103=" + ($allLogA -match '1103') + ", has disk-word=" + ($allLogA -match '(?i)disk'))

# Case B (control): simulate huge free -> install succeeds, payload lands.
$b = Run-Case 'B huge-free' '1099511627776' 'huge'
if ($b.Exit -ne 0) { $failures += "B: control install unexpectedly failed with $($b.Exit)" }
if (-not $b.Probe) { $failures += "B: control install did not land payload" }

# cleanup
foreach ($t in @($a.Target, $b.Target)) { if ($t -and (Test-Path -LiteralPath $t)) { Remove-Item -LiteralPath $t -Recurse -Force } }
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== S13 VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== S13 VERIFICATION PASSED: insufficient disk aborts with 1603, control install succeeds ==="
exit 0
