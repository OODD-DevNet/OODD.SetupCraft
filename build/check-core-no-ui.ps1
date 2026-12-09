# CI 铁律检查（docs/02 §21.6 / NFR-15）：
# 带 <ScCoreNoUi>true</ScCoreNoUi> 的工程不得引用任何 UI 框架程序集/包。
# 退出码 0 = 通过，1 = 违规。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$projects = Get-ChildItem -Path (Join-Path $root 'src') -Recurse -Filter '*.csproj'
$forbidden = @('PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Windows.Forms', 'Avalonia')
$violations = @()

foreach ($p in $projects) {
    $raw = Get-Content -Path $p.FullName -Raw
    if ($raw -notmatch '<ScCoreNoUi>\s*true\s*</ScCoreNoUi>') { continue }

    # 剥离 XML 注释，避免把"禁止引用 XXX"的说明文字误判为真实引用
    $code = [regex]::Replace($raw, '(?s)<!--.*?-->', '')
    # 只看真实的引用节点：Reference / PackageReference / ProjectReference
    $refs = [regex]::Matches($code, '(?s)<(?:PackageReference|ProjectReference|Reference)\b[^>]*>') | ForEach-Object { $_.Value }
    $refText = $refs -join "`n"

    foreach ($f in $forbidden) {
        if ($refText -match [regex]::Escape($f)) {
            $violations += ($p.Name + ' illegally references ' + $f)
        }
    }
}

if ($violations.Count -gt 0) {
    $violations | ForEach-Object { Write-Output ('VIOLATION: ' + $_) }
    exit 1
}
Write-Output ('CORE_NO_UI_CHECK_OK: scanned ' + $projects.Count + ' projects')
exit 0
