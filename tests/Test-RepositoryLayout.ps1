$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$requiredPaths = @(
    "LICENSE",
    "src\RongView\RongView.csproj",
    "src\RongView\Properties\AssemblyInfo.cs",
    "assets\app-icon.ico",
    "packaging\windows\Register-RongView.ps1",
    "scripts\build.ps1",
    "tests\Test-All.ps1",
    "tools\internal"
)

$missingPaths = @($requiredPaths | Where-Object {
    -not (Test-Path -LiteralPath (Join-Path $root $_))
})
if ($missingPaths.Count -gt 0) {
    throw "Required repository paths are missing: $($missingPaths -join ', ')"
}

$legacyRootFiles = @(
    "RongView.cs",
    "RongView.csproj",
    "AssemblyInfo.cs",
    "app.manifest",
    "app-icon.ico",
    "app-icon.png",
    "Register-RongView.ps1",
    "Register-RongView-As-Admin.bat",
    "Unregister-RongView.ps1"
)
$unexpectedLegacyPaths = @($legacyRootFiles | Where-Object {
    Test-Path -LiteralPath (Join-Path $root $_)
})
if (Test-Path -LiteralPath (Join-Path $root "icons")) {
    $unexpectedLegacyPaths += "icons"
}
if ($unexpectedLegacyPaths.Count -gt 0) {
    throw "Legacy root paths remain after migration: $($unexpectedLegacyPaths -join ', ')"
}

$ignoreCandidates = @(
    "dist\RongView.exe",
    "release\RongView-test.zip",
    "tools\internal\private-tool.py",
    "tools\internal\__pycache__\private-tool.pyc"
)
foreach ($candidate in $ignoreCandidates) {
    & git -C $root check-ignore --quiet --no-index -- $candidate
    if ($LASTEXITCODE -ne 0) {
        throw "Expected path is not ignored: $candidate"
    }
}

$trackedFiles = @(& git -C $root ls-files)
if ($LASTEXITCODE -ne 0) {
    throw "Could not inspect tracked repository files."
}
$forbiddenTracked = @($trackedFiles | Where-Object {
    $_ -match '^(dist|release|tools/internal)/' -or
    $_ -match '(?i)\.(exe|zip|pyc)$'
})
if ($forbiddenTracked.Count -gt 0) {
    throw "Generated or internal files are still tracked: $($forbiddenTracked -join ', ')"
}

Write-Host "REPOSITORY_LAYOUT=PASS"
