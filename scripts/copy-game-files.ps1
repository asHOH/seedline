param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [Parameter(Mandatory = $true)][string]$HostDir,
    [string]$RuntimeCache
)
$ErrorActionPreference = 'Stop'

function Copy-ChangedFile([IO.FileInfo]$Source, [string]$Destination) {
    $target = Get-Item -LiteralPath $Destination -ErrorAction SilentlyContinue
    # Reuse unchanged runtime/assets without reading or rewriting the large game pack.
    if (!$target -or $target.Length -ne $Source.Length -or $target.LastWriteTimeUtc -ne $Source.LastWriteTimeUtc) {
        Copy-Item -LiteralPath $Source.FullName -Destination $Destination -Force
    }
}

function Publish-GameAsset([IO.FileInfo]$Source, [string]$Destination) {
    # A failed copy must never leave a truncated pack where a warm launch would accept it.
    $temp = "$Destination.partial"
    Copy-Item -LiteralPath $Source.FullName -Destination $temp -Force
    $copy = Get-Item -LiteralPath $temp
    if ($copy.Length -ne $Source.Length -or $copy.LastWriteTimeUtc -ne $Source.LastWriteTimeUtc) {
        throw "Game file changed during staging: $Source"
    }
    [IO.File]::Move($temp, $Destination)
}

function Get-RuntimeKey([IO.FileInfo[]]$Entries) {
    $metadata = foreach ($file in $Entries) {
        "$($file.Name)|$($file.Length)|$($file.LastWriteTimeUtc.Ticks)"
    }
    $key = $releaseHash + ($metadata -join "`n")
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($key))).Substring(0, 24)
}

function Get-SharedAsset([IO.FileInfo]$Source) {
    # Hosts can change independently of the executable and each asset pack.
    $assetKey = Get-RuntimeKey $Source
    $cache = Join-Path $RuntimeCache $assetKey
    $path = Join-Path $cache $Source.Name
    if ([IO.File]::Exists($path)) { return $path }

    # Only cold publication is serialized. Never link the installation or rewrite a published file.
    $guard = [Threading.Mutex]::new($false, "Local\SeedlineRuntime-$assetKey")
    try {
        try { $null = $guard.WaitOne() } catch [Threading.AbandonedMutexException] {}
        if (![IO.File]::Exists($path)) {
            New-Item -ItemType Directory -Path $cache -Force | Out-Null
            Publish-GameAsset $Source $path
        }
    } finally {
        $guard.ReleaseMutex()
        $guard.Dispose()
    }
    $path
}

$managedName = 'data_sts2_windows_x86_64'
$release = Get-Item -LiteralPath (Join-Path $GameDir 'release_info.json')
$files = @($release, (Get-Item -LiteralPath (Join-Path $GameDir 'SlayTheSpire2.exe')))
$files += Get-ChildItem -LiteralPath $GameDir -File | Where-Object Extension -In '.dll', '.pck'
$assemblies = Get-ChildItem -LiteralPath (Join-Path $GameDir $managedName) -File
if ($RuntimeCache) {
    # A live comparison window also uses the previous host's native DLLs and managed junction.
    # Version the whole host using the normal refresh metadata, without reading the asset pack.
    $releaseHash = (Get-FileHash -LiteralPath $release.FullName).Hash
    $HostDir = Join-Path $HostDir (Get-RuntimeKey ($files + $assemblies))
}
$managed = Join-Path $HostDir $managedName
New-Item -ItemType Directory -Path $HostDir, $managed -Force | Out-Null
foreach ($file in $files) {
    $destination = Join-Path $HostDir $file.Name
    if ($RuntimeCache -and ($file.Name -eq 'SlayTheSpire2.exe' -or $file.Extension -eq '.pck')) {
        if ([IO.File]::Exists($destination)) { continue }
        $asset = Get-SharedAsset $file
        try {
            New-Item -ItemType HardLink -Path $destination -Target $asset | Out-Null
        } catch {
            # Custom hosts can be on a different volume or a filesystem without hard links.
            Publish-GameAsset (Get-Item -LiteralPath $asset) $destination
        }
    } else {
        Copy-ChangedFile $file $destination
    }
}
foreach ($file in $assemblies) {
    Copy-ChangedFile $file (Join-Path $managed $file.Name)
}
if ($RuntimeCache) { $HostDir }
