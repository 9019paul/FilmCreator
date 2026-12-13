param(
    [Parameter(Mandatory = $true)][string] $FilmCraftZip,
    [string] $GnuToolchain
)

$ErrorActionPreference = 'Stop'
$archive = (Resolve-Path -LiteralPath $FilmCraftZip).Path
$expected = '2B9583CACB57FD5ABC092E5ECED14843A50946FCCFEFD7D2833E666E5727F2CE'
if ((Get-FileHash -LiteralPath $archive).Hash -ne $expected) {
    throw 'Use the verified FilmCraft 0.17.0 source archive.'
}
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$build = (New-Item -ItemType Directory -Force (Join-Path $root 'artifacts/ultra-key-build')).FullName
& tar.exe -xf $archive -C $build
if ($LASTEXITCODE) { throw 'Failed to extract FilmCraft.' }

$env:CARGO_HOME = Join-Path $build 'cargo'
$env:CARGO_TARGET_DIR = Join-Path $build 'target'
$cargo = 'cargo.exe'
if ($GnuToolchain) {
    $toolchain = (Resolve-Path -LiteralPath $GnuToolchain).Path
    $cargo = Join-Path $toolchain 'bin/cargo.exe'
    $env:RUSTC = Join-Path $toolchain 'bin/rustc.exe'
    $env:PATH = "$toolchain\bin;$toolchain\lib\rustlib\x86_64-pc-windows-gnu\bin;$env:PATH"
    $env:RUSTFLAGS = '-C linker=rust-lld.exe -C linker-flavor=ld.lld -C link-self-contained=yes'
}
& $cargo build --locked --release -j 1 --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml')
if ($LASTEXITCODE) { throw 'Failed to build the FilmCreator Ultra Key worker.' }
Copy-Item -LiteralPath (Join-Path $env:CARGO_TARGET_DIR 'release/filmcreator-ultra-key.exe') -Destination (Join-Path $root 'tools')
