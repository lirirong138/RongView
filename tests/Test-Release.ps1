param(
    [string]$PackageRoot,
    [switch]$RuntimeSmoke
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $PackageRoot = Join-Path $root "dist"
}
$PackageRoot = [IO.Path]::GetFullPath($PackageRoot)

function Assert-True($condition, $message) {
    if (-not $condition) { throw $message }
}

function Test-PowerShellSyntax($path) {
    $tokens = $null
    $errors = $null
    [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors) | Out-Null
    if ($errors.Count -gt 0) {
        throw "PowerShell syntax error in $path`: $($errors[0].Message)"
    }
}

$requiredFiles = @(
    "RongView.exe",
    "app-icon.ico",
    "LICENSE",
    "Register-RongView.ps1",
    "Register-RongView-As-Admin.bat",
    "Unregister-RongView.ps1",
    "Install-RongView.ps1",
    "Install-RongView.cmd",
    "Uninstall-RongView.ps1",
    "Uninstall-RongView.cmd",
    "format-probes\sample.webp",
    "format-probes\sample.avif",
    "licenses\Lucide-Feather-Chevrons-LICENSE.txt"
)
foreach ($relativePath in $requiredFiles) {
    Assert-True (Test-Path -LiteralPath (Join-Path $PackageRoot $relativePath)) "Missing release file: $relativePath"
}
Assert-True (Test-Path -LiteralPath (Join-Path $PackageRoot "icons")) "Missing release icons folder."

$exePath = Join-Path $PackageRoot "RongView.exe"
$versionInfo = (Get-Item -LiteralPath $exePath).VersionInfo
Assert-True ($versionInfo.FileVersion -match '^\d+\.\d+\.\d+\.\d+$') "RongView.exe has no valid file version."
Assert-True ($versionInfo.ProductVersion -match '^\d+\.\d+\.\d+') "RongView.exe has no valid product version."
Assert-True ($versionInfo.ProductName -eq "荣学长看图 / RongView") "Unexpected product name in RongView.exe."
Assert-True ($versionInfo.CompanyName -eq "RongView") "Unexpected company name in RongView.exe."

Test-PowerShellSyntax (Join-Path $PackageRoot "Register-RongView.ps1")
Test-PowerShellSyntax (Join-Path $PackageRoot "Unregister-RongView.ps1")
Test-PowerShellSyntax (Join-Path $PackageRoot "Install-RongView.ps1")
Test-PowerShellSyntax (Join-Path $PackageRoot "Uninstall-RongView.ps1")

$forbidden = Get-ChildItem -LiteralPath $PackageRoot -Recurse -File | Where-Object {
    $_.Extension -in @(".cs", ".pdb", ".tmp", ".log") -or $_.Name -eq "settings.ini"
}
Assert-True ($forbidden.Count -eq 0) ("Release contains development or user-state files: " + (($forbidden | ForEach-Object FullName) -join ", "))

$iconCount = (Get-ChildItem -LiteralPath (Join-Path $PackageRoot "icons") -Filter "*.svg" -File).Count
Assert-True ($iconCount -ge 20) "Release icon set is incomplete."

$signature = Get-AuthenticodeSignature -FilePath $exePath
$runtimeResult = "SKIPPED"
if ($RuntimeSmoke) {
    $existing = @(Get-Process -Name "RongView" -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $exePath } catch { $false } })
    Assert-True ($existing.Count -eq 0) "Close instances of the tested executable before RuntimeSmoke."

    $qaData = Join-Path $env:TEMP ("RongView-Release-QA-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $qaData | Out-Null
    $previousAppData = $env:RONGVIEW_APPDATA
    $process = $null
    try {
        $env:RONGVIEW_APPDATA = $qaData
        $iconPath = Join-Path $PackageRoot "app-icon.ico"
        $process = Start-Process -FilePath $exePath -ArgumentList ('"' + $iconPath + '"') -PassThru
        $deadline = [DateTime]::UtcNow.AddSeconds(10)
        do {
            Start-Sleep -Milliseconds 150
            $process.Refresh()
        } while (-not $process.HasExited -and $process.MainWindowHandle -eq 0 -and [DateTime]::UtcNow -lt $deadline)

        Assert-True (-not $process.HasExited) "RongView exited during runtime smoke test."
        Assert-True ($process.Responding) "RongView stopped responding during runtime smoke test."
        Assert-True ($process.MainWindowHandle -ne 0) "RongView did not expose its main window."

        $second = Start-Process -FilePath $exePath -ArgumentList ('"' + $iconPath + '"') -PassThru
        Assert-True ($second.WaitForExit(4000)) "Second-instance handoff did not exit."
        Start-Sleep -Milliseconds 250
        $sameExecutable = @(Get-Process -Name "RongView" -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and [IO.Path]::GetFullPath($_.Path) -eq $exePath } catch { $false }
        })
        Assert-True ($sameExecutable.Count -eq 1) "Single-instance runtime check failed."
        $runtimeResult = "PASS"
    }
    finally {
        $env:RONGVIEW_APPDATA = $previousAppData
        if ($null -ne $process -and -not $process.HasExited) {
            Stop-Process -Id $process.Id -Force
        }
        $resolvedQa = [IO.Path]::GetFullPath($qaData)
        $tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
        if ($resolvedQa.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $resolvedQa)) {
            [IO.Directory]::Delete($resolvedQa, $true)
        }
    }
}

$result = [ordered]@{
    packageRoot = $PackageRoot
    fileVersion = $versionInfo.FileVersion
    productVersion = $versionInfo.ProductVersion
    sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $exePath).Hash
    iconCount = $iconCount
    signature = $signature.Status.ToString()
    runtimeSmoke = $runtimeResult
    status = "PASS"
}
$result | ConvertTo-Json -Compress
