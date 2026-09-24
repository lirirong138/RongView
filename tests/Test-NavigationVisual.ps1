param([switch]$Preview)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "artifacts\navigation-visual"
$harness = Join-Path $out "NavigationButtonVisualHarness.exe"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework "WPF"

New-Item -ItemType Directory -Force -Path $out | Out-Null
$output = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })
Copy-Item -LiteralPath (Join-Path $output 'RongView.exe') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $output 'icons') -Destination $out -Recurse -Force

& $csc `
    /nologo `
    /target:winexe `
    /out:$harness `
    "/reference:$(Join-Path $out 'RongView.exe')" `
    "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
    "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
    "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
    "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
    (Join-Path $root "tests\harnesses\NavigationButtonVisualHarness.cs")
if ($LASTEXITCODE -ne 0) { throw "Navigation visual harness compilation failed." }

$renderProcess = Start-Process -FilePath $harness -ArgumentList ('"' + $out + '"') -PassThru -Wait
if ($renderProcess.ExitCode -ne 0) { throw "Navigation visual harness failed with exit code $($renderProcess.ExitCode)." }

$dark = Join-Path $out "navigation-dark.png"
$light = Join-Path $out "navigation-light.png"
$fitDark = Join-Path $out "fit-icon-dark.png"
$fitLight = Join-Path $out "fit-icon-light.png"
if (-not (Test-Path -LiteralPath $dark) -or -not (Test-Path -LiteralPath $light) -or
    -not (Test-Path -LiteralPath $fitDark) -or -not (Test-Path -LiteralPath $fitLight)) {
    throw "Navigation visual previews were not generated."
}

[ordered]@{
    status = "PASS"
    dark = $dark
    light = $light
    fitDark = $fitDark
    fitLight = $fitLight
} | ConvertTo-Json -Compress
