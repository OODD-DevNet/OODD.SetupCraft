$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$src = Join-Path $root 'src\Sc.Launcher.Wpf\bin\Release\net40'
$dst = Join-Path $root 'build\_studio_package\cli\runtime'
# 复制新编译的全部 dll/exe/pdb 到 runtime（含 v1.3.3 接线）
$copied = @()
Get-ChildItem $src -File | Where-Object { $_.Extension -in @('.dll','.exe','.pdb','.config') } | ForEach-Object {
    Copy-Item $_.FullName -Destination $dst -Force
    $copied += $_.Name
}
Write-Output ('COPIED=' + ($copied -join ','))
$exe = Join-Path $dst 'SetupCraft.exe'
Write-Output ('RUNTIME_EXE_SIZE=' + (Get-Item $exe).Length + ' MTIME=' + (Get-Item $exe).LastWriteTime.ToString('o'))

# v2.2：同步 bootstrap stub（默认图标在 stub 的 PE 资源里）。此前只同步 runtime，
# 导致重编 Sc.Bootstrap 后出包仍用旧的无图标 stub，靠出包时 patch 才补得上。
$stubSrc = Join-Path $root 'src\Sc.Bootstrap\bin\Release\net40\SetupCraft.Bootstrap.exe'
$stubDstDir = Join-Path $root 'build\_studio_package\cli'
if (Test-Path $stubSrc) {
  if (-not (Test-Path $stubDstDir)) { New-Item -ItemType Directory -Path $stubDstDir -Force | Out-Null }
  Copy-Item $stubSrc (Join-Path $stubDstDir 'SetupCraft.Bootstrap.exe') -Force
  Write-Output ('STUB_SYNCED=' + $stubSrc)
}

# InstallForge feedback: the installed cli\ directory shipped stale Sc.Pack.dll (33KB)
# while root/net48 had the new one (42KB) -> sc.exe threw TypeLoadException on PeIconWriter.
# Refresh ALL cli assemblies from the current Sc.Cli Release output so every copy matches.
$cliSrc = Join-Path $root 'src\Sc.Cli\bin\Release\net48'
if (Test-Path $cliSrc) {
  if (-not (Test-Path $stubDstDir)) { New-Item -ItemType Directory -Path $stubDstDir -Force | Out-Null }
  $n = 0
  Get-ChildItem -Path $cliSrc -File | Where-Object { $_.Extension -in @('.dll','.exe','.config') } | ForEach-Object {
    Copy-Item $_.FullName -Destination (Join-Path $stubDstDir $_.Name) -Force
    $n++
  }
  Write-Output ('CLI_ASSEMBLIES_SYNCED=' + $n)
}
