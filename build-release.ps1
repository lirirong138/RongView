param([string]$Version, [switch]$Preview, [switch]$UseExistingBuild)
$ErrorActionPreference = "Stop"

& (Join-Path $PSScriptRoot "scripts\build-release.ps1") -Version $Version -Preview:$Preview -UseExistingBuild:$UseExistingBuild
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
