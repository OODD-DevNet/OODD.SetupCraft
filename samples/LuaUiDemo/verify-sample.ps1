$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
. (Join-Path $root 'build\_arp_guard.ps1')
$snap = Save-ScArp
trap { Restore-ScArp -Snapshot $snap | Out-Null; throw }
$exe = (Resolve-Path (Join-Path $root 'samples\LuaUiDemo\dist\setup.exe')).Path
$dir = Join-Path $root 'samples\LuaUiDemo\_verify'
if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$p = Start-Process -FilePath $exe -ArgumentList @('/S', ('/D=' + $dir), ('/LOG=' + (Join-Path $dir 'install.log'))) -PassThru -Wait
Write-Output ('INSTALL_RC=' + $p.ExitCode)
if ($p.ExitCode -ne 0) { throw 'INSTALL_FAILED' }
$manifest = Join-Path $dir 'setupcraft-uninstall.json'
if (-not (Test-Path $manifest)) { throw 'MANIFEST_MISSING' }
$text = [System.IO.File]::ReadAllText($manifest, (New-Object System.Text.UTF8Encoding($false)))
$j = $text | ConvertFrom-Json
Write-Output ('ENABLE_WIZARD=' + $j.enableUninstallWizard)
Write-Output ('PAGES_LEN=' + $j.uninstallPages.Length)
Write-Output ('HAS_UI_DEMO=' + ($text.Contains('ui-demo')))
Write-Output ('HAS_LUA_SET=' + ($text.Contains('UiSetProp')))
Write-Output ('HAS_LUA_GET=' + ($text.Contains('UiGetProp')))
Write-Output ('HAS_PAGE_ENTERED=' + ($text.Contains('pageEntered')))
Write-Output ('README_INSTALLED=' + (Test-Path (Join-Path $dir 'README.txt')))
Write-Output ('UNINSTALLER_INSTALLED=' + (Test-Path (Join-Path $dir 'uninstall.exe')))
