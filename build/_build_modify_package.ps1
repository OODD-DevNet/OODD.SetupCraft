$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$utf8 = New-Object System.Text.UTF8Encoding($false)

# 1) 造两个文件的载荷：a-core.txt（必选组件）、b-extra.txt（可选组件）
$payload = Join-Path $root 'build\_modify_payload'
if (Test-Path $payload) { Remove-Item $payload -Recurse -Force }
New-Item -ItemType Directory -Path $payload -Force | Out-Null
[System.IO.File]::WriteAllText((Join-Path $payload 'a-core.txt'), 'CORE', $utf8)
[System.IO.File]::WriteAllText((Join-Path $payload 'b-extra.txt'), 'EXTRA', $utf8)

# 2) 从现有模板改造：两个 copyFiles 动作分属两个组件；关卸载器/快捷方式/注册表干扰
$template = [System.IO.File]::ReadAllText((Join-Path $root 'build\_studio_package\setupcraft.json'))
$projObj = $template | ConvertFrom-Json

$actCore = [PSCustomObject]@{
    id = 'a-core-copy'; kind = 'copyFiles'; feature = 'feat-core'
    params = [PSCustomObject]@{ source = 'a-core.txt'; target = '{InstallDir}\a-core.txt' }
}
$actB = [PSCustomObject]@{
    id = 'b-extra-copy'; kind = 'copyFiles'; feature = 'feat-extra'
    params = [PSCustomObject]@{ source = 'b-extra.txt'; target = '{InstallDir}\b-extra.txt' }
}
$projObj | Add-Member -NotePropertyName actions -NotePropertyValue @($actCore, $actB) -Force

$featCore = [PSCustomObject]@{ id = 'feat-core'; name = 'Core'; actionIds = @('a-core-copy'); required = $true; selectedByDefault = $true; description = '' }
$featB = [PSCustomObject]@{ id = 'feat-extra'; name = 'Extra'; actionIds = @('b-extra-copy'); required = $false; selectedByDefault = $true; description = '' }
$projObj | Add-Member -NotePropertyName features -NotePropertyValue @($featCore, $featB) -Force
$projObj | Add-Member -NotePropertyName payloadSources -NotePropertyValue @($payload) -Force
$projObj.project.createUninstaller = $false
# 本机会话无 UAC 交互：静默安装用 asInvoker，装到用户可写目录
$projObj.project | Add-Member -NotePropertyName elevationMode -NotePropertyValue 'asInvoker' -Force

# 开启按组件裁剪（出包时把全量组件写进 SelectedComponents）
$projObj | Add-Member -NotePropertyName applyFeatureFilter -NotePropertyValue $true -Force
# 关掉原模板里的快捷方式/注册动作残留（若模板结构不同则忽略）
$projObj.hooks = @()

$projJson = $projObj | ConvertTo-Json -Depth 20
$projPath = Join-Path $root 'build\_modify_verify\setupcraft.json'
New-Item -ItemType Directory -Path (Split-Path $projPath) -Force | Out-Null
[System.IO.File]::WriteAllText($projPath, $projJson, $utf8)
Write-Output ('PROJ=' + $projPath)

# 3) sc build 出包
$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$out = Join-Path $root 'build\_modify_verify\out'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $sc build $projPath -o $out --stub $stub --runtime $runtime --force *>&1 | ForEach-Object { Write-Output $_ }
Write-Output ('BUILD_RC=' + $LASTEXITCODE)
$exe = Join-Path $out 'setup.exe'
if (Test-Path $exe) { Write-Output ('EXE_SIZE=' + (Get-Item $exe).Length) } else { Write-Output 'EXE_MISSING' }
