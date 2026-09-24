param(
    [string]$Version,
    [switch]$Preview
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$releaseRoot = Join-Path $root "release"

if ([string]::IsNullOrWhiteSpace($Version)) {
    $assemblyInfo = Get-Content -LiteralPath (Join-Path $root "src\RongView\Properties\AssemblyInfo.cs") -Raw
    $match = [regex]::Match($assemblyInfo, 'AssemblyInformationalVersion\("([^"]+)"\)')
    if (-not $match.Success) { throw "Could not read AssemblyInformationalVersion." }
    $Version = $match.Groups[1].Value
}
if ($Version -notmatch '^\d+\.\d+\.\d+([.-][0-9A-Za-z.-]+)?$') {
    throw "Version must use semantic version format, for example 1.0.0."
}

$output = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
& (Join-Path $root "build.ps1") -Preview:$Preview
& (Join-Path $root "tests\Test-Stage2.ps1")
& (Join-Path $root "tests\Test-Release.ps1") -PackageRoot $output

$packageName = "RongView-$Version-win-x64"
$packagePath = Join-Path $releaseRoot $packageName
$zipPath = Join-Path $releaseRoot ($packageName + ".zip")
$zipHashPath = Join-Path $releaseRoot ($packageName + ".zip.sha256")
if (Test-Path -LiteralPath $packagePath) { throw "Release package already exists: $packagePath" }
if (Test-Path -LiteralPath $zipPath) { throw "Release archive already exists: $zipPath" }

New-Item -ItemType Directory -Path $packagePath -Force | Out-Null
Get-ChildItem -LiteralPath $output | Copy-Item -Destination $packagePath -Recurse
Copy-Item -LiteralPath (Join-Path $root "README.md") -Destination $packagePath
Copy-Item -LiteralPath (Join-Path $root "CHANGELOG.md") -Destination $packagePath
Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination $packagePath

Set-Content -LiteralPath (Join-Path $packagePath "VERSION") -Value $Version -Encoding UTF8
$manifest = [ordered]@{
    product = "RongView"
    displayName = "荣学长看图"
    version = $Version
    platform = "windows-x64"
    runtime = ".NET Framework 4.8"
    packageType = "portable-with-per-user-installer"
    codeSigning = "unsigned"
    builtAtUtc = [DateTime]::UtcNow.ToString("o")
}
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $packagePath "release-manifest.json") -Encoding UTF8

$hashLines = Get-ChildItem -LiteralPath $packagePath -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative = $_.FullName.Substring($packagePath.Length + 1).Replace('\', '/')
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash.ToLowerInvariant()
    "$hash  $relative"
}
Set-Content -LiteralPath (Join-Path $packagePath "SHA256SUMS.txt") -Value $hashLines -Encoding UTF8

& (Join-Path $root "tests\Test-Release.ps1") -PackageRoot $packagePath
Compress-Archive -LiteralPath $packagePath -DestinationPath $zipPath -CompressionLevel Optimal
$zipHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
Set-Content -LiteralPath $zipHashPath -Value "$zipHash  $($packageName).zip" -Encoding ASCII

[ordered]@{
    package = $packagePath
    archive = $zipPath
    archiveSha256 = $zipHash
    status = "PASS"
} | ConvertTo-Json -Compress
