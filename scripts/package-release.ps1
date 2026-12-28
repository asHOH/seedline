param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$Dotnet = 'dotnet',
    [string]$RitsuLibDir,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -Raw -LiteralPath (Join-Path $repo 'src/Seedline/Seedline.json') | ConvertFrom-Json
$project = [xml](Get-Content -Raw -LiteralPath (Join-Path $repo 'src/Seedline/Seedline.csproj'))
$version = $manifest.version
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$' -or $project.Project.PropertyGroup.Version -ne $version) {
    throw 'Seedline.json and Seedline.csproj must declare the same release version.'
}

$archiveName = "Seedline-$version.zip"
$archivePath = Join-Path $repo "artifacts/$archiveName"
$inputs = [ordered]@{}
foreach ($file in Get-ChildItem -LiteralPath "$repo/src/Seedline" -Recurse -File) {
    $relative = [IO.Path]::GetRelativePath($repo, $file.FullName).Replace('\', '/')
    if ($relative -notmatch '/(bin|obj)/') { $inputs[$relative] = (Get-FileHash -LiteralPath $file.FullName).Hash }
}
$rootInputs = 'Directory.Build.props', 'global.json', 'LICENSE'
foreach ($name in $rootInputs) {
    if (Test-Path -LiteralPath "$repo/$name") { $inputs[$name] = (Get-FileHash -LiteralPath "$repo/$name").Hash }
}
# verify.ps1 resolves relative game paths after switching to the repository root.
$game = [IO.Path]::GetFullPath($GameDir, $repo)
foreach ($name in 'sts2.dll', '0Harmony.dll', 'GodotSharp.dll', 'System.IO.Hashing.dll') {
    $path = Join-Path $game "data_sts2_windows_x86_64/$name"
    if (Test-Path -LiteralPath $path) { $inputs["game/$name"] = (Get-FileHash -LiteralPath $path).Hash }
}

# Preparation precedes the release commit. Compare the inputs, not the recorded HEAD.
if ($CheckOnly) {
    $record = Get-Content -Raw -LiteralPath "$archivePath.build.json" | ConvertFrom-Json -AsHashtable
    if ($record.version -cne $version -or $record.inputSha256 -isnot [Collections.IDictionary]) {
        throw "Invalid build record for $archiveName. Repackage before tagging."
    }
    $changes = Compare-Object @($record.inputSha256.GetEnumerator()) @($inputs.GetEnumerator()) -Property Key,Value -CaseSensitive
    if ($changes) { throw "Release input changed: $($changes[0].Key). Repackage before tagging." }
    $hash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -cne $record.archiveSha256 -or (Get-Content -Raw -LiteralPath "$archivePath.sha256").Trim() -cne "$hash  $archiveName") {
        throw "Release archive or checksum differs from the build record. Repackage before tagging."
    }
    if (Test-Path -LiteralPath "$repo/.git") {
        $pending = git -C $repo status --porcelain --untracked-files=all -- src/Seedline $rootInputs
        if ($LASTEXITCODE) { throw 'Could not check release inputs against HEAD.' }
        if ($pending) { throw "Commit the release inputs before tagging: $pending" }
    }
    Write-Output "Release inputs and assets match the build record for $archiveName."
    return
}

$revision = if (Test-Path -LiteralPath "$repo/.git") {
    git -C $repo rev-parse HEAD
    if ($LASTEXITCODE) { throw 'Could not identify the release revision.' }
}
$null = $PSBoundParameters.Remove('CheckOnly')
& (Join-Path $PSScriptRoot 'verify.ps1') @PSBoundParameters | Tee-Object -Variable verification

$package = Join-Path $repo 'artifacts/Seedline'
# Explicit entries prevent game assemblies, test mods or stale files entering a release.
$entries = [ordered]@{
    'Seedline/Seedline.dll' = Join-Path $package 'Seedline.dll'
    'Seedline/Seedline.json' = Join-Path $package 'Seedline.json'
    'Seedline/LICENSE' = Join-Path $repo 'LICENSE'
}
$stream = [IO.File]::Open($archivePath, [IO.FileMode]::Create)
$archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $entries.GetEnumerator()) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, $entry.Value, $entry.Key, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $archive.Dispose()
    $stream.Dispose()
}
$hash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $archiveName" | Set-Content -LiteralPath "$archivePath.sha256" -Encoding utf8NoBOM
# Local evidence only. The public ZIP and checksum stay unchanged.
[ordered]@{
    version = $version
    revision = $revision
    inputSha256 = $inputs
    archiveSha256 = $hash
    verification = @($verification | ForEach-Object { "$_" })
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$archivePath.build.json" -Encoding utf8NoBOM
Write-Output "Release assets: $archivePath and $archivePath.sha256"
