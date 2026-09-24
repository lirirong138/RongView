param([string]$Version, [switch]$Preview)
$ErrorActionPreference = "Stop"

& (Join-Path $PSScriptRoot "scripts\build-release.ps1") -Version $Version -Preview:$Preview
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
