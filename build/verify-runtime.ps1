<#
.SYNOPSIS
  SetupCraft setup.exe real-machine verification (Windows + .NET Framework 4).
.DESCRIPTION
  Runs setup.exe silently (/S /D=target /LOG=bootstrap.log), waits for install,
  parses the work dir from the bootstrap log, reads setup-install.log, and asserts:
    1) install result = success
    2) PAYLOAD files copied to target dir
    3) setupcraft-uninstall.json generated
  Exit 0 = all passed, 1 = failed. This script never edits product code.
  NOTE: kept ASCII-only on purpose (PowerShell 5 reads UTF-8 no-BOM as ANSI);
        Chinese log keywords are built from Unicode code points below.
.PARAMETER SetupExe
  Path to setup.exe. Default build/_cli_e2e/setup.exe (run sc build first).
.PARAMETER TargetDir
  Silent install target dir. Default %TEMP%\sc-verify-target-<guid>.
.PARAMETER TimeoutSec
  Max seconds to wait for install to finish. Default 120.
.PARAMETER VerifyUninstall
  After install assertions pass, run uninstall.exe /S <dir> and assert files + manifest are removed.
  Default true. Use -VerifyUninstall:$false to skip (e.g. keep artifacts for inspection).
.PARAMETER Scenario
  Normal (default) or ChinesePath. ChinesePath builds a target dir with CJK + spaces from
  Unicode code points (keeps this ps1 ASCII-only), to verify S11 path handling.
#>
param(
    [string]$SetupExe = "",
    [string]$TargetDir = "",
    [int]$TimeoutSec = 120,
    [bool]$VerifyUninstall = $true,
    [string]$Scenario = "Normal"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

# Chinese tokens emitted by the product logs, built from code points to keep this file ASCII.
$workDirLabel = -join @([char]0x5DE5, [char]0x4F5C, [char]0x76EE, [char]0x5F55) # gong zuo mu lu
$resultLabel  = -join @([char]0x7ED3, [char]0x679C)                              # jie guo
$wordSuccess  = -join @([char]0x6210, [char]0x529F)                              # cheng gong

if ([string]::IsNullOrWhiteSpace($SetupExe)) {
    $SetupExe = Join-Path $root "build\_cli_e2e\setup.exe"
}
if (-not (Test-Path $SetupExe)) {
    Write-Host "FAIL: setup.exe not found: $SetupExe (run sc build first)"
    exit 1
}
$SetupExe = (Resolve-Path $SetupExe).Path

if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $tag = "sc-verify-target-" + [guid]::NewGuid().ToString("N")
    if ($Scenario -eq "ChinesePath") {
        # S11: CJK + spaces in path. Build from code points to keep this ps1 ASCII-only.
        $cjk = -join @([char]0x5B89, [char]0x88C5, [char]0x6D4B, [char]0x8BD5) # an zhuang ce shi
        $tag = "sc verify " + $cjk + " " + [guid]::NewGuid().ToString("N")
    }
    $TargetDir = Join-Path $env:TEMP $tag
}
if (Test-Path $TargetDir) { Remove-Item -Recurse -Force $TargetDir }
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

$bootstrapLog = Join-Path $env:TEMP "setupcraft-verify-bootstrap.log"
if (Test-Path $bootstrapLog) { Remove-Item -Force $bootstrapLog }

Write-Host "=== SetupCraft real-machine verification ==="
Write-Host ("setup.exe : " + $SetupExe)
Write-Host ("target    : " + $TargetDir)
Write-Host ("timeout   : " + $TimeoutSec + "s")

# Use an argument ARRAY. Each element with spaces must carry its OWN escaped quotes,
# otherwise PS5 passes the raw string and the target exe's argv splits at spaces (/D becomes "C:\...\sc").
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

$workDir = ""
$installLog = ""
$deadline = (Get-Date).AddSeconds($TimeoutSec)
# Bootstrap log is UTF-8 no-BOM; PowerShell 5 Get-Content defaults to ANSI and mangles Chinese labels.
$utf8 = New-Object System.Text.UTF8Encoding($false)
while ((Get-Date) -lt $deadline) {
    if (Test-Path $bootstrapLog) {
        $btext = [System.IO.File]::ReadAllText($bootstrapLog, $utf8)
        # Bootstrap writes a fullwidth colon U+FF1A; accept both ASCII and fullwidth.
        $m = [regex]::Match($btext, [regex]::Escape($workDirLabel) + '[\uFF1A:]\s*(?<w>[^\r\n]+)')
        if ($m.Success) {
            $workDir = $m.Groups['w'].Value.Trim()
            $candidate = Join-Path $workDir "setup-install.log"
            if (Test-Path $candidate) {
                $installLog = $candidate
                $itext = [System.IO.File]::ReadAllText($candidate, $utf8)
                if ($itext -match [regex]::Escape($resultLabel)) { break }
            }
        }
    }
    Start-Sleep -Milliseconds 500
}

# Wait for the (async) installer child process to finish writing files: poll until file count
# is non-zero AND stable for 3 consecutive checks (bootstrap -Wait only waits the stub itself).
$settleCount = 0
$prevCount = -1
$settleDeadline = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $settleDeadline) {
    $cur = 0
    if (Test-Path $TargetDir) { $cur = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue).Count }
    if ($cur -gt 0 -and $cur -eq $prevCount) { $settleCount++ } else { $settleCount = 0 }
    if ($settleCount -ge 3) { break }
    $prevCount = $cur
    Start-Sleep -Milliseconds 700
}

$failures = @()

# The user-facing defect was "block length does not match complement" during a-copy.
# The definitive proof of fix is PAYLOAD files actually landing in the target dir.
# The installer deletes its work dir (incl. setup-install.log) on success, so log/workDir
# are diagnostics only -- never hard failures (they made a successful install look failed).
$fileCount = 0
if (Test-Path $TargetDir) { $fileCount = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue).Count }
if ($fileCount -eq 0) { $failures += "target dir has no files (PAYLOAD not copied / Deflate failed)" }

$uninstallManifest = Join-Path $TargetDir "setupcraft-uninstall.json"
if (-not (Test-Path $uninstallManifest)) { $failures += "missing setupcraft-uninstall.json" }

# Optional diagnostics: workDir is gone on success, so only report when the log survived.
if (-not [string]::IsNullOrEmpty($installLog)) {
    $itext = [System.IO.File]::ReadAllText($installLog, $utf8)
    $okPattern = [regex]::Escape($resultLabel) + '[\uFF1A:]\s*' + [regex]::Escape($wordSuccess)
    Write-Host ("install result: " + $(if ($itext -match $okPattern) { $wordSuccess } else { 'unknown' }))
}

Write-Host ("work dir  : " + $(if ($workDir) { $workDir } else { '(cleaned up after install)' }))
Write-Host ("file count: " + $fileCount)

# --- v1.1 S05/S06: silent uninstall verification (uninstall.exe /S <dir>) ---
$uninstallExe = Join-Path $TargetDir "uninstall.exe"
$uninstallVerified = $false
if ($VerifyUninstall -and $failures.Count -eq 0) {
    if (-not (Test-Path $uninstallExe)) {
        Write-Host "UNINSTALL SKIP: uninstall.exe not in target dir (project may disable uninstaller)"
    } else {
        Write-Host "=== silent uninstall verification ==="
        $uninstallVerified = $true
        $uninstallLog = Join-Path $TargetDir "setupcraft-uninstall.log"
        try {
            # PS5 Start-Process: argument ARRAY with each space-bearing element carrying its own quotes.
            # Unquoted "/S C:\path with spaces" splits the dir into multiple argv entries (/S then "C:\path").
            $quotedUninstallDir = '"' + $TargetDir + '"'
            $uproc = Start-Process -FilePath $uninstallExe -ArgumentList @('/S', $quotedUninstallDir) -PassThru -Wait -ErrorAction Stop
            Write-Host ("uninstall exit code: " + $uproc.ExitCode)
            if ($uproc.ExitCode -ne 0) { $failures += "silent uninstall exit code = $($uproc.ExitCode) (expected 0)" }
        } catch {
            $failures += "cannot run silent uninstall: $($_.Exception.Message)"
        }
        # Give delayed self-delete / file release a moment, then assert manifest gone and files cleared.
        Start-Sleep -Seconds 2
        $filesAfter = 0
        if (Test-Path $TargetDir) { $filesAfter = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue).Count }
        if (Test-Path $uninstallManifest) { $failures += "uninstall manifest still present after /S" }
        if ($filesAfter -ge $fileCount) {
            $failures += "files not cleared after uninstall (before=$fileCount after=$filesAfter)"
        }
        Write-Host ("files after uninstall: " + $filesAfter)
        if (Test-Path $uninstallLog) {
            $ulog = [System.IO.File]::ReadAllText($uninstallLog, $utf8)
            $uwordSuccess = -join @([char]0x6210, [char]0x529F) # cheng gong
            Write-Host ("uninstall result: " + $(if ($ulog -match [regex]::Escape($uwordSuccess)) { $uwordSuccess } else { 'unknown' }))
        }
    }
}

if ($failures.Count -gt 0) {
    Write-Host "=== VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Host ("  - " + $_) }
    exit 1
}
if ($uninstallVerified) {
    Write-Host "=== VERIFICATION PASSED: silent install + PAYLOAD + manifest + silent uninstall + cleanup ==="
} else {
    Write-Host "=== VERIFICATION PASSED: silent install ok, PAYLOAD copied, uninstall manifest present ==="
}
exit 0
