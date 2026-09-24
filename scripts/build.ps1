param([switch]$Preview)
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $root "src\RongView"
$assetsRoot = Join-Path $root "assets"
$packagingRoot = Join-Path $root "packaging\windows"
$outDir = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
$exe = Join-Path $outDir "RongView.exe"
$icon = Join-Path $assetsRoot "app-icon.ico"
$manifest = Join-Path $sourceRoot "Properties\app.manifest"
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

$resolvedRoot = [IO.Path]::GetFullPath($root).TrimEnd([IO.Path]::DirectorySeparatorChar)
$resolvedOutDir = [IO.Path]::GetFullPath($outDir).TrimEnd([IO.Path]::DirectorySeparatorChar)
$expectedOutput = [IO.Path]::GetFullPath((Join-Path $resolvedRoot $(if ($Preview) { 'artifacts\preview' } else { 'dist' })))
if ($resolvedOutDir -ne $expectedOutput) {
    throw "Refusing to clean an unexpected build output directory: $resolvedOutDir"
}
$resolvedExe = [IO.Path]::GetFullPath($exe)
$runningDistInstances = @(Get-Process -Name "RongView" -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and [IO.Path]::GetFullPath($_.Path) -eq $resolvedExe } catch { $false }
})
if ($runningDistInstances.Count -gt 0) {
    $processIds = ($runningDistInstances | ForEach-Object { $_.Id }) -join ", "
    throw "Close the RongView instance running from dist before building (PID: $processIds)."
}
if (Test-Path -LiteralPath $resolvedOutDir) {
    Get-ChildItem -LiteralPath $resolvedOutDir -Force | Remove-Item -Recurse -Force
}
else {
    New-Item -ItemType Directory -Force -Path $resolvedOutDir | Out-Null
}

if (-not (Test-Path -LiteralPath $icon)) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\assets\make_ico.ps1")
}

$sources = Get-ChildItem -LiteralPath $sourceRoot -Filter "*.cs" -Recurse -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
    Sort-Object Name |
    ForEach-Object { $_.FullName }

& $csc `
    /nologo `
    /target:winexe `
    /platform:anycpu `
    /out:$exe `
    /win32icon:$icon `
    /win32manifest:$manifest `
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

Copy-Item -LiteralPath (Join-Path $packagingRoot "Register-RongView.ps1") -Destination $outDir -Force
Copy-Item -LiteralPath (Join-Path $packagingRoot "Register-RongView-As-Admin.bat") -Destination $outDir -Force
Copy-Item -LiteralPath (Join-Path $packagingRoot "Unregister-RongView.ps1") -Destination $outDir -Force
foreach ($name in @('Install-RongView.ps1','Install-RongView.cmd','Uninstall-RongView.ps1','Uninstall-RongView.cmd')) {
    Copy-Item -LiteralPath (Join-Path $packagingRoot $name) -Destination $outDir -Force
}
if (Test-Path -LiteralPath $icon) {
    Copy-Item -LiteralPath $icon -Destination $outDir -Force
}
Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination $outDir -Force

$iconsDir = Join-Path $assetsRoot "icons"
Copy-Item -LiteralPath (Join-Path $assetsRoot 'format-probes') -Destination $outDir -Recurse -Force
if (Test-Path -LiteralPath $iconsDir) {
    Copy-Item -LiteralPath $iconsDir -Destination $outDir -Recurse -Force
}

$licensesDir = Join-Path $root "licenses"
if (Test-Path -LiteralPath $licensesDir) {
    Copy-Item -LiteralPath $licensesDir -Destination $outDir -Recurse -Force
}

Write-Host "Built: $exe"
