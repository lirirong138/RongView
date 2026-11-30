param([switch]$Preview, [switch]$ProtectedRelease)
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
if ($ProtectedRelease -and -not (Test-Path -LiteralPath (Join-Path $root 'artifacts\update-signing\private-key.dpapi'))) {
    throw 'Protected releases require the existing private signing key. Do not generate a replacement key.'
}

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
$svgRenderer = & (Join-Path $PSScriptRoot 'build-svg-renderer.ps1')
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

$protectionArguments = @('/optimize+', '/debug-')
if ($ProtectedRelease) { $protectionArguments += '/define:PROTECTED_RELEASE' }
& $csc @protectionArguments `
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

$updaterSources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src\Updater') -Filter '*.cs' -File | ForEach-Object FullName)
$updaterSources += @('UpdateProtocol.cs','UpdateTrust.cs') | ForEach-Object { Join-Path $sourceRoot ('Services\'+$_) }
& $csc /nologo /target:winexe /platform:anycpu "/out:$(Join-Path $outDir 'RongView.Updater.exe')" /win32manifest:$manifest `
    "/reference:$(Join-Path $framework 'System.IO.Compression.dll')" `
    "/reference:$(Join-Path $framework 'System.IO.Compression.FileSystem.dll')" `
    "/reference:$(Join-Path $framework 'System.Web.Extensions.dll')" `
    "/reference:$(Join-Path $framework 'System.Windows.Forms.dll')" $updaterSources
if ($LASTEXITCODE -ne 0) { throw 'Updater build failed.' }

$obfuscation = $null
if ($ProtectedRelease) { $obfuscation = & (Join-Path $PSScriptRoot 'Invoke-Obfuscation.ps1') -BuildDirectory $outDir }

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
Copy-Item -LiteralPath (Join-Path $packagingRoot '使用说明.txt') -Destination $outDir -Force
New-Item -ItemType Directory -Path (Join-Path $outDir 'docs') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'docs\AUTO-UPDATE.md') -Destination (Join-Path $outDir 'docs')

$iconsDir = Join-Path $assetsRoot "icons"
Copy-Item -LiteralPath (Join-Path $assetsRoot 'format-probes') -Destination $outDir -Recurse -Force
$svgRendererDir = Join-Path $outDir 'svg-renderer'
New-Item -ItemType Directory -Path $svgRendererDir | Out-Null
Copy-Item -LiteralPath $svgRenderer -Destination (Join-Path $svgRendererDir 'RongView.SvgRenderer.exe')
if (Test-Path -LiteralPath $iconsDir) {
    Copy-Item -LiteralPath $iconsDir -Destination $outDir -Recurse -Force
}

$licensesDir = Join-Path $root "licenses"
if (Test-Path -LiteralPath $licensesDir) {
    Copy-Item -LiteralPath $licensesDir -Destination $outDir -Recurse -Force
}

$inputs = @('src\RongView', 'src\Updater', 'src\SvgRenderer', 'assets', 'packaging\windows', 'licenses') | ForEach-Object {
    Get-ChildItem -LiteralPath (Join-Path $root $_) -Recurse -File |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj|target)[\\/]' }
}
$inputs += Get-Item -LiteralPath $PSCommandPath
$inputs += Get-Item -LiteralPath (Join-Path $PSScriptRoot 'build-svg-renderer.ps1')
$inputs += Get-Item -LiteralPath (Join-Path $root 'scripts\New-PackageIntegrity.ps1')
$inputs += Get-Item -LiteralPath (Join-Path $root 'scripts\Invoke-Obfuscation.ps1')
$inputs += Get-Item -LiteralPath (Join-Path $root 'packaging\obfuscation.xml')
$inputs += Get-Item -LiteralPath (Join-Path $root 'docs\AUTO-UPDATE.md')
$inputHashes = @($inputs | Sort-Object FullName -Unique | ForEach-Object {
    [ordered]@{ path = $_.FullName.Substring($root.Length + 1).Replace('\','/'); sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
})
$sourceText = ($inputHashes | ForEach-Object { $_.sha256 + '  ' + $_.path }) -join "`n"
$sha = [Security.Cryptography.SHA256]::Create()
try { $sourceHash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($sourceText))).Replace('-','').ToLowerInvariant() }
finally { $sha.Dispose() }
$commit = (& git -C $root rev-parse HEAD 2>$null)
if ($LASTEXITCODE -ne 0) { $commit = 'unknown' }
$gitStatus = @(& git -C $root status --porcelain 2>$null)
$info = [ordered]@{
    version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
    buildId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
    builtAtUtc = [DateTime]::UtcNow.ToString('o')
    sourceCommit = $commit
    sourceDirty = ($gitStatus.Count -gt 0)
    sourceSha256 = $sourceHash
    executableSha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    updaterSha256 = (Get-FileHash -LiteralPath (Join-Path $outDir 'RongView.Updater.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
    integrityRequired = [bool]$ProtectedRelease
    obfuscation = $obfuscation
    inputs = $inputHashes
}
$info | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $outDir 'build-info.json') -Encoding UTF8
if ($ProtectedRelease) { & (Join-Path $root 'scripts\New-PackageIntegrity.ps1') -PackageRoot $outDir }

Write-Host "Built: $exe"
