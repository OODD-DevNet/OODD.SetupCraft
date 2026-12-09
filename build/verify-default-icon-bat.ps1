$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$work = Join-Path $root 'build\_default_icon_bat_verify'
if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $work -Force | Out-Null
function Say($m) { Write-Output $m }

# 1) Release build + runtime sync (stub now embeds AppIcon.ico)
foreach ($p in @('src\Sc.Bootstrap\Sc.Bootstrap.csproj','src\Sc.Launcher.Wpf\Sc.Launcher.Wpf.csproj','src\Sc.Uninstaller\Sc.Uninstaller.csproj','src\Sc.Cli\Sc.Cli.csproj')) {
  & dotnet build (Join-Path $root $p) -c Release -v q *>&1 | Out-Null
  if ($LASTEXITCODE -ne 0) { throw ('BUILD_FAILED=' + $p) }
}
& (Join-Path $root 'build\_sync_runtime.ps1') *>&1 | Out-Null
Say 'RELEASE_BUILD_AND_SYNC=OK'

# 2) Project WITHOUT applicationIcon -> must still get default icon
$p = ([System.IO.File]::ReadAllText((Join-Path $root 'build\_studio_package\setupcraft.json')) | ConvertFrom-Json)
$p.project.PSObject.Properties.Remove('applicationIcon')
$p.project.createUninstaller = $true
$p.project | Add-Member -NotePropertyName elevationMode -NotePropertyValue 'asInvoker' -Force
$projPath = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($projPath, ($p | ConvertTo-Json -Depth 20), $utf8)

$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$out = Join-Path $work 'out'
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $sc build $projPath -o $out --stub $stub --runtime $runtime --force *>&1 | ForEach-Object { Say $_ }
if ($LASTEXITCODE -ne 0) { throw 'PACKAGE_BUILD_FAILED' }
$exe = Join-Path $out 'setup.exe'
$report = Join-Path $out 'build-report.txt'
if (Test-Path $report) { [System.IO.File]::ReadAllLines($report) | Where-Object { $_ -like '*icon*' -or $_ -like '*Icon*' } | ForEach-Object { Say ('REPORT: ' + $_) } }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class VIcon2 {
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint icons);
}
'@
$nStub = [VIcon2]::ExtractIconEx($stub, -1, $null, $null, 0)
$nExe  = [VIcon2]::ExtractIconEx($exe, -1, $null, $null, 0)
Say ('ICON_STUB=' + $nStub + ' ICON_SETUP=' + $nExe)
if ($nStub -lt 1 -or $nExe -lt 1) { throw 'DEFAULT_ICON_MISSING' }

# 3) Silent install -> bat + file list must exist
$inst = Join-Path $work 'installed'
New-Item -ItemType Directory -Path $inst -Force | Out-Null
$installLog = Join-Path $work 'install.log'
$proc = Start-Process -FilePath $exe -ArgumentList @('/S', ('/D=' + $inst), ('/LOG=' + $installLog)) -PassThru -Wait
Start-Sleep -Milliseconds 1500
Say ('INSTALL_RC=' + $proc.ExitCode)
$bat = Join-Path $inst 'uninstall.bat'
$list = Join-Path $inst 'setupcraft-uninstall-files.txt'
if (-not (Test-Path $bat) -or -not (Test-Path $list)) { throw 'DUAL_TRACK_FILES_MISSING' }
$lines = [System.IO.File]::ReadAllLines($list, [System.Text.Encoding]::Default)
Say ('FILE_LIST_COUNT=' + $lines.Count)
Say ('BAT_EXE_FIRST=' + ([System.IO.File]::ReadAllText($bat) -like '*uninstall.exe*'))
$arpKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SetupCraft-Studio'
Say ('ARP_BEFORE=' + (Test-Path $arpKey))

# 4) Simulate AV deleting uninstall.exe, then run bat -> emergency uninstall
Remove-Item (Join-Path $inst 'uninstall.exe') -Force
$emergencyLog = Join-Path $env:TEMP 'setupcraft-emergency-uninstall.log'
if (Test-Path $emergencyLog) { Remove-Item $emergencyLog -Force }
$bp = Start-Process -FilePath $bat -WorkingDirectory $work -PassThru -Wait
Say ('BAT_RC=' + $bp.ExitCode)
if ($bp.ExitCode -ne 0) { throw ('BAT_FAILED=' + $bp.ExitCode) }
Start-Sleep -Seconds 3 # 延迟清理由后台 PowerShell 执行，等它跑完再验残留
if (-not (Test-Path $emergencyLog)) { throw 'EMERGENCY_LOG_MISSING' }
$logText = [System.IO.File]::ReadAllText($emergencyLog, $utf8)
if ($logText -notlike '*emergency uninstall finished*') { throw 'EMERGENCY_MARKER_MISSING' }
Say ('ARP_AFTER=' + (Test-Path $arpKey))
if (Test-Path $arpKey) { throw 'ARP_KEY_NOT_REMOVED' }
$leftovers = @()
if (Test-Path (Join-Path $inst 'setupcraft-uninstall.json')) { $leftovers += 'manifest' }
if (Test-Path (Join-Path $inst 'net40\Sc.Core.dll')) { $leftovers += 'net40\Sc.Core.dll' }
if (Test-Path (Join-Path $inst 'uninstall.bat')) { $leftovers += 'bat(self-delete failed)' }
if ($leftovers.Count -gt 0) { throw ('EMERGENCY_LEFTOVERS=' + ($leftovers -join ',')) }
Say 'EMERGENCY_UNINSTALL=OK'
Say 'VERIFY_DEFAULT_ICON_BAT=PASS'
