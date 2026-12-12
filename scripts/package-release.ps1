param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$Dotnet = 'dotnet',
    [string]$RitsuLibDir
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -Raw -LiteralPath (Join-Path $repo 'src/Seedline/Seedline.json') | ConvertFrom-Json
$project = [xml](Get-Content -Raw -LiteralPath (Join-Path $repo 'src/Seedline/Seedline.csproj'))
$version = $manifest.version
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$' -or $project.Project.PropertyGroup.Version -ne $version) {
    throw 'Seedline.json and Seedline.csproj must declare the same release version.'
}

# Preparation runs before the version bump is committed. Record the working inputs as well as HEAD.
$revision = if (Test-Path -LiteralPath "$repo/.git") {
    git -C $repo rev-parse HEAD
    if ($LASTEXITCODE) { throw 'Could not identify the release revision.' }
}
$inputs = [ordered]@{}
foreach ($file in Get-ChildItem -LiteralPath "$repo/src/Seedline" -Recurse -File) {
    $relative = [IO.Path]::GetRelativePath($repo, $file.FullName).Replace('\', '/')
    if ($relative -notmatch '/(bin|obj)/') { $inputs[$relative] = (Get-FileHash -LiteralPath $file.FullName).Hash }
}
foreach ($name in 'Directory.Build.props', 'global.json', 'LICENSE') {
    if (Test-Path -LiteralPath "$repo/$name") { $inputs[$name] = (Get-FileHash -LiteralPath "$repo/$name").Hash }
}
# verify.ps1 resolves relative game paths after switching to the repository root.
$game = [IO.Path]::GetFullPath($GameDir, $repo)
foreach ($name in 'sts2.dll', '0Harmony.dll', 'GodotSharp.dll', 'System.IO.Hashing.dll') {
    $path = Join-Path $game "data_sts2_windows_x86_64/$name"
    if (Test-Path -LiteralPath $path) { $inputs["game/$name"] = (Get-FileHash -LiteralPath $path).Hash }
}

& (Join-Path $PSScriptRoot 'verify.ps1') @PSBoundParameters | Tee-Object -Variable verification

$package = Join-Path $repo 'artifacts/Seedline'
$archivePath = Join-Path $repo "artifacts/Seedline-$version.zip"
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
"$hash  $([IO.Path]::GetFileName($archivePath))" | Set-Content -LiteralPath "$archivePath.sha256" -Encoding utf8NoBOM
# Local evidence only. The public ZIP and checksum stay unchanged.
[ordered]@{
    version = $version
    revision = $revision
    inputSha256 = $inputs
    archiveSha256 = $hash
    verification = @($verification | ForEach-Object { "$_" })
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$archivePath.build.json" -Encoding utf8NoBOM
Write-Output "Release assets: $archivePath and $archivePath.sha256"
