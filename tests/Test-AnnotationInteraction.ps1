param([switch]$Preview)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\annotation-interaction'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath (Join-Path $root $(if ($Preview) {'artifacts\preview\RongView.exe'} else {'dist\RongView.exe'})) -Destination $out -Force
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework 'WPF'
$harness = Join-Path $out 'AnnotationInteractionHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$harness" `
    "/reference:$(Join-Path $out 'RongView.exe')" `
    "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
    "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
    "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
    "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
    "/reference:$(Join-Path $framework 'System.Drawing.dll')" `
    (Join-Path $root 'tests\harnesses\AnnotationInteractionHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Annotation harness compilation failed.' }
& $harness $out
if ($LASTEXITCODE -ne 0) { throw 'Annotation interaction tests failed.' }
