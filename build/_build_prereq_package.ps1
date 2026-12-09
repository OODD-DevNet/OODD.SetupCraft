$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$utf8 = New-Object System.Text.UTF8Encoding($false)

# 1) 造依赖包目录：prereq-dep\dep.txt（保留子目录结构 stage 进 PAYLOAD）
$depSrc = Join-Path $root 'build\_prereq_dep_src\prereq-dep'
if (Test-Path (Join-Path $root 'build\_prereq_dep_src')) { Remove-Item (Join-Path $root 'build\_prereq_dep_src') -Recurse -Force }
New-Item -ItemType Directory -Path $depSrc -Force | Out-Null
[System.IO.File]::WriteAllText((Join-Path $depSrc 'dep.txt'), 'PREREQ-PAYLOAD-OK', $utf8)

# 2) 从现有 setupcraft.json 改造：加 prerequisite + payloadSources 指向依赖包父目录
$template = [System.IO.File]::ReadAllText((Join-Path $root 'build\_studio_package\setupcraft.json'))
$projObj = $template | ConvertFrom-Json

# 加 prerequisite（JSON 对象用 PSCustomObject，序列化后字段齐全）
$preq = [PSCustomObject]@{
    id = 'depcheck'
    name = '依赖载荷验证'
    when = ''
    payloadPath = 'prereq-dep\dep.txt'
    installCommand = 'cmd.exe /c if exist "{PayloadDir}\prereq-dep\dep.txt" (echo PREREQ-DEP-EXTRACTED > "{InstallDir}\dep-marker.txt")'
    successCodes = '0'
    requiresRestart = $false
}
$projObj | Add-Member -NotePropertyName prerequisites -NotePropertyValue @($preq) -Force
# payloadSources 必须指向依赖包目录本身：CopyTree 以源目录名作为 stage 落点，
# 故源目录名须等于 PayloadPath 的前缀（prereq-dep），载荷才落在 stage\prereq-dep\dep.txt。
$srcList = @($projObj.payloadSources) + @((Join-Path $root 'build\_prereq_dep_src\prereq-dep'))
$projObj | Add-Member -NotePropertyName payloadSources -NotePropertyValue $srcList -Force
# 关掉卸载器注册/快捷方式/注册表，减少干扰（保留 a-copy 释放文件即可）
$projObj.project.createUninstaller = $false

$projJson = $projObj | ConvertTo-Json -Depth 20
$projPath = Join-Path $root 'build\_prereq_verify\setupcraft.json'
New-Item -ItemType Directory -Path (Split-Path $projPath) -Force | Out-Null
[System.IO.File]::WriteAllText($projPath, $projJson, $utf8)
Write-Output ('PROJ=' + $projPath)

# 3) sc build 出包
$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$out = Join-Path $root 'build\_prereq_verify\out'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $sc build $projPath -o $out --stub $stub --runtime $runtime --force *>&1 | ForEach-Object { Write-Output $_ }
Write-Output ('BUILD_RC=' + $LASTEXITCODE)
$exe = Join-Path $out 'setup.exe'
if (Test-Path $exe) { Write-Output ('EXE_SIZE=' + (Get-Item $exe).Length) } else { Write-Output 'EXE_MISSING' }
