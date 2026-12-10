$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -Raw -LiteralPath "$repo/src/Seedline/Seedline.json" | ConvertFrom-Json).version
$source = "$repo/docs/releases/$version.md"
$lines = @(Get-Content -LiteralPath $source | Where-Object { $_.Trim() })
if ($lines.Count -lt 2 -or $lines[0] -cne "# Seedline $version") {
    throw "Expected a '# Seedline $version' heading and release notes in $source."
}
$notes = foreach ($line in ($lines | Select-Object -Skip 1)) {
    if ($line -match '^## (\S.*)$') {
        ''
        "[b]$($Matches[1])[/b]"
        continue
    }
    if ($line -notmatch '^- (\S.*)$') { throw "Expected one plain-text bullet per change in $source." }
    $Matches[1]
}
Set-Content -LiteralPath "$repo/workshop/release-notes/$version.en.txt" -Encoding utf8NoBOM -Value (@("[b]v$version[/b]", '') + $notes)
