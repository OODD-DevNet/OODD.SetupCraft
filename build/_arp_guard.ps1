# Shared ARP guard for verification scripts: a smoke install writes the same ARP id
# (SetupCraft-Studio) as a real install and would otherwise overwrite / leave behind
# a stale entry pointing at a deleted smoke dir -> Control Panel "may have been uninstalled".
$script:ScArpPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\SetupCraft-Studio'

function Save-ScArp {
    $snap = New-Object PSObject -Property @{ Existed = $false; Values = @{} }
    if (Test-Path -LiteralPath $script:ScArpPath) {
        $item = Get-Item -LiteralPath $script:ScArpPath -ErrorAction SilentlyContinue
        if ($item) {
            $u = [string]$item.GetValue('UninstallString', '')
            $loc = [string]$item.GetValue('InstallLocation', '')
            # A leftover from a previous crashed smoke run is not a real install:
            # treat as absent so Restore removes it instead of restoring a stale entry.
            $isSmoke = ($u -match '_release_smoke|_uninstallpath_target') -or ($loc -match '_release_smoke|_uninstallpath_target')
            if (-not $isSmoke) {
                $snap.Existed = $true
                foreach ($name in $item.GetValueNames()) {
                    $snap.Values[$name] = @{ V = $item.GetValue($name); K = $item.GetValueKind($name) }
                }
            }
        }
    }
    return $snap
}

function Restore-ScArp {
    param([Parameter(Mandatory = $true)]$Snapshot)
    if (Test-Path -LiteralPath $script:ScArpPath) {
        Remove-Item -LiteralPath $script:ScArpPath -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($Snapshot.Existed) {
        $key = New-Item -Path $script:ScArpPath -Force
        foreach ($name in $Snapshot.Values.Keys) {
            $e = $Snapshot.Values[$name]
            $key.SetValue($name, $e.V, $e.K)
        }
    }
    Write-Output ('ARP_RESTORED=' + $Snapshot.Existed)
}
