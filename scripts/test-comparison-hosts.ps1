$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-hosts.ps1"

$checks = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/comparison-ui-checks'
$queued, $live, $closed = 1..3 | ForEach-Object { Join-Path $checks ([guid]::NewGuid().ToString('N')) }
try {
    foreach ($dir in $queued, $live, $closed) {
        New-Item -ItemType Directory -Path (Join-Path $dir 'host') -Force | Out-Null
    }
    Set-Content -LiteralPath (Join-Path $live 'game.pid') -Value $PID
    Set-Content -LiteralPath (Join-Path $closed 'game.pid') -Value ([int]::MaxValue)
    Clear-ComparisonHosts @($live)
    if (!(Test-Path -LiteralPath "$queued/host") -or !(Test-Path -LiteralPath "$live/host") -or
        (Test-Path -LiteralPath "$closed/host")) { throw 'Expected only the closed manual host to be removed.' }
    Write-Output 'Cleanup kept a queued sibling and a live window and retired a closed window.'
} finally {
    foreach ($dir in $queued, $live, $closed) {
        if (Test-Path -LiteralPath "$dir/game.pid") { Remove-Item -LiteralPath "$dir/game.pid" }
        if (Test-Path -LiteralPath "$dir/host") { [IO.Directory]::Delete("$dir/host") }
        if (Test-Path -LiteralPath $dir) { [IO.Directory]::Delete($dir) }
    }
}
