param([switch]$PointerStates)

$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$out=Join-Path $root 'artifacts\interaction'
New-Item -ItemType Directory -Force -Path $out | Out-Null
# Isolated source copy: suppress registry, tray and IPC side effects during offscreen UI rendering.
$source=[IO.File]::ReadAllText((Join-Path $root 'src\RongView\RongView.cs'))
foreach($name in @('ApplyWindowsStartupSetting','InitializeTrayIcon','StartSingleInstancePipeServer','RegisterScreenshotHotkey')) {
    $match=[regex]::Match($source, 'private (void|bool) '+$name+'\(\)\s*\{')
    if(-not $match.Success) { throw "Missing isolation hook: $name" }
    $begin=$source.IndexOf('{',$match.Index); $end=$begin+1; $depth=1
    while($depth -gt 0) { if($source[$end] -eq '{') {$depth++}; if($source[$end] -eq '}') {$depth--}; $end++ }
    $replacement=if($name -eq 'RegisterScreenshotHotkey') {'{ return true; }'} else {'{ }'}
    $source=$source.Substring(0,$begin)+$replacement+$source.Substring($end)
}
$shadow=Join-Path $out 'RongView.InteractionCopy.cs'
[IO.File]::WriteAllText($shadow,$source,[Text.UTF8Encoding]::new($true))
$sources=@(Get-ChildItem (Join-Path $root 'src\RongView') -Recurse -Filter '*.cs' -File | Where-Object {$_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Name -ne 'RongView.cs'} | ForEach-Object FullName)
$sources+=$shadow; $sources+=(Join-Path $root 'tests\harnesses\InteractionHarness.cs')
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wpf=Join-Path $framework 'WPF'
$references=@('System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','Microsoft.VisualBasic.dll') | ForEach-Object { '/reference:'+(Join-Path $framework $_) }
$references+=@('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll','UIAutomationProvider.dll','UIAutomationTypes.dll') | ForEach-Object { '/reference:'+(Join-Path $wpf $_) }
$exe=Join-Path $out 'InteractionHarness.exe'
$manifest=Join-Path $root 'src\RongView\Properties\app.manifest'
& (Join-Path $framework 'csc.exe') /nologo /target:exe /main:InteractionHarness "/win32manifest:$manifest" "/out:$exe" $references $sources
if($LASTEXITCODE -ne 0) { throw 'Interaction compilation failed' }
Copy-Item -LiteralPath (Join-Path $root 'assets\icons') -Destination $out -Recurse -Force
Copy-Item -LiteralPath (Join-Path $root 'assets\format-probes') -Destination $out -Recurse -Force
$settings=Join-Path $out 'settings'; New-Item -ItemType Directory -Force $settings | Out-Null
[IO.File]::WriteAllText((Join-Path $settings 'settings.ini'),"Language=zh-CN`nStartWithWindows=false`nMinimizeToTrayOnClose=false`n")
Remove-Item -LiteralPath (Join-Path $settings 'browse-state.xml') -Force -ErrorAction SilentlyContinue
$previous=$env:RONGVIEW_APPDATA
try { $env:RONGVIEW_APPDATA=$settings; & $exe $out ([string][bool]$PointerStates) | Tee-Object -FilePath (Join-Path $out 'results.txt'); if($LASTEXITCODE -ne 0) {throw 'Interaction probes failed'} }
finally { $env:RONGVIEW_APPDATA=$previous }
