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
    "RongView.Updater.exe",
    "docs\AUTO-UPDATE.md",
    "build-info.json",
    "icons\打印.svg",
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
    "format-probes\sample.svg",
    "svg-renderer\RongView.SvgRenderer.exe",
    "licenses\resvg-THIRD-PARTY-NOTICES.txt",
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

$build = Get-Content -LiteralPath (Join-Path $PackageRoot 'build-info.json') -Raw | ConvertFrom-Json
Assert-True ($build.version -eq $versionInfo.ProductVersion) 'Build record version does not match executable.'
Assert-True ($build.executableSha256 -eq (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash) 'Build record executable hash mismatch.'
Assert-True ($build.updaterSha256 -eq (Get-FileHash -LiteralPath (Join-Path $PackageRoot 'RongView.Updater.exe') -Algorithm SHA256).Hash) 'Build record updater hash mismatch.'
if ($build.integrityRequired) {
    Assert-True (Test-Path -LiteralPath (Join-Path $PackageRoot 'integrity.xml')) 'Protected build is missing the signed integrity manifest.'
    $verifier = Start-Process -FilePath $exePath -ArgumentList '--verify-package' -WindowStyle Hidden -PassThru
    if (-not $verifier.WaitForExit(15000)) { $verifier.Kill(); throw 'Integrity verification timed out.' }
    Assert-True ($verifier.ExitCode -eq 0) 'Signed package integrity verification failed.'
}
$releaseManifest = Join-Path $PackageRoot 'release-manifest.json'
if (Test-Path -LiteralPath $releaseManifest) {
    $manifest = Get-Content -LiteralPath $releaseManifest -Raw | ConvertFrom-Json
    Assert-True ($manifest.version -eq $versionInfo.ProductVersion -and $manifest.buildId -eq $build.buildId) 'Release manifest does not match build.'
    Assert-True ((Get-Content -LiteralPath (Join-Path $PackageRoot 'VERSION') -Raw).Trim() -eq $build.version) 'VERSION file does not match build.'
    $listed = @{}
    foreach ($line in Get-Content -LiteralPath (Join-Path $PackageRoot 'SHA256SUMS.txt')) {
        Assert-True ($line -match '^([0-9a-f]{64})  (.+)$') 'Invalid checksum entry.'
        $expectedHash = $Matches[1]; $relative = $Matches[2]
        $target = [IO.Path]::GetFullPath((Join-Path $PackageRoot $relative))
        Assert-True ($target.StartsWith($PackageRoot.TrimEnd('\')+'\', [StringComparison]::OrdinalIgnoreCase)) 'Checksum path escapes package.'
        Assert-True (-not $listed.ContainsKey($relative)) 'Duplicate checksum entry.'
        $listed[$relative] = $true
        Assert-True ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -eq $expectedHash) "Package checksum mismatch: $relative"
    }
    foreach ($file in Get-ChildItem -LiteralPath $PackageRoot -Recurse -File) {
        $relative = $file.FullName.Substring($PackageRoot.Length+1).Replace('\','/')
        Assert-True ($relative -eq 'SHA256SUMS.txt' -or $listed.ContainsKey($relative)) "Unlisted package file: $relative"
    }
}

Test-PowerShellSyntax (Join-Path $PackageRoot "Register-RongView.ps1")
Test-PowerShellSyntax (Join-Path $PackageRoot "Unregister-RongView.ps1")
Test-PowerShellSyntax (Join-Path $PackageRoot "Install-RongView.ps1")
Test-PowerShellSyntax (Join-Path $PackageRoot "Uninstall-RongView.ps1")

$forbidden = Get-ChildItem -LiteralPath $PackageRoot -Recurse -File | Where-Object {
    $_.Extension -in @(".cs", ".pdb", ".tmp", ".log", ".key", ".pem", ".pfx", ".dpapi", ".nupkg") -or $_.Name -in @("settings.ini", "mapping.xml", "Mapping.txt", "obfuscation.xml") -or $_.Name -like 'Obfuscar*'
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
