param([switch]$Preview, [switch]$Live)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\screenshot-translation'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath (Join-Path $root $(if ($Preview) {'artifacts\preview\RongView.exe'} else {'dist\RongView.exe'})) -Destination $out -Force
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework 'WPF'
$resilience = Join-Path $out 'TranslationResilienceHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$resilience" "/reference:$(Join-Path $framework 'System.Web.Extensions.dll')" `
    (Join-Path $root 'src\RongView\Services\ScreenshotTranslationService.cs') (Join-Path $root 'src\RongView\Services\ScreenshotTranslationSession.cs') `
    (Join-Path $root 'tests\harnesses\TranslationResilienceHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Translation resilience compilation failed.' }
& $resilience | Tee-Object -FilePath (Join-Path $out 'resilience-results.txt')
if ($LASTEXITCODE -ne 0) { throw 'Translation resilience tests failed.' }
$references = @('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll') | ForEach-Object { '/reference:' + (Join-Path $wpf $_) }
$references += '/reference:' + (Join-Path $framework 'System.Xaml.dll')
$references += '/reference:' + (Join-Path $framework 'System.Drawing.dll')
$references += '/reference:' + (Join-Path $out 'RongView.exe')
$harness = Join-Path $out 'ScreenshotTranslationHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$harness" $references (Join-Path $root 'tests\harnesses\ScreenshotTranslationHarness.cs')
if ($LASTEXITCODE -ne 0) { throw 'Screenshot translation harness compilation failed.' }
$arguments = @($out)
if ($Live) { $arguments += 'live' }
$previousAppData = $env:RONGVIEW_APPDATA
try {
    $env:RONGVIEW_APPDATA = Join-Path $out 'appdata'
    & $harness @arguments | Tee-Object -FilePath (Join-Path $out $(if ($Live) {'results-live.txt'} else {'results.txt'}))
    if ($LASTEXITCODE -ne 0) { throw 'Screenshot translation regression failed.' }
}
finally { $env:RONGVIEW_APPDATA = $previousAppData }
