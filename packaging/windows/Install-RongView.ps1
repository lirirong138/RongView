param(
    [string]$SourceRoot = $PSScriptRoot,
    [string]$InstallDirectory = (Join-Path $env:LOCALAPPDATA 'Programs\RongView'),
    [switch]$Quiet, [switch]$NoLaunch, [switch]$NoDesktopShortcut, [switch]$Isolated
)
$ErrorActionPreference = 'Stop'
try {
    $source = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
    $target = [IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\')
    if ($target -eq [IO.Path]::GetPathRoot($target).TrimEnd('\') -or $source -eq $target -or $source.StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Choose a separate application folder.' }
    if (-not (Test-Path -LiteralPath (Join-Path $source 'RongView.exe'))) { throw 'RongView.exe is missing from the package.' }
    # Reject junctions throughout the destination ancestry before any move or write.
    $ancestor = $target
    while ($ancestor) {
        if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Installation through a junction or symbolic link is not supported.' }
        $ancestor = Split-Path -Parent $ancestor
    }
    $markerName = '.rongview-install.json'
    $oldFiles = @()
    if (Test-Path -LiteralPath $target) {
        $marker = Join-Path $target $markerName
        if (-not (Test-Path -LiteralPath $marker)) { throw 'The destination already exists without a RongView installation record. Choose a new folder.' }
        $old = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
        if ($old.product -ne 'RongView') { throw 'Invalid installation record.' }
        $oldFiles = @($old.files)
        if (@(Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'The existing installation contains linked files or folders.' }
    }
    if (@(Get-Process -Name RongView -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq (Join-Path $target 'RongView.exe') } catch { $false } }).Count) { throw 'Close the installed RongView before upgrading.' }
    if (-not $Quiet) {
        Add-Type -AssemblyName System.Windows.Forms
        $answer = [Windows.Forms.MessageBox]::Show("将安装或升级荣学长看图：`n`n$target`n`n旧版本会保留为备份。您的图片和设置将保留。", '荣学长看图安装', 'OKCancel', 'Information')
        if ($answer -ne 'OK') { return }
    }
    $parent = Split-Path -Parent $target
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    $stage = Join-Path $parent ('.RongView.install-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage | Out-Null
    if (Test-Path -LiteralPath $target) { Get-ChildItem -LiteralPath $target -Force | Copy-Item -Destination $stage -Recurse -Force }
    $owned = @()
    foreach ($name in @('RongView.exe','RongView.Updater.exe','integrity.xml','使用说明.txt','build-info.json','SHA256SUMS.txt','app-icon.ico','LICENSE','README.md','CHANGELOG.md','VERSION','release-manifest.json','Register-RongView.ps1','Register-RongView-As-Admin.bat','Unregister-RongView.ps1','Install-RongView.ps1','Install-RongView.cmd','Uninstall-RongView.ps1','Uninstall-RongView.cmd','icons','licenses','format-probes','svg-renderer','docs')) {
        $item = Join-Path $source $name
        if (-not (Test-Path -LiteralPath $item)) { continue }
        if ((Get-Item -LiteralPath $item).PSIsContainer) {
            foreach ($file in Get-ChildItem -LiteralPath $item -Recurse -File) { $owned += $file.FullName.Substring($source.Length + 1) }
        } else { $owned += $name }
        Copy-Item -LiteralPath $item -Destination $stage -Recurse -Force
    }
    $version = (Get-Item -LiteralPath (Join-Path $stage 'RongView.exe')).VersionInfo.ProductVersion
    @{ product='RongView'; version=$version; files=@(($oldFiles + $owned) | Sort-Object -Unique); isolated=[bool]$Isolated } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $stage $markerName) -Encoding UTF8
    $backup = $null
    if (Test-Path -LiteralPath $target) {
        $backup = $target + '.previous-' + (Get-Date -Format yyyyMMdd-HHmmss) + '-' + [Guid]::NewGuid().ToString('N').Substring(0,6)
        Move-Item -LiteralPath $target -Destination $backup
    }
    try { Move-Item -LiteralPath $stage -Destination $target }
    catch { if ($backup -and -not (Test-Path -LiteralPath $target)) { Move-Item -LiteralPath $backup -Destination $target }; throw }
    if (-not $Isolated) {
        $exe = Join-Path $target 'RongView.exe'
        $shell = New-Object -ComObject WScript.Shell
        $links = @((Join-Path ([Environment]::GetFolderPath('Programs')) 'RongView.lnk'))
        if (-not $NoDesktopShortcut) { $links += Join-Path ([Environment]::GetFolderPath('Desktop')) 'RongView.lnk' }
        foreach ($link in $links) { $shortcut = $shell.CreateShortcut($link); $shortcut.TargetPath=$exe; $shortcut.WorkingDirectory=$target; $shortcut.Save() }
        $reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RongView'
        New-Item -Path $reg -Force | Out-Null
        $values = @{ DisplayName='RongView'; DisplayVersion=$version; Publisher='RongView'; InstallLocation=$target; DisplayIcon=$exe; UninstallString=('powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + (Join-Path $target 'Uninstall-RongView.ps1') + '"') }
        foreach ($key in $values.Keys) { New-ItemProperty -Path $reg -Name $key -Value $values[$key] -PropertyType String -Force | Out-Null }
    }
    Write-Output "INSTALL=PASS PATH=$target BACKUP=$backup"
    if (-not $NoLaunch -and -not $Isolated) { Start-Process -FilePath (Join-Path $target 'RongView.exe') -WindowStyle Hidden }
} catch {
    if (-not $Quiet) { Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.MessageBox]::Show($_.Exception.Message, '荣学长看图安装', 'OK', 'Error') | Out-Null }
    throw
}
