[CmdletBinding()]
param(
    [string]$Shortcut = (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'FilmCreator.lnk'),
    [string]$InstallRoot = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'FilmCreator\Versions')
)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'patch.json') -Raw | ConvertFrom-Json
$shell = New-Object -ComObject WScript.Shell
if (!(Test-Path -LiteralPath $Shortcut -PathType Leaf)) { throw 'FilmCreator desktop shortcut was not found.' }
$original = $shell.CreateShortcut($Shortcut)
$sourceExe = $original.TargetPath
if (!(Test-Path -LiteralPath $sourceExe -PathType Leaf)) { throw 'The FilmCreator shortcut target is missing.' }
$source = Split-Path -Parent $sourceExe
$release = Join-Path $InstallRoot ('0.3.0-' + $manifest.release)
$targetExe = Join-Path $release 'FilmCreator.exe'
$payload = Join-Path $PSScriptRoot 'payload'
foreach ($entry in $manifest.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $payload $entry.name)).Hash -ne $entry.sha256) {
        throw ('Incomplete patch file: ' + $entry.name)
    }
}
function Confirm-Release([string]$directory) {
    foreach($entry in $manifest.files) {
        if ((Get-FileHash -LiteralPath (Join-Path $directory $entry.name)).Hash -ne $entry.sha256) {
            throw 'The existing patch folder contains a different build.'
        }
    }
}
if ($sourceExe -eq $targetExe) { Confirm-Release $release; Write-Host 'FilmCreator 0.3 is already installed.'; return }
if ((Get-FileHash -LiteralPath (Join-Path $source 'FilmCreator.dll')).Hash -ne $manifest.baseApp -or
    (Get-FileHash -LiteralPath (Join-Path $source 'FilmCreator.Core.dll')).Hash -ne $manifest.baseCore) {
    throw 'This patch requires the FilmCreator 0.2.0 build used for this project.'
}
foreach($entry in $manifest.tools) {
    if ((Get-FileHash -LiteralPath (Join-Path $source $entry.name)).Hash -ne $entry.sha256) { throw ('Different or missing tool: '+$entry.name) }
}
[IO.Directory]::CreateDirectory($InstallRoot) | Out-Null
if (!(Test-Path -LiteralPath $release)) {
    $stage = Join-Path $InstallRoot ([guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    try {
        foreach ($item in Get-ChildItem -LiteralPath $source -Force) { Copy-Item -LiteralPath $item.FullName -Destination $stage -Recurse -Force }
        foreach ($entry in $manifest.files) { Copy-Item -LiteralPath (Join-Path $payload $entry.name) -Destination (Join-Path $stage $entry.name) -Force }
        Confirm-Release $stage
        Copy-Item -LiteralPath $Shortcut -Destination (Join-Path $stage 'FilmCreator-0.2.lnk')
        [IO.Directory]::Move($stage,$release)
    } finally {
        if (Test-Path -LiteralPath $stage) {
            $resolved = (Resolve-Path -LiteralPath $stage).Path
            if ([IO.Path]::GetDirectoryName($resolved) -eq [IO.Path]::GetFullPath($InstallRoot) -and [IO.Path]::GetFileName($resolved) -match '^[a-f0-9]{32}$') {
                Remove-Item -LiteralPath $resolved -Recurse -Force
            }
        }
    }
} else { Confirm-Release $release }
$newShortcut = Join-Path (Split-Path -Parent $Shortcut) ([guid]::NewGuid().ToString('N')+'.lnk')
try {
    Copy-Item -LiteralPath $Shortcut -Destination $newShortcut
    $link=$shell.CreateShortcut($newShortcut)
    $link.TargetPath=$targetExe
    $link.WorkingDirectory=$release
    $link.IconLocation=$targetExe+',0'
    $link.Save()
    [IO.File]::Replace($newShortcut,$Shortcut,(Join-Path $release ('previous-'+[guid]::NewGuid().ToString('N')+'.lnk')))
} finally { if(Test-Path -LiteralPath $newShortcut){Remove-Item -LiteralPath $newShortcut} }
Write-Host ('FilmCreator 0.3 is ready: '+$targetExe)
Write-Host ('Previous version shortcut: '+(Join-Path $release 'FilmCreator-0.2.lnk'))
