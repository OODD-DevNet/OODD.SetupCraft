# Verifies the "使用文档" (feat-docs) component is genuinely optional:
#   - default silent install  -> docs\ present (backward compatible, feat-docs selectedByDefault=true)
#   - /Set:component:feat-docs=false -> docs\ ABSENT (previously a shell: docs always copied with core)
# Smoke installs overwrite the real ARP; snapshot + restore on any exit.
param([string]$Exe)
$ErrorActionPreference = 'Stop'
function Say($m) { Write-Output $m }
. (Join-Path $PSScriptRoot '_arp_guard.ps1')
$arpSnap = Save-ScArp
trap { Restore-ScArp -Snapshot $arpSnap | Out-Null; throw }
if (-not (Test-Path $Exe)) { throw 'EXE_MISSING' }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$root = Split-Path -Parent $Exe
$log1 = Join-Path $root '_docsopt_default_install.log'
$log2 = Join-Path $root '_docsopt_nodocs_install.log'

function Install-Into([string]$dir, [string[]]$extra, [string]$log) {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $args = @('/S', ('/D=' + $dir), ('/LOG=' + $log)) + $extra
    $p = Start-Process -FilePath $Exe -ArgumentList $args -PassThru -Wait
    Start-Sleep -Milliseconds 900
    return $p.ExitCode
}

# 1) default install => docs present
$defaultDir = Join-Path $root '_docsopt_default'
$rc1 = Install-Into $defaultDir @() $log1
Say ('DEFAULT_RC=' + $rc1)
if ($rc1 -ne 0) { throw ('DEFAULT_INSTALL_FAILED=' + $rc1) }
$docsDefault = Join-Path $defaultDir 'docs'
if (-not (Test-Path $docsDefault)) { throw 'DEFAULT_DOCS_MISSING' }
$cntDefault = @(Get-ChildItem -Path $docsDefault -File -Filter '*.md').Count
Say ('DEFAULT_DOCS_COUNT=' + $cntDefault)
if ($cntDefault -lt 1) { throw 'DEFAULT_DOCS_EMPTY' }
$coreDefault = Join-Path $defaultDir 'net48\SetupCraft.Studio.exe'
if (-not (Test-Path $coreDefault)) { throw 'DEFAULT_CORE_MISSING' }
Say 'DEFAULT_INSTALL=OK'

# 2) deselect feat-docs => docs ABSENT, core still present
$noDocsDir = Join-Path $root '_docsopt_nodocs'
$rc2 = Install-Into $noDocsDir @('/Set:component:feat-docs=false') $log2
Say ('NO_DOCS_RC=' + $rc2)
if ($rc2 -ne 0) { throw ('NO_DOCS_INSTALL_FAILED=' + $rc2) }
$docsNo = Join-Path $noDocsDir 'docs'
if (Test-Path $docsNo) {
    $left = @(Get-ChildItem -Path $docsNo -File -Filter '*.md' -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) { throw ('DOCS_STILL_INSTALLED=' + $left.Count) }
}
Say 'NO_DOCS_DOCS_ABSENT=OK'
$coreNo = Join-Path $noDocsDir 'net48\SetupCraft.Studio.exe'
if (-not (Test-Path $coreNo)) { throw 'NO_DOCS_CORE_MISSING' }
Say 'NO_DOCS_CORE_PRESENT=OK'

# 3) cleanup smoke dirs
foreach ($d in @($defaultDir, $noDocsDir)) {
    if (Test-Path $d) { Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue }
}
Say 'VERIFY_DOCS_OPTIONAL=PASS'
