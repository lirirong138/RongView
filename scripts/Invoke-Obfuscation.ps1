param([Parameter(Mandatory=$true)][string]$BuildDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$inputDir = (Resolve-Path -LiteralPath $BuildDirectory).Path
$version = '2.2.50'
$expected = '8790e1e36d613613311ec512129a6701c63576428692f20a95988a351fdc3187'
$cache = Join-Path $root ('artifacts\tool-cache\obfuscar\' + $version)
New-Item -ItemType Directory -Path $cache -Force | Out-Null
$archive = Join-Path $cache ('obfuscar.' + $version + '.nupkg')
if (-not (Test-Path -LiteralPath $archive)) {
    $download = $archive + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        Invoke-WebRequest -Uri ('https://api.nuget.org/v3-flatcontainer/obfuscar/' + $version + '/obfuscar.' + $version + '.nupkg') -OutFile $download
        if ((Get-FileHash -LiteralPath $download).Hash -ne $expected) { throw 'Obfuscar download checksum mismatch.' }
        Move-Item -LiteralPath $download -Destination $archive
    } finally { if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download } }
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $expected) { throw 'Cached Obfuscar checksum mismatch.' }
# Extract only a verified archive into a fresh run directory; never trust a mutable tool cache.
$run = Join-Path $root ('artifacts\obfuscation\' + [Guid]::NewGuid().ToString('N'))
$tool = Join-Path $run 'tool'
$output = Join-Path $run 'output'
$mapping = Join-Path $run 'mapping.xml'
New-Item -ItemType Directory -Path $output -Force | Out-Null
Expand-Archive -LiteralPath $archive -DestinationPath $tool
$config = [xml][IO.File]::ReadAllText((Join-Path $root 'packaging\obfuscation.xml'))
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$values = @{INPUT=$inputDir; OUTPUT=$output; MAPPING=$mapping; FRAMEWORK=$framework; WPF=(Join-Path $framework 'WPF'); MAIN=(Join-Path $inputDir 'RongView.exe'); UPDATER=(Join-Path $inputDir 'RongView.Updater.exe')}
foreach ($node in $config.SelectNodes('//@*')) { if ($values.ContainsKey($node.Value)) { $node.Value = $values[$node.Value] } }
$configPath = Join-Path $run 'obfuscation.xml'
$config.Save($configPath)
& (Join-Path $tool 'tools\Obfuscar.Console.exe') $configPath | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Obfuscation failed; no protected package will be created.' }
if (-not (Test-Path -LiteralPath $mapping)) { throw 'Obfuscator did not produce a verification map.' }
foreach ($name in @('RongView.exe','RongView.Updater.exe')) {
    $result = Join-Path $output $name
    if (-not (Test-Path -LiteralPath $result)) { throw "Missing obfuscated output: $name" }
    if ((Get-FileHash -LiteralPath $result).Hash -eq (Get-FileHash -LiteralPath (Join-Path $inputDir $name)).Hash) { throw "Assembly was not transformed: $name" }
}
foreach ($name in @('RongView.exe','RongView.Updater.exe')) { Copy-Item -LiteralPath (Join-Path $output $name) -Destination (Join-Path $inputDir $name) -Force }
# Paths and the symbol map are local build diagnostics and must not be published.
[IO.File]::WriteAllText((Join-Path $root 'artifacts\obfuscation\latest-run.txt'), $run)
[ordered]@{ tool='Obfuscar'; version=$version; packageSha256=$expected; policy='private-symbols-and-strings-v1'; mappingSha256=(Get-FileHash -LiteralPath $mapping).Hash.ToLowerInvariant() }
