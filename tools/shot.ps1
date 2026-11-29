<#
    截取指定进程主窗口（或指定 hwnd）的截图，用于界面比对。
    用法： powershell -ExecutionPolicy Bypass -File shot.ps1 -Process ScreenSubtitle -Out D:\x.png
           powershell -ExecutionPolicy Bypass -File shot.ps1 -Hwnd 0x12345 -Out D:\x.png
#>
param(
    [string]$Process = "",
    [string]$Hwnd = "",
    [Parameter(Mandatory=$true)][string]$Out,
    [int]$Pad = 0
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class ShotApi {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetDpiForWindow(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  public static IntPtr FindMain(uint pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p == pid && IsWindowVisible(h)) {
        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, hh = r.Bottom - r.Top;
        if (w > 200 && hh > 100) { found = h; return false; }
      }
      return true;
    }, IntPtr.Zero);
    return found;
  }
}
"@
[void][ShotApi]::SetProcessDpiAwarenessContext([IntPtr](-4))

$h = [IntPtr]::Zero
if ($Hwnd -ne "") {
    $h = [IntPtr][int64]$Hwnd
} else {
    if ($Process -eq "") { throw "需要 -Process 或 -Hwnd" }
    $proc = Get-Process -Name $Process -ErrorAction Stop | Select-Object -First 1
    $h = [ShotApi]::FindMain([uint32]$proc.Id)
}
if ($h -eq [IntPtr]::Zero) { throw "找不到窗口" }

[void][ShotApi]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 500

$r = New-Object ShotApi+RECT
[void][ShotApi]::GetWindowRect($h, [ref]$r)
$dpi = [ShotApi]::GetDpiForWindow($h)
$w = $r.Right - $r.Left
$hh = $r.Bottom - $r.Top
Write-Host ("hwnd=0x{0:X} rect=({1},{2}) {3}x{4} dpi={5} 逻辑={6}x{7}" -f $h.ToInt64(), $r.Left, $r.Top, $w, $hh, $dpi, [int]($w * 96 / $dpi), [int]($hh * 96 / $dpi))

$x = [Math]::Max(0, $r.Left - $Pad); $y = [Math]::Max(0, $r.Top - $Pad)
$cw = $w + 2 * $Pad; $ch = $hh + 2 * $Pad
$bmp = New-Object System.Drawing.Bitmap($cw, $ch)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($cw, $ch)))
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host "已保存 $Out ($cw x $ch)"
