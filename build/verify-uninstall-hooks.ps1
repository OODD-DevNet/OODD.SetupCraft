<#
.SYNOPSIS
  Uninstall-phase hook verification: "clean up (stop service / delete registry) BEFORE uninstall" (ASCII-only).
.DESCRIPTION
  Proves the beforeUninstall hook is wired from project JSON -> manifest -> uninstall.exe,
  runs synchronously, and gates the uninstall. Two scenarios:

  A) SUCCESS: a beforeUninstall hook deletes a test registry key; a marker is written only
     if that deletion succeeded (&&). Then uninstall reverse-actions run (probe removed).
     Asserts marker exists, probe gone, uninstall exit 0.

  B) FAIL-ABORT: a beforeUninstall hook exits 7 (continueOnError=false). The uninstall must
     abort with exit 1603, leave the probe file intact, and keep the uninstall manifest.
     This proves "cleanup fails => uninstall does not proceed".

  Never edits product code. Uses a unique GUID per run so registry keys / markers do not clash.
#>
param(
    [int]$TimeoutSec = 90
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc, $stub, $runtime)) {
    if (-not (Test-Path -LiteralPath $f)) { Write-Output "FATAL: missing $f"; exit 1 }
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()

function Build-And-Install([string]$work, [string]$hookCommand, [string]$regValue) {
    $probeFile = Join-Path $work 'unhook-probe.txt'
    [System.IO.File]::WriteAllText($probeFile, 'UNHOOK-PROBE', $utf8)

    $json = @()
    $json += '{'
    $json += '  "schemaVersion": 1,'
    $json += '  "project": { "appName": "UninstallHook Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "UnhookProbe", "createShortcut": false, "createUninstaller": true, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
    $json += '  "theme": { "preset": "Light" },'
    $json += '  "variables": {},'
    $json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
    $json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy", "a-reg"] } ],'
    $json += '  "actions": ['
    $json += '    { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } },'
    $json += '    { "id": "a-reg", "kind": "writeRegistry", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "key": "' + $regValue.Replace('\','\\') + '", "name": "UnhookProbe", "value": "installed" } }'
    $json += '  ],'
    $json += '  "hooks": ['
    $json += '    { "id": "h-before", "point": "beforeUninstall", "command": "' + $hookCommand.Replace('\','\\').Replace('"','\"') + '", "continueOnError": false, "actionFilter": "", "when": "" }'
    $json += '  ],'
    $json += '  "payloadSources": [ "' + $probeFile.Replace('\','\\') + '" ],'
    $json += '  "i18n": {}'
    $json += '}'
    $projPath = Join-Path $work 'setupcraft.json'
    [System.IO.File]::WriteAllText($projPath, ($json -join "`r`n"), $utf8)

    $buildLog = Join-Path $work 'build.log'
    & $sc build $projPath -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
    $setup = Join-Path $work 'out\setup.exe'
    if (-not (Test-Path $setup)) { throw "setup.exe not built in $work" }

    $target = Join-Path $env:TEMP ("sc-unhook-" + [guid]::NewGuid().ToString("N"))
    $qDir = '/D="' + $target + '"'
    $log = Join-Path $env:TEMP ("sc-unhook-boot-" + [guid]::NewGuid().ToString("N") + ".log")
    $null = Start-Process -FilePath $setup -ArgumentList @('/S', $qDir, ('/LOG="' + $log + '"')) -PassThru -Wait
    Start-Sleep -Seconds 2
    return $target
}

Write-Output "=== Uninstall-phase hook verification ==="

# ---------------- Scenario A: successful pre-cleanup ----------------
$guidA = [guid]::NewGuid().ToString("N").Substring(0, 10)
$workA = Join-Path $root ("build\_unhook_a_" + $guidA)
New-Item -ItemType Directory -Force -Path $workA | Out-Null
$regA = "HKCU\Software\OODD\UnhookProbeA$guidA"
$markerA = Join-Path $env:TEMP ("sc-unhook-marker-" + $guidA + ".txt")
# beforeUninstall hook script: delete the test registry key; write marker ONLY IF deletion succeeded (&&).
# Marker presence therefore proves the pre-cleanup command ran AND succeeded before uninstall continued.
$batA = Join-Path $workA 'preclean.bat'
$batALines = @()
$batALines += '@echo off'
$batALines += 'reg delete "' + $regA + '" /f >nul 2>&1 && type nul > "' + $markerA + '"'
$batALines += 'exit /b 0'
[System.IO.File]::WriteAllText($batA, ($batALines -join "`r`n"), $utf8)
$hookA = 'cmd.exe /c ' + $batA
Write-Output "--- Scenario A: successful pre-cleanup ---"
$targetA = Build-And-Install $workA $hookA $regA

$probeA = Join-Path $targetA 'unhook-probe.txt'
$manifestA = Join-Path $targetA 'setupcraft-uninstall.json'
Write-Output ("A: probe exists after install = " + (Test-Path $probeA) + ", manifest exists = " + (Test-Path $manifestA))
if (-not (Test-Path $probeA)) { $failures += "A: probe file not copied at install" }
if (-not (Test-Path $manifestA)) { $failures += "A: uninstall manifest missing" }

$uninstallA = Join-Path $targetA 'uninstall.exe'
if (Test-Path $uninstallA) {
    $ua = Start-Process -FilePath $uninstallA -ArgumentList @('/S', ('"' + $targetA + '"')) -PassThru -Wait
    Write-Output ("A: uninstall exit = " + $ua.ExitCode)
    if ($ua.ExitCode -ne 0) { $failures += "A: uninstall exit $($ua.ExitCode) (expected 0)" }
    Start-Sleep -Seconds 2
    $markerOK = Test-Path $markerA
    $probeGone = -not (Test-Path $probeA)
    Write-Output ("A: pre-cleanup succeeded (marker) = " + $markerOK + ", reverse-action ran (probe removed) = " + $probeGone)
    if (-not $markerOK) { $failures += "A: beforeUninstall pre-cleanup did not run/succeed (marker missing)" }
    if (-not $probeGone) { $failures += "A: reverse-action did not remove probe after successful cleanup" }
    $ulogA = Join-Path $targetA 'setupcraft-uninstall.log'
    if (Test-Path $ulogA) { [System.IO.File]::ReadAllLines($ulogA, $utf8) | ForEach-Object { Write-Output ("A-LOG| " + $_) } }
} else {
    $failures += "A: uninstall.exe missing"
}

# ---------------- Scenario B: failing pre-cleanup aborts uninstall ----------------
$guidB = [guid]::NewGuid().ToString("N").Substring(0, 10)
$workB = Join-Path $root ("build\_unhook_b_" + $guidB)
New-Item -ItemType Directory -Force -Path $workB | Out-Null
$regB = "HKCU\Software\OODD\UnhookProbeB$guidB"
# beforeUninstall hook fails deliberately (exit 7), continueOnError=false -> must abort uninstall.
$batB = Join-Path $workB 'fail.bat'
[System.IO.File]::WriteAllText($batB, "@echo off`r`nexit /b 7`r`n", $utf8)
$hookB = 'cmd.exe /c ' + $batB
Write-Output "--- Scenario B: failing pre-cleanup aborts uninstall ---"
$targetB = Build-And-Install $workB $hookB $regB

$probeB = Join-Path $targetB 'unhook-probe.txt'
$manifestB = Join-Path $targetB 'setupcraft-uninstall.json'
if (-not (Test-Path $probeB)) { $failures += "B: probe file not copied at install" }
$uninstallB = Join-Path $targetB 'uninstall.exe'
if (Test-Path $uninstallB) {
    $ub = Start-Process -FilePath $uninstallB -ArgumentList @('/S', ('"' + $targetB + '"')) -PassThru -Wait
    Write-Output ("B: uninstall exit = " + $ub.ExitCode + " (expected 1603)")
    if ($ub.ExitCode -ne 1603) { $failures += "B: uninstall exit $($ub.ExitCode) (expected 1603 abort)" }
    $probeStillThere = Test-Path $probeB
    $manifestStillThere = Test-Path $manifestB
    Write-Output ("B: probe intact = " + $probeStillThere + ", manifest intact = " + $manifestStillThere)
    if (-not $probeStillThere) { $failures += "B: probe removed despite failed pre-cleanup (uninstall should have aborted)" }
    if (-not $manifestStillThere) { $failures += "B: manifest deleted despite failed pre-cleanup" }
    $ulogB = Join-Path $targetB 'setupcraft-uninstall.log'
    if (Test-Path $ulogB) {
        [System.IO.File]::ReadAllLines($ulogB, $utf8) | ForEach-Object { Write-Output ("B-LOG| " + $_) }
        $btext = [System.IO.File]::ReadAllText($ulogB, $utf8)
        # Prove the before hook ran and aborted: log records the hook failure.
        if ($btext -notmatch 'beforeUninstall') { $failures += "B: uninstall log missing beforeUninstall hook failure record" }
        # §6.7 lingering doubt: the packed uninstall.exe must be the freshly-built one that
        # writes细分码 1202. A stale Debug candidate (ResolveDefaultUninstaller used to prefer
        # Debug over Release) would omit this code -- assert it explicitly.
        if ($btext -notmatch '1202') { $failures += "B: uninstall log missing error code 1202 (stale Debug uninstall.exe packed?)" }
    } else {
        $failures += "B: uninstall log missing"
    }
} else {
    $failures += "B: uninstall.exe missing"
}

# ---------------- cleanup ----------------
foreach ($d in @($workA, $workB)) { if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force } }
foreach ($t in @($targetA, $targetB)) { if ($t -and (Test-Path -LiteralPath $t)) { Remove-Item -LiteralPath $t -Recurse -Force } }
if (Test-Path $markerA) { Remove-Item -LiteralPath $markerA -Force }

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== UNINSTALL HOOK VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== UNINSTALL HOOK VERIFICATION PASSED: before-cleanup runs synchronously; success gates reverse-actions, failure aborts uninstall (1603/1202) ==="
exit 0
