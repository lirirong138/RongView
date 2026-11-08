param([switch]$Preview)
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "artifacts\print-feature"
$harness = Join-Path $out "PrintFeatureHarness.exe"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = Join-Path $framework "WPF"
$output = Join-Path $root $(if ($Preview) { 'artifacts\preview' } else { 'dist' })

New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath (Join-Path $output 'RongView.exe') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $output 'icons') -Destination $out -Recurse -Force

& $csc `
    /nologo `
    /target:exe `
    /out:$harness `
    "/reference:$(Join-Path $out 'RongView.exe')" `
    "/reference:$(Join-Path $wpf 'PresentationCore.dll')" `
    "/reference:$(Join-Path $wpf 'PresentationFramework.dll')" `
    "/reference:$(Join-Path $wpf 'WindowsBase.dll')" `
    "/reference:$(Join-Path $framework 'System.Xaml.dll')" `
    (Join-Path $root "tests\harnesses\PrintFeatureHarness.cs")
if ($LASTEXITCODE -ne 0) { throw "Print feature harness compilation failed." }

$source = Get-Content -LiteralPath (Join-Path $root 'src\RongView\RongView.cs') -Raw
if ($source -notmatch 'AddMenuItem\(menu, T\("PrintContext"\), .*"Ctrl\+P"') { throw "Print context-menu route is missing." }
if ($source -notmatch 'IsPrintShortcut\(key, modifiers\)') { throw "Ctrl+P route is missing." }
if ($source -notmatch 'PrinterSettings\.InstalledPrinters\.Count == 0') { throw "No-printer feedback route is missing." }
$printIconName = ([string][char]0x6253) + ([string][char]0x5370) + '.svg'
if (-not (Test-Path -LiteralPath (Join-Path (Join-Path $output 'icons') $printIconName))) { throw "Packaged print icon is missing." }

$appData = Join-Path $out 'appdata'
New-Item -ItemType Directory -Force -Path $appData | Out-Null
$env:RONGVIEW_APPDATA = $appData
try {
    & $harness $out
    if ($LASTEXITCODE -ne 0) { throw "Print feature harness failed with exit code $LASTEXITCODE." }
}
finally {
    Remove-Item Env:RONGVIEW_APPDATA -ErrorAction SilentlyContinue
}
