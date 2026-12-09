<#
.SYNOPSIS
  S10 real-machine verification: elevationMode three tiers actually change the PE manifest (ASCII-only).
.DESCRIPTION
  Builds three packages (asInvoker / highestAvailable / requireAdministrator) via sc build, reads the
  stub PE bytes of each setup.exe and asserts requestedExecutionLevel matches the tier. Also runs a
  silent install to a per-user temp dir for each tier to prove the package still functions.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc,$stub,$runtime)) { if (-not (Test-Path $f)) { Write-Output "FATAL missing $f"; exit 1 } }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()
$guid = [guid]::NewGuid().ToString("N").Substring(0,8)

function Read-Level([byte[]]$b) {
    $s = [System.Text.Encoding]::ASCII.GetString($b)
    $i = $s.IndexOf('level="')
    if ($i -lt 0) { return '' }
    $i += 7
    $j = $s.IndexOf('"', $i)
    if ($j -le $i) { return '' }
    return $s.Substring($i, $j - $i).Trim()
}

function Build-Tier([string]$mode, [string]$dir) {
    $payload = Join-Path $dir 'payload.txt'
    [System.IO.File]::WriteAllText($payload, ('ELEV-' + $mode), $utf8)
    $j = @(
        '{',
        '  "schemaVersion": 1,',
        ('  "project": {{ "appName": "S10 Elev Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S10Elev", "createShortcut": false, "createUninstaller": false, "elevationMode": "{0}", "signCertPath": "", "signPassword": "", "signTimestampUrl": "" }},' -f $mode),
        '  "theme": { "preset": "Light" },',
        '  "variables": {},',
        '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],',
        '  "features": [ { "id": "feat", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],',
        '  "actions": [ { "id": "a-copy", "kind": "copyFiles", "feature": "feat", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } } ],',
        '  "hooks": [],',
        '  "payloadSources": [ "' + $payload.Replace('\','\\') + '" ],',
        '  "i18n": {}',
        '}'
    )
    $dir = [System.IO.Path]::GetFullPath($dir)
    $proj = Join-Path $dir 'setupcraft.json'
    [System.IO.File]::WriteAllText($proj, ($j -join "`r`n"), $utf8)
    [System.IO.File]::WriteAllText((Join-Path $env:TEMP 's10-last-input.json'), ($j -join "`r`n"), $utf8)
    & $sc build $proj -o (Join-Path $dir 'out') --stub $stub --runtime $runtime --force > (Join-Path $dir 'build.log') 2>&1
    return ([System.IO.Path]::GetFullPath((Join-Path $dir 'out\setup.exe')))
}

Write-Output "=== S10 elevation three-tier verification ==="
foreach ($mode in @('asInvoker','highestAvailable','requireAdministrator')) {
    $dir = Join-Path $root ("build\_s10_" + $mode + "_" + $guid)
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $setup = Build-Tier $mode $dir
    if (-not (Test-Path $setup)) { $failures += "$mode : setup.exe not built"; continue }

    # read manifest level from stub prefix (first 64KB contains .rsrc manifest)
    $b = [System.IO.File]::ReadAllBytes($setup)
    $n = [Math]::Min(65536, $b.Length)
    $prefix = New-Object byte[] $n
    [Array]::Copy($b, 0, $prefix, 0, $n)
    $level = Read-Level $prefix
    Write-Output ("$mode : setup.exe manifest level = '$level'")
    if ($level -ne $mode) { $failures += "$mode : manifest level is '$level', expected '$mode'" }

    # run silent install to per-user temp dir (no elevation needed) to prove package works
    $target = Join-Path $env:TEMP ("sc-s10-" + $mode + "-" + $guid)
    $p = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $target + '"')) -PassThru -Wait
    $probe = Test-Path (Join-Path $target 'payload.txt')
    Write-Output ("$mode : silent install exit=" + $p.ExitCode + " payloadLanded=" + $probe)
    if ($p.ExitCode -ne 0) { $failures += "$mode : silent install failed $($p.ExitCode)" }
    if (-not $probe) { $failures += "$mode : payload not landed" }
    if (Test-Path $target) { Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== S10 VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== S10 VERIFICATION PASSED: three tiers produce distinct manifests; all packages install ==="
exit 0
