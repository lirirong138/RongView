$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$localExe = Join-Path $root "RongView.exe"
$repoRoot = [IO.Path]::GetFullPath((Join-Path $root "..\.."))
$builtExe = Join-Path $repoRoot "dist\RongView.exe"
$exe = if (Test-Path -LiteralPath $localExe) { $localExe } else { $builtExe }

if (-not (Test-Path -LiteralPath $exe)) {
    throw "RongView.exe was not found next to this script or in the repository dist folder. Run build.ps1 first."
}

$exe = (Resolve-Path -LiteralPath $exe).Path
$progId = "RongView.Image"
$displayName = (-join @([char]0x8363, [char]0x5B66, [char]0x957F, [char]0x770B, [char]0x56FE)) + " (RongView)"
$companyName = "RongView"
$description = "Lightweight image viewer"
$exeName = "RongView.exe"
$extensions = @(
    ".3fr", ".ari", ".arw", ".avif", ".avifs", ".bay", ".bmp", ".cap", ".cr2", ".cr3", ".crw", ".dcr",
    ".dcs", ".dib", ".dng", ".drf", ".eip", ".erf", ".fff", ".gif", ".hdp", ".heic", ".heics", ".heif",
    ".heifs", ".ico", ".iiq", ".j2c", ".j2k", ".jfif", ".jif", ".jng", ".jp2", ".jpe", ".jpeg", ".jpf",
    ".jpg", ".jpm", ".jpx", ".jxr", ".k25", ".kdc", ".mdc", ".mef", ".mos", ".mrw", ".nef", ".nrw",
    ".orf", ".pef", ".png", ".psb", ".psd", ".ptx", ".pxn", ".r3d", ".raf", ".raw", ".rw2", ".rwl", ".rwz", ".sr2",
    ".srf", ".srw", ".svg", ".tif", ".tiff", ".webp", ".wdp", ".x3f"
)
$classesRoot = "HKCU:\Software\Classes"
$appRoot = "HKCU:\Software\RongView"
$classesAppRoot = "$classesRoot\Applications\$exeName"
$appPathsRoot = "HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\$exeName"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

function Set-DefaultValue($path, $value) {
    New-Item -Path $path -Force | Out-Null
    Set-Item -Path $path -Value $value
}

Set-DefaultValue "$classesRoot\$progId" "$displayName Image"
Set-DefaultValue "$classesRoot\$progId\DefaultIcon" "`"$exe`",0"
Set-DefaultValue "$classesRoot\$progId\shell\open\command" "`"$exe`" `"%1`""

Set-DefaultValue "$classesAppRoot" $displayName
New-ItemProperty -Path $classesAppRoot -Name "FriendlyAppName" -Value $displayName -PropertyType String -Force | Out-Null
New-ItemProperty -Path $classesAppRoot -Name "ApplicationCompany" -Value $companyName -PropertyType String -Force | Out-Null
New-ItemProperty -Path $classesAppRoot -Name "ApplicationDescription" -Value $description -PropertyType String -Force | Out-Null
New-ItemProperty -Path $classesAppRoot -Name "ApplicationIcon" -Value "`"$exe`",0" -PropertyType String -Force | Out-Null
Set-DefaultValue "$classesAppRoot\DefaultIcon" "`"$exe`",0"
Set-DefaultValue "$classesAppRoot\shell\open\command" "`"$exe`" `"%1`""
New-Item -Path "$classesAppRoot\SupportedTypes" -Force | Out-Null

Set-DefaultValue $appPathsRoot $exe
New-ItemProperty -Path $appPathsRoot -Name "Path" -Value (Split-Path -Parent $exe) -PropertyType String -Force | Out-Null

foreach ($ext in $extensions) {
    $fileExtRoot = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$ext"
    New-Item -Path "$fileExtRoot\OpenWithList" -Force | Out-Null
    New-ItemProperty -Path "$fileExtRoot\OpenWithList" -Name "a" -Value $exeName -PropertyType String -Force | Out-Null
    New-ItemProperty -Path "$fileExtRoot\OpenWithList" -Name "MRUList" -Value "a" -PropertyType String -Force | Out-Null
    New-Item -Path "$fileExtRoot\OpenWithProgids" -Force | Out-Null
    New-ItemProperty -Path "$fileExtRoot\OpenWithProgids" -Name $progId -Value ([byte[]]@()) -PropertyType Binary -Force | Out-Null

    $existingUserChoice = Test-Path -LiteralPath "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$ext\UserChoice"
    if (-not $existingUserChoice -and $ext -ne '.svg') {
        Set-DefaultValue "$classesRoot\$ext" $progId
    }

    New-Item -Path "$classesRoot\$ext\OpenWithProgids" -Force | Out-Null
    New-ItemProperty -Path "$classesRoot\$ext\OpenWithProgids" -Name $progId -Value ([byte[]]@()) -PropertyType Binary -Force | Out-Null
    New-ItemProperty -Path "$classesAppRoot\SupportedTypes" -Name $ext -Value "" -PropertyType String -Force | Out-Null

    New-Item -Path "$classesRoot\SystemFileAssociations\$ext\shell\RongView" -Force | Out-Null
    New-ItemProperty -Path "$classesRoot\SystemFileAssociations\$ext\shell\RongView" -Name "MUIVerb" -Value "Open with $displayName" -PropertyType String -Force | Out-Null
    New-ItemProperty -Path "$classesRoot\SystemFileAssociations\$ext\shell\RongView" -Name "Icon" -Value "`"$exe`",0" -PropertyType String -Force | Out-Null
    Set-DefaultValue "$classesRoot\SystemFileAssociations\$ext\shell\RongView\command" "`"$exe`" `"%1`""
}

New-Item -Path "$appRoot\Capabilities\FileAssociations" -Force | Out-Null
New-Item -Path "$classesAppRoot\Capabilities\FileAssociations" -Force | Out-Null
foreach ($ext in $extensions) {
    New-ItemProperty -Path "$appRoot\Capabilities\FileAssociations" -Name $ext -Value $progId -PropertyType String -Force | Out-Null
    New-ItemProperty -Path "$classesAppRoot\Capabilities\FileAssociations" -Name $ext -Value $progId -PropertyType String -Force | Out-Null
}
New-ItemProperty -Path "$appRoot\Capabilities" -Name "ApplicationName" -Value $displayName -PropertyType String -Force | Out-Null
New-ItemProperty -Path "$appRoot\Capabilities" -Name "ApplicationDescription" -Value $description -PropertyType String -Force | Out-Null
New-ItemProperty -Path "$appRoot\Capabilities" -Name "ApplicationIcon" -Value "`"$exe`",0" -PropertyType String -Force | Out-Null
New-ItemProperty -Path "$classesAppRoot\Capabilities" -Name "ApplicationName" -Value $displayName -PropertyType String -Force | Out-Null
New-ItemProperty -Path "$classesAppRoot\Capabilities" -Name "ApplicationDescription" -Value $description -PropertyType String -Force | Out-Null
New-ItemProperty -Path "$classesAppRoot\Capabilities" -Name "ApplicationIcon" -Value "`"$exe`",0" -PropertyType String -Force | Out-Null
New-Item -Path "HKCU:\Software\RegisteredApplications" -Force | Out-Null
New-ItemProperty -Path "HKCU:\Software\RegisteredApplications" -Name "RongView" -Value "Software\RongView\Capabilities" -PropertyType String -Force | Out-Null
New-ItemProperty -Path "HKCU:\Software\RegisteredApplications" -Name $exeName -Value "Software\Classes\Applications\$exeName\Capabilities" -PropertyType String -Force | Out-Null

if ($isAdmin) {
    $machineAppRoot = "HKLM:\Software\RongView"
    New-Item -Path "$machineAppRoot\Capabilities\FileAssociations" -Force | Out-Null
    foreach ($ext in $extensions) {
        New-ItemProperty -Path "$machineAppRoot\Capabilities\FileAssociations" -Name $ext -Value $progId -PropertyType String -Force | Out-Null
    }
    New-ItemProperty -Path "$machineAppRoot\Capabilities" -Name "ApplicationName" -Value $displayName -PropertyType String -Force | Out-Null
    New-ItemProperty -Path "$machineAppRoot\Capabilities" -Name "ApplicationDescription" -Value $description -PropertyType String -Force | Out-Null
    New-ItemProperty -Path "$machineAppRoot\Capabilities" -Name "ApplicationIcon" -Value "`"$exe`",0" -PropertyType String -Force | Out-Null
    New-Item -Path "HKLM:\Software\RegisteredApplications" -Force | Out-Null
    New-ItemProperty -Path "HKLM:\Software\RegisteredApplications" -Name "RongView" -Value "Software\RongView\Capabilities" -PropertyType String -Force | Out-Null
}

try {
    $shellApplication = New-Object -ComObject Shell.Application
    $shellApplication.Namespace(0).Self.InvokeVerb("Refresh")
}
catch {
    Write-Host "Shell refresh skipped. Restart Explorer or sign out if Windows Settings does not refresh immediately."
}

Write-Host "$displayName has been registered."
if (-not $isAdmin) {
    Write-Host "Tip: run this script as Administrator once if $displayName still does not appear in Windows Settings."
}
Write-Host "Windows may still require one manual confirmation: Settings > Apps > Default apps > $displayName."
