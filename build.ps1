param([switch]$Preview, [switch]$ProtectedRelease)
$ErrorActionPreference = "Stop"

& (Join-Path $PSScriptRoot "scripts\build.ps1") -Preview:$Preview -ProtectedRelease:$ProtectedRelease
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
