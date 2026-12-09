$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$src = Join-Path $root 'src\Sc.Studio\bin\Release\net48'
$dst = Join-Path $root 'build\_studio_package\cli'
foreach ($name in @('SetupCraft.Studio.exe', 'SetupCraft.Studio.pdb')) {
    $s = Join-Path $src $name
    if (Test-Path $s) {
        Copy-Item $s -Destination (Join-Path $dst $name) -Force
        $i = Get-Item (Join-Path $dst $name)
        Write-Output ('SYNCED=' + $name + ' SIZE=' + $i.Length + ' MTIME=' + $i.LastWriteTime.ToString('o'))
    } else {
        Write-Output ('MISSING=' + $s)
    }
}
# Ship ONLY user-facing docs with the installer (usage + field dictionary).
# The curated list lives in user-docs.txt (UTF-8) so this script stays pure ASCII;
# PS5 would garble non-ASCII literals in a UTF-8-no-BOM .ps1.
$docSrc = Join-Path $root 'docs'
$docDst = Join-Path $root 'build\_studio_package\docs'
$docList = Join-Path $root 'build\user-docs.txt'
if (Test-Path $docSrc) {
  if (-not (Test-Path $docDst)) { New-Item -ItemType Directory -Path $docDst -Force | Out-Null }
  # Drop previously shipped R&D docs so a trimmed release never leaks them.
  Get-ChildItem -Path $docDst -File -Filter '*.md' | ForEach-Object { Remove-Item $_.FullName -Force }
  foreach ($name in (Get-Content -Path $docList -Encoding UTF8 | Where-Object { $_ -and (-not $_.StartsWith('#')) })) {
    $s = Join-Path $docSrc $name
    if (Test-Path $s) {
      Copy-Item $s -Destination (Join-Path $docDst $name) -Force
      Write-Output ('DOC_SYNCED=' + $name)
    } else {
      Write-Output ('DOC_MISSING=' + $name)
    }
  }
  # Ship Apache-2.0 LICENSE with the user docs (installer payload docs\LICENSE).
  $licenseSrc = Join-Path $root 'LICENSE'
  if (Test-Path $licenseSrc) {
    Copy-Item $licenseSrc -Destination (Join-Path $docDst 'LICENSE') -Force
    Write-Output 'LICENSE_SYNCED'
  }
  # Ship the AI usage skill tree under docs\skill (all files, not just markdown).
  $skillSrc = Join-Path $root 'docs\skill'
  $skillDst = Join-Path $docDst 'skill'
  if (Test-Path $skillSrc) {
    if (Test-Path $skillDst) { Remove-Item $skillDst -Recurse -Force }
    Copy-Item $skillSrc -Destination $skillDst -Recurse -Force
    $n = @(Get-ChildItem -Path $skillDst -Recurse -File).Count
    Write-Output ('SKILL_SYNCED=' + $n + ' files')
  } else {
    Write-Output 'SKILL_MISSING'
  }
}
