param(
    [Parameter(Mandatory=$true)][string]$ShortcutsFolder,
    [string]$ReleaseDirectory = (Join-Path $PSScriptRoot '..\artifacts\VNCManager'),
    [string]$UpdateFolderName = 'VNCManagerUpdate',
    [Parameter(Mandatory=$true)][ValidateNotNullOrEmpty()][string]$Notes
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
if ([string]::IsNullOrWhiteSpace($UpdateFolderName) -or $UpdateFolderName -in @('.','..') -or
    $UpdateFolderName.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) { throw 'Invalid update subfolder name' }
$app = Join-Path ([IO.Path]::GetFullPath($ReleaseDirectory)) 'app'
$exe = Join-Path $app 'VncTray.exe'
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
# Keep a three-part label for builds like 1.8.0 (FileBuildPart can be 0).
$version = if ($info.FilePrivatePart -gt 0) {
        '{0}.{1}.{2}.{3}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart,$info.FilePrivatePart
    } else {
        '{0}.{1}.{2}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart
    }
$folder = Join-Path ([IO.Path]::GetFullPath($ShortcutsFolder)) $UpdateFolderName
[void][IO.Directory]::CreateDirectory($folder)
$temporary = Join-Path $folder ('.package-' + [Guid]::NewGuid().ToString('N') + '.tmp')
$manifestTemporary = Join-Path $folder ('.version-' + [Guid]::NewGuid().ToString('N') + '.tmp')
$historyTemporary = Join-Path $folder ('.history-' + [Guid]::NewGuid().ToString('N') + '.tmp')
$publishLock = [IO.File]::Open((Join-Path $folder '.publish.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
function VersionKey([string]$value) {
    $v = [Version]::Parse($value)
    return [Version]::new($v.Major,$v.Minor,[Math]::Max(0,$v.Build),[Math]::Max(0,$v.Revision))
}
try {
    $historyPath = Join-Path $folder 'releases.json'
    $manifest = Join-Path $folder 'version.json'
    $history = @()
    if ([IO.File]::Exists($historyPath)) { $history = @(Get-Content -LiteralPath $historyPath -Raw | ConvertFrom-Json) }
    elseif ([IO.File]::Exists($manifest)) { $history = @(Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json) }
    foreach ($release in $history) { [void](VersionKey $release.version) }
    [IO.Compression.ZipFile]::CreateFromDirectory($app,$temporary,[IO.Compression.CompressionLevel]::Optimal,$true)
    $hash = (Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash.ToLowerInvariant()
    $package = "VNCManager-$version-$($hash.Substring(0,12)).zip"
    $existing = @($history | Where-Object { (VersionKey $_.version) -eq (VersionKey $version) })
    if ($existing.Count -gt 1 -or ($existing.Count -eq 1 -and $existing[0].sha256 -ne $hash)) {
        throw 'This version is already published with different contents. Increase the release version.'
    }
    $destination = Join-Path $folder $package
    if (Test-Path -LiteralPath $destination) {
        if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { throw 'Package name collision' }
        [IO.File]::Delete($temporary)
    } else { [IO.File]::Move($temporary,$destination) }
    if ($existing.Count -eq 0) {
        $history += [pscustomobject]@{version=$version;package=$package;sha256=$hash;notes=$Notes;publishedAt=[DateTimeOffset]::UtcNow.ToString('o')}
    }
    $history = @($history | Sort-Object -Property @{Expression={VersionKey $_.version};Descending=$true})
    $historyJson = ConvertTo-Json -InputObject $history -Depth 5
    [IO.File]::WriteAllText($historyTemporary,$historyJson,[Text.UTF8Encoding]::new($false))
    if ([IO.File]::Exists($historyPath)) { [IO.File]::Move($historyTemporary,$historyPath,$true) }
    else { [IO.File]::Move($historyTemporary,$historyPath) }
    # Keep the latest manifest for clients running version 1.0.
    $json = $history[0] | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText($manifestTemporary,$json,[Text.UTF8Encoding]::new($false))
    if ([IO.File]::Exists($manifest)) { [IO.File]::Move($manifestTemporary,$manifest,$true) }
    else { [IO.File]::Move($manifestTemporary,$manifest) }
    Write-Output "Published version $version to $manifest"
} finally {
    if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    if ([IO.File]::Exists($manifestTemporary)) { [IO.File]::Delete($manifestTemporary) }
    if ([IO.File]::Exists($historyTemporary)) { [IO.File]::Delete($historyTemporary) }
    $publishLock.Dispose()
}
