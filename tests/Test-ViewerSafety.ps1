$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$out=Join-Path $root 'artifacts\viewer-safety'
New-Item -ItemType Directory -Force -Path $out | Out-Null
# Isolated source copy: suppress registry, tray and IPC side effects during offscreen UI rendering.
$source=[IO.File]::ReadAllText((Join-Path $root 'src\RongView\RongView.cs'))
foreach($name in @('ApplyWindowsStartupSetting','InitializeTrayIcon','StartSingleInstancePipeServer')) {
    $match=[regex]::Match($source, 'private void '+$name+'\(\)\s*\{')
    if(-not $match.Success) { throw "Missing isolation hook: $name" }
    $begin=$source.IndexOf('{',$match.Index); $end=$begin+1; $depth=1
    while($depth -gt 0) { if($source[$end] -eq '{') {$depth++}; if($source[$end] -eq '}') {$depth--}; $end++ }
    $source=$source.Substring(0,$begin)+'{ }'+$source.Substring($end)
}
$shadow=Join-Path $out 'RongView.AuditCopy.cs'
[IO.File]::WriteAllText($shadow,$source,[Text.UTF8Encoding]::new($true))
$sources=@(Get-ChildItem (Join-Path $root 'src\RongView') -Recurse -Filter '*.cs' -File | Where-Object {$_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Name -ne 'RongView.cs'} | ForEach-Object FullName)
$sources+=$shadow; $sources+=(Join-Path $root 'tests\harnesses\ViewerSafetyHarness.cs')
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wpf=Join-Path $framework 'WPF'
$references=@('System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','Microsoft.VisualBasic.dll') | ForEach-Object { '/reference:'+(Join-Path $framework $_) }
$references+=@('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll','UIAutomationProvider.dll','UIAutomationTypes.dll') | ForEach-Object { '/reference:'+(Join-Path $wpf $_) }
$exe=Join-Path $out 'ViewerSafetyHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe /main:ViewerSafetyHarness "/out:$exe" $references $sources
if($LASTEXITCODE -ne 0) { throw 'Audit compilation failed' }
Copy-Item -LiteralPath (Join-Path $root 'assets\icons') -Destination $out -Recurse -Force
Copy-Item -LiteralPath (Join-Path $root 'assets\format-probes') -Destination $out -Recurse -Force
$renderer = & (Join-Path $root 'scripts\build-svg-renderer.ps1')
$rendererDir = Join-Path $out 'svg-renderer'
New-Item -ItemType Directory -Path $rendererDir -Force | Out-Null
Copy-Item -LiteralPath $renderer -Destination (Join-Path $rendererDir 'RongView.SvgRenderer.exe') -Force
$settings=Join-Path $out 'settings'; New-Item -ItemType Directory -Force $settings | Out-Null
[IO.File]::WriteAllText((Join-Path $settings 'settings.ini'),"Language=zh-CN`nStartWithWindows=false`nMinimizeToTrayOnClose=false`n")
Remove-Item -LiteralPath (Join-Path $settings 'browse-state.xml') -Force -ErrorAction SilentlyContinue
$previous=$env:RONGVIEW_APPDATA
try { $env:RONGVIEW_APPDATA=$settings; & $exe $out | Tee-Object -FilePath (Join-Path $out 'results.txt'); if($LASTEXITCODE -ne 0) {throw 'Audit probes failed'} }
finally { $env:RONGVIEW_APPDATA=$previous }
