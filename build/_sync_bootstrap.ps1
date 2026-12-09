$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$src = Join-Path $root 'src\Sc.Bootstrap\bin\Release\net40\SetupCraft.Bootstrap.exe'
$dst = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
if (-not (Test-Path $src)) { Write-Output 'FATAL: built bootstrap missing'; exit 1 }
$i = Get-Item $src
Write-Output ('SRC=' + $i.Length + ' ' + $i.LastWriteTime.ToString('o'))
Copy-Item $src -Destination $dst -Force
$d = Get-Item $dst
Write-Output ('DST=' + $d.Length + ' ' + $d.LastWriteTime.ToString('o'))
