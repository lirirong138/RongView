param(
    [string]$Version,
    [switch]$Preview,
    [switch]$UseExistingBuild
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
$sourceVersion = [regex]::Match((Get-Content -LiteralPath (Join-Path $root 'src\RongView\Properties\AssemblyInfo.cs') -Raw), 'AssemblyInformationalVersion\("([^"]+)"\)').Groups[1].Value
if ($Version -ne $sourceVersion) { throw 'Set the version in AssemblyInfo.cs before building a release.' }

$output = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
if (-not $UseExistingBuild) { & (Join-Path $root "build.ps1") -Preview:$Preview -ProtectedRelease }
$build = Get-Content -LiteralPath (Join-Path $output 'build-info.json') -Raw | ConvertFrom-Json
if (-not $build.integrityRequired) { throw 'Build a protected release with build.ps1 -ProtectedRelease before packaging.' }
if ($build.obfuscation.tool -ne 'Obfuscar' -or $build.obfuscation.policy -ne 'private-symbols-and-strings-v1') { throw 'Release requires the verified obfuscation stage.' }
if ($Version -ne $build.version -or $Version -ne (Get-Item -LiteralPath (Join-Path $output 'RongView.exe')).VersionInfo.ProductVersion) {
    throw 'Package version must match the compiled assembly and build record.'
}
foreach ($inputFile in $build.inputs) {
    $inputPath = [IO.Path]::GetFullPath((Join-Path $root $inputFile.path))
    if (-not $inputPath.StartsWith($root.TrimEnd('\')+'\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Build input escapes workspace.' }
    if ((Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash -ne $inputFile.sha256) { throw "Source changed since build: $($inputFile.path)" }
}
$currentInputs = @(@('src\RongView','src\Updater','src\SvgRenderer','assets','packaging\windows','licenses') | ForEach-Object {
    Get-ChildItem -LiteralPath (Join-Path $root $_) -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|target)[\\/]' }
} | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\','/') }) + @('scripts/build.ps1','scripts/build-svg-renderer.ps1','scripts/New-PackageIntegrity.ps1','scripts/Invoke-Obfuscation.ps1','packaging/obfuscation.xml','docs/AUTO-UPDATE.md')
if (Compare-Object @($build.inputs | ForEach-Object path | Sort-Object) @($currentInputs | Sort-Object)) { throw 'Build input file set changed. Rebuild before packaging.' }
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
    buildId = $build.buildId
    sourceCommit = $build.sourceCommit
    sourceDirty = $build.sourceDirty
    sourceSha256 = $build.sourceSha256
    executableSha256 = $build.executableSha256
}
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $packagePath "release-manifest.json") -Encoding UTF8
& (Join-Path $root 'scripts\New-PackageIntegrity.ps1') -PackageRoot $packagePath

$hashLines = Get-ChildItem -LiteralPath $packagePath -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative = $_.FullName.Substring($packagePath.Length + 1).Replace('\', '/')
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash.ToLowerInvariant()
    "$hash  $relative"
}
Set-Content -LiteralPath (Join-Path $packagePath "SHA256SUMS.txt") -Value $hashLines -Encoding UTF8

& (Join-Path $root "tests\Test-Release.ps1") -PackageRoot $packagePath
& (Join-Path $root 'tests\Test-PackageIntegrity.ps1') -PackageRoot $packagePath
& (Join-Path $root 'tests\Test-ProtectedPackage.ps1') -PackageRoot $packagePath
Compress-Archive -LiteralPath $packagePath -DestinationPath $zipPath -CompressionLevel Optimal
$verifiedRoot = Join-Path $root ('artifacts\release-verification\' + $build.buildId)
if (Test-Path -LiteralPath $verifiedRoot) { throw "Verification directory already exists: $verifiedRoot" }
Expand-Archive -LiteralPath $zipPath -DestinationPath $verifiedRoot
$expandedPackage = Join-Path $verifiedRoot $packageName
& (Join-Path $root "tests\Test-Release.ps1") -PackageRoot $expandedPackage -RuntimeSmoke
if ((Get-FileHash -LiteralPath (Join-Path $expandedPackage 'RongView.exe') -Algorithm SHA256).Hash -ne $build.executableSha256) {
    throw 'Archive executable does not match the tested build.'
}
$zipHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
Set-Content -LiteralPath $zipHashPath -Value "$zipHash  $($packageName).zip" -Encoding ASCII

[ordered]@{
    package = $packagePath
    archive = $zipPath
    archiveSha256 = $zipHash
    status = "PASS"
} | ConvertTo-Json -Compress
