param(
    [int]$WindowPid,
    [long]$WindowHandle = 0,
    [int]$ClickX = -1,
    [int]$ClickY = -1,
    [string]$Keys = "",
    [int]$DelayMs = 800,
    [string]$Out = ""
)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public struct PRECT { public int Left, Top, Right, Bottom; }
public static class UiProbe {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out PRECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  public const uint LEFTDOWN = 0x02, LEFTUP = 0x04;
}
'@
$h = if ($WindowHandle -ne 0) { [IntPtr]$WindowHandle } else { (Get-Process -Id $WindowPid).MainWindowHandle }
[UiProbe]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 500
$r = New-Object PRECT
[UiProbe]::GetWindowRect($h, [ref]$r) | Out-Null
if ($ClickX -ge 0) {
    [UiProbe]::SetCursorPos($r.Left + $ClickX, $r.Top + $ClickY) | Out-Null
    Start-Sleep -Milliseconds 200
    [UiProbe]::mouse_event([UiProbe]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    [UiProbe]::mouse_event([UiProbe]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
}
if ($Keys -ne "") {
    $wsh = New-Object -ComObject WScript.Shell
    $wsh.SendKeys($Keys)
}
Start-Sleep -Milliseconds $DelayMs
if ($Out -ne "") {
    [UiProbe]::GetWindowRect($h, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    "saved $Out"
}
