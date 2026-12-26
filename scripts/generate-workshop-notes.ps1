$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$current = (Get-Content -Raw -LiteralPath "$repo/src/Seedline/Seedline.json" | ConvertFrom-Json).version
$base = "$repo/workshop/release-notes/$current"

# The Chinese note can include releases skipped on the Workshop.
$versions = @($current)
if (Test-Path -LiteralPath "$base.zh-CN.txt") {
    foreach ($line in Get-Content -LiteralPath "$base.zh-CN.txt") {
        if ($line -cmatch '^\[b\]v(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)\[/b\]$' -and $Matches[1] -ne $current) {
            $versions += $Matches[1]
        }
    }
}

$notes = foreach ($version in $versions) {
    $source = "$repo/docs/releases/$version.md"
    $lines = @(Get-Content -LiteralPath $source | Where-Object { $_.Trim() })
    if ($lines.Count -lt 2 -or $lines[0] -cne "# Seedline $version") {
        throw "Expected a '# Seedline $version' heading and release notes in $source."
    }
    if ($version -ne $current) { '' }
    "[b]v$version[/b]"
    ''
    foreach ($line in ($lines | Select-Object -Skip 1)) {
        if ($line -match '^## (\S.*)$') {
            ''
            "[b]$($Matches[1])[/b]"
            continue
        }
        if ($line -notmatch '^- (\S.*)$') { throw "Expected one plain-text bullet per change in $source." }
        $Matches[1]
    }
}
Set-Content -LiteralPath "$base.en.txt" -Encoding utf8NoBOM -Value $notes
