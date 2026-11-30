param([switch]$Preview)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$source=Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
$sandbox=Join-Path $env:TEMP ('RongView-Install-Test-'+[Guid]::NewGuid().ToString('N'))
$target=Join-Path $sandbox 'app'
New-Item -ItemType Directory -Path $sandbox | Out-Null
try {
    & (Join-Path $source 'Install-RongView.ps1') -SourceRoot $source -InstallDirectory $target -Quiet -NoLaunch -Isolated
    if (-not (Test-Path -LiteralPath (Join-Path $target 'RongView.exe'))) { throw 'Fresh install failed' }
    if (-not (Test-Path -LiteralPath (Join-Path $target 'svg-renderer\RongView.SvgRenderer.exe'))) { throw 'SVG renderer was not installed' }
    Set-Content -LiteralPath (Join-Path $target 'my-picture.txt') -Value 'USER CONTENT'
    & (Join-Path $source 'Install-RongView.ps1') -SourceRoot $source -InstallDirectory $target -Quiet -NoLaunch -Isolated
    if ((Get-Content -LiteralPath (Join-Path $target 'my-picture.txt')) -ne 'USER CONTENT') { throw 'Upgrade removed unknown content' }
    if (@(Get-ChildItem -LiteralPath $sandbox -Directory -Filter 'app.previous-*').Count -ne 1) { throw 'Upgrade backup missing' }
    & (Join-Path $source 'Uninstall-RongView.ps1') -InstallDirectory $target -Quiet -Isolated
    if (Test-Path -LiteralPath (Join-Path $target 'RongView.exe')) { throw 'Uninstall left program' }
    if (Test-Path -LiteralPath (Join-Path $target 'svg-renderer\RongView.SvgRenderer.exe')) { throw 'Uninstall left SVG renderer' }
    if ((Get-Content -LiteralPath (Join-Path $target 'my-picture.txt')) -ne 'USER CONTENT') { throw 'Uninstall removed user content' }
    $refused=$false
    try { & (Join-Path $source 'Install-RongView.ps1') -SourceRoot $source -InstallDirectory $target -Quiet -NoLaunch -Isolated } catch { $refused=$true }
    if (-not $refused) { throw 'Accepted unowned destination' }
    $outside=Join-Path $sandbox 'outside.txt'; Set-Content -LiteralPath $outside -Value 'KEEP'
    @{product='RongView';files=@('..\outside.txt')} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $target '.rongview-install.json')
    $refused=$false
    try { & (Join-Path $source 'Uninstall-RongView.ps1') -InstallDirectory $target -Quiet -Isolated } catch { $refused=$true }
    if (-not $refused -or (Get-Content -LiteralPath $outside) -ne 'KEEP') { throw 'Unsafe uninstall record accepted' }
    Write-Output 'INSTALLER_TESTS=PASS (fresh, upgrade, backup, unknown-file preservation, unowned-folder refusal, path escape refusal; registry/shortcuts not modified)'
} finally {
    $resolved=[IO.Path]::GetFullPath($sandbox)
    $temp=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\'
    if ($resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path -Leaf $resolved).StartsWith('RongView-Install-Test-')) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
