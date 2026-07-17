$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = Join-Path $root "dist"
$exe = Join-Path $outDir "RongView.exe"
$icon = Join-Path $root "app-icon.ico"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework "WPF"

if (-not (Test-Path -LiteralPath $csc)) {
    $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    $framework = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
    $wpf = Join-Path $framework "WPF"
}

if (-not (Test-Path -LiteralPath $csc)) {
    throw "C# compiler was not found. Install .NET Framework 4.x Developer Pack or Visual Studio Build Tools."
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null
Remove-Item -LiteralPath (Join-Path $outDir "ImageViwer.exe") -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $outDir "Register-ImageViwer.ps1") -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $outDir "Register-ImageViwer-As-Admin.bat") -Force -ErrorAction SilentlyContinue

if (-not (Test-Path -LiteralPath $icon)) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\make_ico.ps1")
}

$sources = Get-ChildItem -LiteralPath $root -Filter "*.cs" |
    Sort-Object Name |
    ForEach-Object { $_.FullName }

& $csc `
    /nologo `
    /target:winexe `
    /platform:anycpu `
    /out:$exe `
    /win32icon:$icon `
    "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
    "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
    "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
    "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
    "/reference:$(Join-Path $framework 'System.Drawing.dll')" `
    "/reference:$(Join-Path $framework 'System.Windows.Forms.dll')" `
    "/reference:$(Join-Path $framework 'Microsoft.VisualBasic.dll')" `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

Copy-Item -LiteralPath (Join-Path $root "Register-RongView.ps1") -Destination $outDir -Force
Copy-Item -LiteralPath (Join-Path $root "Register-RongView-As-Admin.bat") -Destination $outDir -Force
if (Test-Path -LiteralPath $icon) {
    Copy-Item -LiteralPath $icon -Destination $outDir -Force
}

$iconsDir = Join-Path $root "icons"
if (Test-Path -LiteralPath $iconsDir) {
    Copy-Item -LiteralPath $iconsDir -Destination $outDir -Recurse -Force
}

Write-Host "Built: $exe"
