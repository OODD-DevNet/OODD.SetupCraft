param([string]$Exe)
$ErrorActionPreference = 'Stop'
function Say($m) { Write-Output $m }
# Smoke install writes ARP id SetupCraft-Studio, overwriting any real install's entry.
# Snapshot before and restore after so the host's Control Panel is left untouched.
. (Join-Path $PSScriptRoot '_arp_guard.ps1')
$arpSnap = Save-ScArp
trap { Restore-ScArp -Snapshot $arpSnap | Out-Null; throw }
if (-not (Test-Path $Exe)) { throw 'RELEASE_EXE_MISSING' }
# Normalize to absolute path: launcher resolves /D relative to its own temp runtime dir.
# A relative -Exe (e.g. dist\setup.exe) would make /D=dist\_release_smoke land in the wrong place.
$Exe = (Resolve-Path -LiteralPath $Exe).Path
Say ('RESOLVED_EXE=' + $Exe)

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RelIcon {
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint icons);
}
'@
$n = [RelIcon]::ExtractIconEx($Exe, -1, $null, $null, 0)
Say ('ICON_COUNT=' + $n)
if ($n -lt 1) { throw 'RELEASE_ICON_MISSING' }

$root = Split-Path -Parent $Exe
$smoke = Join-Path $root '_release_smoke'
if (Test-Path $smoke) { Remove-Item $smoke -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $smoke -Force | Out-Null
$log = Join-Path $root '_release_smoke_install.log'
$p = Start-Process -FilePath $Exe -ArgumentList @('/S', ('/D=' + $smoke), ('/LOG=' + $log)) -PassThru -Wait
Start-Sleep -Milliseconds 1200
Say ('INSTALL_RC=' + $p.ExitCode)
if ($p.ExitCode -ne 0) { throw ('RELEASE_INSTALL_FAILED=' + $p.ExitCode) }

$manifest = Join-Path $smoke 'setupcraft-uninstall.json'
if (-not (Test-Path $manifest)) { throw 'UNINSTALL_MANIFEST_MISSING' }
$text = [System.IO.File]::ReadAllText($manifest, (New-Object System.Text.UTF8Encoding($false)))
if ($text -notmatch '"appVersion"\s*:\s*"0\.1\.1"') { throw 'RELEASE_VERSION_WRONG' }
Say 'MANIFEST_VERSION=0.1.1'
if (-not (Test-Path (Join-Path $smoke 'uninstall.bat'))) { throw 'DUAL_TRACK_BAT_MISSING' }
if (-not (Test-Path (Join-Path $smoke 'net48\SetupCraft.Studio.exe'))) { throw 'STUDIO_EXE_MISSING_IN_PAYLOAD' }
if (-not (Test-Path (Join-Path $smoke 'cli\sc.exe'))) { throw 'CLI_MISSING_IN_PAYLOAD' }
if (-not (Test-Path (Join-Path $smoke 'docs\skill\SKILL.md'))) { throw 'SKILL_MISSING_IN_PAYLOAD' }
if (Test-Path (Join-Path $smoke 'docs\MCP-*.md')) { throw 'MCP_DOC_STILL_SHIPPED' }
Say 'PAYLOAD_DOCS_AND_SKILL=OK'

$vi = (Get-Item -LiteralPath $Exe).VersionInfo
Say ('VERSIONINFO=' + $vi.FileDescription + '|' + $vi.CompanyName + '|' + $vi.ProductVersion)
if ($vi.FileDescription -notlike '*SetupCraft Studio*') { throw 'VERSIONINFO_DESCRIPTION_WRONG' }
if ($vi.CompanyName -ne 'OODD') { throw 'VERSIONINFO_COMPANY_WRONG' }
if ($vi.ProductVersion -ne '0.1.1') { throw 'VERSIONINFO_VERSION_WRONG' }

$hCli = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $smoke 'cli\Sc.Pack.dll')).Hash
$hRoot = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $smoke 'net48\Sc.Pack.dll')).Hash
if ($hCli -ne $hRoot) { throw 'INSTALLED_CLI_ASSEMBLY_STALE' }
Say 'INSTALLED_CLI_ASSEMBLIES=CONSISTENT'

$docCount = @(Get-ChildItem -Path (Join-Path $smoke 'docs') -File -Filter '*.md').Count
Say ('SHIPPED_DOC_COUNT=' + $docCount)
# 白名单 6 份：5 用户文档（MCP 文档已移除）；skill 子树单独校验，不计入根目录数
if ($docCount -gt 6) { throw 'SHIPPED_DOCS_TOO_MANY' }

# Real regression for InstallForge finding: installed cli\sc.exe must be able to load
# PeIconWriter from its OWN directory (stale Sc.Pack.dll caused TypeLoadException).
$installedCli = Join-Path $smoke 'cli\sc.exe'
$smokeOut = Join-Path $smoke 'cli-smoke-out'
$template = 'g:\OpenSoft\OODD.SetupCraft\build\_studio_package\setupcraft.json'
& $installedCli build $template -o $smokeOut --stub (Join-Path $smoke 'net48\SetupCraft.Studio.exe') --runtime (Join-Path $smoke 'cli\runtime') --force *>&1 | ForEach-Object { Say ('CLI_SMOKE: ' + $_) }
if ($LASTEXITCODE -ne 0) { throw ('INSTALLED_CLI_BUILD_FAILED=' + $LASTEXITCODE) }
Say 'INSTALLED_CLI_BUILD=OK'

$sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $Exe).Hash.ToLowerInvariant()
$size = (Get-Item -LiteralPath $Exe).Length
Say ('SHA256=' + $sha)
Say ('SIZE=' + $size)
[System.IO.File]::WriteAllText((Join-Path $root 'release-check.txt'),
    ('exe=' + (Split-Path -Leaf $Exe) + [Environment]::NewLine +
     'version=0.1.1' + [Environment]::NewLine +
     'size=' + $size + [Environment]::NewLine +
     'sha256=' + $sha + [Environment]::NewLine),
    (New-Object System.Text.UTF8Encoding($false)))
Remove-Item $smoke -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $log -Force -ErrorAction SilentlyContinue
Restore-ScArp -Snapshot $arpSnap | ForEach-Object { Say $_ }
Say 'VERIFY_RELEASE=PASS'
