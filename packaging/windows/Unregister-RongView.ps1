param([switch]$CurrentUserOnly)
$ErrorActionPreference = "Stop"

$progId = "RongView.Image"
$exeName = "RongView.exe"
$extensions = @(
    ".3fr", ".ari", ".arw", ".avif", ".avifs", ".bay", ".bmp", ".cap", ".cr2", ".cr3", ".crw", ".dcr",
    ".dcs", ".dib", ".dng", ".drf", ".eip", ".erf", ".fff", ".gif", ".hdp", ".heic", ".heics", ".heif",
    ".heifs", ".ico", ".iiq", ".j2c", ".j2k", ".jfif", ".jif", ".jng", ".jp2", ".jpe", ".jpeg", ".jpf",
    ".jpg", ".jpm", ".jpx", ".jxr", ".k25", ".kdc", ".mdc", ".mef", ".mos", ".mrw", ".nef", ".nrw",
    ".orf", ".pef", ".png", ".psb", ".psd", ".ptx", ".pxn", ".r3d", ".raf", ".raw", ".rw2", ".rwl", ".rwz", ".sr2",
    ".srf", ".srw", ".svg", ".tif", ".tiff", ".webp", ".wdp", ".x3f"
)

function Remove-KeyIfPresent($path) {
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

function Remove-PropertyIfPresent($path, $name) {
    if (-not (Test-Path -LiteralPath $path)) { return }
    $property = Get-ItemProperty -LiteralPath $path -Name $name -ErrorAction SilentlyContinue
    if ($null -ne $property) {
        Remove-ItemProperty -LiteralPath $path -Name $name -Force
    }
}

$classesRoot = "HKCU:\Software\Classes"
foreach ($ext in $extensions) {
    $fileExtRoot = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$ext"
    Remove-PropertyIfPresent "$fileExtRoot\OpenWithProgids" $progId

    $openWithList = "$fileExtRoot\OpenWithList"
    if (Test-Path -LiteralPath $openWithList) {
        $values = Get-ItemProperty -LiteralPath $openWithList
        foreach ($property in $values.PSObject.Properties) {
            if ($property.Name -notmatch '^PS' -and $property.Value -eq $exeName) {
                Remove-ItemProperty -LiteralPath $openWithList -Name $property.Name -Force
            }
        }
    }

    Remove-PropertyIfPresent "$classesRoot\$ext\OpenWithProgids" $progId
    Remove-KeyIfPresent "$classesRoot\SystemFileAssociations\$ext\shell\RongView"
    if (Test-Path -LiteralPath "$classesRoot\$ext") {
        $currentDefault = (Get-Item -LiteralPath "$classesRoot\$ext").GetValue("")
        if ($currentDefault -eq $progId) {
            Set-Item -LiteralPath "$classesRoot\$ext" -Value ""
        }
    }
}

Remove-KeyIfPresent "$classesRoot\$progId"
Remove-KeyIfPresent "$classesRoot\Applications\$exeName"
Remove-KeyIfPresent "HKCU:\Software\RongView"
Remove-KeyIfPresent "HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\$exeName"
Remove-PropertyIfPresent "HKCU:\Software\RegisteredApplications" "RongView"
Remove-PropertyIfPresent "HKCU:\Software\RegisteredApplications" $exeName

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin -and -not $CurrentUserOnly) {
    Remove-KeyIfPresent "HKLM:\Software\RongView"
    Remove-PropertyIfPresent "HKLM:\Software\RegisteredApplications" "RongView"
}

try {
    $shellApplication = New-Object -ComObject Shell.Application
    $shellApplication.Namespace(0).Self.InvokeVerb("Refresh")
}
catch {
    Write-Host "Shell refresh skipped. Sign out if Windows Settings does not refresh immediately."
}

Write-Host "RongView file-association registrations were removed."
Write-Host "Windows UserChoice defaults were left untouched."
