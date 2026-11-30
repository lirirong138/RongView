param([Parameter(Mandatory=$true)][string]$PackageRoot, [string]$KeyPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $KeyPath) { $KeyPath = Join-Path $root 'artifacts\update-signing\private-key.dpapi' }
$PackageRoot = (Resolve-Path -LiteralPath $PackageRoot).Path.TrimEnd('\')
Add-Type -AssemblyName System.Security
$rsa = [Security.Cryptography.RSACryptoServiceProvider]::new()
$rsa.PersistKeyInCsp = $false
try {
    $private = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyPath), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    $rsa.FromXmlString([Text.Encoding]::UTF8.GetString($private))
    $trust = [IO.File]::ReadAllText((Join-Path $root 'src\RongView\Services\UpdateTrust.cs'))
    if (-not $trust.Contains('"' + $rsa.ToXmlString($false) + '"')) { throw 'Signing key does not match the pinned public key.' }
    $payload = [xml]'<Files product="RongView"/>'
    $exe = Join-Path $PackageRoot 'RongView.exe'
    $info = (Get-Item -LiteralPath $exe).VersionInfo
    $assemblyVersion = [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString()
    if ($info.ProductName -ne '荣学长看图 / RongView' -or $info.CompanyName -ne 'RongView' -or $info.LegalCopyright -ne 'Copyright © 2026 RongView') {
        throw 'Refusing to sign an unexpected application identity.'
    }
    foreach ($attribute in @{entryPoint='RongView.exe'; title='RongView'; displayName=$info.ProductName; publisher=$info.CompanyName; copyright=$info.LegalCopyright; version=$info.ProductVersion; assemblyVersion=$assemblyVersion}.GetEnumerator()) {
        $payload.DocumentElement.SetAttribute($attribute.Key, $attribute.Value)
    }
    foreach ($file in Get-ChildItem -LiteralPath $PackageRoot -Recurse -File | Sort-Object FullName) {
        $relative = $file.FullName.Substring($PackageRoot.Length + 1).Replace('\','/')
        if ($relative -in @('integrity.xml','SHA256SUMS.txt')) { continue }
        $entry = $payload.CreateElement('File')
        $entry.SetAttribute('path', $relative)
        $entry.SetAttribute('sha256', (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant())
        [void]$payload.DocumentElement.AppendChild($entry)
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($payload.OuterXml)
    $signature = $rsa.SignData($bytes, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
    $envelope = [xml]'<RongViewIntegrity schema="2"><Payload/><Signature/></RongViewIntegrity>'
    $envelope.DocumentElement.Payload = [Convert]::ToBase64String($bytes)
    $envelope.DocumentElement.Signature = [Convert]::ToBase64String($signature)
    if ([Text.Encoding]::UTF8.GetByteCount($envelope.OuterXml) -gt 65536) { throw 'Integrity manifest exceeds runtime limit.' }
    [IO.File]::WriteAllText((Join-Path $PackageRoot 'integrity.xml'), $envelope.OuterXml, [Text.UTF8Encoding]::new($false))
    Write-Host 'PACKAGE_INTEGRITY_SIGNED=PASS'
} finally {
    if ($private) { [Array]::Clear($private, 0, $private.Length) }
    $rsa.Dispose()
}
