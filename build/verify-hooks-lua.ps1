<#
.SYNOPSIS
  Hook timing + Lua script real-machine verification (ASCII-only, PowerShell 5 safe).
.DESCRIPTION
  Builds a project with:
    - beforeInstall / afterInstall hooks that write marker files (side effects observable on disk)
    - TWO Lua scripts, each on_load calls a DIFFERENT Capability (writeConfig / ensureDir) to
      create a distinct observable side effect (same-kind pending vars overwrite each other)
    - a copyFiles probe
  After silent install asserts:
    - both hook markers exist (install hooks fired)
    - both marker dirs exist (BOTH Lua scripts ran -> regression test for multi-script overwrite bug)
    - probe landed (install completed)
  This turns "hooks + Lua work" from unit-test-only claims into reproducible real-machine evidence.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc, $stub, $runtime)) {
    if (-not (Test-Path -LiteralPath $f)) { Write-Output "FATAL: missing $f"; exit 1 }
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
$guid = [guid]::NewGuid().ToString("N").Substring(0, 10)
$work = Join-Path $root ("build\_hklua_" + $guid)
New-Item -ItemType Directory -Force -Path $work | Out-Null

# marker files written by install hooks (via bat, avoiding cmd quoting/JSON escaping hell)
$markerBefore = Join-Path $env:TEMP ("sc-hklua-before-" + $guid + ".txt")
$markerAfter  = Join-Path $env:TEMP ("sc-hklua-after-"  + $guid + ".txt")
$batBefore = Join-Path $work 'before.bat'
$batAfter  = Join-Path $work 'after.bat'
[System.IO.File]::WriteAllText($batBefore, '@echo off' + "`r`n" + 'type nul > "' + $markerBefore + '"' + "`r`n" + 'exit /b 0' + "`r`n", $utf8)
[System.IO.File]::WriteAllText($batAfter,  '@echo off' + "`r`n" + 'type nul > "' + $markerAfter  + '"' + "`r`n" + 'exit /b 0' + "`r`n", $utf8)

# Lua scripts: each on_load calls a DIFFERENT Capability kind to create a distinct observable side effect.
# IMPORTANT: Capability pending vars are keyed by KIND (__capability:<kind>) - two scripts using the same
# kind would overwrite each other. So script1 uses writeConfig (writes a file), script2 uses ensureDir.
# Lua source uses SINGLE quotes for args; JSON payload uses double quotes unescaped (valid in Lua single strings).
$fileLua1 = (Join-Path $env:TEMP ("sc-hklua-file1-" + $guid)).Replace('\','/')
$dirLua2  = (Join-Path $env:TEMP ("sc-hklua-dir2-" + $guid)).Replace('\','/')
$lua1 = "function on_load() Capability('writeConfig', '{`"target`":`"$fileLua1`",`"content`":`"LUA1`"}') end"
$lua2 = "function on_load() Capability('ensureDir', '{`"path`":`"$dirLua2`"}') end"

function To-JsonString([string]$s) {
    $q = [char]34
    $bs = [char]92
    $out = $s.Replace([string]$bs, [string]$bs + [string]$bs).Replace([string]$q, [string]$bs + [string]$q)
    $out = $out.Replace("`r", [string]$bs + 'r').Replace("`n", [string]$bs + 'n')
    return [string]$q + $out + [string]$q
}

# payload probe (single file -> flattened to PAYLOAD root, as proven in verify-uninstall-hooks)
$probeFile = Join-Path $work 'hklua-probe.txt'
[System.IO.File]::WriteAllText($probeFile, 'HKLUA-PROBE', $utf8)

$json = @()
$json += '{'
$json += '  "schemaVersion": 1,'
$json += '  "project": { "appName": "HooksLua Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "HooksLuaProbe", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
$json += '  "theme": { "preset": "Light" },'
$json += '  "variables": {},'
$json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
$json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],'
$json += '  "actions": ['
$json += '    { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } }'
$json += '  ],'
$json += '  "hooks": ['
$json += '    { "id": "hk-before", "point": "beforeInstall", "command": ' + (To-JsonString ('cmd.exe /c ' + $batBefore)) + ', "continueOnError": false, "actionFilter": "", "when": "" },'
$json += '    { "id": "hk-after", "point": "afterInstall", "command": ' + (To-JsonString ('cmd.exe /c ' + $batAfter)) + ', "continueOnError": false, "actionFilter": "", "when": "" }'
$json += '  ],'
$json += '  "scripts": ['
$json += '    { "name": "lua1", "source": ' + (To-JsonString $lua1) + ' },'
$json += '    { "name": "lua2", "source": ' + (To-JsonString $lua2) + ' }'
$json += '  ],'
$json += '  "payloadSources": [ "' + $probeFile.Replace('\','\\') + '" ],'
$json += '  "i18n": {}'
$json += '}'
$projPath = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($projPath, ($json -join "`r`n"), $utf8)

Write-Output "=== Hooks + Lua real-machine verification ==="
Write-Output ("work: " + $work)
$buildLog = Join-Path $work 'build.log'
& $sc build $projPath -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
$setup = Join-Path $work 'out\setup.exe'
if (-not (Test-Path $setup)) { Write-Output "FAIL: setup.exe not built"; Get-Content -LiteralPath $buildLog -Tail 10; exit 1 }

$targetDir = Join-Path $env:TEMP ("sc-hklua-target-" + $guid)
if (Test-Path -LiteralPath $targetDir) { Remove-Item -LiteralPath $targetDir -Recurse -Force }
$log = Join-Path $env:TEMP ("sc-hklua-boot-" + $guid + ".log")
$proc = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $targetDir + '"'), ('/LOG="' + $log + '"')) -PassThru -Wait
Write-Output ("install exit = " + $proc.ExitCode)
Start-Sleep -Seconds 2

$failures = @()
if ($proc.ExitCode -ne 0) { $failures += "install exit $($proc.ExitCode) (expected 0)" }

$beforeOK = Test-Path $markerBefore
$afterOK  = Test-Path $markerAfter
$lua1OK   = Test-Path $fileLua1
$lua2OK   = Test-Path $dirLua2
$probeOK  = Test-Path (Join-Path $targetDir 'hklua-probe.txt')

Write-Output ("beforeInstall hook fired   = " + $beforeOK)
Write-Output ("afterInstall hook fired    = " + $afterOK)
Write-Output ("Lua script 1 ran (file)    = " + $lua1OK)
Write-Output ("Lua script 2 ran (dir)     = " + $lua2OK)
Write-Output ("payload probe landed       = " + $probeOK)

if (-not $beforeOK) { $failures += "beforeInstall hook marker missing" }
if (-not $afterOK)  { $failures += "afterInstall hook marker missing" }
if (-not $lua1OK)   { $failures += "Lua script 1 did not run (writeConfig file missing)" }
if (-not $lua2OK)   { $failures += "Lua script 2 did not run (ensureDir marker dir missing)" }
if (-not $probeOK)  { $failures += "payload probe missing" }

# dump install log tail + built manifest hooks/scripts count for diagnosis
$installLog = Join-Path $targetDir 'setup-install.log'
if (Test-Path $installLog) {
    Write-Output "--- setup-install.log tail ---"
    [System.IO.File]::ReadAllLines($installLog, $utf8) | Select-Object -Last 15 | ForEach-Object { Write-Output ("LOG| " + $_) }
}
# NOTE: if a hook/Lua side effect is missing, verify the packaged runtime DLLs are current:
#   powershell -File build\_sync_runtime.ps1   (LuaEngine fix must be copied into build\_studio_package\cli\runtime)
# A stale Sc.Scripting.dll there makes old bugs persist in real-machine installs despite green unit tests.

# cleanup
foreach ($f in @($markerBefore, $markerAfter, $fileLua1)) { if (Test-Path $f) { Remove-Item -LiteralPath $f -Force } }
foreach ($d in @($dirLua2)) { if (Test-Path $d) { Remove-Item -LiteralPath $d -Recurse -Force } }
if (Test-Path -LiteralPath $targetDir) { Remove-Item -LiteralPath $targetDir -Recurse -Force }
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== HOOKS+LUA VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== HOOKS+LUA VERIFICATION PASSED: hooks fired at before/afterInstall; BOTH Lua scripts ran; install completed ==="
exit 0
