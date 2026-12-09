$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$utf8 = New-Object System.Text.UTF8Encoding($false)

# v2.0 完整版 Modify 专用双组件包：
#   - createUninstaller=$true  -> 装出 setupcraft-uninstall.json -> 版本检测 source=uninstallManifest
#     -> RepairPlanner 才可能判 ComponentModify（走 ARP 兜底会降级 PlainOverwrite，进不了增量分支）。
#   - enableComponentModify=true -> 同版本重装自动请求 Modify（无需命令行 /Set:__requestModify）。
#   - asInvoker -> 本机会话无 UAC 交互可静默安装到 %TEMP%。
# 载荷 a-core.txt（必选 feat-core）/ b-extra.txt（可选 feat-extra）。

$payload = Join-Path $root 'build\_modify_v2_payload'
if (Test-Path $payload) { Remove-Item $payload -Recurse -Force }
New-Item -ItemType Directory -Path $payload -Force | Out-Null
[System.IO.File]::WriteAllText((Join-Path $payload 'a-core.txt'), 'CORE-V1', $utf8)
[System.IO.File]::WriteAllText((Join-Path $payload 'b-extra.txt'), 'EXTRA-V1', $utf8)

$template = [System.IO.File]::ReadAllText((Join-Path $root 'build\_studio_package\setupcraft.json'))
$projObj = $template | ConvertFrom-Json

# payload://stream 把整个 PAYLOAD 解到 target（目录），用 include 前缀限定每个动作只落自己的文件。
# target 必须是目录（{InstallDir}），不是文件路径——否则会解成 {InstallDir}\a-core.txt\a-core.txt 嵌套。
$actCore = [PSCustomObject]@{
    id = 'a-core-copy'; kind = 'copyFiles'; feature = 'feat-core'
    params = [PSCustomObject]@{ source = 'payload'; target = '{InstallDir}'; include = 'a-core.txt' }
}
$actB = [PSCustomObject]@{
    id = 'b-extra-copy'; kind = 'copyFiles'; feature = 'feat-extra'
    params = [PSCustomObject]@{ source = 'payload'; target = '{InstallDir}'; include = 'b-extra.txt' }
}
# 无组件动作：解出卸载器自身（无 feature 时每次增量都执行，但 include 只碰卸载器文件，不影响 A/B 的 mtime）。
$actUninst = [PSCustomObject]@{
    id = 'uninstall-files'; kind = 'copyFiles'; feature = ''
    params = [PSCustomObject]@{ source = 'payload'; target = '{InstallDir}'; include = 'uninstall.exe;Sc.Core.dll;Sc.Install.dll;Sc.Pack.dll;Sc.UI.Wpf.dll;Sc.UI.Abstractions.dll' }
}
$projObj | Add-Member -NotePropertyName actions -NotePropertyValue @($actCore, $actB, $actUninst) -Force

$featCore = [PSCustomObject]@{ id = 'feat-core'; name = 'Core'; actionIds = @('a-core-copy'); required = $true; selectedByDefault = $true; description = '' }
$featB = [PSCustomObject]@{ id = 'feat-extra'; name = 'Extra'; actionIds = @('b-extra-copy'); required = $false; selectedByDefault = $true; description = '' }
$projObj | Add-Member -NotePropertyName features -NotePropertyValue @($featCore, $featB) -Force
# 用文件路径（非目录）：文件放包根，条目名即 a-core.txt / b-extra.txt，include 才能精确匹配、
# 解到 InstallDir 根目录。目录型 payloadSource 会保留目录名前缀（_modify_v2_payload\...）。
$projObj | Add-Member -NotePropertyName payloadSources -NotePropertyValue @((Join-Path $payload 'a-core.txt'), (Join-Path $payload 'b-extra.txt')) -Force

# 关键：开启卸载清单，版本检测走 uninstallManifest 分支
$projObj.project.createUninstaller = $true
$projObj.project | Add-Member -NotePropertyName elevationMode -NotePropertyValue 'asInvoker' -Force
$projObj.project | Add-Member -NotePropertyName enableComponentModify -NotePropertyValue $true -Force
$projObj.project | Add-Member -NotePropertyName showModifyInControlPanel -NotePropertyValue $false -Force
# 控制面板展示元数据（顺带真机验证 ARP 写入）
$projObj.project | Add-Member -NotePropertyName supportUrl -NotePropertyValue 'https://example.com/support' -Force
$projObj.project | Add-Member -NotePropertyName helpUrl -NotePropertyValue 'https://example.com/help' -Force
$projObj.project | Add-Member -NotePropertyName updateUrl -NotePropertyValue 'https://example.com/update' -Force

$projObj | Add-Member -NotePropertyName applyFeatureFilter -NotePropertyValue $true -Force
$projObj.hooks = @()

$projJson = $projObj | ConvertTo-Json -Depth 20
$projPath = Join-Path $root 'build\_modify_v2_verify\setupcraft.json'
New-Item -ItemType Directory -Path (Split-Path $projPath) -Force | Out-Null
[System.IO.File]::WriteAllText($projPath, $projJson, $utf8)
Write-Output ('PROJ=' + $projPath)

$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$out = Join-Path $root 'build\_modify_v2_verify\out'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $sc build $projPath -o $out --stub $stub --runtime $runtime --force *>&1 | ForEach-Object { Write-Output $_ }
Write-Output ('BUILD_RC=' + $LASTEXITCODE)
$exe = Join-Path $out 'setup.exe'
if (Test-Path $exe) { Write-Output ('EXE_SIZE=' + (Get-Item $exe).Length) } else { Write-Output 'EXE_MISSING' }
