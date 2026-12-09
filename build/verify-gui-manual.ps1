<#
.SYNOPSIS
  S01 real-machine verification: launch interactive wizard for the USER to click, then verify
  the install landed (ASCII-only; no UIA automation -- user drives the GUI).
.DESCRIPTION
  Builds a fresh package, launches setup.exe interactively with a fixed /D target dir, writes
  WAITING status, then polls for payload.txt in the target dir. The user clicks Next -> Install
  -> Finish in the wizard; once payload.txt appears, writes PASS. Verifies the full GUI path.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$status = Join-Path $root 'build\_s01_manual_status.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)
function S([string]$m) { [System.IO.File]::WriteAllText($status, $m, $utf8); Write-Output $m }

try {
    $sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
    $stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
    $runtime = Join-Path $root 'build\_studio_package\cli\runtime'
    foreach ($f in @($sc,$stub,$runtime)) { if (-not (Test-Path $f)) { throw "missing $f" } }

    $guid = [guid]::NewGuid().ToString("N").Substring(0,8)
    $work = Join-Path $root ("build\_s01m_" + $guid)
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $payload = Join-Path $work 'payload.txt'
    [System.IO.File]::WriteAllText($payload, ('GUI-MANUAL-' + $guid), $utf8)
    $target = Join-Path $env:TEMP ("sc-s01-manual-" + $guid)

    $lines = @(
        '{',
        '  "schemaVersion": 1,',
        '  "project": { "appName": "S01 Gui Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "S01Gui", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },',
        '  "theme": { "preset": "Light" },',
        '  "variables": {},',
        '  "pages": [ { "id": "welcome", "title": "Welcome", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],',
        '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],',
        '  "actions": [ { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } } ],',
        '  "hooks": [],',
        '  "payloadSources": [ "' + $payload.Replace('\','\\') + '" ],',
        '  "i18n": {}',
        '}'
    )
    $proj = Join-Path $work 'setupcraft.json'
    [System.IO.File]::WriteAllText($proj, ($lines -join "`r`n"), $utf8)
    $buildLog = Join-Path $work 'build.log'
    & $sc build $proj -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
    $setup = Join-Path $work 'out\setup.exe'
    if (-not (Test-Path $setup)) { throw "setup not built`n$(Get-Content $buildLog -Raw)" }
    $setupCopy = Join-Path $env:TEMP ("s01m-" + $guid + ".exe")
    Copy-Item $setup $setupCopy -Force

    S ("LAUNCHING|target=" + $target + "|guid=" + $guid)
    $boot = Start-Process -FilePath $setupCopy -ArgumentList @('/D="' + $target + '"') -PassThru

    # Wait for user to click through. Poll up to 5 minutes.
    $deadline = (Get-Date).AddMinutes(5)
    $probe = Join-Path $target 'payload.txt'
    while ((Get-Date) -lt $deadline) {
        if (Test-Path -LiteralPath $probe) {
            $content = [System.IO.File]::ReadAllText($probe, $utf8)
            if ($content -match ('GUI-MANUAL-' + $guid)) {
                S ("PASS|payload landed at " + $probe + "|content=" + $content)
                # leave target dir in place as evidence
                exit 0
            }
        }
        Start-Sleep -Seconds 2
    }
    S ("TIMEOUT|no payload after 5 min, target=" + $target)
    exit 1
}
catch {
    S ("ERROR|" + $_.Exception.Message)
    exit 1
}
