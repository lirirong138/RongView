$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$rustup = (Get-Command rustup.exe -ErrorAction SilentlyContinue).Source
if (-not $rustup) { $rustup = Join-Path $env:USERPROFILE '.cargo\bin\rustup.exe' }
$toolchain = 'stable-x86_64-pc-windows-gnu'
if (-not (Test-Path -LiteralPath $rustup)) {
    throw "Install Rust with rustup and run 'rustup toolchain install $toolchain' to build SVG support."
}
$sysroot = & $rustup run $toolchain rustc --print sysroot
if ($LASTEXITCODE -ne 0) { throw "Run 'rustup toolchain install $toolchain' to build SVG support." }

$target = 'x86_64-pc-windows-gnu'
$output = Join-Path $root 'artifacts\svg-renderer'
$previousPath = $env:Path
$previousFlags = $env:RUSTFLAGS
try {
    $env:Path = (Join-Path $sysroot "lib\rustlib\$target\bin\self-contained") + ';' + $previousPath
    $env:RUSTFLAGS = '-C target-feature=+crt-static'
    & $rustup run $toolchain cargo build --locked --release --target $target --target-dir $output `
        --manifest-path (Join-Path $root 'src\SvgRenderer\Cargo.toml') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'SVG renderer build failed.' }
    Join-Path $output "$target\release\rongview-svg-renderer.exe"
} finally {
    $env:Path = $previousPath
    $env:RUSTFLAGS = $previousFlags
}
