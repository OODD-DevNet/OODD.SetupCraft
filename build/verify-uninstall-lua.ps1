# L3 real-machine verification: uninstaller runs on_before_uninstall / on_after_uninstall Lua hooks.
# Scripts use Capability('writeConfig') to create marker files (observable, sandbox-safe).
# Smoke install overwrites real ARP; snapshot + restore on any exit.
$ErrorActionPreference = 'Stop'
function Say($m) { Write-Output $m }
. (Join-Path $PSScriptRoot '_arp_guard.ps1')
$arpSnap = Save-ScArp
trap { Restore-ScArp -Snapshot $arpSnap | Out-Null; Say ('ERROR: ' + $_); throw }
$root = Split-Path -Parent $PSScriptRoot
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
foreach ($f in @($sc, $stub, $runtime)) {
    if (-not (Test-Path -LiteralPath $f)) { throw ('MISSING=' + $f) }
}
$work = Join-Path $root 'build\_unlua_work'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work -Force | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$markerBefore = Join-Path $work 'LUA_BEFORE_UNINSTALL.marker'
$markerAfter  = Join-Path $work 'LUA_AFTER_UNINSTALL.marker'

function To-JsonString([string]$s) {
    $q = [char]34; $bs = [char]92
    $out = $s.Replace([string]$bs, [string]$bs + [string]$bs).Replace([string]$q, [string]$bs + [string]$q)
    $out = $out.Replace("`r", [string]$bs + 'r').Replace("`n", [string]$bs + 'n')
    return [string]$q + $out + [string]$q
}

$capBefore = '{' + '"target":"' + $markerBefore.Replace('\','/') + '","content":"BEFORE"' + '}'
$capAfter  = '{' + '"target":"' + $markerAfter.Replace('\','/')  + '","content":"AFTER"' + '}'
$lua = 'function on_before_uninstall() Capability(''writeConfig'', ' + (To-JsonString $capBefore) + ') end' + "`r`n" +
       'function on_after_uninstall() Capability(''writeConfig'', ' + (To-JsonString $capAfter) + ') end'

$probeFile = Join-Path $work 'unlua-probe.txt'
[System.IO.File]::WriteAllText($probeFile, 'UNLUA-PROBE', $utf8)
$json = @()
$json += '{'
$json += '  "schemaVersion": 1,'
$json += '  "project": { "appName": "UnLua Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "UnLuaProbe", "createShortcut": false, "createUninstaller": true, "enableComponentModify": false, "asInvoker": true, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
$json += '  "theme": { "preset": "Light" },'
$json += '  "variables": {},'
$json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
$json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],'
$json += '  "actions": ['
$json += '    { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } }'
$json += '  ],'
$json += '  "hooks": [],'
$json += '  "scripts": [ { "name": "unlua", "source": ' + (To-JsonString $lua) + ' } ],'
$json += '  "payloadSources": [ "' + $probeFile.Replace('\','\\') + '" ],'
$json += '  "i18n": {}'
$json += '}'
$projPath = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($projPath, ($json -join "`r`n"), $utf8)

$buildLog = Join-Path $work 'build.log'
& $sc build $projPath -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
$setup = Join-Path $work 'out\setup.exe'
if (-not (Test-Path $setup)) { throw ('BUILD_FAILED see ' + $buildLog) }

$targetDir = Join-Path $env:TEMP ('sc-unlua-target-' + [Guid]::NewGuid().ToString('N'))
if (Test-Path $targetDir) { Remove-Item $targetDir -Recurse -Force }
$installLog = Join-Path $work 'install.log'
$p = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $targetDir + '"'), ('/LOG="' + $installLog + '"')) -PassThru -Wait
Start-Sleep -Milliseconds 800
Say ('INSTALL_RC=' + $p.ExitCode)
if ($p.ExitCode -ne 0) { throw ('INSTALL_FAILED=' + $p.ExitCode) }

# Verify SCRIPTS.json persisted into install dir (L3 install-side change)
$persisted = Join-Path $targetDir 'SCRIPTS.json'
if (-not (Test-Path $persisted)) { throw 'SCRIPTS_JSON_NOT_PERSISTED_IN_INSTALL_DIR' }
Say 'SCRIPTS_PERSISTED=OK'

# Uninstall silently -> uninstaller should load persisted SCRIPTS.json + fire both hooks
$uninstaller = Join-Path $targetDir 'uninstall.exe'
if (-not (Test-Path $uninstaller)) { throw 'UNINSTALLER_MISSING' }
$up = Start-Process -FilePath $uninstaller -ArgumentList @('/S', ('"' + $targetDir + '"')) -PassThru -Wait
Start-Sleep -Milliseconds 600
Say ('UNINSTALL_RC=' + $up.ExitCode)
if ($up.ExitCode -ne 0) { throw ('UNINSTALL_FAILED=' + $up.ExitCode) }

$beforeOK = Test-Path $markerBefore
$afterOK  = Test-Path $markerAfter
Say ('BEFORE_UNINSTALL_HOOK=' + $beforeOK)
Say ('AFTER_UNINSTALL_HOOK=' + $afterOK)
if (-not $beforeOK) { throw 'BEFORE_UNINSTALL_HOOK_MISSING' }
if (-not $afterOK)  { throw 'AFTER_UNINSTALL_HOOK_MISSING' }

# Cleanup markers + smoke dirs
foreach ($f in @($markerBefore, $markerAfter)) { if (Test-Path $f) { Remove-Item $f -Force } }
Say 'VERIFY_UNINSTALL_LUA=PASS'
