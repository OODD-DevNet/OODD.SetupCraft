# =====================================================================
# SetupCraft real-machine verification: UPGRADE / OVERWRITE install (S04).
# Installs the SAME setup.exe twice into one target dir, asserting the
# second (overwrite) run succeeds, files are intact, and the uninstall
# manifest stays valid. NOTE: this verifies repeated/overwrite install;
# true cross-version upgrade (version detection, downgrade block) is v1.3.
#
# ASCII-only source (PowerShell 5 reads as ANSI). Chinese paths are built
# from code points only if -Scenario ChinesePath is requested.
# =====================================================================
param(
    [string]$SetupExe = "",
    [int]$TimeoutSec = 120
)

$ErrorActionPreference = "Stop"
$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()

if ([string]::IsNullOrWhiteSpace($SetupExe)) {
    $SetupExe = "G:\OpenSoft\OODD.SetupCraft\build\_cli_e2e\setup.exe"
}
if (-not (Test-Path $SetupExe)) { Write-Error "setup.exe not found: $SetupExe"; exit 1 }

$TargetDir = Join-Path $env:TEMP ("sc-upgrade-" + [guid]::NewGuid().ToString("N"))
$bootstrapLog = Join-Path $env:TEMP ("setupcraft-upgrade-bootstrap-" + [guid]::NewGuid().ToString("N") + ".log")
$manifest = Join-Path $TargetDir "setupcraft-uninstall.json"

Write-Host "=== SetupCraft UPGRADE/OVERWRITE verification ==="
Write-Host ("setup.exe : " + $SetupExe)
Write-Host ("target    : " + $TargetDir)

function Invoke-Install {
    param([string]$Label)
    $enc = New-Object System.Text.UTF8Encoding($false)
    $argList = @('/S', ('/D="' + $TargetDir + '"'), ('/LOG="' + $bootstrapLog + '"'))
    $proc = Start-Process -FilePath $SetupExe -ArgumentList $argList -PassThru -Wait -ErrorAction Stop
    Write-Host ("  $Label => bootstrap exit=" + $proc.ExitCode)
    if ($proc.ExitCode -ne 0) { $script:failures += "$Label bootstrap exit $($proc.ExitCode)" }
    # install is async inside launcher; poll for manifest
    $ok = $false
    for ($i = 0; $i -lt $TimeoutSec; $i++) {
        if (Test-Path $manifest) {
            $txt = [System.IO.File]::ReadAllText($manifest, $enc)
            if ($txt -match '"appName"') { $ok = $true; break }
        }
        Start-Sleep -Seconds 1
    }
    if (-not $ok) { $script:failures += "$Label did not produce uninstall manifest" }
    Write-Host ("  $Label => manifest " + $(if ($ok) { 'OK' } else { 'MISSING' }))
}

# First install
Invoke-Install -Label "install#1"
$files1 = 0
if (Test-Path $TargetDir) { $files1 = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue).Count }
Write-Host ("  files after install#1: " + $files1)
if ($files1 -eq 0) { $failures += "install#1 produced no files" }

# Second install (overwrite)
Invoke-Install -Label "install#2"
$files2 = 0
if (Test-Path $TargetDir) { $files2 = @(Get-ChildItem -LiteralPath $TargetDir -Recurse -File -ErrorAction SilentlyContinue).Count }
Write-Host ("  files after install#2: " + $files2)
if ($files2 -lt $files1) { $failures += "overwrite lost files ($files1 -> $files2)" }

# Verify uninstall still works after overwrite
$uninstallExe = Join-Path $TargetDir "uninstall.exe"
if (Test-Path $uninstallExe) {
    $quoted = '"' + $TargetDir + '"'
    try {
        $up = Start-Process -FilePath $uninstallExe -ArgumentList @('/S', $quoted) -PassThru -Wait -ErrorAction Stop
        Write-Host ("  uninstall after overwrite => exit=" + $up.ExitCode)
        if ($up.ExitCode -ne 0) { $failures += "uninstall after overwrite exit $($up.ExitCode)" }
    } catch { $failures += "uninstall after overwrite failed: $($_.Exception.Message)" }
    Start-Sleep -Seconds 2
    if (Test-Path $manifest) { $failures += "manifest still present after uninstall" }
} else {
    $failures += "uninstall.exe missing after overwrite"
}

Write-Host ""
if ($failures.Count -gt 0) {
    Write-Host "=== UPGRADE VERIFICATION FAILED ==="
    foreach ($f in $failures) { Write-Host ("  - " + $f) }
    exit 1
}
Write-Host "=== UPGRADE VERIFICATION PASSED: overwrite + intact files + valid uninstall ==="
exit 0
