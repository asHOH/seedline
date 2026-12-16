$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

function Read-MinimumGameVersion([string]$path) {
    $manifest = Get-Content -Raw -LiteralPath (Join-Path $repo $path) | ConvertFrom-Json
    $version = $manifest.min_game_version
    if ($version -isnot [string] -or [string]::IsNullOrWhiteSpace($version)) {
        throw "Missing or invalid min_game_version in $path."
    }
    return $version
}

function Read-VersionDeclaration([string]$path, [string]$pattern) {
    $text = Get-Content -Raw -LiteralPath (Join-Path $repo $path)
    $declarations = [regex]::Matches($text, $pattern)
    if ($declarations.Count -eq 1) { return $declarations[0].Groups[1].Value }
    return "<expected one declaration, found $($declarations.Count)>"
}

$source = 'src/Seedline/Seedline.json'
$expected = Read-MinimumGameVersion $source

# ValidatedBuild and historical test results identify tested builds, not the minimum.
$versions = [ordered]@{}
$runtime = 'src/Seedline/GameCompatibility.cs'
$versions[$runtime] = Read-VersionDeclaration $runtime '(?m)^\s*internal\s+const\s+string\s+MinimumVersion\s*=\s*"([^"]+)"\s*;'
$versions['README.md'] = Read-VersionDeclaration 'README.md' '(?m)^- +[*]*Requirements:[*]* +StS2 +[*]*v([^\s*+]+)\+'
foreach ($path in 'tests/Seedline.Checks/Seedline.Checks.json', 'tests/Seedline.ComparisonUi/Seedline.Checks.json',
    'research/performance/Seedline.Performance.json') {
    $versions[$path] = Read-MinimumGameVersion $path
}

$differences = foreach ($path in $versions.Keys) {
    if ($versions[$path] -cne $expected) { "  $path has '$($versions[$path])'" }
}
if ($differences) {
    throw "Expected minimum game version '$expected' from $source.`n$($differences -join "`n")"
}
Write-Output "Minimum game version $expected matches across manifests, runtime and README."
