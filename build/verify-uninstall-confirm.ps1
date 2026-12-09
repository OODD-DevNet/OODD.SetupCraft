<#
.SYNOPSIS
  Verify uninstall confirmation: (1) ARP QuietUninstallString has NO /S (so control panel
  uninstall goes through the confirmation dialog); (2) non-silent uninstall.exe does NOT
  delete files until the user confirms (we launch it, then kill it while the dialog is up).
  Silent /S path is covered by existing verify-runtime.ps1 (zero regression).
#>
$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$setup = Join-Path $root 'build\_modify_v2_verify\out\setup.exe'
if (-not (Test-Path $setup)) { Write-Host "FAIL: setup.exe missing"; exit 1 }

$failures = @()
$target = Join-Path $env:TEMP ("sc-uninst-confirm-" + [guid]::NewGuid().ToString("N"))
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Force -Path $target | Out-Null

function Invoke-Setup([string[]]$args2) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $setup
    $psi.Arguments = ((@('/S', ('/D=' + $target)) + $args2) | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(120000)) { try { $p.Kill() } catch {}; return -999 }
    Start-Sleep -Milliseconds 1200
    return $p.ExitCode
}

Write-Host "=== STEP 1: silent install to create ARP entry ==="
$rc = Invoke-Setup @()
Write-Host ("install exit=" + $rc)
if ($rc -ne 0) { $failures += "install exit=$rc" }
$uninst = Join-Path $target 'uninstall.exe'
if (-not (Test-Path $uninst)) { $failures += "uninstall.exe missing"; $failures | ForEach-Object { Write-Host $_ }; exit 1 }

Write-Host "=== STEP 2: check ARP QuietUninstallString ==="
$appName = 'SetupCraft Studio'
$arpPath = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + $appName
$quiet = ''
$modifyPath = ''
if (Test-Path $arpPath) {
    $props = Get-ItemProperty -Path $arpPath
    $quiet = [string]$props.QuietUninstallString
    $modifyPath = [string]$props.ModifyPath
    Write-Host ("QuietUninstallString=" + $quiet)
}
if ($quiet -match '/S') { $failures += "QuietUninstallString still has /S (control-panel uninstall would be silent)" }
if ([string]::IsNullOrEmpty($quiet)) { $failures += "QuietUninstallString missing" }

Write-Host "=== STEP 3: non-silent uninstall.exe must NOT delete before confirmation ==="
# Launch uninstall.exe with NO /S. It should show a modal Yes/No dialog and block.
# We wait 2s, verify a-core.txt still exists (dialog is up, nothing deleted), then kill it.
$coreFile = Join-Path $target 'a-core.txt'
$before = Test-Path $coreFile
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $uninst
$psi.Arguments = '"' + $target + '"'
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $false
$p = [System.Diagnostics.Process]::Start($psi)
Start-Sleep -Seconds 3
$stillThere = Test-Path $coreFile
$hasExited = $p.HasExited
Write-Host ("before=" + $before + " stillThere=" + $stillThere + " processExited=" + $hasExited)
if (-not $stillThere) { $failures += "a-core.txt deleted WITHOUT user confirmation (dialog did not block!)" }
try { if (-not $p.HasExited) { $p.Kill() } } catch {}

if ($failures.Count -gt 0) {
    Write-Host "=== UNINSTALL CONFIRM VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Host ("  - " + $_) }
    exit 1
}
Write-Host "=== UNINSTALL CONFIRM VERIFICATION PASSED ==="
Write-Host ("TARGET=" + $target)
exit 0
