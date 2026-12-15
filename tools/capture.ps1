param([string]$page = "overview", [int]$wait = 4)

$ErrorActionPreference = 'Stop'
Get-Process AstraTweak -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$src = @'
using System;
using System.Runtime.InteropServices;
public class Win32Capture {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
Add-Type -TypeDefinition $src
Add-Type -AssemblyName System.Drawing

$appArgs = if ($page -eq 'overview') { @() } else { @("--page=$page") }
$startParams = @{
    FilePath = (Join-Path $PSScriptRoot '..\src\AstraTweak\bin\Debug\net8.0-windows\AstraTweak.exe')
    PassThru = $true
}
if ($appArgs.Count -gt 0) { $startParams.ArgumentList = $appArgs }
$proc = Start-Process @startParams
Start-Sleep -Seconds $wait
$p = Get-Process -Id $proc.Id -ErrorAction SilentlyContinue
if (-not $p) { Write-Output "APP EXITED"; exit 1 }

$h = $p.MainWindowHandle
$r = New-Object Win32Capture+RECT
[Win32Capture]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[Win32Capture]::PrintWindow($h, $hdc, 2) | Out-Null
$g.ReleaseHdc($hdc); $g.Dispose()
$path = Join-Path $env:TEMP "astra-$page.png"
$bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output $path
