param([switch]$Preview)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
$testRoot = Join-Path $root ('artifacts\pinned-image-transforms\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $output 'RongView.exe') -Destination $testRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$references = @('PresentationCore','PresentationFramework','WindowsBase') | ForEach-Object { '/reference:' + (Join-Path $framework ('WPF\' + $_ + '.dll')) }
$harness = Join-Path $testRoot 'PinnedImageTransformHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$harness" $references "/reference:$(Join-Path $framework 'System.Xaml.dll')" "/reference:$(Join-Path $testRoot 'RongView.exe')" (Join-Path $root 'tests\harnesses\PinnedImageTransformHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Pinned image harness compilation failed.' }
& $harness $testRoot
if ($LASTEXITCODE -ne 0) { throw "Pinned image tests failed: $testRoot" }
Write-Output "PINNED_IMAGE_TEST_OUTPUT=$testRoot"
