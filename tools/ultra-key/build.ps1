param(
    [string] $FilmCraftZip = (Join-Path $PSScriptRoot 'filmcraft-0.17.0.zip'),
    [string] $GnuToolchain
)

function Get-ArchiveDigest([string]$FilePath) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($FilePath)
    try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
$ErrorActionPreference = 'Stop'
$archive = (Resolve-Path -LiteralPath $FilmCraftZip).Path
$expected = '2B9583CACB57FD5ABC092E5ECED14843A50946FCCFEFD7D2833E666E5727F2CE'
$pinned = '87B6D724593705133E6041380716BA3C7846C6D0CBC341145DDCBF31FC7CC9A7'
$hash = (Get-ArchiveDigest $archive)
if ($hash -notin @($expected, $pinned)) {
    throw 'Use the verified FilmCraft 0.17.0 source archive.'
}
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$build = (New-Item -ItemType Directory -Force (Join-Path $root 'artifacts/ultra-key-build')).FullName
$source = Join-Path $build 'filmcraft-main'
[void](New-Item -ItemType Directory -Force -Path $source)
& tar.exe -xf $archive --strip-components 1 -C $source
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
