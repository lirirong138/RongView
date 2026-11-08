param(
    [Parameter(Mandatory=$true)][string]$Archive,
    [string]$KeyPath,
    [string]$NotesFile,
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $KeyPath) { $KeyPath = Join-Path $root 'artifacts\update-signing\private-key.dpapi' }
$Archive = (Resolve-Path -LiteralPath $Archive).Path
$match = [regex]::Match([IO.Path]::GetFileName($Archive), '^RongView-(\d+\.\d+\.\d+)-win-x64\.zip$')
if (-not $match.Success) { throw 'Use a stable, versioned RongView release ZIP.' }
$version = $match.Groups[1].Value
$validation = Join-Path $root ('artifacts\update-signing-validation\'+[Guid]::NewGuid().ToString('N'))
Expand-Archive -LiteralPath $Archive -DestinationPath $validation
$package = Join-Path $validation ([IO.Path]::GetFileNameWithoutExtension($Archive))
& (Join-Path $root 'tests\Test-Release.ps1') -PackageRoot $package
if ((Get-Item -LiteralPath (Join-Path $package 'RongView.exe')).VersionInfo.ProductVersion -ne $version) { throw 'Archive name and package version differ.' }
$size = (Get-Item -LiteralPath $Archive).Length
if ($size -lt 1 -or $size -gt 128MB) { throw 'Update archive exceeds the download size limit.' }
if (-not $OutputPath) { $OutputPath = Join-Path (Split-Path -Parent $Archive) ('update-feed\'+$version+'\update.xml') }
if (Test-Path -LiteralPath $OutputPath) { throw 'Manifest already exists. Published versions are immutable.' }
$notes = if ($NotesFile) { [IO.File]::ReadAllText((Resolve-Path -LiteralPath $NotesFile).Path) } else { 'RongView '+$version }
if ($notes.Length -gt 4000) { throw 'Release notes must be at most 4000 characters.' }
Add-Type -AssemblyName System.Security
$rsa = [Security.Cryptography.RSACryptoServiceProvider]::new()
$rsa.PersistKeyInCsp = $false
try {
    $private = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $KeyPath).Path), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    $rsa.FromXmlString([Text.Encoding]::UTF8.GetString($private))
    $trust = [IO.File]::ReadAllText((Join-Path $root 'src\RongView\Services\UpdateTrust.cs'))
    if (-not $trust.Contains('"'+$rsa.ToXmlString($false)+'"')) { throw 'Signing key does not match the pinned public key.' }
    $build = Get-Content -LiteralPath (Join-Path $package 'build-info.json') -Raw | ConvertFrom-Json
    $keyInput = @($build.inputs | Where-Object path -eq 'src/RongView/Services/UpdateTrust.cs')
    if ($keyInput.Count -ne 1 -or $keyInput[0].sha256 -ne (Get-FileHash -LiteralPath (Join-Path $root 'src\RongView\Services\UpdateTrust.cs') -Algorithm SHA256).Hash) {
        throw 'The archive was not built with this verification key. Rebuild and verify the release.'
    }
    $payload = [xml]'<Release/>'
    $release = $payload.DocumentElement
    $attributes = @{ product='RongView'; platform='windows-x64'; channel='stable'; version=$version;
        url=('https://github.com/lirirong138/RongView/releases/download/v'+$version+'/RongView-'+$version+'-win-x64.zip');
        sha256=(Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash.ToLowerInvariant(); size=$size.ToString() }
    foreach($key in $attributes.Keys) { $release.SetAttribute($key, $attributes[$key]) }
    $release.InnerText = $notes
    $bytes = [Text.Encoding]::UTF8.GetBytes($payload.OuterXml)
    $signature = $rsa.SignData($bytes, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
    $envelope = [xml]'<RongViewUpdate schema="1"><Payload/><Signature/></RongViewUpdate>'
    $envelope.DocumentElement.SelectSingleNode('Payload').InnerText = [Convert]::ToBase64String($bytes)
    $envelope.DocumentElement.SelectSingleNode('Signature').InnerText = [Convert]::ToBase64String($signature)
    New-Item -ItemType Directory -Path (Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))) -Force | Out-Null
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath), $envelope.OuterXml, [Text.UTF8Encoding]::new($false))
    Write-Output ('SIGNED_UPDATE_MANIFEST='+[IO.Path]::GetFullPath($OutputPath))
    Write-Output ('Upload the ZIP and this file (asset name: update.xml) together to draft release v'+$version+', then publish the draft as Latest.')
} finally {
    if ($private) { [Array]::Clear($private, 0, $private.Length) }
    $rsa.Dispose()
}
