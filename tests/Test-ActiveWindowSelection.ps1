param([switch]$Preview)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root $(if ($Preview) { 'artifacts\preview\RongView.exe' } else { 'dist\RongView.exe' })
if (-not (Test-Path -LiteralPath $exe)) { throw "RongView.exe was not found. Run build.ps1 first." }

$nativeSource = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class RongViewActiveWindowProbe
{
    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }

    public sealed class WindowInfo
    {
        public IntPtr Handle;
        public NativeRect Rect;
        public bool Visible;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint sourceThread, uint targetThread, bool attach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect rect, int size);

    public static bool ForceForeground(IntPtr hwnd)
    {
        uint targetProcess;
        var targetThread = GetWindowThreadProcessId(hwnd, out targetProcess);
        var currentThread = GetCurrentThreadId();
        uint foregroundProcess;
        var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out foregroundProcess);
        var foregroundAttached = foregroundThread != 0 && foregroundThread != currentThread && foregroundThread != targetThread &&
                                 AttachThreadInput(currentThread, foregroundThread, true);
        var attached = targetThread != 0 && targetThread != currentThread &&
                       AttachThreadInput(currentThread, targetThread, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            SetFocus(hwnd);
            return GetForegroundWindow() == hwnd;
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, targetThread, false);
            if (foregroundAttached) AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    public static bool TryGetVisibleBounds(IntPtr hwnd, out NativeRect rect)
    {
        if (DwmGetWindowAttribute(hwnd, 9, out rect, Marshal.SizeOf(typeof(NativeRect))) == 0 && rect.Width > 0 && rect.Height > 0)
            return true;
        return GetWindowRect(hwnd, out rect) && rect.Width > 0 && rect.Height > 0;
    }

    public static WindowInfo[] GetWindows(int processId)
    {
        var result = new List<WindowInfo>();
        EnumWindows((hwnd, lParam) =>
        {
            uint ownerProcessId;
            GetWindowThreadProcessId(hwnd, out ownerProcessId);
            if (ownerProcessId != (uint)processId) return true;
            NativeRect rect;
            TryGetVisibleBounds(hwnd, out rect);
            result.Add(new WindowInfo { Handle = hwnd, Rect = rect, Visible = IsWindowVisible(hwnd) });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }
}
'@

Add-Type -TypeDefinition $nativeSource -Language CSharp

$existing = @(Get-Process -Name "RongView" -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $exe } catch { $false } })
if ($existing.Count -gt 0) { throw "Close running RongView instances before the active-window selection test." }

$testRoot = Join-Path ([IO.Path]::GetTempPath()) ("RongView-Active-Window-" + [Guid]::NewGuid().ToString("N"))
[IO.Directory]::CreateDirectory($testRoot) | Out-Null
$previousAppData = $env:RONGVIEW_APPDATA
$process = $null
$succeeded = $false
try {
    $env:RONGVIEW_APPDATA = $testRoot
    $imagePath = Join-Path $root "assets\app-icon.png"
    $process = Start-Process -FilePath $exe -ArgumentList ('"' + $imagePath + '"') -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        Start-Sleep -Milliseconds 120
        $process.Refresh()
    } while (-not $process.HasExited -and $process.MainWindowHandle -eq 0 -and [DateTime]::UtcNow -lt $deadline)
    if ($process.HasExited -or $process.MainWindowHandle -eq 0) { throw "RongView did not expose its image window." }

    if (-not [RongViewActiveWindowProbe]::ForceForeground($process.MainWindowHandle)) {
        throw "Could not make the RongView image window foreground for the test."
    }
    Start-Sleep -Milliseconds 180

    $expectedBounds = [RongViewActiveWindowProbe+NativeRect]::new()
    if (-not [RongViewActiveWindowProbe]::TryGetVisibleBounds($process.MainWindowHandle, [ref]$expectedBounds)) {
        throw "Could not read the active image window bounds."
    }

    [RongViewActiveWindowProbe]::PostMessage(
        $process.MainWindowHandle,
        0x0312,
        [IntPtr]0x4943,
        [IntPtr]::Zero) | Out-Null

    $logPath = Join-Path $testRoot "Logs\RongView.log"
    $targetLine = $null
    $targetDeadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        Start-Sleep -Milliseconds 100
        if (Test-Path -LiteralPath $logPath) {
            $targetLine = Get-Content -LiteralPath $logPath | Where-Object { $_ -match '\[Screenshot\.Target\]' } | Select-Object -Last 1
        }
    } while ([string]::IsNullOrWhiteSpace($targetLine) -and [DateTime]::UtcNow -lt $targetDeadline)
    if ([string]::IsNullOrWhiteSpace($targetLine)) { throw "Screenshot did not record an active-window target." }

    $match = [regex]::Match($targetLine, 'hwnd=0x([0-9A-F]+); bounds=(-?\d+),(-?\d+) (\d+)x(\d+)')
    if (-not $match.Success) { throw "Could not parse screenshot target diagnostics: $targetLine" }
    $actualHandle = [Int64]::Parse($match.Groups[1].Value, [Globalization.NumberStyles]::HexNumber)
    $actualLeft = [int]$match.Groups[2].Value
    $actualTop = [int]$match.Groups[3].Value
    $actualWidth = [int]$match.Groups[4].Value
    $actualHeight = [int]$match.Groups[5].Value
    $exactTarget = $actualHandle -eq $process.MainWindowHandle.ToInt64() -and
                   $actualLeft -eq $expectedBounds.Left -and
                   $actualTop -eq $expectedBounds.Top -and
                   $actualWidth -eq $expectedBounds.Width -and
                   $actualHeight -eq $expectedBounds.Height
    if (-not $exactTarget) {
        throw "Active target mismatch. Expected hwnd=0x$($process.MainWindowHandle.ToInt64().ToString('X')) $($expectedBounds.Left),$($expectedBounds.Top) $($expectedBounds.Width)x$($expectedBounds.Height); actual=$targetLine"
    }

    $overlays = @([RongViewActiveWindowProbe]::GetWindows($process.Id) | Where-Object {
        $_.Handle -ne $process.MainWindowHandle -and $_.Visible
    })
    foreach ($overlay in $overlays) {
        [RongViewActiveWindowProbe]::PostMessage($overlay.Handle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    }

    $succeeded = $true
    Write-Host "ACTIVE_WINDOW_SELECTION=PASS; hwnd=0x$($actualHandle.ToString('X')); bounds=$actualLeft,$actualTop ${actualWidth}x${actualHeight}"
}
finally {
    $env:RONGVIEW_APPDATA = $previousAppData
    if ($null -ne $process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
        $process.WaitForExit()
    }
    if ($succeeded -and (Test-Path -LiteralPath $testRoot)) {
        $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
        $resolvedTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        if ($resolvedTestRoot.StartsWith($resolvedTempRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Split-Path -Leaf $resolvedTestRoot).StartsWith("RongView-Active-Window-", [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
        }
    }
    elseif (-not $succeeded) {
        Write-Host "Active-window selection test data retained at: $testRoot"
    }
}
