param(
    [Parameter(Mandatory=$true)][string]$Action,
    [int]$X = 0,
    [int]$Y = 0,
    [int]$W = 0,
    [int]$H = 0,
    [string]$Src = "",
    [string]$Out = "",
    [string]$Text = "",
    [string]$ProcessName = "DiskMap"
)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32Tool {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
"@
[Win32Tool]::SetProcessDPIAware() | Out-Null

$proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Error "window not found"; exit 1 }
$hwnd = $proc.MainWindowHandle
$rect = New-Object Win32Tool+RECT
[Win32Tool]::GetWindowRect($hwnd, [ref]$rect) | Out-Null

function Move-To([int]$sx, [int]$sy) {
    [Win32Tool]::SetCursorPos($sx, $sy) | Out-Null
    Start-Sleep -Milliseconds 60
    # generate real relative mouse input so WinUI receives WM_POINTER move events
    [Win32Tool]::mouse_event(0x0001, 1, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 50
    [Win32Tool]::mouse_event(0x0001, [uint32]::MaxValue, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 100
}

if ($Action -eq "info") {
    $pt = New-Object Win32Tool+POINT
    $okCur = [Win32Tool]::GetCursorPos([ref]$pt)
    $fg = [Win32Tool]::GetForegroundWindow()
    [uint32]$fgPid = 0
    [Win32Tool]::GetWindowThreadProcessId($fg, [ref]$fgPid) | Out-Null
    $fgName = ""
    try { $fgName = (Get-Process -Id $fgPid -ErrorAction SilentlyContinue).ProcessName } catch { }
    Write-Output ("hwnd={0} rect=({1},{2})-({3},{4}) size={5}x{6} cursor=({7},{8}) ok={9} fg={10}/{11} thisPid={12}" -f $hwnd, $rect.Left, $rect.Top, $rect.Right, $rect.Bottom, ($rect.Right-$rect.Left), ($rect.Bottom-$rect.Top), $pt.X, $pt.Y, $okCur, $fgName, $fgPid, $PID)
}
elseif ($Action -eq "shot") {
    $w = $rect.Right - $rect.Left; $hh = $rect.Bottom - $rect.Top
    if (-not $Out) { $Out = "C:\Users\TRSEIMC\WorkBuddy\2026-12-17-22-13-52\DiskMap\winshot.png" }
    $bmp = New-Object System.Drawing.Bitmap($w, $hh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size($w, $hh)))
    $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Output "saved $Out ($w x $hh) at ($($rect.Left),$($rect.Top))"
}
elseif ($Action -eq "crop") {
    $srcImg = [System.Drawing.Image]::FromFile($Src)
    $bmp = New-Object System.Drawing.Bitmap($W, $H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.DrawImage($srcImg, (New-Object System.Drawing.Rectangle(0, 0, $W, $H)), (New-Object System.Drawing.Rectangle($X, $Y, $W, $H)), [System.Drawing.GraphicsUnit]::Pixel)
    $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose(); $srcImg.Dispose()
    Write-Output "cropped $Out ($W x $H) from ($X,$Y)"
}
elseif ($Action -eq "fg") {
    [Win32Tool]::SetForegroundWindow($hwnd) | Out-Null
}
elseif ($Action -eq "move") {
    Move-To ($rect.Left + $X) ($rect.Top + $Y)
    Write-Output ("moved to screen ({0},{1})" -f ($rect.Left + $X), ($rect.Top + $Y))
}
elseif ($Action -eq "click" -or $Action -eq "rclick" -or $Action -eq "dblclick") {
    [Win32Tool]::SetForegroundWindow($hwnd) | Out-Null
    Start-Sleep -Milliseconds 150
    $sx = $rect.Left + $X; $sy = $rect.Top + $Y
    Move-To $sx $sy
    $down = 0x0002; $up = 0x0004
    $rdown = 0x0008; $rup = 0x0010
    if ($Action -eq "rclick") {
        [Win32Tool]::mouse_event($rdown, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60
        [Win32Tool]::mouse_event($rup, 0, 0, 0, [UIntPtr]::Zero)
    } else {
        $count = if ($Action -eq "dblclick") { 2 } else { 1 }
        for ($i = 0; $i -lt $count; $i++) {
            [Win32Tool]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40
            [Win32Tool]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 90
        }
    }
    Write-Output "$Action at window ($X,$Y) screen ($sx,$sy)"
}
elseif ($Action -eq "text") {
    [Win32Tool]::SetForegroundWindow($hwnd) | Out-Null
    Start-Sleep -Milliseconds 150
    Move-To ($rect.Left + $X) ($rect.Top + $Y)
    [Win32Tool]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40
    [Win32Tool]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 250
    Set-Clipboard -Value $Text
    $ctrl = [byte]0x11; $sc = [byte][Win32Tool]::MapVirtualKey(0x11, 0)
    [Win32Tool]::keybd_event($ctrl, $sc, 0, [UIntPtr]::Zero)
    foreach ($vk in @(0x41, 0x56)) {
        $b = [byte]$vk; $s = [byte][Win32Tool]::MapVirtualKey([uint32]$vk, 0)
        [Win32Tool]::keybd_event($b, $s, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40
        [Win32Tool]::keybd_event($b, $s, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120
    }
    [Win32Tool]::keybd_event($ctrl, $sc, 2, [UIntPtr]::Zero)
    Write-Output "typed at window ($X,$Y): $Text"
}
elseif ($Action -eq "rawclick" -or $Action -eq "rawrclick") {
    $sx = $rect.Left + $X; $sy = $rect.Top + $Y
    Move-To $sx $sy
    $dn = if ($Action -eq "rawrclick") { 0x0008 } else { 0x0002 }
    $up = if ($Action -eq "rawrclick") { 0x0010 } else { 0x0004 }
    [Win32Tool]::mouse_event($dn, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60
    [Win32Tool]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
    Write-Output "$Action at screen ($sx,$sy)"
}
elseif ($Action -eq "rawtext") {
    Set-Clipboard -Value $Text
    $ctrl = [byte]0x11; $sc = [byte][Win32Tool]::MapVirtualKey(0x11, 0)
    [Win32Tool]::keybd_event($ctrl, $sc, 0, [UIntPtr]::Zero)
    foreach ($vk in @(0x41, 0x56)) {
        $b = [byte]$vk; $s = [byte][Win32Tool]::MapVirtualKey([uint32]$vk, 0)
        [Win32Tool]::keybd_event($b, $s, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40
        [Win32Tool]::keybd_event($b, $s, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120
    }
    [Win32Tool]::keybd_event($ctrl, $sc, 2, [UIntPtr]::Zero)
    Write-Output "rawtext: $Text"
}
elseif ($Action -eq "rawkey") {
    $vk = [byte]$X
    $scan = [byte][Win32Tool]::MapVirtualKey([uint32]$vk, 0)
    [Win32Tool]::keybd_event($vk, $scan, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 50
    [Win32Tool]::keybd_event($vk, $scan, 2, [UIntPtr]::Zero)
    Write-Output "rawkey 0x$($vk.ToString('X2'))"
}
elseif ($Action -eq "key") {
    # X = virtual key code (e.g. 0x0D Enter, 0x1B Esc)
    [Win32Tool]::SetForegroundWindow($hwnd) | Out-Null
    $vk = [byte]$X
    $scan = [byte][Win32Tool]::MapVirtualKey([uint32]$vk, 0)
    [Win32Tool]::keybd_event($vk, $scan, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40
    [Win32Tool]::keybd_event($vk, $scan, 2, [UIntPtr]::Zero)
    Write-Output "key 0x$($vk.ToString('X2'))"
}
