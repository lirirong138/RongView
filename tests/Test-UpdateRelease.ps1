param(
    [Parameter(Mandatory=$true)][string]$BaselinePackage,
    [Parameter(Mandatory=$true)][string]$Package,
    [Parameter(Mandatory=$true)][string]$Archive,
    [Parameter(Mandatory=$true)][string]$Manifest
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$Package=(Resolve-Path -LiteralPath $Package).Path
$BaselinePackage=(Resolve-Path -LiteralPath $BaselinePackage).Path
$version=(Get-Item -LiteralPath (Join-Path $Package 'RongView.exe')).VersionInfo.ProductVersion
$run=Join-Path $root ('artifacts\update-release\'+[Guid]::NewGuid().ToString('N'))
$target=Join-Path $run '便携程序 with spaces'; $cache=Join-Path $run 'cache'; $profile=Join-Path $run 'profile'
foreach($folder in @($target,$cache,$profile)) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }
Get-ChildItem -LiteralPath $BaselinePackage -Force | Copy-Item -Destination $target -Recurse
Copy-Item -LiteralPath $Archive -Destination (Join-Path $cache 'package.zip')
Copy-Item -LiteralPath $Manifest -Destination (Join-Path $cache 'update.xml')
Copy-Item -LiteralPath (Join-Path $Package 'RongView.Updater.exe') -Destination $cache
[IO.File]::WriteAllText((Join-Path $profile 'settings.ini'),"Language=zh-CN`nStartWithWindows=false`nMinimizeToTrayOnClose=false`n")
[IO.File]::WriteAllText((Join-Path $target '私人文件.txt'),'KEEP-ME')
$envBefore=$env:RONGVIEW_APPDATA; $parent=$null; $helper=$null; $restarted=$null
$targetExe=Join-Path $target 'RongView.exe'
$startedAt=Get-Date
try {
    $env:RONGVIEW_APPDATA=$profile
    $identity=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value+'|'+[Diagnostics.Process]::GetCurrentProcess().SessionId+'|'+[IO.Path]::GetFullPath($profile).TrimEnd('\').ToUpperInvariant()
    $sha=[Security.Cryptography.SHA256]::Create()
    try { $suffix=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($identity))).Replace('-','').Substring(0,32) } finally { $sha.Dispose() }
    $parent=Start-Process -FilePath $targetExe -ArgumentList ('"'+(Join-Path $target 'format-probes\sample.png')+'"') -WindowStyle Hidden -PassThru
    $deadline=[DateTime]::UtcNow.AddSeconds(15)
    do { Start-Sleep -Milliseconds 100; $parent.Refresh() } while(-not $parent.HasExited -and $parent.MainWindowHandle -eq 0 -and [DateTime]::UtcNow -lt $deadline)
    if($parent.HasExited -or $parent.MainWindowHandle -eq 0) { throw 'Baseline viewer did not start.' }
    $arguments='--apply "'+$target+'" "'+$cache+'" '+$parent.Id+' '+$parent.StartTime.ToUniversalTime().Ticks+' "Local\RongView.SingleInstance.v2.'+$suffix+'"'
    $helper=Start-Process -FilePath (Join-Path $cache 'RongView.Updater.exe') -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $deadline=[DateTime]::UtcNow.AddSeconds(25)
    while(-not (Test-Path -LiteralPath (Join-Path $cache 'updater.ready')) -and -not $helper.HasExited -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
    if(-not (Test-Path -LiteralPath (Join-Path $cache 'updater.ready'))) { throw ('Helper preparation failed: '+(Get-Content -LiteralPath (Join-Path $cache 'result.txt') -Raw -ErrorAction SilentlyContinue)) }
    [IO.File]::WriteAllText((Join-Path $cache 'updater.apply'),'approved')
    if(-not $parent.CloseMainWindow() -or -not $parent.WaitForExit(15000)) { throw 'Baseline viewer did not exit gracefully.' }
    if(-not $helper.WaitForExit(30000) -or $helper.ExitCode -ne 0) { throw 'Production updater did not complete.' }
    $deadline=[DateTime]::UtcNow.AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 150
        $restarted=Get-Process -Name RongView -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -eq $targetExe -and $_.StartTime -ge $startedAt -and $_.Id -ne $parent.Id } catch { $false }
        } | Select-Object -First 1
        if($restarted) { $restarted.Refresh() }
    } while((-not $restarted -or $restarted.MainWindowHandle -eq 0) -and [DateTime]::UtcNow -lt $deadline)
    if(-not $restarted -or $restarted.MainWindowHandle -eq 0 -or -not $restarted.Responding) { throw 'Updated production viewer did not relaunch.' }
    if((Get-Item -LiteralPath $targetExe).VersionInfo.ProductVersion -ne $version) { throw 'Wrong installed version.' }
    foreach($line in Get-Content -LiteralPath (Join-Path $Package 'SHA256SUMS.txt')) {
        if($line -notmatch '^([a-f0-9]{64})  (.+)$') { throw 'Bad package checksum line.' }
        if((Get-FileHash -LiteralPath (Join-Path $target $Matches[2]) -Algorithm SHA256).Hash -ne $Matches[1]) { throw 'Updated file hash mismatch.' }
    }
    if([IO.File]::ReadAllText((Join-Path $target '私人文件.txt')) -ne 'KEEP-ME') { throw 'User file was modified.' }
    if(-not (Test-Path -LiteralPath (Join-Path $profile 'browse-state.xml'))) { throw 'Browsing state was not retained.' }
    $result=[ordered]@{status='PASS';version=$version;executableSha256=(Get-FileHash -LiteralPath $targetExe -Algorithm SHA256).Hash;parentExited=$parent.HasExited;newPid=$restarted.Id;responding=$restarted.Responding;userFilePreserved=$true;browsingMemoryPreserved=$true;run=$run}
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'result.json') -Encoding UTF8
    Write-Output ('LIVE_PACKAGE_UPDATE=PASS '+($result | ConvertTo-Json -Compress))
} finally {
    $env:RONGVIEW_APPDATA=$envBefore
    foreach($process in @($parent,$helper,$restarted)) {
        if($process -and -not $process.HasExited) {
            if($process.Path -in @($targetExe,(Join-Path $cache 'RongView.Updater.exe'))) {
                $null=$process.CloseMainWindow()
                if(-not $process.WaitForExit(3000)) { Stop-Process -Id $process.Id -Force }
            }
        }
    }
}
