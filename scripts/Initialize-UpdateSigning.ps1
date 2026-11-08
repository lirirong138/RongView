param([string]$KeyPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $KeyPath) { $KeyPath = Join-Path $root 'artifacts\update-signing\private-key.dpapi' }
$trustPath = Join-Path $root 'src\RongView\Services\UpdateTrust.cs'
if (Test-Path -LiteralPath $KeyPath) { throw 'A signing key already exists. Never replace a deployed verification key without a migration release.' }
$source = [IO.File]::ReadAllText($trustPath)
if (-not $source.Contains('"UNCONFIGURED"')) { throw 'A verification key is already pinned. Restore the original private key instead of generating another.' }
Add-Type -AssemblyName System.Security
$rsa = [Security.Cryptography.RSACryptoServiceProvider]::new(3072)
$rsa.PersistKeyInCsp = $false
try {
    $privateBytes = [Text.Encoding]::UTF8.GetBytes($rsa.ToXmlString($true))
    $protected = [Security.Cryptography.ProtectedData]::Protect($privateBytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    New-Item -ItemType Directory -Path (Split-Path -Parent $KeyPath) -Force | Out-Null
    [IO.File]::WriteAllBytes($KeyPath, $protected)
    $public = $rsa.ToXmlString($false)
    [IO.File]::WriteAllText($trustPath, $source.Replace('"UNCONFIGURED"', ('"'+$public+'"')), [Text.UTF8Encoding]::new($false))
    Write-Output ('UPDATE_SIGNING_READY account=' + [Security.Principal.WindowsIdentity]::GetCurrent().Name)
    Write-Output ('Encrypted key: ' + [IO.Path]::GetFullPath($KeyPath))
    Write-Output 'Back up the encrypted key and this Windows user profile. The private key is never included in release packages.'
} finally {
    if ($privateBytes) { [Array]::Clear($privateBytes, 0, $privateBytes.Length) }
    $rsa.Dispose()
}
