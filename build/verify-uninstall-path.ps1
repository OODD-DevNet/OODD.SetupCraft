# Verifies the Control Panel "Uninstall" entry points to a real file.
# Regression: template once wrote {InstallDir}\net40\uninstall.exe while the
# payload actually extracts uninstall.exe to {InstallDir} -> Windows showed
# "error while trying to uninstall, may have already been uninstalled".
param([string]$Exe)
$ErrorActionPreference = 'Stop'
function Say-Log([string]$m) { Write-Output $m }
# Smoke install overwrites the real install's ARP entry; snapshot + restore on any exit.
. (Join-Path $PSScriptRoot '_arp_guard.ps1')
$arpSnap = Save-ScArp
trap { Restore-ScArp -Snapshot $arpSnap | Out-Null; throw }
if (-not (Test-Path $Exe)) { throw 'EXE_MISSING' }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
Say-Log ('RESOLVED_EXE=' + $Exe)

$root = Split-Path -Parent $Exe
$target = Join-Path $root '_uninstallpath_target'
if (Test-Path $target) { Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $target -Force | Out-Null
$log = Join-Path $root '_uninstallpath_install.log'

$p = Start-Process -FilePath $Exe -ArgumentList @('/S', ('/D=' + $target), ('/LOG=' + $log)) -PassThru -Wait
Start-Sleep -Milliseconds 1000
Say-Log ('INSTALL_RC=' + $p.ExitCode)
if ($p.ExitCode -ne 0) { throw ('INSTALL_FAILED=' + $p.ExitCode) }

# uninstall.exe must exist at the install root (where the payload extracts it).
$exeAtRoot = Join-Path $target 'uninstall.exe'
if (-not (Test-Path $exeAtRoot)) { throw 'UNINSTALL_EXE_NOT_AT_ROOT' }
Say-Log 'UNINSTALL_EXE_AT_ROOT=OK'

# Read back the HKCU ARP UninstallString for the setupcraft uninstall entry.
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\SetupCraft-Studio'
if (-not (Test-Path $arp)) { throw 'ARP_ENTRY_MISSING' }
$uninstallString = (Get-ItemProperty -LiteralPath $arp -Name UninstallString).UninstallString
Say-Log ('UNINSTALL_STRING=' + $uninstallString)

# Strip surrounding quotes, expand nothing else; our value is a plain path.
$path = $uninstallString.Trim().Trim('"')
if (-not (Test-Path -LiteralPath $path)) {
    throw ('UNINSTALL_STRING_TARGET_MISSING=' + $path)
}
Say-Log 'UNINSTALL_STRING_TARGET_EXISTS=OK'

# DisplayIcon drives the Control Panel list icon; missing => generic document icon.
$displayIcon = (Get-ItemProperty -LiteralPath $arp -Name DisplayIcon -ErrorAction SilentlyContinue).DisplayIcon
Say-Log ('DISPLAY_ICON=' + $displayIcon)
if ([string]::IsNullOrEmpty($displayIcon)) { throw 'DISPLAY_ICON_MISSING' }
$iconPath = $displayIcon.Split(',')[0].Trim().Trim('"')
if (-not (Test-Path -LiteralPath $iconPath)) { throw ('DISPLAY_ICON_TARGET_MISSING=' + $iconPath) }
Say-Log 'DISPLAY_ICON_TARGET_EXISTS=OK'

# The staged uninstall.exe must carry a real icon resource (branded via PeIconWriter).
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class IconProbe {
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
  public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint icons);
}
'@
$iconCount = [IconProbe]::ExtractIconEx($iconPath, -1, $null, $null, 0)
Say-Log ('ICON_COUNT=' + $iconCount)
if ($iconCount -lt 1) { throw 'UNINSTALL_EXE_HAS_NO_ICON' }

# Control Panel columns: Publisher / DisplayVersion / EstimatedSize must be populated.
$props = Get-ItemProperty -LiteralPath $arp
$publisher = $props.Publisher
$dispVer = $props.DisplayVersion
$estSize = $props.EstimatedSize
Say-Log ('PUBLISHER=' + $publisher)
Say-Log ('DISPLAY_VERSION=' + $dispVer)
Say-Log ('ESTIMATED_SIZE_KB=' + $estSize)
if ([string]::IsNullOrEmpty($publisher)) { throw 'ARP_PUBLISHER_MISSING' }
if ([string]::IsNullOrEmpty($dispVer)) { throw 'ARP_DISPLAY_VERSION_MISSING' }
if ($null -eq $estSize -or $estSize -le 0) { throw 'ARP_ESTIMATED_SIZE_MISSING' }

# Control Panel "Change" entry: NoModify=0 and ModifyPath must point to a DURABLE
# setup.exe copy inside the install dir (not the downloaded package the user deletes).
$noModify = $props.NoModify
$modifyPath = $props.ModifyPath
Say-Log ('NO_MODIFY=' + $noModify)
Say-Log ('MODIFY_PATH=' + $modifyPath)
if ($noModify -ne 0) { throw 'ARP_NO_MODIFY_NOT_ZERO' }
if ([string]::IsNullOrEmpty($modifyPath)) { throw 'ARP_MODIFY_PATH_MISSING' }
$parts = $modifyPath.Split('"')
$mPath = $parts[1]
if ($mPath.IndexOf($target, [StringComparison]::OrdinalIgnoreCase) -lt 0) { throw 'MODIFY_PATH_NOT_IN_INSTALL_DIR' }
if (-not (Test-Path -LiteralPath $mPath)) { throw 'MODIFY_PATH_TARGET_MISSING' }
Say-Log 'MODIFY_PATH_DURABLE=OK'

# ModifyPath must carry /D=<original install dir> so the wizard pre-fills the
# original path on Change/Repair (user must not re-pick the install folder).
$dirMatch = [regex]::Match($modifyPath, '/D="([^"]+)"')
if (-not $dirMatch.Success) { throw 'MODIFY_PATH_MISSING_DIR_OVERRIDE' }
$dirArg = $dirMatch.Groups[1].Value
if ($dirArg.IndexOf($target, [StringComparison]::OrdinalIgnoreCase) -lt 0) { throw 'MODIFY_DIR_OVERRIDE_WRONG' }
Say-Log ('MODIFY_DIR_OVERRIDE=' + $dirArg)
Say-Log 'MODIFY_PREFILLS_ORIGINAL_PATH=OK'

# Control Panel "Repair" entry: Windows calls ModifyPath for both Change and Repair;
# NoRepair must be 0 so the Repair button is shown (it reuses the durable ModifyPath).
$noRepair = $props.NoRepair
Say-Log ('NO_REPAIR=' + $noRepair)
if ($noRepair -ne 0) { throw 'ARP_NO_REPAIR_NOT_ZERO' }
Say-Log 'REPAIR_ENTRY_SHOWN=OK'

# Restore the host's ARP entry (real install) or remove the smoke entry we created.
Restore-ScArp -Snapshot $arpSnap | ForEach-Object { Say-Log $_ }
Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $log -Force -ErrorAction SilentlyContinue
Say-Log 'VERIFY_UNINSTALL_PATH=PASS'
