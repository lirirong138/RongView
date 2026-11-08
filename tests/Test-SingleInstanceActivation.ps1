param([switch]$Preview)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$executable = Join-Path $root $(if ($Preview) { 'artifacts\preview\RongView.exe' } else { 'dist\RongView.exe' })
if (-not (Test-Path -LiteralPath $executable)) { throw 'Build RongView before testing activation.' }
$output = Join-Path $root 'artifacts\single-instance-activation'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$harness = Join-Path $output 'SingleInstanceActivationHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$harness" "/reference:$(Join-Path $framework 'System.Windows.Forms.dll')" "/reference:$(Join-Path $framework 'System.Drawing.dll')" (Join-Path $root 'tests\harnesses\SingleInstanceActivationHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Activation harness compilation failed.' }
$data = Join-Path $output ([Guid]::NewGuid().ToString('N'))
& $harness $executable $data | Tee-Object -FilePath (Join-Path $output 'results.txt')
if ($LASTEXITCODE -ne 0) { throw "Single-instance activation failed. Evidence: $data" }
