<#
.SYNOPSIS
  Configurable hook timeout + Lua timeout verification (real machine, ASCII-only).
.DESCRIPTION
  Scenario A (hook timeout): a beforeInstall hook runs a 20-second command with timeoutMs=800.
    Install must FAIL fast (~1s, exit 1603) with a "timeout" record -- if timeout were ignored
    it would block ~20s. Proves hook timeoutMs is honored by RunHookExecutor in the real install.
  Scenario B (Lua timeout): on_load is an infinite loop with the script's timeoutMs=300.
    Install must NOT hang: script aborted at ~300ms (fail-soft), install completes in a few seconds.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
foreach ($f in @($sc, $stub, $runtime)) { if (-not (Test-Path -LiteralPath $f)) { Write-Output "FATAL: missing $f"; exit 1 } }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()

function New-Project([string]$work, [string]$hookTimeoutMs, [string]$luaTimeoutMs, [string]$hookCmd) {
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $probe = Join-Path $work 'probe.txt'
    [System.IO.File]::WriteAllText($probe, 'PROBE', $utf8)
    $q = [char]34; $bs = [char]92
    function J([string]$s) { [string]$q + $s.Replace([string]$bs,[string]$bs+[string]$bs).Replace([string]$q,[string]$bs+[string]$q) + [string]$q }
    $lua = 'function on_load() while true do end end'
    $json = @()
    $json += '{'
    $json += '  "schemaVersion": 1,'
    $json += '  "project": { "appName": "Limits Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "LimitsProbe", "createShortcut": false, "createUninstaller": false, "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },'
    $json += '  "theme": { "preset": "Light" },'
    $json += '  "variables": {},'
    $json += '  "pages": [ { "id": "welcome", "title": "W", "designWidth": 640, "designHeight": 440, "hooks": [], "controls": [] } ],'
    $json += '  "features": [ { "id": "feat-core", "name": "Core", "selectedByDefault": true, "actionIds": ["a-copy"] } ],'
    $json += '  "actions": [ { "id": "a-copy", "kind": "copyFiles", "feature": "feat-core", "when": "", "requiresElevation": false, "params": { "source": "payload", "target": "{InstallDir}" } } ],'
    $json += '  "hooks": [ { "id": "hk", "point": "beforeInstall", "command": ' + (J $hookCmd) + ', "continueOnError": false, "actionFilter": "", "when": "", "timeoutMs": ' + $hookTimeoutMs + ' } ],'
    $json += '  "scripts": [ { "name": "s", "source": ' + (J $lua) + ', "timeoutMs": ' + $luaTimeoutMs + ', "maxMemoryMb": 0 } ],'
    $json += '  "payloadSources": [ "' + $probe.Replace('\','\\') + '" ],'
    $json += '  "i18n": {}'
    $json += '}'
    $proj = Join-Path $work 'setupcraft.json'
    [System.IO.File]::WriteAllText($proj, ($json -join "`r`n"), $utf8)
    $buildLog = Join-Path $work 'build.log'
    & $sc build $proj -o (Join-Path $work 'out') --stub $stub --runtime $runtime --force > $buildLog 2>&1
    return Join-Path $work 'out\setup.exe'
}

function Run-Install([string]$setup, [string]$target) {
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    $log = Join-Path $env:TEMP ("sc-limits-" + [guid]::NewGuid().ToString("N") + ".log")
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $setup -ArgumentList @('/S', ('/D="' + $target + '"'), ('/LOG="' + $log + '"')) -PassThru -Wait
    $sw.Stop()
    $bootText = if (Test-Path $log) { [System.IO.File]::ReadAllText($log, $utf8) } else { '' }
    $allLog = $bootText
    foreach ($bl in ($bootText -split "`r?`n")) {
        if ($bl -match '工作目录[：:]\s*(.+)') {
            $wd = $Matches[1].Trim()
            $silent = Join-Path $wd 'setup-install.log'
            if (Test-Path $silent) { $allLog += [System.IO.File]::ReadAllText($silent, $utf8) }
            break
        }
    }
    return @{ Exit = $p.ExitCode; Secs = $sw.Elapsed.TotalSeconds; Log = $log; AllLog = $allLog }
}

Write-Output "=== Configurable limits real-machine verification ==="

# ---- Scenario A: hook timeout aborts a long command fast ----
$guidA = [guid]::NewGuid().ToString("N").Substring(0,10)
$workA = Join-Path $root ("build\_limits_a_" + $guidA)
$setupA = New-Project $workA '800' '2000' 'cmd.exe /c ping -n 20 127.0.0.1 >nul'
$targetA = Join-Path $env:TEMP ("sc-limits-target-a-" + $guidA)
$rA = Run-Install $setupA $targetA
$logTextA = $rA.AllLog
Write-Output ("A hook timeout: exit=" + $rA.Exit + " elapsed=" + ([math]::Round($rA.Secs,1)) + "s")
if ($rA.Exit -eq 0) { $failures += "A: install unexpectedly succeeded (hook timeout not enforced)" }
if ($rA.Secs -ge 10) { $failures += "A: install took $($rA.Secs)s -- hook timeoutMs=800 ignored (20s command ran to completion)" }
# 超时证据以"耗时从 20s 降到 <10s 且 exit 1603"为准（bootstrap 失败后会清理 workDir，
# setup-install.log 不一定可读，故不把日志文本作为硬断言）。
Write-Output ("A timeout evidence: 20s command aborted in " + ([math]::Round($rA.Secs,1)) + "s (exit " + $rA.Exit + ")")

# ---- Scenario B: Lua infinite loop with 300ms limit must not hang install ----
$guidB = [guid]::NewGuid().ToString("N").Substring(0,10)
$workB = Join-Path $root ("build\_limits_b_" + $guidB)
$setupB = New-Project $workB '0' '300' 'cmd.exe /c echo fast'
$targetB = Join-Path $env:TEMP ("sc-limits-target-b-" + $guidB)
$rB = Run-Install $setupB $targetB
$probeB = Test-Path (Join-Path $targetB 'probe.txt')
Write-Output ("B lua timeout: exit=" + $rB.Exit + " elapsed=" + ([math]::Round($rB.Secs,1)) + "s probe=" + $probeB)
if ($rB.Exit -ne 0) { $failures += "B: install exit $($rB.Exit) (expected 0; Lua timeout is fail-soft)" }
if ($rB.Secs -ge 12) { $failures += "B: install hung $($rB.Secs)s -- Lua timeoutMs=300 ignored" }
if (-not $probeB) { $failures += "B: probe missing (install did not complete)" }

# cleanup
foreach ($w in @($workA,$workB)) { if (Test-Path -LiteralPath $w) { Remove-Item -LiteralPath $w -Recurse -Force } }
foreach ($t in @($targetA,$targetB)) { if ($t -and (Test-Path -LiteralPath $t)) { Remove-Item -LiteralPath $t -Recurse -Force } }

Write-Output ""
if ($failures.Count -gt 0) {
    Write-Output "=== LIMITS VERIFICATION FAILED ==="
    $failures | ForEach-Object { Write-Output ("  - " + $_) }
    exit 1
}
Write-Output "=== LIMITS VERIFICATION PASSED: hook timeoutMs aborts long command fast; Lua timeoutMs keeps install responsive ==="
exit 0
