function Get-ArchiveDigest([string]$FilePath) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($FilePath)
    try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot 'ffmpeg.exe'
$expected = '2CE797A0F88D7F067180338FB227F7B1928EA727BD9A4D7A1D022F7C52AF71A3'
if (Test-Path -LiteralPath $target) {
    if ((Get-ArchiveDigest $target) -ne $expected) { throw 'Unexpected tools/ffmpeg.exe. Move it aside before restoring.' }
    Write-Host 'FFmpeg 7.1 verified.'
    exit 0
}
$url = 'https://files.pythonhosted.org/packages/e5/55/1d50cdd78d862a30c2ce44f01cea387f77b364b21fa2fecf1590258b215b/imageio_ffmpeg-0.7.0-py3-none-win_amd64.whl'
$wheel = [IO.Path]::GetTempFileName()
$binary = [IO.Path]::GetTempFileName()
try {
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $wheel
    if ((Get-ArchiveDigest $wheel) -ne '7A22B45F60321D4172BDF2BC61F716BCE4C81B85727BD59C7C7E371055A6A440') { throw 'Wheel hash mismatch.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($wheel)
    try {
        $entry = $zip.GetEntry('imageio_ffmpeg/binaries/ffmpeg-win-x86_64-v7.1.exe')
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $binary, $true)
    } finally { $zip.Dispose() }
    if ((Get-ArchiveDigest $binary) -ne $expected) { throw 'FFmpeg hash mismatch.' }
    [IO.File]::Copy($binary, $target, $false)
    Write-Host 'FFmpeg 7.1 restored and verified.'
} finally {
    Remove-Item -LiteralPath $wheel, $binary -Force -ErrorAction SilentlyContinue
}
