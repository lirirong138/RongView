param([string]$PackageRoot)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $PackageRoot) { $PackageRoot = Join-Path $root 'artifacts\preview' }
$PackageRoot = (Resolve-Path -LiteralPath $PackageRoot).Path
$work = Join-Path $root ('artifacts\integrity-tests\' + [Guid]::NewGuid().ToString('N'))
$copy = Join-Path $work '同事分享 空格路径'
New-Item -ItemType Directory -Path $copy -Force | Out-Null
Get-ChildItem -LiteralPath $PackageRoot | Copy-Item -Destination $copy -Recurse
$build = Get-Content -LiteralPath (Join-Path $copy 'build-info.json') -Raw | ConvertFrom-Json
if (-not $build.integrityRequired) { throw 'Test requires a protected release build.' }
function Assert-Verification([string]$folder, [int]$expected, [string]$label) {
    $p = Start-Process -FilePath (Join-Path $folder 'RongView.exe') -ArgumentList '--verify-package' -WindowStyle Hidden -PassThru
    if (-not $p.WaitForExit(15000)) { $p.Kill(); throw "$label timed out" }
    if ($p.ExitCode -ne $expected) { throw "$label expected $expected, got $($p.ExitCode)" }
    Write-Output ($label + '=PASS')
}
Assert-Verification $copy 0 'ORIGINAL_OFFLINE_PACKAGE'
foreach ($name in @('RongView.exe','RongView.Updater.exe','app-icon.ico','icons\打印.svg','Install-RongView.ps1','使用说明.txt')) {
    $path = Join-Path $copy $name
    $bytes = [IO.File]::ReadAllBytes($path)
    try {
        [IO.File]::WriteAllBytes($path, ($bytes + [byte[]]@(1,2,3)))
        Assert-Verification $copy 2 ('TAMPER_' + $name)
    } finally { [IO.File]::WriteAllBytes($path, $bytes) }
}
$icon = Join-Path $copy 'app-icon.ico'
Move-Item -LiteralPath $icon -Destination ($icon + '.saved')
try { Assert-Verification $copy 2 'MISSING_ASSET' }
finally { Move-Item -LiteralPath ($icon + '.saved') -Destination $icon }
$manifest = Join-Path $copy 'integrity.xml'
$original = [IO.File]::ReadAllBytes($manifest)
try {
    Remove-Item -LiteralPath $manifest
    Assert-Verification $copy 2 'MISSING_MANIFEST_FAILS_CLOSED'
    [IO.File]::WriteAllBytes($manifest, $original)
    $doc = [xml][IO.File]::ReadAllText($manifest)
    $signature = [Convert]::FromBase64String($doc.DocumentElement.Signature)
    $signature[0] = $signature[0] -bxor 1
    $doc.DocumentElement.Signature = [Convert]::ToBase64String($signature)
    [IO.File]::WriteAllText($manifest, $doc.OuterXml)
    Assert-Verification $copy 2 'INVALID_RSA_SIGNATURE'
    $doc = [xml][Text.Encoding]::UTF8.GetString($original)
    $payload = [xml][Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($doc.DocumentElement.Payload))
    $entry = $payload.SelectSingleNode('/Files/File[@path="app-icon.ico"]')
    $entry.SetAttribute('sha256', ('0' * 64))
    $doc.DocumentElement.Payload = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($payload.OuterXml))
    [IO.File]::WriteAllText($manifest, $doc.OuterXml)
    Assert-Verification $copy 2 'FORGED_HASH_INVENTORY'
} finally { [IO.File]::WriteAllBytes($manifest, $original) }
# User-owned extra files are not part of the immutable program inventory.
[IO.File]::WriteAllText((Join-Path $copy 'my-photo-notes.txt'), 'user data')
Assert-Verification $copy 0 'USER_FILES_ALLOWED'
# A mixed update can recover only using an independently authenticated helper.
$assembly = [Reflection.Assembly]::LoadFile((Join-Path $copy 'RongView.exe'))
$bootstrap = $assembly.GetType('RongView.UpdateBootstrap').GetMethod('PrepareHelper', [Reflection.BindingFlags]'Static,NonPublic')
$backupName = '.rongview-update-backup-test'
$backup = Join-Path $copy $backupName
New-Item -ItemType Directory -Path $backup | Out-Null
foreach ($name in @('RongView.Updater.exe','integrity.xml')) { Copy-Item -LiteralPath (Join-Path $copy $name) -Destination $backup }
$journal = Join-Path $copy '.rongview-update-transaction.xml'
[IO.File]::WriteAllText($journal, ('<Transaction backup="' + $backupName + '"/>'))
$helper = Join-Path $copy 'RongView.Updater.exe'
$helperBytes = [IO.File]::ReadAllBytes($helper)
try {
    [IO.File]::WriteAllBytes($helper, ($helperBytes + [byte[]]@(9)))
    $prepared = $bootstrap.Invoke($null, [object[]]@([string]$copy, [string](Join-Path $work 'recovery-cache')))
    if ((Get-FileHash -LiteralPath $prepared).Hash -ne (Get-FileHash -LiteralPath (Join-Path $backup 'RongView.Updater.exe')).Hash) { throw 'Recovery did not select verified backup.' }
    Write-Output 'SIGNED_BACKUP_RECOVERY=PASS'
    [IO.File]::WriteAllBytes((Join-Path $backup 'RongView.Updater.exe'), ($helperBytes + [byte[]]@(8)))
    $rejected = $false
    try { [void]$bootstrap.Invoke($null, [object[]]@([string]$copy, [string](Join-Path $work 'bad-recovery-cache'))) }
    catch { $rejected = $true }
    if (-not $rejected) { throw 'Corrupt recovery helper was accepted.' }
    Write-Output 'CORRUPT_BACKUP_REJECTED=PASS'
} finally { [IO.File]::WriteAllBytes($helper, $helperBytes); Remove-Item -LiteralPath $journal }
$installed = Join-Path $work 'installed'
& (Join-Path $copy 'Install-RongView.ps1') -SourceRoot $copy -InstallDirectory $installed -Quiet -NoLaunch -Isolated
Assert-Verification $installed 0 'INSTALLED_PACKAGE_INTEGRITY'
Write-Output ('PACKAGE_INTEGRITY_TESTS=PASS OUTPUT=' + $work)
