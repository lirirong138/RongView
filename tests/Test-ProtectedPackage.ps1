param([string]$PackageRoot, [string]$MappingPath)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if (-not $PackageRoot) { $PackageRoot=Join-Path $root 'artifacts\preview' }
$PackageRoot=(Resolve-Path -LiteralPath $PackageRoot).Path
$build=Get-Content -LiteralPath (Join-Path $PackageRoot 'build-info.json') -Raw | ConvertFrom-Json
if (-not $MappingPath) { $MappingPath=Join-Path ([IO.File]::ReadAllText((Join-Path $root 'artifacts\obfuscation\latest-run.txt'))) 'mapping.xml' }
if (-not $build.obfuscation -or (Get-FileHash -LiteralPath $MappingPath).Hash -ne $build.obfuscation.mappingSha256) { throw 'Protected behavior tests require the matching private map.' }
$out=Join-Path $root ('artifacts\protected-behavior\'+[Guid]::NewGuid().ToString('N'))
$app=Join-Path $out 'app'; New-Item -ItemType Directory -Path $app -Force | Out-Null
Get-ChildItem -LiteralPath $PackageRoot | Copy-Item -Destination $app -Recurse
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'; $wpf=Join-Path $framework 'WPF'
$refs=@('System.Xaml.dll','System.Drawing.dll') | ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$refs+=@('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll') | ForEach-Object {'/reference:'+(Join-Path $wpf $_)}
$exe=Join-Path $app 'ProtectedPackageHarness.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$exe" $refs (Join-Path $root 'tests\harnesses\ProtectedPackageHarness.cs')
if($LASTEXITCODE -ne 0){throw 'Protected harness compilation failed.'}
$profile=Join-Path $out 'profile'; New-Item -ItemType Directory -Path $profile -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $profile 'settings.ini'), "Language=zh-CN`nStartWithWindows=false`nMinimizeToTrayOnClose=false`n")
[IO.File]::WriteAllText((Join-Path $profile 'update-settings.xml'), '<Updates check="false" download="false"/>')
$previous=$env:RONGVIEW_APPDATA
try { $env:RONGVIEW_APPDATA=$profile; & $exe $MappingPath $out | Tee-Object -FilePath (Join-Path $out 'results.txt'); if($LASTEXITCODE -ne 0){throw 'Protected behavior tests failed.'} }
finally { $env:RONGVIEW_APPDATA=$previous }
if((Get-FileHash -LiteralPath (Join-Path $app 'RongView.exe')).Hash -ne $build.executableSha256){throw 'Tested executable differs from release.'}
Write-Output ('PROTECTED_BEHAVIOR_OUTPUT='+$out)
