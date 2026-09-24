param([switch]$Preview)
$ErrorActionPreference = "Stop"

& (Join-Path $PSScriptRoot "scripts\build.ps1") -Preview:$Preview
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
