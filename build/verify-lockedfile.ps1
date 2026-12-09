<#
.SYNOPSIS
  S09 real-machine verification: onLocked=stopProcess kills a FileShare.None lock holder
  and overwrites the locked file (ASCII-only, strong assertions + fail control group).
.DESCRIPTION
  Compiles a tiny lockholder.exe that opens the installed target with FileShare.None.
  (1) install once; (2) start lockholder on the target file -> REAL OS-level lock;
  (3) reinstall with new payload content -> copyFiles must detect the lock, kill
  lockholder, retry overwrite (exit 0); assert killed + content replaced.
  Control group: same lock with onLocked=fail -> install must fail, file unchanged,
  holder still alive -- proves the lock was real and the kill was causal.
  Never edits product code.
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
$work = Join-Path $root ("build\_s09_" + $guid)
New-Item -ItemType Directory -Force -Path $work | Out-Null

# Compile lockholder.exe: opens a file with FileShare.None and sleeps (unique process name).
$lockSrc = @'
using System;
using System.IO;
using System.Threading;
class LockHolder {
    static int Main(string[] args) {
        if (args.Length < 1) return 2;
        try {
            using (FileStream fs = new FileStream(args[0], FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                Thread.Sleep(180000);
            }
        } catch { return 3; }
        return 0;
    }
}
'@
$lockCs  = Join-Path $work 'lockholder.cs'
$lockExe = Join-Path $work 'lockholder.exe'
[System.IO.File]::WriteAllText($lockCs, $lockSrc, $utf8)
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { Write-Output "FATAL: csc.exe not found"; exit 1 }
$compileLog = Join-Path $work 'csc.log'
& $csc /nologo /out:$lockExe $lockCs > $compileLog 2>&1
if (-not (Test-Path $lockExe)) { Write-Output "FATAL: lockholder compile failed"; Get-Content $compileLog; exit 1 }

$payloadDir = Join-Path $work 'payload-src'
# Lock target lives OUTSIDE {InstallDir}: a same-version reinstall would take the
# SnapshotRepair path and try Directory.Move on the install dir; a FileShare.None
# handle inside it makes that Move fail with 1107 before copyFiles is ever reached.
$copyTarget = Join-Path $work 'copytarget'
New-Item -ItemType Directory -Force -Path $payloadDir | Out-Null
New-Item -ItemType Directory -Force -Path $copyTarget | Out-Null
[System.IO.File]::WriteAllText((Join-Path $payloadDir 'lockme.dat'), 'V1', $utf8)
[System.IO.File]::WriteAllText((Join-Path $payloadDir 'marker.txt'), 'M1', $utf8)

function Write-Project([string]$path, [string]$onLocked) {
    $esc = $payloadDir.Replace('\','\\')
    $escTarget = $copyTarget.Replace('\','\\')
    $json = @()
    $json += '{'
    $json += '  "schemaVersion": 1,'
    $json += '  "project": { "appName": "S09 Lock Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S09Lock", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
    $json += '  "theme": { "preset": "Light" },'
    $json += '  "variables": {},'
    $json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
    $json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],'
    # source must be an ABSOLUTE dir: source="payload" resolves to payload://stream which BYPASSES
    # onLocked entirely. payloadSources must stay EMPTY or StudioBuildService rewrites source.
    $json += '  "actions": [ { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "' + $esc + '", "target": "' + $escTarget + '", "overwrite": "always", "onLocked": "' + $onLocked + '", "stopProcess": "lockholder" } } ],'
    $json += '  "hooks": [],'
    $json += '  "payloadSources": [],'
    $json += '  "i18n": {}'
    $json += '}'
    [System.IO.File]::WriteAllText($path, ($json -join "`r`n"), $utf8)
}

$proj = Join-Path $work 'setupcraft.json'
Write-Project $proj 'stopProcess'
$buildLog = Join-Path $work 'build.log'
& $sc build $proj -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
$setup = Join-Path $work 'out\setup.exe'
if (-not (Test-Path $setup)) { Write-Output "FATAL: setup.exe not built"; Get-Content $buildLog; exit 1 }

$target = Join-Path $env:TEMP ("sc-s09-" + $guid)
function Run-Install([string]$log) {
    $p = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $target + '"'), ('/LOG="' + $log + '"')) -PassThru -Wait
    return $p.ExitCode
}

Write-Output "=== S09 stopProcess strong verification ==="

# Step 1: initial install so lockme.dat lands in target
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
$e1 = Run-Install (Join-Path $env:TEMP ("sc-s09-i1-" + $guid + ".log"))
$lockFile = Join-Path $copyTarget 'lockme.dat'
Write-Output ("step1 install exit=" + $e1 + " lockFileLanded=" + (Test-Path $lockFile))
if ($e1 -ne 0 -or -not (Test-Path $lockFile)) { $failures += "step1 install failed or lockme.dat missing" }

if (Test-Path $lockFile) {
    # Step 2: real OS lock via FileShare.None (running EXE image alone was not reliable)
    $holder = Start-Process -FilePath $lockExe -ArgumentList ('"' + $lockFile + '"') -PassThru
    Start-Sleep -Seconds 1
    $aliveBefore = -not $holder.HasExited
    Write-Output ("step2 lockholder running=" + $aliveBefore + " pid=" + $holder.Id)
    if (-not $aliveBefore) { $failures += "step2 lockholder exited before install (cannot test lock)" }

    # Step 3: change payload, reinstall -> must kill holder then overwrite
    [System.IO.File]::WriteAllText((Join-Path $payloadDir 'lockme.dat'), 'V2', $utf8)
    [System.IO.File]::WriteAllText((Join-Path $payloadDir 'marker.txt'), 'M2', $utf8)
    & $sc build $proj -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
    $log2 = Join-Path $env:TEMP ("sc-s09-i2-" + $guid + ".log")
    $e2 = Run-Install $log2
    Start-Sleep -Seconds 1
    $holder.Refresh()
    $aliveAfter = -not $holder.HasExited
    Write-Output ("step3 exit=" + $e2 + " holderAliveAfter=" + $aliveAfter)
    if (Test-Path $log2) { [System.IO.File]::ReadAllLines($log2, $utf8) | ForEach-Object { Write-Output ("I2| " + $_) } }
    $content = ''
    try { if (Test-Path $lockFile) { $content = [System.IO.File]::ReadAllText($lockFile, $utf8) } }
    catch { $content = 'LOCKED' }
    $marker = ''
    try { if (Test-Path (Join-Path $copyTarget 'marker.txt')) { $marker = [System.IO.File]::ReadAllText((Join-Path $copyTarget 'marker.txt'), $utf8) } }
    catch { $marker = 'LOCKED' }
    Write-Output ("step3 lockme=" + $content + " marker=" + $marker)
    if ($e2 -ne 0) { $failures += "step3 reinstall failed $e2" }
    if ($aliveAfter) { $failures += "step3 lockholder NOT killed -> stopProcess branch did not run" }
    if ($content -ne 'V2' -or $marker -ne 'M2') { $failures += "step3 locked files not overwritten" }
    try { if (-not $holder.HasExited) { $holder.Kill() } } catch { }
}

# Step 4: control group - onLocked=fail must NOT kill holder and MUST fail
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
$null = Run-Install (Join-Path $env:TEMP ("sc-s09-ctl0-" + $guid + ".log"))
Write-Project $proj 'fail'
& $sc build $proj -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
$lockFileCtl = Join-Path $copyTarget 'lockme.dat'
if (Test-Path $lockFileCtl) {
    $holder2 = Start-Process -FilePath $lockExe -ArgumentList ('"' + $lockFileCtl + '"') -PassThru
    Start-Sleep -Seconds 1
    $eCtl = Run-Install (Join-Path $env:TEMP ("sc-s09-ctl-" + $guid + ".log"))
    Start-Sleep -Milliseconds 500
    $holder2.Refresh()
    $ctlContent = ''
    try { $ctlContent = [System.IO.File]::ReadAllText($lockFileCtl, $utf8) }
    catch { $ctlContent = 'LOCKED' }
    Write-Output ("step4 control exit=" + $eCtl + " holderAlive=" + (-not $holder2.HasExited) + " content=" + $ctlContent)
    if ($eCtl -eq 0) { $failures += "control: onLocked=fail unexpectedly succeeded" }
    if ($holder2.HasExited) { $failures += "control: onLocked=fail killed the holder" }
    if ($ctlContent -ne 'V2' -and $ctlContent -ne 'LOCKED') { $failures += "control: locked file was overwritten under fail mode" }
    try { if (-not $holder2.HasExited) { $holder2.Kill() } } catch { }
} else {
    $failures += "control: lockme.dat missing after initial install"
}

try { & cmd /c "taskkill /F /IM lockholder.exe >nul 2>&1" } catch { }
Start-Sleep -Milliseconds 300
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue }
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== S09 VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== S09 VERIFICATION PASSED: real lock -> holder killed -> overwrite; control group confirms ==="
exit 0
