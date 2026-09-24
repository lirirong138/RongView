param([string]$InstallDirectory = $PSScriptRoot, [switch]$Quiet, [switch]$Isolated)
$ErrorActionPreference = 'Stop'
try {
    $target = [IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\')
    $marker = Join-Path $target '.rongview-install.json'
    $record = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
    if ($record.product -ne 'RongView') { throw 'Invalid installation record.' }
    if (@(Get-Process -Name RongView -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq (Join-Path $target 'RongView.exe') } catch { $false } }).Count) { throw 'Close RongView before uninstalling.' }
    # Validate the complete removal set before removing even one file.
    $paths = @()
    foreach ($relative in $record.files) {
        $path = [IO.Path]::GetFullPath((Join-Path $target $relative))
        if (-not $path.StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe path in installation record.' }
        $paths += $path
    }
    $ancestor = $target
    while ($ancestor) {
        if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Linked installation folders are not supported.' }
        $ancestor = Split-Path -Parent $ancestor
    }
    if (@(Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Linked installation files are not supported.' }
    if (-not $Quiet) {
        Add-Type -AssemblyName System.Windows.Forms
        if ([Windows.Forms.MessageBox]::Show('卸载荣学长看图？您的图片、设置和旧版本备份将保留。', '荣学长看图卸载', 'OKCancel', 'Question') -ne 'OK') { return }
    }
    if (-not $Isolated -and -not $record.isolated) {
        $quotedExe = '"' + (Join-Path $target 'RongView.exe') + '"'
        $commandKey = Get-Item -LiteralPath 'HKCU:\Software\Classes\RongView.Image\shell\open\command' -ErrorAction SilentlyContinue
        if ($commandKey -and ([string]$commandKey.GetValue('')).StartsWith($quotedExe, [StringComparison]::OrdinalIgnoreCase)) {
            & (Join-Path $target 'Unregister-RongView.ps1') -CurrentUserOnly
        }
        $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        $run = Get-ItemProperty -Path $runKey -Name 'RongView' -ErrorAction SilentlyContinue
        if ($run -and ([string]$run.RongView).StartsWith($quotedExe, [StringComparison]::OrdinalIgnoreCase)) { Remove-ItemProperty -Path $runKey -Name 'RongView' }
    }
    foreach ($path in $paths) { if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path -Force } }
    Remove-Item -LiteralPath $marker -Force
    Get-ChildItem -LiteralPath $target -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object { if (-not @(Get-ChildItem -LiteralPath $_.FullName -Force).Count) { Remove-Item -LiteralPath $_.FullName } }
    if (-not @(Get-ChildItem -LiteralPath $target -Force).Count) { Remove-Item -LiteralPath $target }
    if (-not $Isolated -and -not $record.isolated) {
        $reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RongView'
        if ((Get-ItemProperty -Path $reg -ErrorAction SilentlyContinue).InstallLocation -eq $target) { Remove-Item -LiteralPath $reg -Force }
        $shell = New-Object -ComObject WScript.Shell
        foreach ($folder in @('Programs','Desktop')) {
            $link = Join-Path ([Environment]::GetFolderPath($folder)) 'RongView.lnk'
            if ((Test-Path -LiteralPath $link) -and $shell.CreateShortcut($link).TargetPath -eq (Join-Path $target 'RongView.exe')) { Remove-Item -LiteralPath $link }
        }
    }
    Write-Output 'UNINSTALL=PASS'
} catch {
    if (-not $Quiet) { Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.MessageBox]::Show($_.Exception.Message, '荣学长看图卸载', 'OK', 'Error') | Out-Null }
    throw
}
