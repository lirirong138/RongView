$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$testOut = Join-Path $env:TEMP "RongView-SafeDocument-Test.exe"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework "WPF"

if (-not (Test-Path -LiteralPath $csc)) {
    $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    $framework = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
    $wpf = Join-Path $framework "WPF"
}

& $csc `
    /nologo `
    /target:exe `
    /platform:anycpu `
    "/out:$testOut" `
    "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
    "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
    "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
    "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
    (Join-Path $root "src\RongView\Services\FolderCatalogService.cs") `
    "/reference:$(Join-Path $framework 'System.Drawing.dll')" `
    (Join-Path $root "src\RongView\Imaging\GifFrameReader.cs") `
    (Join-Path $root "src\RongView\Imaging\ImageProcessingService.cs") `
    (Join-Path $root "src\RongView\Imaging\PsdDecoder.cs") `
    (Join-Path $root "src\RongView\Imaging\SvgImageDecoder.cs") `
    (Join-Path $root "tests\harnesses\SafeDocumentTests.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Stage 2 test compilation failed with exit code $LASTEXITCODE."
}

& $testOut
if ($LASTEXITCODE -ne 0) {
    throw "Stage 2 tests failed with exit code $LASTEXITCODE."
}
