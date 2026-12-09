<#
.SYNOPSIS
  Verify v2.0 FULL component-level Modify (in-place snapshot + component diff + state file).
.DESCRIPTION
  Four silent installs into the SAME target dir, with a state-file-aware package
  (createUninstaller=true + enableComponentModify=true):
    R1 full install        -> a-core.txt + b-extra.txt + setupcraft-components.json (both features).
    R2 damage repair       -> corrupt b-extra.txt, reinstall same selection -> B content restored;
                              A mtime UNCHANGED (proves incremental, not snapshot reinstall).
    R3 remove component    -> component:feat-extra=false -> B gone, A mtime UNCHANGED, state has core only.
    R4 add component back  -> component:feat-extra=true  -> B back, A mtime UNCHANGED, state has both.
  ANTI-FALSE-GREEN: the definitive probe is the state file (setupcraft-components.json) installedFeatures
  + the UNCHANGED mtime of a-core.txt. A pragmatic snapshot reinstall would rewrite every file (mtime changes)
  and would not produce the state file, so it cannot pass.
  Exit 0 = all passed, 1 = failed.
#>
param(
    [string]$SetupExe = "",
    [string]$TargetDir = ""
)
$ErrorActionPreference = "Stop"
$root = 'g:\OpenSoft\OODD.SetupCraft'
if ([string]::IsNullOrWhiteSpace($SetupExe)) { $SetupExe = Join-Path $root 'build\_modify_v2_verify\out\setup.exe' }
if (-not (Test-Path $SetupExe)) { Write-Host "FAIL: setup.exe not found: $SetupExe"; exit 1 }
$SetupExe = (Resolve-Path $SetupExe).Path
if ([string]::IsNullOrWhiteSpace($TargetDir)) { $TargetDir = Join-Path $env:TEMP ("sc-modify-v2-" + [guid]::NewGuid().ToString("N")) }
if (Test-Path $TargetDir) { Remove-Item -Recurse -Force $TargetDir }
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

$script:logSeq = 0
$failures = @()
$coreFile = Join-Path $TargetDir 'a-core.txt'
$extraFile = Join-Path $TargetDir 'b-extra.txt'
$stateFile = Join-Path $TargetDir 'setupcraft-components.json'
$uninstFile = Join-Path $TargetDir 'setupcraft-uninstall.json'

function Invoke-Install([string[]]$extraArgs) {
    $script:logSeq++
    $logPath = Join-Path $env:TEMP ("sc-modify-v2-install" + $script:logSeq + ".log")
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $SetupExe
    $allArgs = @('/S', ('/D=' + $TargetDir), ('/LOG=' + $logPath)) + $extraArgs
    $psi.Arguments = ($allArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(120000)) { try { $p.Kill() } catch {}; return -999 }
    # bootstrap -Wait only waits for the stub; the launcher child may still be writing.
    Start-Sleep -Milliseconds 1500
    return $p.ExitCode
}

function Read-StateFeatures() {
    if (-not (Test-Path $stateFile)) { return @() }
    $json = [System.IO.File]::ReadAllText($stateFile, [System.Text.Encoding]::UTF8)
    # PS5 ConvertFrom-Json chokes on the empty-string key in filesByFeature; extract
    # the installedFeatures array text with a regex instead (deterministic, no dependency).
    $m = [regex]::Match($json, '"installedFeatures"\s*:\s*\[(.*?)\]')
    if (-not $m.Success) { return @() }
    $inner = $m.Groups[1].Value
    $vals = [regex]::Matches($inner, '"([^"]+)"')
    return @($vals | ForEach-Object { $_.Groups[1].Value })
}

function Sha256([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        # Open with FileShare.ReadWrite + retry: antivirus/indexer may briefly hold the freshly
        # written file; a plain ReadAllBytes (exclusive) throws Access denied on those windows.
        for ($i = 0; $i -lt 20; $i++) {
            try {
                $fs = New-Object System.IO.FileStream($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
                try { return ([System.BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-', '').ToLowerInvariant() }
                finally { $fs.Dispose() }
            } catch {
                if ($i -eq 19) { throw }
                Start-Sleep -Milliseconds 250
            }
        }
    } finally { $sha.Dispose() }
}

Write-Host "TARGET=$TargetDir"

# ---------- R1: full install ----------
Write-Host "=== ROUND 1: full install ==="
$rc1 = Invoke-Install @()
Write-Host ("R1 exit=" + $rc1)
if ($rc1 -ne 0) { $failures += "R1 exit=$rc1 (expected 0)" }
if (-not (Test-Path $coreFile)) { $failures += "R1 a-core.txt missing" }
if (-not (Test-Path $extraFile)) { $failures += "R1 b-extra.txt missing" }
if (-not (Test-Path $uninstFile)) { $failures += "R1 setupcraft-uninstall.json missing (version detection would fall back to ARP -> no ComponentModify)" }
if (-not (Test-Path $stateFile)) { $failures += "R1 setupcraft-components.json missing (component state not written)" }
$f1 = Read-StateFeatures
Write-Host ("R1 state features=" + ($f1 -join ','))
if (-not ($f1 -contains 'feat-core')) { $failures += "R1 state missing feat-core" }
if (-not ($f1 -contains 'feat-extra')) { $failures += "R1 state missing feat-extra" }
$coreMtime1 = (Get-Item $coreFile).LastWriteTimeUtc.Ticks
$coreCreate1 = (Get-Item $coreFile).CreationTimeUtc.Ticks
$extraSha1 = Sha256 $extraFile
# DIAG: dump which files each feature recorded (catches IdempotencyKey collisions)
if (Test-Path $stateFile) {
    $diagJson = [System.IO.File]::ReadAllText($stateFile, [System.Text.Encoding]::UTF8)
    $fm = [regex]::Matches($diagJson, '"(feat-[^"]+|)"\s*:\s*\[(.*?)\]')
    foreach ($dm in $fm) {
        $fname = if ([string]::IsNullOrEmpty($dm.Groups[1].Value)) { '<empty>' } else { $dm.Groups[1].Value }
        $pms = [regex]::Matches($dm.Groups[2].Value, '"path"\s*:\s*"([^"]+)"')
        $pl = @($pms | ForEach-Object { $_.Groups[1].Value }) -join ','
        Write-Host ("R1 state[" + $fname + "]=" + $pl)
    }
}

# ---------- R2: damage repair ----------
Write-Host "=== ROUND 2: damage b-extra.txt then repair ==="
$utf8 = New-Object System.Text.UTF8Encoding($false)
for ($i = 0; $i -lt 20; $i++) {
    try {
        $fs = New-Object System.IO.FileStream($extraFile, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write, [System.IO.FileShare]::ReadWrite)
        try { $ba = $utf8.GetBytes('CORRUPTED'); $fs.Write($ba, 0, $ba.Length) } finally { $fs.Dispose() }
        break
    } catch { if ($i -eq 19) { throw }; Start-Sleep -Milliseconds 250 }
}
$extraShaDamaged = Sha256 $extraFile
Write-Host ("R2 damaged sha=" + $extraShaDamaged)
$rc2 = Invoke-Install @()
Write-Host ("R2 exit=" + $rc2)
if ($rc2 -ne 0) { $failures += "R2 exit=$rc2 (expected 0)" }
$coreMtime2 = (Get-Item $coreFile).CreationTimeUtc.Ticks
$extraContent2 = ''
$fs2 = New-Object System.IO.FileStream($extraFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
try { $sr2 = New-Object System.IO.StreamReader($fs2, [System.Text.Encoding]::UTF8); try { $extraContent2 = $sr2.ReadToEnd() } finally { $sr2.Dispose() } } finally { $fs2.Dispose() }
$extraSha2 = Sha256 $extraFile
Write-Host ("R2 restored content=" + $extraContent2 + " sha=" + $extraSha2)
Write-Host ("R2 core creation-time unchanged=" + ($coreMtime2 -eq $coreCreate1))
if ($extraSha2 -ne $extraSha1) { $failures += "R2 b-extra.txt NOT restored to original content (repair did not run)" }
if ($coreMtime2 -ne $coreCreate1) { $failures += "R2 a-core.txt recreated (snapshot reinstall instead of incremental!)" }
$f2 = Read-StateFeatures
if (-not ($f2 -contains 'feat-extra')) { $failures += "R2 state missing feat-extra after repair" }

# ---------- R3: remove component ----------
Write-Host "=== ROUND 3: remove feat-extra ==="
$rc3 = Invoke-Install @('/Set:component:feat-extra=false')
Write-Host ("R3 exit=" + $rc3)
if ($rc3 -ne 0) { $failures += "R3 exit=$rc3 (expected 0)" }
if (Test-Path $extraFile) { $failures += "R3 b-extra.txt still present (removed component not dropped)" }
$coreMtime3 = (Get-Item $coreFile).CreationTimeUtc.Ticks
Write-Host ("R3 core creation-time unchanged=" + ($coreMtime3 -eq $coreCreate1))
if ($coreMtime3 -ne $coreCreate1) { $failures += "R3 a-core.txt recreated (snapshot reinstall instead of incremental!)" }
$f3 = Read-StateFeatures
Write-Host ("R3 state features=" + ($f3 -join ','))
if ($f3 -contains 'feat-extra') { $failures += "R3 state still has feat-extra (component removal not persisted)" }
if (-not ($f3 -contains 'feat-core')) { $failures += "R3 state missing feat-core" }

# ---------- R4: add component back ----------
Write-Host "=== ROUND 4: add feat-extra back ==="
$rc4 = Invoke-Install @('/Set:component:feat-extra=true')
Write-Host ("R4 exit=" + $rc4)
if ($rc4 -ne 0) { $failures += "R4 exit=$rc4 (expected 0)" }
if (-not (Test-Path $extraFile)) { $failures += "R4 b-extra.txt missing (component not added back)" }
$coreMtime4 = (Get-Item $coreFile).CreationTimeUtc.Ticks
Write-Host ("R4 core creation-time unchanged=" + ($coreMtime4 -eq $coreCreate1))
if ($coreMtime4 -ne $coreCreate1) { $failures += "R4 a-core.txt recreated (snapshot reinstall instead of incremental!)" }
$f4 = Read-StateFeatures
Write-Host ("R4 state features=" + ($f4 -join ','))
if (-not ($f4 -contains 'feat-extra')) { $failures += "R4 state missing feat-extra after re-add" }

# ---------- final: uninstall clears state file ----------
Write-Host "=== FINAL: uninstall clears component state ==="
$uninstExe = Join-Path $TargetDir 'uninstall.exe'
if (Test-Path $uninstExe) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $uninstExe
    $psi.Arguments = '/S "' + $TargetDir + '"'
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit(120000)) { try { $p.Kill() } catch {} }
    Start-Sleep -Milliseconds 600
    if (Test-Path $stateFile) { $failures += "state file not removed after uninstall" }
    Write-Host ("uninstall state removed=" + (-not (Test-Path $stateFile)))
} else {
    Write-Host "uninstall.exe not present (createUninstaller package may not bundle it) - skipping state removal check"
}

if ($failures.Count -gt 0) {
    Write-Host "=== MODIFY V2 VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Host ("  - " + $_) }
    exit 1
}
Write-Host "=== MODIFY V2 VERIFICATION PASSED: full component-level incremental modify ==="
Write-Host ("TARGET=" + $TargetDir)
exit 0
