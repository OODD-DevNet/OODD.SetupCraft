<#
.SYNOPSIS
  Drive v1.3.4 prerequisite verification on the VMware VM via WinRM (ASCII-only).
.DESCRIPTION
  Copies the prerequisite test setup.exe + verify-prereq.ps1 to the VM, runs the
  end-to-end check remotely, and prints the result. Reuses the scadmin credential
  and VM IP from run-vm-matrix.ps1.
#>
param(
    [string]$VmIp = "192.168.1.18",
    [string]$User = "scadmin",
    [string]$Password = "ScTest123!",
    [string]$SetupExe = ""
)
$ErrorActionPreference = "Continue"

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SetupExe)) {
    $SetupExe = Join-Path $root "build\_prereq_verify\out\setup.exe"
}
if (-not (Test-Path $SetupExe)) { Write-Output "FATAL: setup.exe not found: $SetupExe"; exit 1 }

# 0. connectivity preflight
Write-Output "=== 0. Preflight ping + WinRM ==="
$ping = Test-Connection -ComputerName $VmIp -Count 1 -Quiet -ErrorAction SilentlyContinue
Write-Output ("PING=" + $(if ($ping) { "OK" } else { "FAIL" }))

$sec = ConvertTo-SecureString $Password -AsPlainText -Force
$cred = New-Object System.Management.Automation.PSCredential($User, $sec)
$vmWork = "C:\Users\$User\sc-prereq-verify"

try {
    $session = New-PSSession -ComputerName $VmIp -Credential $cred -Authentication Negotiate -ErrorAction Stop
    Write-Output ("SESSION=OK Id=" + $session.Id)
} catch {
    Write-Output ("SESSION=FAIL " + $_.Exception.Message)
    exit 1
}

try {
    Write-Output "=== 1. VM info ==="
    Invoke-Command -Session $session -ScriptBlock {
        [PSCustomObject]@{
            Computer = $env:COMPUTERNAME
            User = [Security.Principal.WindowsIdentity]::GetCurrent().Name
            OS = (Get-CimInstance Win32_OperatingSystem).Caption
        } | ConvertTo-Json -Compress
    }

    Write-Output "=== 2. Prepare work dir + copy artifacts ==="
    Invoke-Command -Session $session -ScriptBlock {
        param($dir)
        if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    } -ArgumentList $vmWork
    Copy-Item -ToSession $session -Path $SetupExe -Destination (Join-Path $vmWork "setup.exe") -Force
    Copy-Item -ToSession $session -Path (Join-Path $PSScriptRoot "verify-prereq.ps1") -Destination (Join-Path $vmWork "verify-prereq.ps1") -Force
    Write-Output "COPY=OK"

    Write-Output "=== 3. Run prerequisite verification on VM ==="
    Invoke-Command -Session $session -ScriptBlock {
        param($dir)
        Set-Location $dir
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dir "verify-prereq.ps1") -SetupExe (Join-Path $dir "setup.exe") -TimeoutSec 90 2>&1
        $out | ForEach-Object { Write-Output ("VM| " + $_) }
        Write-Output ("VM_PREREQ_RC=" + $LASTEXITCODE)
    } -ArgumentList $vmWork
} finally {
    Remove-PSSession $session
    Write-Output "SESSION_CLOSED"
}
Write-Output "=== DONE ==="
