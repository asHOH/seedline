# Select a scenario's default recordings and the game build they must establish.
function Get-ComparisonFixture([string]$Scenario) {
    $legacy = 'v0.114.0/a7b9a9c0'
    $current = 'v0.115.0/5b7e59a8'
    $build, $set = switch ($Scenario) {
        # Game-over histories must be eligible partners for runs recorded on the running build.
        { $_ -like 'run-end-*' } { $current, 'inspection'; break }
        { $_ -in 'replay-entry','blocked-replay','active-replay','replay-profiles','reset-prompts','fight-ordinals','event-ordinals',
            'unknown-ordinals','potion-effects','potion-checks','cross-profile','live-partner-resume',
            'live-route-colors','live-partner-modes' } { $current, 'inspection'; break }
        { $_ -in 'live-map','live-landmarks','live-shop','live-grant','live-map-act2' } { $current, 'live-boots'; break }
        { $_ -in 'candy-gem','reward-ordinals','ancient-cards' } { $current, 'candy-gem'; break }
        { $_ -in 'potion-grants','potion-cards' } { $current, $_; break }
        { $_ -in 'permanent-ordinals','potion-discard' } { $current, 'ordinals'; break }
        'transform-ordinals' { $current, 'leaf-draw'; break }
        'dish-ordinals' { $current, 'conveyor'; break }
        { $_ -in 'hp-trend','double-boss','defeat-floor','room-spacing' } { $legacy, 'a9-a10'; break }
        { $_ -in 'boots-compass','back-layout','compass-ordinals','act-map-extra-boss' } { $legacy, 'boots-compass'; break }
        { $_ -in 'natural-drift','localized','reward-inspection','act-map-overlap','act-map-underdocks' } { $legacy, 'natural-drift'; break }
        { $_ -in 'timing-entry','entry-inventory' } { $legacy, 'entry-inventory'; break }
        { $_ -in 'millisecond-replay','act-map','act-map-fur-coat','act-map-shared-coat' } { $legacy, 'millisecond-replay'; break }
        { $_ -in 'counter-pair','solo-switch' } { $legacy, 'counter-pair'; break }
        default { $legacy, '' }
    }
    $directory = if ($set -eq 'inspection') { 'tests/inspection-histories' }
        elseif ($set) { "tests/comparison-fixtures/$set/histories" }
        else { 'tests/comparison-fixtures/histories' }
    @{ Directory = $directory; Build = $build }
}

function Initialize-ComparisonProfiles([string]$Account) {
    $two = Join-Path $Account 'modded/profile2/saves/history'
    $three = Join-Path $Account 'modded/profile3/saves/history'
    New-Item -ItemType Directory -Path $two, $three -Force | Out-Null
    $tests = Join-Path $PSScriptRoot '../tests'
    Copy-Item -LiteralPath "$tests/inspection-histories/branch/1797513936.run" -Destination "$Account/modded/profile1/saves/history"
    Copy-Item -LiteralPath "$tests/inspection-histories/branch/1797514382.run" -Destination $three
    Copy-Item -Path "$tests/comparison-fixtures/candy-gem/histories/*.run" -Destination $three
    # Same name and start as the active profile's newest run, but a different route.
    $collision = Get-Content -Raw -LiteralPath "$tests/inspection-histories/1797361345.run" | ConvertFrom-Json -AsHashtable
    $collision.start_time = 1797513936
    $collision | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath "$two/1797513936.run"
}

# Keep the two original A10 recordings together for automated replay and ordinal checks.
function Get-ManualComparisonHistories {
    $tests = Join-Path $PSScriptRoot '../tests'
    Get-ChildItem -LiteralPath "$tests/inspection-histories/branch", "$tests/comparison-fixtures/candy-gem/histories" -Filter '*.run' -File
}

function Assert-ComparisonFixtureBuild([string]$Scenario, [string]$Build, [IO.FileInfo[]]$Files) {
    if (!$Files) { throw "No histories for $Scenario." }
    foreach ($file in $Files) {
        $history = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable
        $environments = $history.seedline_comparison.environments
        if (!$environments -or $environments.Where({ $_.game_build -cne $Build }).Count) {
            throw "$Scenario expects $Build in every recorded environment of $($file.Name). Check -FixtureDir."
        }
    }
}
