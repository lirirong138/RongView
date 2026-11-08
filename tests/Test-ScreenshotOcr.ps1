param([switch]$Preview)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\screenshot-ocr'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath (Join-Path $root $(if ($Preview) {'artifacts\preview\RongView.exe'} else {'dist\RongView.exe'})) -Destination $out -Force
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework 'WPF'
$references = @('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll') | ForEach-Object { '/reference:' + (Join-Path $wpf $_) }
$references += @('System.Xaml.dll','System.Drawing.dll') | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$references += '/reference:' + (Join-Path $out 'RongView.exe')
$harness = Join-Path $out 'ScreenshotOcrHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$harness" $references (Join-Path $root 'tests\harnesses\ScreenshotOcrHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Screenshot OCR harness compilation failed.' }
& $harness $out | Tee-Object -FilePath (Join-Path $out 'results.txt')
if ($LASTEXITCODE -ne 0) { throw 'Screenshot OCR regression failed.' }
