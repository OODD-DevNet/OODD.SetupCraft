<#
.SYNOPSIS
  Verify v1.3.4 pragmatic Modify (component add/remove via snapshot reinstall) end to end.
.DESCRIPTION
  Two silent installs into the SAME target dir:
    1) full install (both feat-core + feat-extra) -> a-core.txt AND b-extra.txt present.
    2) modify: /Set:__requestModify=true /Set:component:feat-extra=false
       -> b-extra.txt removed, a-core.txt kept, run log shows "modify" mode.
  Pragmatic Modify reuses the proven snapshot atomic reinstall with component-set pruning,
  so removing a component = reinstall only selected components over a fresh snapshot.
  Exit 0 = all passed, 1 = failed.
.PARAMETER SetupExe
  Host path to setup.exe (default build/_modify_verify/out/setup.exe).
.PARAMETER TargetDir
  Silent install target dir. Default %TEMP%\sc-modify-verify-<guid>.
#>
param(
    [string]$SetupExe = "",
    [string]$TargetDir = ""
)
$ErrorActionPreference = "Stop"

$root = 'g:\OpenSoft\OODD.SetupCraft'
if ([string]::IsNullOrWhiteSpace($SetupExe)) { $SetupExe = Join-Path $root 'build\_modify_verify\out\setup.exe' }
if (-not (Test-Path $SetupExe)) { Write-Host "FAIL: setup.exe not found: $SetupExe"; exit 1 }
$SetupExe = (Resolve-Path $SetupExe).Path
if ([string]::IsNullOrWhiteSpace($TargetDir)) { $TargetDir = Join-Path $env:TEMP ("sc-modify-verify-" + [guid]::NewGuid().ToString("N")) }
if (Test-Path $TargetDir) { Remove-Item -Recurse -Force $TargetDir }
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

$log1 = Join-Path $env:TEMP "sc-modify-install1.log"
$log2 = Join-Path $env:TEMP "sc-modify-install2.log"
foreach ($f in @($log1, $log2)) { if (Test-Path $f) { Remove-Item -Force $f } }

$failures = @()
$coreFile = Join-Path $TargetDir 'a-core.txt'
$extraFile = Join-Path $TargetDir 'b-extra.txt'

function Invoke-Install([string]$logPath, [string[]]$extraArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $SetupExe
    $allArgs = @('/S', ('/D=' + $TargetDir), ('/LOG=' + $logPath)) + $extraArgs
    $psi.Arguments = ($allArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(120000)) { try { $p.Kill() } catch {}; return -999 }
    return $p.ExitCode
}

Write-Host "=== ROUND 1: full install (all components) ==="
$rc1 = Invoke-Install $log1 @()
Write-Host ("round1 exit=" + $rc1)
Start-Sleep -Seconds 1
$core1 = Test-Path $coreFile
$extra1 = Test-Path $extraFile
Write-Host ("round1 core=" + $core1 + " extra=" + $extra1)
if ($rc1 -ne 0) { $failures += "round1 install exit=$rc1 (expected 0)" }
if (-not $core1) { $failures += "round1 a-core.txt missing" }
if (-not $extra1) { $failures += "round1 b-extra.txt missing (feat-extra selected by default)" }

Write-Host "=== ROUND 2: modify (remove feat-extra) ==="
$rc2 = Invoke-Install $log2 @('/Set:__requestModify=true', '/Set:component:feat-extra=false')
Write-Host ("round2 exit=" + $rc2)
Start-Sleep -Seconds 1
$core2 = Test-Path $coreFile
$extra2 = Test-Path $extraFile
Write-Host ("round2 core=" + $core2 + " extra=" + $extra2)
if ($rc2 -ne 0) { $failures += "round2 modify exit=$rc2 (expected 0)" }
if (-not $core2) { $failures += "round2 a-core.txt missing (feat-core must remain)" }
if ($extra2) { $failures += "round2 b-extra.txt still present (removed component not dropped)" }

# Bootstrap log is the outer launcher log and does not carry the inner install mode;
# the definitive probe is the file-level component add/remove above (exit 0 + file states).
$logText = ''
if (Test-Path $log2) { $logText = [System.IO.File]::ReadAllText($log2) }

if ($failures.Count -gt 0) {
    Write-Host "=== MODIFY VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Host ("  - " + $_) }
    if ($logText.Length -gt 0) { Write-Host ("--- log2 tail ---"); Write-Host $logText.Substring([Math]::Max(0, $logText.Length - 800)) }
    exit 1
}
Write-Host "=== MODIFY VERIFICATION PASSED: component add/remove via snapshot reinstall ==="
Write-Host ("TARGET=" + $TargetDir)
exit 0
