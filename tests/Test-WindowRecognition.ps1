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

$testRoot = Join-Path ([IO.Path]::GetTempPath()) ("RongView-Window-Recognition-" + [Guid]::NewGuid().ToString("N"))
[IO.Directory]::CreateDirectory($testRoot) | Out-Null
$testExe = Join-Path $testRoot "WindowRecognitionHarness.exe"
$succeeded = $false
try {
    & $csc `
        /nologo `
        /target:exe `
        /platform:anycpu `
        /main:RongView.WindowRecognitionHarness `
        /out:$testExe `
        "/win32manifest:$(Join-Path $root 'src\RongView\Properties\app.manifest')" `
        "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
        "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
        "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
        "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
        "/reference:$(Join-Path $framework 'System.Drawing.dll')" `
        "/reference:$(Join-Path $framework 'System.Windows.Forms.dll')" `
        "/reference:$(Join-Path $framework 'Microsoft.VisualBasic.dll')" `
        (Join-Path $root "src\RongView\Interop\NativeMethods.cs") `
        (Join-Path $root "tests\harnesses\WindowRecognitionHarness.cs")
    if ($LASTEXITCODE -ne 0) { throw "Window recognition harness build failed." }

    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "Window recognition harness failed with exit code $LASTEXITCODE." }
    $succeeded = $true
}
finally {
    if ($succeeded -and (Test-Path -LiteralPath $testRoot)) {
        $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
        $resolvedTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        if ($resolvedTestRoot.StartsWith($resolvedTempRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Split-Path -Leaf $resolvedTestRoot).StartsWith("RongView-Window-Recognition-", [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
        }
    }
    elseif (-not $succeeded) {
        Write-Host "Window recognition test data retained at: $testRoot"
    }
}
