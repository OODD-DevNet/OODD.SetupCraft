<#
.SYNOPSIS
  Verify v1.3.4 prerequisite payload-release chain end to end (ASCII-only on purpose).
.DESCRIPTION
  Installs setup.exe silently into a fresh target dir. The test project declares a
  prerequisite with PayloadPath=prereq-dep\dep.txt and an installCommand that writes
  dep-marker.txt ONLY IF {PayloadDir}\prereq-dep\dep.txt exists at run time.
  Therefore dep-marker.txt is the definitive end-to-end probe: it appears only when
  the prepare-phase extractFiles released the payload AND the run command's variable
  expanded AND the file was found. Also asserts main install copied payload files.
  Exit 0 = all passed, 1 = failed.
.PARAMETER SetupExe
  Host path to setup.exe.
.PARAMETER TargetDir
  Silent install target dir. Default %TEMP%\sc-prereq-verify-<guid>.
.PARAMETER TimeoutSec
  Max seconds to wait for dep-marker.txt. Default 120.
#>
param(
    [string]$SetupExe = "",
    [string]$TargetDir = "",
    [int]$TimeoutSec = 120
)
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($SetupExe)) {
    Write-Host "FAIL: -SetupExe is required"
    exit 1
}
if (-not (Test-Path $SetupExe)) {
    Write-Host "FAIL: setup.exe not found: $SetupExe"
    exit 1
}
$SetupExe = (Resolve-Path $SetupExe).Path

if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path $env:TEMP ("sc-prereq-verify-" + [guid]::NewGuid().ToString("N"))
}
if (Test-Path $TargetDir) { Remove-Item -Recurse -Force $TargetDir }
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

$bootstrapLog = Join-Path $env:TEMP "sc-prereq-bootstrap.log"
if (Test-Path $bootstrapLog) { Remove-Item -Force $bootstrapLog }

Write-Host "=== v1.3.4 prerequisite payload-release verification ==="
Write-Host ("setup.exe : " + $SetupExe)
Write-Host ("target    : " + $TargetDir)

$quotedDir = '/D="' + $TargetDir + '"'
$quotedLog = '/LOG="' + $bootstrapLog + '"'
$argList = @('/S', $quotedDir, $quotedLog)
try {
    $proc = Start-Process -FilePath $SetupExe -ArgumentList $argList -PassThru -Wait -ErrorAction Stop
    Write-Host ("bootstrap exit code: " + $proc.ExitCode)
} catch {
    Write-Host ("FAIL: cannot start setup.exe: " + $_.Exception.Message)
    exit 1
}

# Poll until dep-marker.txt appears (installer child process is async relative to stub).
$marker = Join-Path $TargetDir "dep-marker.txt"
$deadline = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $deadline) {
    if (Test-Path $marker) { break }
    Start-Sleep -Milliseconds 500
}

$failures = @()
if (-not (Test-Path $marker)) {
    $failures += "dep-marker.txt NOT created: prepare extract or run command did not find prereq-dep\dep.txt"
} else {
    $content = [System.IO.File]::ReadAllText($marker)
    if ($content -notmatch "PREREQ-DEP-EXTRACTED") {
        $failures += "dep-marker.txt has unexpected content: " + $content.Trim()
    } else {
        Write-Host "dep-marker : PREREQ-DEP-EXTRACTED (prerequisite payload found at run time)"
    }
}

$fileCount = 0
if (Test-Path $TargetDir) { $fileCount = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue).Count }
if ($fileCount -eq 0) {
    $failures += "target dir has no files (main install / PAYLOAD copy failed)"
} else {
    Write-Host ("main files : " + $fileCount + " landed in target dir")
}

if (Test-Path $bootstrapLog) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $btext = [System.IO.File]::ReadAllText($bootstrapLog, $utf8)
    if ($btext.Length -gt 0) { Write-Host ("bootstrap.log size: " + $btext.Length) }
}

if ($failures.Count -gt 0) {
    Write-Host "=== PREREQ VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Host ("  - " + $_) }
    exit 1
}
Write-Host "=== PREREQ VERIFICATION PASSED: prepare extract + run variable + main install ==="
exit 0
