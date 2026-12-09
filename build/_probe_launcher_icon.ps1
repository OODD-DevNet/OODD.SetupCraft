$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class IconProbe2 {
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
  public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint icons);
}
'@
$exe = (Resolve-Path 'build\_studio_package\cli\runtime\SetupCraft.exe').Path
$n = [IconProbe2]::ExtractIconEx($exe, -1, $null, $null, 0)
Write-Output ('LAUNCHER_EXE_ICON_COUNT=' + $n)
if ($n -lt 1) { throw 'LAUNCHER_EXE_HAS_NO_ICON' }
Write-Output 'LAUNCHER_ICON_OK'
