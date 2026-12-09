<#
.SYNOPSIS
  B-class: S10 standard-user UAC behavior verification on the VMware VM (ASCII-only).
  Builds three elevation tiers, runs each as a standard (non-admin) user on the VM via
  schtasks with a pre-written .cmd wrapper (avoids /tr quote hell on Win10 10240).
  asInvoker should install to user-writable temp WITHOUT admin; requireAdministrator
  under LIMITED token is expected to fail (UAC prompt cannot be satisfied headless).
#>
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$sc      = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub    = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$vm      = '192.168.1.18'
$vmUser  = 'scadmin'
$vmPass  = 'ScTest123!'
$stdUser = 'scstd'
$stdPass = 'ScTest123!'
foreach ($f in @($sc,$stub,$runtime)) { if (-not (Test-Path $f)) { Write-Output "FATAL missing $f"; exit 1 } }
$sec = ConvertTo-SecureString $vmPass -AsPlainText -Force
$cred = New-Object System.Management.Automation.PSCredential($vmUser, $sec)
$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()
$guid = [guid]::NewGuid().ToString('N').Substring(0,8)

Write-Output '=== 0. Preflight ==='
try { $w = Test-WSMan -ComputerName $vm -Credential $cred -Authentication Negotiate -ErrorAction Stop }
catch { Start-Sleep -Seconds 3; try { $w = Test-WSMan -ComputerName $vm -Credential $cred -Authentication Negotiate -ErrorAction Stop } catch { Write-Output ('WSMAN_FAIL=' + $_.Exception.Message); exit 1 } }
Write-Output 'WSMAN_OK'

Write-Output '=== 1. Build three elevation tiers locally ==='
$tiers = @{}
foreach ($mode in @('asInvoker','highestAvailable','requireAdministrator')) {
    $dir = Join-Path $env:TEMP ("sc-uac-" + $mode + "-" + $guid)
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $payload = Join-Path $dir 'payload.txt'
    [System.IO.File]::WriteAllText($payload, ('UAC-' + $mode), $utf8)
    $j = @(
        '{',
        '  "schemaVersion": 1,',
        ('  "project": {{ "appName": "UAC Probe", "appVersion": "1.0.0", "publisher": "OODD", "installDirHint": "UACProbe", "createShortcut": false, "createUninstaller": false, "elevationMode": "{0}", "signCertPath": "", "signPassword": "", "signTimestampUrl": "" }},' -f $mode),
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
    $proj = Join-Path $dir 'setupcraft.json'
    [System.IO.File]::WriteAllText($proj, ($j -join "`r`n"), $utf8)
    & $sc build $proj -o (Join-Path $dir 'out') --stub $stub --runtime $runtime --force > (Join-Path $dir 'build.log') 2>&1
    $setup = Join-Path $dir 'out\setup.exe'
    if (-not (Test-Path $setup)) { $failures += "$mode setup.exe not built"; continue }
    $tiers[$mode] = $setup
    Write-Output ("BUILT=" + $mode + " BYTES=" + (Get-Item $setup).Length)
}

Write-Output '=== 2. Ensure standard user + copy tiers + write wrappers to VM ==='
$vmWork = "C:\Users\Public\uac-$guid"
$remote = Invoke-Command -ComputerName $vm -Credential $cred -Authentication Negotiate -ScriptBlock {
    param($work, $stdUser, $stdPass)
    $ErrorActionPreference = 'Continue'
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $existing = & net user $stdUser 2>&1
    if ($LASTEXITCODE -ne 0) { & net user $stdUser $stdPass /add 2>&1 | Out-Null; Write-Output ('STD_CREATED=' + ($LASTEXITCODE -eq 0)) }
    else { Write-Output 'STD_CREATED=ALREADY_EXISTS' }
    $admins = & net localgroup Administrators 2>&1 | Out-String
    Write-Output ('STD_IS_ADMIN=' + ($admins -match $stdUser))
    # schtasks task subject needs SeBatchLogonRight; grant it idempotently
    $cfg = 'C:\Users\Public\secpol_uac.cfg'
    $db  = 'C:\Users\Public\secpol_uac.sdb'
    secedit /export /cfg $cfg /quiet 2>&1 | Out-Null
    $lines = Get-Content $cfg
    $hit = $lines | Where-Object { $_ -match '^SeBatchLogonRight\s*=' }
    if ($hit -and $hit -notmatch ([regex]::Escape($stdUser))) {
        $new = $hit + ',' + $stdUser
        $lines = $lines | ForEach-Object { if ($_ -eq $hit) { $new } else { $_ } }
        [IO.File]::WriteAllLines($cfg, $lines)
        secedit /configure /db $db /cfg $cfg /areas USER_RIGHTS /quiet 2>&1 | Out-Null
    }
    $chk = Get-Content $cfg | Where-Object { $_ -match '^SeBatchLogonRight\s*=' }
    Write-Output ('STD_BATCH_LOGON=' + ($chk -match ([regex]::Escape($stdUser))))
    } -ArgumentList $vmWork, $stdUser, $stdPass
$remote | ForEach-Object { Write-Output ('VM| ' + $_) }

$session = New-PSSession -ComputerName $vm -Credential $cred -Authentication Negotiate
foreach ($mode in $tiers.Keys) {
    Copy-Item -ToSession $session -Path $tiers[$mode] -Destination (Join-Path $vmWork ("setup-" + $mode + ".exe")) -Force
}
Remove-PSSession $session

Write-Output '=== 3. Run each tier as standard user via schtasks /ru scstd ==='
foreach ($mode in @('asInvoker','highestAvailable','requireAdministrator')) {
    if (-not $tiers.ContainsKey($mode)) { continue }
    $result = Invoke-Command -ComputerName $vm -Credential $cred -Authentication Negotiate -ScriptBlock {
        param($mode, $work, $stdUser, $stdPass, $guid)
        $ErrorActionPreference = 'Continue'
        $setup = Join-Path $work ("setup-" + $mode + ".exe")
        $target = Join-Path 'C:\Users\Public' ("uac-target-" + $mode + "-" + $guid)
        $log = Join-Path $work ("run-" + $mode + ".log")
        $rcFile = $log + '.rc'
        $wrapper = Join-Path $work ("run-" + $mode + ".cmd")
        $cmdBody = '@echo off' + "`r`n" +
                   '"' + $setup + '" /S /D="' + $target + '" > "' + $log + '" 2>&1' + "`r`n" +
                   'echo %ERRORLEVEL% > "' + $rcFile + '"' + "`r`n"
        [System.IO.File]::WriteAllText($wrapper, $cmdBody, [System.Text.Encoding]::ASCII)
        if (Test-Path $rcFile) { Remove-Item $rcFile -Force }
        if (Test-Path $log) { Remove-Item $log -Force }
        $task = 'scuac-' + $mode + '-' + $guid
        schtasks /create /tn $task /tr ('cmd.exe /c "' + $wrapper + '"') /sc once /st 23:59 /ru $stdUser /rp $stdPass /f 2>&1 | Out-Null
        $createRc = $LASTEXITCODE
        schtasks /run /tn $task 2>&1 | Out-Null
        $runRc = $LASTEXITCODE
        $rc = $null
        for ($i=0; $i -lt 60; $i++) {
            if (Test-Path $rcFile) {
                try { $rc = [IO.File]::ReadAllText($rcFile).Trim(); break } catch { Start-Sleep -Milliseconds 100 }
            }
            Start-Sleep -Milliseconds 500
        }
        # handle release may lag process exit -> retry reads (same as A4 LockedFilePolicy)
        $payloadFile = Join-Path $target 'payload.txt'
        $payload = $false; $content = ''; $logText = ''
        for ($i=0; $i -lt 30; $i++) {
            try {
                $payload = Test-Path $payloadFile
                if ($payload) { $content = [IO.File]::ReadAllText($payloadFile) }
                if (Test-Path $log) { $lt = ([System.IO.File]::ReadAllText($log) -replace '\s+', ' '); $logText = $lt.Substring(0, [Math]::Min(200, $lt.Length)) }
                break
            } catch { Start-Sleep -Milliseconds 100 }
        }
        schtasks /delete /tn $task /f 2>&1 | Out-Null
        return "RC=$rc CREATE=$createRc RUN=$runRc PAYLOAD=$payload CONTENT=$content LOG=$logText"
    } -ArgumentList $mode, $vmWork, $stdUser, $stdPass, $guid
    $res = ($result | Out-String).Trim()
    Write-Output ("RESULT_" + $mode + "=" + $res)
    if ($mode -eq 'asInvoker' -and $res -notmatch 'PAYLOAD=True CONTENT=UAC-asInvoker') {
        $failures += 'asInvoker under standard user did NOT land payload'
    }
    if ($mode -eq 'highestAvailable' -and $res -notmatch 'PAYLOAD=True CONTENT=UAC-highestAvailable') {
        $failures += 'highestAvailable under standard user did NOT land payload'
    }
    if ($mode -eq 'requireAdministrator' -and $res -match 'PAYLOAD=True') {
        $failures += 'requireAdministrator unexpectedly landed payload under standard user (UAC was bypassed)'
    }
}

Write-Output ''
if ($failures.Count -gt 0) {
    Write-Output '=== UAC STANDARD-USER VERIFICATION FAILED ==='
    $failures | ForEach-Object { Write-Output ('  - ' + $_) }
    exit 1
}
Write-Output '=== UAC STANDARD-USER VERIFICATION PASSED ==='
exit 0
