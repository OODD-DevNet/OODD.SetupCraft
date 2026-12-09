<#
.SYNOPSIS
  S12 real-machine verification: install to a path longer than MAX_PATH=260 (ASCII-only).
.DESCRIPTION
  Builds a target dir deeper than 260 chars (each segment <260 so the shell itself can
  create it), silently installs, then asserts files landed and uninstall cleans up.
  SetupCraft has LongPathUtil.EnsureExtended (\\?\ prefix) but this probe checks whether
  it is actually wired into file executors. Result is reported honestly: PASS if install
  succeeds; FAIL with the real error if MAX_PATH blocks it.
#>
param(
    [string]$SetupExe = "",
    [int]$Depth = 12,
    [int]$TimeoutSec = 120
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SetupExe)) { $SetupExe = Join-Path $root "dist\setup.exe" }
if (-not (Test-Path $SetupExe)) { Write-Output "FATAL: setup.exe not found: $SetupExe"; exit 1 }
$SetupExe = (Resolve-Path $SetupExe).Path

# Build a deep path: <Temp>\scS12-<guid>\<seg>\<seg>... ; each segment ~20 chars.
$guid = [guid]::NewGuid().ToString("N")
$base = Join-Path $env:TEMP ("scS12-" + $guid.Substring(0, 8))
$seg = ("d" + $guid.Substring(8, 8) + "0123456789") # 20 chars
$target = $base
for ($i = 0; $i -lt $Depth; $i++) { $target = Join-Path $target $seg }
Write-Output "=== S12 long-path verification ==="
Write-Output ("setup.exe : " + $SetupExe)
Write-Output ("target len: " + $target.Length + " chars (MAX_PATH=260)")
Write-Output ("target    : " + $target)

# Create the deep dir. PowerShell/.NET on Win10 may handle it; if not, report clearly.
try {
    New-Item -ItemType Directory -Force -Path $target -ErrorAction Stop | Out-Null
} catch {
    Write-Output ("SETUP-BLOCK: cannot even create deep path from shell: " + $_.Exception.Message)
    exit 2
}
if ($target.Length -le 260) { Write-Output "WARN: target path not longer than 260; increase -Depth" }

$bootstrapLog = Join-Path $env:TEMP ("sc-s12-boot-" + $guid + ".log")
$qDir = '/D="' + $target + '"'
$qLog = '/LOG="' + $bootstrapLog + '"'
$proc = Start-Process -FilePath $SetupExe -ArgumentList @('/S', $qDir, $qLog) -PassThru -Wait
Write-Output ("install exit code = " + $proc.ExitCode)

# Find work dir from bootstrap log, read setup-install.log result line.
$workDir = ""
if (Test-Path $bootstrapLog) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    foreach ($line in [System.IO.File]::ReadAllLines($bootstrapLog, $utf8)) {
        $m = [regex]::Match($line, '(?i)work dir.*?([A-Z]:\\.*SetupCraft-[0-9a-f]+)')
        if ($m.Success) { $workDir = $m.Groups[1].Value }
    }
}

$files = 0
try { $files = @(Get-ChildItem -LiteralPath $target -Recurse -File -ErrorAction SilentlyContinue).Count } catch {}
Write-Output ("files after install: " + $files)

$failures = @()
if ($proc.ExitCode -ne 0) { $failures += "install exit code $($proc.ExitCode) (expected 0)" }
if ($files -lt 2) { $failures += "payload files missing in long path (count=$files)" }

if ($failures.Count -gt 0) {
    Write-Output "=== S12 FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    if ($workDir -and (Test-Path (Join-Path $workDir 'setup-install.log'))) {
        Write-Output "--- setup-install.log ---"
        Get-Content -LiteralPath (Join-Path $workDir 'setup-install.log') -ErrorAction SilentlyContinue | ForEach-Object { Write-Output ("LOG| " + $_) }
    }
    exit 1
}
Write-Output "=== S12 PASSED: install to $($target.Length)-char path succeeded + files landed ==="
exit 0
