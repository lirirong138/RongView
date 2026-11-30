param(
    [Parameter(Mandatory=$true)][string]$BaselinePackage,
    [Parameter(Mandatory=$true)][string]$Package,
    [Parameter(Mandatory=$true)][string]$Archive,
    [Parameter(Mandatory=$true)][string]$Manifest
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$BaselinePackage=(Resolve-Path -LiteralPath $BaselinePackage).Path
$Package=(Resolve-Path -LiteralPath $Package).Path
$Archive=(Resolve-Path -LiteralPath $Archive).Path
$Manifest=(Resolve-Path -LiteralPath $Manifest).Path
$run=Join-Path $root ('artifacts\manual-update-flow\'+[Guid]::NewGuid().ToString('N'))
$target=Join-Path $run '便携程序 with spaces'; $profile=Join-Path $run 'profile'
New-Item -ItemType Directory -Path $target,$profile -Force | Out-Null
Get-ChildItem -LiteralPath $BaselinePackage | Copy-Item -Destination $target -Recurse
$baselineVersion=(Get-Item -LiteralPath (Join-Path $BaselinePackage 'RongView.exe')).VersionInfo.ProductVersion
$version=(Get-Item -LiteralPath (Join-Path $Package 'RongView.exe')).VersionInfo.ProductVersion
if ([version]$baselineVersion -ge [version]$version) { throw 'Manual update fixture needs an older baseline.' }
$assemblyInfo=[IO.File]::ReadAllText((Join-Path $root 'src\RongView\Properties\AssemblyInfo.cs'))
$assemblyInfo=[regex]::Replace($assemblyInfo,'AssemblyVersion\("[^"]+"\)','AssemblyVersion("'+$baselineVersion+'.0")')
$assemblyInfo=[regex]::Replace($assemblyInfo,'AssemblyFileVersion\("[^"]+"\)','AssemblyFileVersion("'+$baselineVersion+'.0")')
$assemblyInfo=[regex]::Replace($assemblyInfo,'AssemblyInformationalVersion\("[^"]+"\)','AssemblyInformationalVersion("'+$baselineVersion+'")')
$infoPath=Join-Path $run 'AssemblyInfo.cs'; [IO.File]::WriteAllText($infoPath,$assemblyInfo)
$sources=@(Get-ChildItem -LiteralPath (Join-Path $root 'src\RongView') -Filter '*.cs' -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Name -ne 'AssemblyInfo.cs' } | ForEach-Object FullName)
$sources+=$infoPath; $sources+=Join-Path $root 'tests\harnesses\ManualUpdateFlowHarness.cs'
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@('System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','Microsoft.VisualBasic.dll') | ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$refs+=@('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll') | ForEach-Object {'/reference:'+(Join-Path $framework ('WPF\'+$_))}
$targetExe=Join-Path $target 'RongView.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /main:RongView.ManualUpdateFlowHarness "/out:$targetExe" ('/win32manifest:'+(Join-Path $root 'src\RongView\Properties\app.manifest')) $refs $sources
if($LASTEXITCODE -ne 0){throw 'Manual update UI harness compilation failed.'}
[IO.File]::WriteAllText((Join-Path $profile 'settings.ini'),"Language=zh-CN`nStartWithWindows=false`nMinimizeToTrayOnClose=false`n")
[IO.File]::WriteAllText((Join-Path $target '私人文件.txt'),'KEEP-ME')
$previous=$env:RONGVIEW_APPDATA; $process=$null; $restarted=$null; $began=Get-Date
try {
    $env:RONGVIEW_APPDATA=$profile
    $process=Start-Process -FilePath $targetExe -ArgumentList ('"'+$Manifest+'" "'+$Archive+'" "'+$run+'"') -WindowStyle Hidden -PassThru
    if(-not $process.WaitForExit(95000) -or $process.ExitCode -ne 0){throw ('Manual check did not finish: '+$run)}
    $deadline=[DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 150
        $restarted=Get-Process -Name RongView -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $targetExe -and $_.Id -ne $process.Id -and $_.StartTime -gt $began } catch {$false} } | Select-Object -First 1
        if($restarted){$restarted.Refresh()}
    } while((-not $restarted -or $restarted.MainWindowHandle -eq 0) -and [DateTime]::UtcNow -lt $deadline)
    if(-not $restarted -or $restarted.MainWindowHandle -eq 0 -or -not $restarted.Responding){throw ('Updated viewer did not restart: '+$run)}
    if(-not (Test-Path -LiteralPath (Join-Path $run 'clicked.txt')) -or [IO.File]::ReadAllText((Join-Path $run 'transport.txt')) -ne "manifest`npackage`n"){throw 'Expected one manual check and automatic download.'}
    foreach($line in Get-Content -LiteralPath (Join-Path $Package 'SHA256SUMS.txt')) {
        if($line -notmatch '^([a-f0-9]{64})  (.+)$'){throw 'Invalid release checksums.'}
        if((Get-FileHash -LiteralPath (Join-Path $target $Matches[2])).Hash -ne $Matches[1]){throw 'Updated package differs from release.'}
    }
    if([IO.File]::ReadAllText((Join-Path $target '私人文件.txt')) -ne 'KEEP-ME' -or -not (Test-Path -LiteralPath (Join-Path $profile 'browse-state.xml'))){throw 'User data was not retained.'}
    [xml]$settings=Get-Content -LiteralPath (Join-Path $profile 'update-settings.xml') -Raw
    if($settings.Updates.frequency -ne 'monthly'){throw 'Update frequency was not retained.'}
    $result=[ordered]@{status='PASS';version=$version;manualButton=$true;automaticDownload=$true;automaticInstallAndRestart=$true;cadenceBypassed=$true;userFilesAndBrowsingPreserved=$true;monthlyPreferencePreserved=$true;run=$run}
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'result.json') -Encoding UTF8
    Write-Output ('MANUAL_UPDATE_FLOW=PASS '+($result | ConvertTo-Json -Compress))
} finally {
    $env:RONGVIEW_APPDATA=$previous
    foreach($owned in @($process,$restarted)) {
        if($owned -and -not $owned.HasExited -and $owned.Path -eq $targetExe){$null=$owned.CloseMainWindow(); if(-not $owned.WaitForExit(3000)){Stop-Process -Id $owned.Id -Force}}
    }
}
