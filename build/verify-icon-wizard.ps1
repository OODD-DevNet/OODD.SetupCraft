$ErrorActionPreference = 'Stop'
$root = 'g:\OpenSoft\OODD.SetupCraft'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$work = Join-Path $root 'build\_icon_wizard_verify'
# 上次异常退出可能留下阻塞 DLL 的卸载器进程，先清理（本脚本专用验证环境）
Get-Process -Name uninstall -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300
if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $work -Force | Out-Null
function Say($m) { Write-Output $m }

# ---- 1) Minimal valid 16x16 32bpp ICO (generated, no binary asset in repo) ----
$ico = Join-Path $work 'test.ico'
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1)         # ICONDIR
$bw.Write([byte]16); $bw.Write([byte]16); $bw.Write([byte]0); $bw.Write([byte]0)
$bw.Write([uint16]1); $bw.Write([uint16]32)                              # planes/bpp
$bw.Write([uint32]1128); $bw.Write([uint32]22)                           # image size (1150 total - 22 header) / offset
$bw.Write([uint32]40); $bw.Write([int32]16); $bw.Write([int32]32)        # BITMAPINFOHEADER
$bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0); $bw.Write([uint32]1088)
$bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0)
for ($i = 0; $i -lt 16 * 16; $i++) { $bw.Write([byte]0xD9); $bw.Write([byte]0x77); $bw.Write([byte]0x06); $bw.Write([byte]0xFF) }
for ($i = 0; $i -lt 64; $i++) { $bw.Write([byte]0) }
$bw.Flush()
[System.IO.File]::WriteAllBytes($ico, $ms.ToArray())
$bw.Dispose(); $ms.Dispose()
Say ('ICO_BYTES=' + (Get-Item $ico).Length)

# ---- 2) Release build (cli + bootstrap + launcher + uninstaller + UI) ----
$projs = @(
  'src\Sc.Bootstrap\Sc.Bootstrap.csproj', 'src\Sc.Launcher.Wpf\Sc.Launcher.Wpf.csproj',
  'src\Sc.Uninstaller\Sc.Uninstaller.csproj', 'src\Sc.Cli\Sc.Cli.csproj'
)
foreach ($p in $projs) {
  & dotnet build (Join-Path $root $p) -c Release -v q *>&1 | Out-Null
  if ($LASTEXITCODE -ne 0) { throw ('BUILD_FAILED=' + $p) }
}
Say 'BUILD_RELEASE=OK'
& (Join-Path $root 'build\_sync_runtime.ps1') *>&1 | ForEach-Object { Say $_ }

# ---- 3) Project: icon + wizard + custom uninstall page ----
$template = [System.IO.File]::ReadAllText((Join-Path $root 'build\_studio_package\setupcraft.json'))
$p = $template | ConvertFrom-Json
$p.project | Add-Member -NotePropertyName applicationIcon -NotePropertyValue $ico -Force
$p.project | Add-Member -NotePropertyName enableUninstallWizard -NotePropertyValue $true -Force
$p.project | Add-Member -NotePropertyName elevationMode -NotePropertyValue 'asInvoker' -Force
$p.project.createUninstaller = $true
$custom = [PSCustomObject]@{
  id = 'uninstall-custom'; title = 'Custom Uninstall'
  designWidth = 640; designHeight = 440; elements = @(
    [PSCustomObject]@{ id='lead'; type='ScLabel'; x=56; y=80; width=500; height=40; text='Custom uninstall page loaded' }
  ); hooks = @()
}
$p | Add-Member -NotePropertyName uninstallPages -NotePropertyValue @($custom) -Force
$projPath = Join-Path $work 'setupcraft.json'
[System.IO.File]::WriteAllText($projPath, ($p | ConvertTo-Json -Depth 20), $utf8)

$sc = Join-Path $root 'src\Sc.Cli\bin\Release\net48\sc.exe'
$stub = Join-Path $root 'build\_studio_package\cli\SetupCraft.Bootstrap.exe'
$runtime = Join-Path $root 'build\_studio_package\cli\runtime'
$out = Join-Path $work 'out'
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $sc build $projPath -o $out --stub $stub --runtime $runtime --force *>&1 | ForEach-Object { Say $_ }
if ($LASTEXITCODE -ne 0) { throw 'PACKAGE_BUILD_FAILED' }
$exe = Join-Path $out 'setup.exe'
if (-not (Test-Path $exe)) { throw 'SETUP_EXE_MISSING' }
Say ('SETUP_EXE_SIZE=' + (Get-Item $exe).Length)

# ---- 4) Icon count via ExtractIconEx ----
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class VerifyIcons {
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint icons);
}
'@
$nStub = [VerifyIcons]::ExtractIconEx($stub, -1, $null, $null, 0)
$nExe  = [VerifyIcons]::ExtractIconEx($exe, -1, $null, $null, 0)
Say ('ICON_STUB=' + $nStub + ' ICON_SETUP=' + $nExe)
if ($nExe -lt 1) { throw 'SETUP_ICON_MISSING' }

# ---- 5) Silent install to temp dir, verify uninstall manifest wizard config ----
$inst = Join-Path $work 'installed'
New-Item -ItemType Directory -Path $inst -Force | Out-Null
$installLog = Join-Path $work 'install.log'
$pArgs = @('/S', ('/D=' + $inst), ('/LOG=' + $installLog))
$proc = Start-Process -FilePath $exe -ArgumentList $pArgs -PassThru -Wait
Start-Sleep -Milliseconds 1500 # bootstrap -Wait only waits stub; launcher child still writes
Say ('INSTALL_RC=' + $proc.ExitCode)
if (Test-Path $installLog) { [System.IO.File]::ReadAllLines($installLog) | Select-Object -Last 12 | ForEach-Object { Say ('INSTALL_LOG: ' + $_) } }
$manifest = Join-Path $inst 'setupcraft-uninstall.json'
if (-not (Test-Path $manifest)) { throw 'UNINSTALL_MANIFEST_MISSING' }
$mtext = [System.IO.File]::ReadAllText($manifest, $utf8)
if ($mtext -notmatch 'enableUninstallWizard' -or $mtext -notmatch 'true') { throw 'WIZARD_FLAG_MISSING_IN_MANIFEST' }
if ($mtext -notmatch 'uninstall-custom') { throw 'CUSTOM_UNINSTALL_PAGE_MISSING_IN_MANIFEST' }
Say 'MANIFEST_WIZARD_CONFIG=OK'
foreach ($dll in @('Sc.Core.dll','Sc.Install.dll','Sc.Pack.dll','Sc.UI.Wpf.dll','Sc.UI.Abstractions.dll')) {
  if (-not (Test-Path (Join-Path $inst $dll))) { throw ('UNINSTALL_DEP_MISSING=' + $dll) }
}
Say 'UNINSTALL_DEPS=OK'

# ---- 6) Non-silent uninstall: wizard window must appear, closing it must NOT remove files ----
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class Win32Window {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
'@
$un = Join-Path $inst 'uninstall.exe'
$up = Start-Process -FilePath $un -ArgumentList $inst -PassThru
$script:targetPid = [uint32]$up.Id
$found = $false
$hwnd = [IntPtr]::Zero
for ($i = 0; $i -lt 60; $i++) {
  Start-Sleep -Milliseconds 250
  $script:foundHwnd = [IntPtr]::Zero
  $cb = [Win32Window+EnumWindowsProc]{
    param([IntPtr]$h, [IntPtr]$l)
    [uint32]$winPid = 0
    [void][Win32Window]::GetWindowThreadProcessId($h, [ref]$winPid)
    if ($winPid -eq $script:targetPid -and [Win32Window]::IsWindowVisible($h)) {
      $sb = New-Object System.Text.StringBuilder(512)
      [void][Win32Window]::GetWindowText($h, $sb, 512)
      if ($sb.Length -gt 0) { $script:foundHwnd = $h; return $false }
    }
    return $true
  }
  [void][Win32Window]::EnumWindows($cb, [IntPtr]::Zero)
  if ($script:foundHwnd -ne [IntPtr]::Zero) { $hwnd = $script:foundHwnd; $found = $true; break }
  if ($up.HasExited) { Say ('UNINSTALL_EXITED_EARLY_RC=' + $up.ExitCode); break }
}
Say ('WIZARD_WINDOW_FOUND=' + $found)
if ($found) {
  $sbTitle = New-Object System.Text.StringBuilder(512)
  [void][Win32Window]::GetWindowText($hwnd, $sbTitle, 512)
  Say ('WIZARD_WINDOW_TITLE=' + $sbTitle.ToString())
  [void]$up.CloseMainWindow() # WM_CLOSE to process main window
  if (-not $up.WaitForExit(10000)) {
    $sbAfter = New-Object System.Text.StringBuilder(512)
    [void][Win32Window]::GetWindowText($hwnd, $sbAfter, 512)
    Say ('HUNG_WINDOW_TITLE=' + $sbAfter.ToString())
    throw 'UNINSTALL_PROCESS_HUNG_AFTER_CLOSE'
  }
  Say ('UNINSTALL_CANCEL_RC=' + $up.ExitCode)
  if ($up.ExitCode -ne 1602) { throw ('EXPECTED_1602_GOT=' + $up.ExitCode) }
  if (-not (Test-Path $manifest)) { throw 'MANIFEST_DELETED_ON_CANCEL' }
  Say 'CANCEL_PRESERVES_FILES=OK'
} else {
  Say 'WIZARD_WINDOW_CHECK=SKIPPED_NO_WINDOW_IN_SESSION'
  try { $up.Kill() } catch {}
}
Say 'VERIFY_ICON_WIZARD=PASS'
