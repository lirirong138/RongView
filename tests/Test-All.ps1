param(
    [switch]$SkipBuild,
    [switch]$RuntimeSmoke,
    [switch]$Preview
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if (-not $SkipBuild) {
    & (Join-Path $root "build.ps1") -Preview:$Preview
}

& (Join-Path $root "tests\Test-RepositoryLayout.ps1")
if ($LASTEXITCODE -ne 0) { throw "Repository layout validation failed." }

& (Join-Path $root "tests\Test-Stage2.ps1")
if ($LASTEXITCODE -ne 0) { throw "Stage 2 regression tests failed." }

& (Join-Path $root "tests\Test-SafeDocuments.ps1")
& (Join-Path $root "tests\Test-ViewerSafety.ps1")
& (Join-Path $root "tests\Test-SequenceBrowsing.ps1")
& (Join-Path $root "tests\Test-SequenceView.ps1")
& (Join-Path $root "tests\Test-Reliability.ps1")
& (Join-Path $root "tests\Test-Interaction.ps1")
& (Join-Path $root "tests\Test-Browsing.ps1")
& (Join-Path $root "tests\Test-Updates.ps1")
& (Join-Path $root "tests\Test-GifPlayback.ps1")
& (Join-Path $root "tests\Test-DeletedImageRecovery.ps1")
& (Join-Path $root "tests\Test-Installer.ps1") -Preview:$Preview
& (Join-Path $root "tests\Test-AnnotationInteraction.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Annotation interaction tests failed." }

& (Join-Path $root "tests\Test-ScreenshotOcr.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Screenshot OCR tests failed." }

& (Join-Path $root "tests\Test-ScreenshotTranslation.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Screenshot translation tests failed." }

$output = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
& (Join-Path $root "tests\Test-Release.ps1") -PackageRoot $output -RuntimeSmoke:$RuntimeSmoke
if ($LASTEXITCODE -ne 0) { throw "Release validation failed." }

& (Join-Path $root "tests\Test-ScreenshotGeometry.ps1") -ExecutablePath (Join-Path $output 'RongView.exe')
if ($LASTEXITCODE -ne 0) { throw "Screenshot geometry regression tests failed." }

& (Join-Path $root "tests\Test-WindowRecognition.ps1")
if ($LASTEXITCODE -ne 0) { throw "Window recognition regression test failed." }

& (Join-Path $root "tests\Test-ActiveWindowSelection.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Active-window screenshot integration test failed." }

& (Join-Path $root "tests\Test-SingleInstanceActivation.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Single-instance activation test failed." }

& (Join-Path $root "tests\Test-ScreenshotDpiRecovery.ps1")
if ($LASTEXITCODE -ne 0) { throw "Screenshot stale-DPI recovery test failed." }

& (Join-Path $root "tests\Test-NavigationVisual.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Navigation visual rendering tests failed." }

& (Join-Path $root "tests\Test-PrintFeature.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Print feature tests failed." }

& (Join-Path $root "tests\Test-PinnedImageTransforms.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { throw "Pinned image transform tests failed." }

$msbuild = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if (Test-Path -LiteralPath $msbuild) {
    & $msbuild (Join-Path $root "src\RongView\RongView.csproj") /t:Build /p:Configuration=Release /p:Platform=x64 /nologo /verbosity:minimal
    if ($LASTEXITCODE -ne 0) { throw "Visual Studio project build failed." }
}

Write-Host "ALL_TESTS=PASS"
