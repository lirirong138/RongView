$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $framework "csc.exe"
$wpf = Join-Path $framework "WPF"
if (-not (Test-Path -LiteralPath $csc)) {
    $framework = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
    $csc = Join-Path $framework "csc.exe"
    $wpf = Join-Path $framework "WPF"
}
if (-not (Test-Path -LiteralPath $csc)) { throw "C# compiler was not found." }

$testRoot = Join-Path ([IO.Path]::GetTempPath()) ("RongView-Dpi-Recovery-" + [Guid]::NewGuid().ToString("N"))
[IO.Directory]::CreateDirectory($testRoot) | Out-Null
$testExe = Join-Path $testRoot "ScreenshotDpiRecoveryHarness.exe"
$succeeded = $false
try {
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $root "src\RongView") -Filter "*.cs" -Recurse -File |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        Sort-Object FullName |
        ForEach-Object FullName)
    $sources += Join-Path $root "tests\harnesses\ScreenshotDpiRecoveryHarness.cs"
    & $csc `
        /nologo `
        /target:exe `
        /platform:anycpu `
        /main:RongView.ScreenshotDpiRecoveryHarness `
        /out:$testExe `
        "/win32manifest:$(Join-Path $root 'src\RongView\Properties\app.manifest')" `
        "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
        "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
        "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
        "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
        "/reference:$(Join-Path $framework 'System.Drawing.dll')" `
        "/reference:$(Join-Path $framework 'System.Windows.Forms.dll')" `
        "/reference:$(Join-Path $framework 'Microsoft.VisualBasic.dll')" `
        $sources
    if ($LASTEXITCODE -ne 0) { throw "DPI recovery harness build failed." }

    $previousAppData = $env:RONGVIEW_APPDATA
    $env:RONGVIEW_APPDATA = Join-Path $testRoot "AppData"
    try {
        & $testExe
        if ($LASTEXITCODE -ne 0) { throw "DPI recovery harness failed with exit code $LASTEXITCODE." }
    }
    finally {
        $env:RONGVIEW_APPDATA = $previousAppData
    }
    $succeeded = $true
}
finally {
    if ($succeeded -and (Test-Path -LiteralPath $testRoot)) {
        $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
        $resolvedTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        if ($resolvedTestRoot.StartsWith($resolvedTempRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Split-Path -Leaf $resolvedTestRoot).StartsWith("RongView-Dpi-Recovery-", [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
        }
    }
    elseif (-not $succeeded) {
        Write-Host "DPI recovery test data retained at: $testRoot"
    }
}
