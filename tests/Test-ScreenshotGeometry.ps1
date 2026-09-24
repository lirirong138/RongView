param(
    [int]$Iterations = 8,
    [int]$BackgroundDelayMilliseconds = 1500,
    [string]$CapturePath = "",
    [string]$ExecutablePath = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$exe = if ([string]::IsNullOrWhiteSpace($ExecutablePath)) {
    Join-Path $root "dist\RongView.exe"
}
else {
    [IO.Path]::GetFullPath($ExecutablePath)
}
if (-not (Test-Path -LiteralPath $exe)) { throw "RongView.exe was not found. Run build.ps1 first." }
if ($Iterations -lt 1 -or $Iterations -gt 50) { throw "Iterations must be between 1 and 50." }

$nativeSource = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

public static class RongViewScreenshotGeometryProbe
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
        public uint Dpi;
    }

    [DllImport("shcore.dll")]
    public static extern int GetProcessDpiAwareness(IntPtr process, out int awareness);

    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public static WindowInfo[] GetWindows(int processId)
    {
        var result = new List<WindowInfo>();
        EnumWindows((hwnd, lParam) =>
        {
            uint ownerProcessId;
            GetWindowThreadProcessId(hwnd, out ownerProcessId);
            if (ownerProcessId != (uint)processId) return true;
            NativeRect rect;
            GetWindowRect(hwnd, out rect);
            uint dpi = 0;
            try { dpi = GetDpiForWindow(hwnd); } catch { }
            result.Add(new WindowInfo { Handle = hwnd, Rect = rect, Visible = IsWindowVisible(hwnd), Dpi = dpi });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }
}
'@

Add-Type -TypeDefinition $nativeSource -Language CSharp

$testRoot = Join-Path ([IO.Path]::GetTempPath()) ("RongView-Screenshot-Geometry-" + [Guid]::NewGuid().ToString("N"))
[IO.Directory]::CreateDirectory($testRoot) | Out-Null
$process = $null
$succeeded = $false
$previousDpiContext = [IntPtr]::Zero

try {
    # DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4. This keeps the probe's
    # GetSystemMetrics/GetWindowRect values in the same physical pixel space as RongView.
    $previousDpiContext = [RongViewScreenshotGeometryProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))

    $startInfo = [Diagnostics.ProcessStartInfo]::new($exe)
    $startInfo.UseShellExecute = $false
    $startInfo.EnvironmentVariables["RONGVIEW_APPDATA"] = $testRoot
    $process = [Diagnostics.Process]::Start($startInfo)

    $deadline = [DateTime]::UtcNow.AddSeconds(12)
    do {
        Start-Sleep -Milliseconds 100
        $process.Refresh()
    } while ($process.MainWindowHandle -eq [IntPtr]::Zero -and [DateTime]::UtcNow -lt $deadline)
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) { throw "Main window did not initialize." }

    $awareness = -1
    $awarenessResult = [RongViewScreenshotGeometryProbe]::GetProcessDpiAwareness($process.Handle, [ref]$awareness)
    if ($awarenessResult -ne 0 -or $awareness -ne 2) {
        throw "Expected per-monitor DPI awareness (2), actual=$awareness, HRESULT=$awarenessResult."
    }

    $virtualLeft = [RongViewScreenshotGeometryProbe]::GetSystemMetrics(76)
    $virtualTop = [RongViewScreenshotGeometryProbe]::GetSystemMetrics(77)
    $virtualWidth = [RongViewScreenshotGeometryProbe]::GetSystemMetrics(78)
    $virtualHeight = [RongViewScreenshotGeometryProbe]::GetSystemMetrics(79)
    if ($virtualWidth -le 0 -or $virtualHeight -le 0) { throw "Virtual screen metrics are invalid." }

    # Put the owner window in the same background/minimized state that previously
    # allowed its WPF transform to become stale.
    [RongViewScreenshotGeometryProbe]::PostMessage(
        $process.MainWindowHandle,
        0x0112,
        [IntPtr]0xF020,
        [IntPtr]::Zero) | Out-Null
    Start-Sleep -Milliseconds $BackgroundDelayMilliseconds

    $observed = @()
    $logPath = Join-Path $testRoot "Logs\RongView.log"
    for ($iteration = 1; $iteration -le $Iterations; $iteration++) {
        [RongViewScreenshotGeometryProbe]::PostMessage(
            $process.MainWindowHandle,
            0x0312,
            [IntPtr]0x4943,
            [IntPtr]::Zero) | Out-Null

        $overlay = $null
        $overlayDeadline = [DateTime]::UtcNow.AddSeconds(8)
        do {
            Start-Sleep -Milliseconds 100
            $overlay = [RongViewScreenshotGeometryProbe]::GetWindows($process.Id) |
                Where-Object {
                    $_.Handle -ne $process.MainWindowHandle -and
                    $_.Visible -and
                    $_.Rect.Left -eq $virtualLeft -and
                    $_.Rect.Top -eq $virtualTop -and
                    $_.Rect.Width -eq $virtualWidth -and
                    $_.Rect.Height -eq $virtualHeight
                } |
                Select-Object -First 1
        } while ($null -eq $overlay -and [DateTime]::UtcNow -lt $overlayDeadline)

        if ($null -eq $overlay) {
            $visibleRects = [RongViewScreenshotGeometryProbe]::GetWindows($process.Id) |
                Where-Object { $_.Visible } |
                ForEach-Object { "$($_.Rect.Left),$($_.Rect.Top) $($_.Rect.Width)x$($_.Rect.Height)" }
            throw "Iteration $iteration did not create an exact virtual-screen overlay. Visible=$($visibleRects -join '; ')"
        }
        if ($overlay.Dpi -lt 48 -or $overlay.Dpi -gt 768) {
            throw "Iteration $iteration returned an invalid overlay DPI: $($overlay.Dpi)."
        }

        $observed += "$($overlay.Rect.Width)x$($overlay.Rect.Height)@$($overlay.Dpi)"
        $diagnosticDeadline = [DateTime]::UtcNow.AddSeconds(3)
        do {
            Start-Sleep -Milliseconds 80
            $diagnosticCount = if (Test-Path -LiteralPath $logPath) {
                @(Get-Content -LiteralPath $logPath | Where-Object { $_ -match '\[Screenshot\.Overlay\]' }).Count
            }
            else {
                0
            }
        } while ($diagnosticCount -lt $iteration -and [DateTime]::UtcNow -lt $diagnosticDeadline)
        if ($diagnosticCount -lt $iteration) {
            throw "Iteration $iteration did not write its final overlay geometry diagnostics."
        }

        if ($iteration -eq 1 -and -not [string]::IsNullOrWhiteSpace($CapturePath)) {
            Add-Type -AssemblyName System.Drawing
            $resolvedCapturePath = [IO.Path]::GetFullPath($CapturePath)
            $captureDirectory = [IO.Path]::GetDirectoryName($resolvedCapturePath)
            if (-not [string]::IsNullOrWhiteSpace($captureDirectory)) {
                [IO.Directory]::CreateDirectory($captureDirectory) | Out-Null
            }
            $captureBitmap = [Drawing.Bitmap]::new($virtualWidth, $virtualHeight)
            try {
                $captureGraphics = [Drawing.Graphics]::FromImage($captureBitmap)
                try {
                    $captureGraphics.CopyFromScreen($virtualLeft, $virtualTop, 0, 0, $captureBitmap.Size)
                }
                finally {
                    $captureGraphics.Dispose()
                }
                $captureBitmap.Save($resolvedCapturePath, [Drawing.Imaging.ImageFormat]::Png)
            }
            finally {
                $captureBitmap.Dispose()
            }
        }

        [RongViewScreenshotGeometryProbe]::PostMessage(
            $overlay.Handle,
            0x0010,
            [IntPtr]::Zero,
            [IntPtr]::Zero) | Out-Null

        $closeDeadline = [DateTime]::UtcNow.AddSeconds(4)
        do {
            Start-Sleep -Milliseconds 80
            $stillOpen = [RongViewScreenshotGeometryProbe]::GetWindows($process.Id) |
                Where-Object { $_.Handle -eq $overlay.Handle -and $_.Visible } |
                Select-Object -First 1
        } while ($null -ne $stillOpen -and [DateTime]::UtcNow -lt $closeDeadline)
        if ($null -ne $stillOpen) { throw "Iteration $iteration overlay did not close." }
    }

    $log = Get-Content -LiteralPath $logPath
    $openLines = @($log | Where-Object { $_ -match '\[Screenshot\.Open\]' })
    $overlayLines = @($log | Where-Object { $_ -match '\[Screenshot\.Overlay\]' })
    if ($openLines.Count -ne $Iterations -or $overlayLines.Count -ne $Iterations) {
        throw "Expected $Iterations geometry log pairs; open=$($openLines.Count), overlay=$($overlayLines.Count)."
    }
    foreach ($line in $overlayLines) {
        $expected = "requested=$virtualLeft,$virtualTop ${virtualWidth}x${virtualHeight}; actual=$virtualLeft,$virtualTop ${virtualWidth}x${virtualHeight}"
        $content = "contentPixels=${virtualWidth}x${virtualHeight}"
        $bitmap = "bitmap=${virtualWidth}x${virtualHeight}"
        if (-not $line.Contains($expected) -or
            -not $line.Contains($content) -or
            -not $line.Contains($bitmap) -or
            -not $line.Contains("reveal=stable") -or
            -not $line.Contains("opacity=1") -or
            -not $line.Contains("revealed=True")) {
            throw "Overlay window or rendered content does not match physical pixels: $line"
        }
    }

    $succeeded = $true
    [ordered]@{
        status = "PASS"
        awareness = $awareness
        virtualScreenPixels = "${virtualWidth}x${virtualHeight}"
        backgroundState = "minimized"
        iterations = $Iterations
        observed = $observed
    } | ConvertTo-Json -Compress
}
finally {
    if ($null -ne $process -and -not $process.HasExited) {
        $process.Kill()
        $process.WaitForExit()
    }
    if ($previousDpiContext -ne [IntPtr]::Zero) {
        [RongViewScreenshotGeometryProbe]::SetThreadDpiAwarenessContext($previousDpiContext) | Out-Null
    }
    if ($succeeded) {
        $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
        $resolvedTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        $safeLeaf = Split-Path -Leaf $resolvedTestRoot
        if ($resolvedTestRoot.StartsWith($resolvedTempRoot, [StringComparison]::OrdinalIgnoreCase) -and
            $safeLeaf.StartsWith("RongView-Screenshot-Geometry-", [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
        }
    }
    else {
        Write-Host "Screenshot geometry test data retained at: $testRoot"
    }
}
