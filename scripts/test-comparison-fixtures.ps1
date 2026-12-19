$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-fixtures.ps1"
$repo = Split-Path -Parent $PSScriptRoot
foreach ($scenario in 'standard','observations','fight-ordinals','replay-entry','replay-profiles','run-end-floor-one',
    'live-partner-resume','live-route-colors','live-partner-modes','live-map','live-grant','live-landmarks',
    'live-shop','live-map-act2','cross-profile','reset-prompts','compass-ordinals',
    'hp-trend','reward-inspection','reward-ordinals','permanent-ordinals','transform-ordinals',
    'dish-ordinals','potion-grants','potion-cards','entry-inventory','counter-pair','act-map') {
    $fixture = Get-ComparisonFixture $scenario
    $files = @(Get-ChildItem -LiteralPath (Join-Path $repo $fixture.Directory) -File -Filter '*.run')
    Assert-ComparisonFixtureBuild $scenario $fixture.Build $files
}

# The same seed was recorded on both builds. Neither pair can stand in for the other.
$old = Get-ComparisonFixture standard
$current = Get-ComparisonFixture fight-ordinals
$manual = @(Get-ManualComparisonHistories)
Assert-ComparisonFixtureBuild inspection $current.Build $manual
$pair = @($manual | Where-Object { (Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json).ascension -eq 10 })
if ($manual.Count -ne 4 -or $pair.Count -ne 2) { throw 'Expected a manual A10 pair and the Candy/Gem pair.' }
$boots = @(Get-ChildItem -LiteralPath (Join-Path $repo (Get-ComparisonFixture live-map).Directory) -Filter '*.run' -File)
if ($boots.Count -ne 2) { throw 'Expected the two live Boots routes.' }
foreach ($file in $pair + $boots) {
    $evidence = Get-Content -Raw -LiteralPath "$($file.FullName).json" | ConvertFrom-Json
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne $evidence.sha256) { throw "History differs from evidence for $($file.Name)." }
}
$a, $b = $pair | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json }
if ($a.seed -cne $b.seed -or !$a.win -or !$b.win -or
    $a.seedline_comparison.environments[0].seedline_version -cne $b.seedline_comparison.environments[0].seedline_version -or
    $a.seedline_comparison.map_coords[0][1][0] -eq $b.seedline_comparison.map_coords[0][1][0]) {
    throw 'Expected two same-seed wins on one Seedline version taking different first branches.'
}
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
