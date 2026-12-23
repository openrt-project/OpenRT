# Saves a picture of the window that the process with the given id shows. Without a window it saves nothing.
param([Parameter(Mandatory)][int]$ProcessId, [Parameter(Mandatory)][string]$Picture)
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;

public static class GameWindow
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr canvas, uint flags);
}
'@

$window = (Get-Process -Id $ProcessId).MainWindowHandle
if ($window -eq [IntPtr]::Zero) { exit 0 }
$rect = New-Object GameWindow+Rect
if (-not [GameWindow]::GetWindowRect($window, [ref]$rect)) { throw 'ERR_START_TEST_PICTURE: the window has no size' }

$bitmap = New-Object System.Drawing.Bitmap ($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$canvas = $graphics.GetHdc()
# 2 asks for what the graphics card drew, and other windows in front of this one do not matter.
$drawn = [GameWindow]::PrintWindow($window, $canvas, 2)
$graphics.ReleaseHdc($canvas)
if (-not $drawn) { throw 'ERR_START_TEST_PICTURE: the window could not be drawn' }
$bitmap.Save($Picture, [System.Drawing.Imaging.ImageFormat]::Bmp)
