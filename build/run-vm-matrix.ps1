<#
.SYNOPSIS
  Drive SetupCraft real-machine verification on a VMware VM via WinRM.
.DESCRIPTION
  Host-side orchestrator (ASCII-only). Copies setup.exe + verify scripts to the VM,
  runs the P0 scenarios remotely, and collects results. Uses scadmin credential.
  Prereq (host): WinRM service running + TrustedHosts contains the VM IP.
  Prereq (VM): WinRM enabled + firewall allows + scadmin account with password.
.PARAMETER VmIp
  VM IP address. Default 192.168.1.18.
.PARAMETER User / Password
  VM admin credential. Defaults scadmin / ScTest123!.
.PARAMETER SetupExe
  Host path to setup.exe. Default <repo>\dist\setup.exe.
.PARAMETER Scenarios
  Comma-separated: Normal,ChinesePath,Upgrade,Resume. Default all.
#>
param(
    [string]$VmIp = "192.168.1.18",
    [string]$User = "scadmin",
    [string]$Password = "ScTest123!",
    [string]$SetupExe = "",
    [string]$Scenarios = "Normal,ChinesePath"
)
$ErrorActionPreference = "Continue"

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SetupExe)) { $SetupExe = Join-Path $root "dist\setup.exe" }
if (-not (Test-Path $SetupExe)) { Write-Output "FATAL: setup.exe not found: $SetupExe"; exit 1 }

$sec = ConvertTo-SecureString $Password -AsPlainText -Force
$cred = New-Object System.Management.Automation.PSCredential($User, $sec)
$vmWork = "C:\Users\$User\sc-vm-verify"

function New-Session {
    try {
        $s = New-PSSession -ComputerName $VmIp -Credential $cred -Authentication Negotiate -ErrorAction Stop
        Write-Host ("SESSION=OK Id=" + $s.Id)
        return $s
    } catch {
        Write-Host ("SESSION=FAIL " + $_.Exception.Message)
        return $null
    }
}

$session = New-Session
if ($null -eq $session) { exit 1 }

try {
    Write-Output "=== 0. VM info ==="
    Invoke-Command -Session $session -ScriptBlock {
        [PSCustomObject]@{
            Computer = $env:COMPUTERNAME
            User = [Security.Principal.WindowsIdentity]::GetCurrent().Name
            OS = (Get-CimInstance Win32_OperatingSystem).Caption
        } | ConvertTo-Json -Compress
    }

    Write-Output "=== 1. Prepare VM work dir + copy artifacts ==="
    Invoke-Command -Session $session -ScriptBlock {
        param($dir)
        if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    } -ArgumentList $vmWork
    Copy-Item -ToSession $session -Path $SetupExe -Destination (Join-Path $vmWork "setup.exe") -Force
    $scripts = @("verify-runtime.ps1", "verify-upgrade.ps1", "verify-resume.ps1")
    foreach ($s in $scripts) {
        Copy-Item -ToSession $session -Path (Join-Path $PSScriptRoot $s) -Destination (Join-Path $vmWork $s) -Force
    }
    Write-Output "COPY=OK"

    $scList = $Scenarios.Split(',')
    foreach ($sc in $scList) {
        $sc = $sc.Trim()
        Write-Output "=== SCENARIO $sc ==="
        switch ($sc) {
            "Normal" {
                Invoke-Command -Session $session -ScriptBlock {
                    param($dir)
                    Set-Location $dir
                    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dir "verify-runtime.ps1") -SetupExe (Join-Path $dir "setup.exe") 2>&1
                    $out | ForEach-Object { Write-Output ("NORMAL| " + $_) }
                    Write-Output ("SCENARIO_NORMAL_RC=" + $LASTEXITCODE)
                } -ArgumentList $vmWork
            }
            "ChinesePath" {
                Invoke-Command -Session $session -ScriptBlock {
                    param($dir)
                    Set-Location $dir
                    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dir "verify-runtime.ps1") -SetupExe (Join-Path $dir "setup.exe") -Scenario ChinesePath 2>&1
                    $out | ForEach-Object { Write-Output ("CHINESE| " + $_) }
                    Write-Output ("SCENARIO_CHINESE_RC=" + $LASTEXITCODE)
                } -ArgumentList $vmWork
            }
            default { Write-Output ("SCENARIO_UNKNOWN=" + $sc) }
        }
    }
} finally {
    Remove-PSSession $session
    Write-Output "SESSION_CLOSED"
}
Write-Output "=== DONE ==="
