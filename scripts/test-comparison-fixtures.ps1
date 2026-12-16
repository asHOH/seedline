$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-fixtures.ps1"
$repo = Split-Path -Parent $PSScriptRoot
foreach ($scenario in 'standard','observations','fight-ordinals','replay-entry','compass-ordinals',
    'hp-trend','reward-inspection','reward-ordinals','permanent-ordinals','transform-ordinals',
    'dish-ordinals','potion-grants','potion-cards','entry-inventory','counter-pair','act-map') {
    $fixture = Get-ComparisonFixture $scenario
    $files = @(Get-ChildItem -LiteralPath (Join-Path $repo $fixture.Directory) -File -Filter '*.run')
    Assert-ComparisonFixtureBuild $scenario $fixture.Build $files
}

# The same seed was recorded on both builds. Neither pair can stand in for the other.
$old = Get-ComparisonFixture standard
$current = Get-ComparisonFixture fight-ordinals
Assert-ComparisonFixtureBuild observations $old.Build (Get-Item "$repo/tests/comparison-fixtures/observations/1796546499.run")
if ($old.Build -ne (Get-ComparisonFixture observations).Build -or
    $current.Build -ne (Get-ComparisonFixture replay-entry).Build) { throw 'Unexpected replay expectations.' }
$legacyFiles = Get-ChildItem -LiteralPath (Join-Path $repo $old.Directory) -File -Filter '*.run'
try {
    Assert-ComparisonFixtureBuild fight-ordinals $current.Build $legacyFiles
    throw 'Legacy histories passed a current-build check.'
} catch {
    if ($_.Exception.Message -notlike 'fight-ordinals expects *') { throw }
}
