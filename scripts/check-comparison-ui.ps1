param([Parameter(Mandatory)][string]$GameDir, [string]$FixtureDir, [string]$Scenario = 'standard', [switch]$KeepOpen, [switch]$InspectionOnly, [string]$HostDir = '.cache/comparison-ui-host', [ValidateSet('eng','zhs','zht')][string]$Language = 'eng', [switch]$WithStandard)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-fixtures.ps1"
if ($KeepOpen -and $InspectionOnly) { throw 'Use -KeepOpen to run checks first, or -InspectionOnly to skip them, not both.' }
if ($WithStandard -and $InspectionOnly) { throw '-WithStandard runs checks and cannot be combined with -InspectionOnly.' }
if (!$InspectionOnly -and $Scenario -eq 'standard' -and $Language -ne 'eng') {
    throw "The standard rendered checks expect English. Use -Scenario localized -Language $Language -FixtureDir tests/comparison-fixtures/natural-drift/histories for Chinese checks."
}
Add-Type -Path (Join-Path $PSScriptRoot 'ComparisonDesktop.cs')
$repo = Split-Path -Parent $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$release = Get-Content -Raw -LiteralPath (Join-Path $game 'release_info.json') | ConvertFrom-Json
$gameBuild = "$($release.version)/$($release.commit)"
$fixture = Get-ComparisonFixture $Scenario $FixtureDir $gameBuild
if (!$InspectionOnly -or $fixture.Policy -eq 'Host') { Assert-ComparisonFixtureBuild $fixture -Automated:(!$InspectionOnly) }
$defaultWindow = ($KeepOpen -or $InspectionOnly) -and $Scenario -eq 'standard' -and !$FixtureDir
if ($defaultWindow) {
    $defaultLibrary = Get-ComparisonFixture inspection -GameBuild $gameBuild
    Assert-ComparisonFixtureBuild $defaultLibrary
}
if ($WithStandard -and $Scenario -ne 'standard') {
    & $PSCommandPath -GameDir $GameDir -HostDir $HostDir -Scenario standard
}
$runtime = Join-Path $repo $HostDir
$runDir = Join-Path $repo ('.cache/comparison-ui-checks/' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $runDir -Force | Out-Null
$settingsDir = Join-Path $runDir 'SlayTheSpire2/default/1'
$historyDir = Join-Path $settingsDir 'modded/profile1/saves/history'
New-Item -ItemType Directory -Path $historyDir -Force | Out-Null
$fixture.Files | Copy-Item -Destination $historyDir
if ($Scenario -eq 'discovery-sparse') {
    # Two recorded pairs, then one history per other seed from the optional library.
    $FixtureDir = [IO.Path]::GetFullPath(($FixtureDir ? $FixtureDir : 'tests/comparison-fixtures/histories'), $repo)
    $seeds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($file in $fixture.Files) {
        $null = $seeds.Add((Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json).seed)
    }
    $n = $fixture.Files.Count
    foreach ($file in Get-ChildItem -LiteralPath $FixtureDir -Recurse -Filter '*.run' -File | Sort-Object Name -Descending) {
        # Keep the newest recorded pair as the natural entry into comparison.
        if ($file.Name -cge '1796580546.run' -or (Test-Path -LiteralPath (Join-Path $historyDir $file.Name))) { continue }
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        if (!$history.seed -or !$seeds.Add($history.seed)) { continue }
        Copy-Item -LiteralPath $file.FullName -Destination $historyDir
        if (++$n -eq 1000) { break }
    }
    $originalCount = $n
    $templates = @(Get-ChildItem -LiteralPath (Join-Path $repo 'tests/comparison-fixtures') -Recurse -Filter '*.run' -File |
        ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json -AsHashtable })
    $stamp = 1796570000
    while ($n -lt 1000) {
        $stamp++
        $path = Join-Path $historyDir "$stamp.run"
        $seed = "SPARSE$stamp"
        if ((Test-Path -LiteralPath $path) -or !$seeds.Add($seed)) { continue }
        $copy = $templates[$n % $templates.Count]
        $copy.start_time = $stamp
        $copy.seed = $seed
        if ($copy.seedline_comparison) { $copy.seedline_comparison.run_id = [Guid]::NewGuid().ToString() }
        $copy | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $path
        $n++
    }
    Write-Output "Sparse library: $originalCount recorded histories, $(1000 - $originalCount) distinct-seed fixture copies."
} elseif ($Scenario -in 'live-partner-modes', 'history-picker-modes') {
    if ($Scenario -eq 'live-partner-modes') {
        # Model a Standard A9 defeat alongside a Dread A10 victory on the disposable pair.
        $standard = Join-Path $historyDir '1797362837.run'
        $loss = Get-Content -Raw -LiteralPath $standard | ConvertFrom-Json -AsHashtable
        $loss.win = $false
        $loss.ascension = 9
        $loss | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $standard
        $path = Join-Path $historyDir '1797361345.run'
    } else {
        $path = Join-Path $historyDir '1796508184.run'
    }
    $dread = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $dread.game_mode = 'dread'
    $dread | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
    if ($Scenario -eq 'history-picker-modes') {
        $dread.seed = 'UNRELATED'
        $dread.game_mode = 'standard'
        $dread.start_time = 1796500000
        $dread | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath (Join-Path $historyDir '1796500000.run')
        # A second pair to switch to while the first pair is still selected.
        $dread.seed = 'ANOTHERPAIR'
        foreach ($time in 1796500001, 1796500002) {
            $dread.start_time = $time
            $dread | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath (Join-Path $historyDir "$time.run")
        }
    }
} elseif ($Scenario -eq 'wide-hp') {
    # This split elite fits a collapsed room on the right, but not the expanded HP history.
    $path = Join-Path $historyDir '1796580527.run'
    $history = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $fight = $history.seedline_comparison.combat_hp_loss.Where({ ($_.at -join ',') -eq '1,13,0' })[0]
    $fight.hp_changes[1] = @(-1, 1) * 10 + $fight.hp_changes[1]
    $stats = $history.map_point_history[1][13].player_stats[0]
    $stats.hp_healed += 10
    $stats.damage_taken += 10
    $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
} elseif ($Scenario -eq 'live-grant') {
    # Keep the floor's actual potion and belt changes, but supply the potion through Alchemize.
    foreach ($file in Get-ChildItem -LiteralPath $historyDir -Filter '*.run') {
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        $floor = $history.seedline_comparison.offers.Where({ ($_.at -join ',') -eq '0,1,0' })
        $potion = $floor.Where({ $_.items[0].type -eq 'potion' })[0]
        $drop = $history.seedline_comparison.potion_drops[0]
        if (($drop[0] -join ',') -ne '0,1,0' -or !$drop[2] -or $potion.items[0].value.id -ne 'POTION.LIQUID_BRONZE') {
            throw 'Expected a Liquid Bronze drop on floor 2.'
        }
        $drop[2] = $false
        foreach ($offer in $floor) { $offer.actions[0].order++ }
        $potion.actions[0].order = 2
        $potion.kind = 'grant'
        $potion.source = 'CARD.ALCHEMIZE'
        $potion.address = $potion.items[0].entry = '["potion identity","effects","Uncommon",0]'
        $potion.items[0].in_combat = $true
        $belts = $history.seedline_comparison.potion_belts
        $belts[3] = @(2, 'victory', $belts[4][2])
        $belts[4] = @(3, 'entry')
        $history | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $file.FullName
    }
} elseif ($Scenario -eq 'build-warning') {
    $path = Join-Path $historyDir '1796503236.run'
    $older = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $older.seedline_comparison.complete = $false
    $older | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
}
$inspectionFixtures = @(Get-ChildItem -LiteralPath $historyDir -Filter '*.run' -File)
if ($Scenario -eq 'cross-profile') {
    Initialize-ComparisonProfiles $settingsDir
    Assert-ComparisonFixtureBuild $fixture (Get-ChildItem -LiteralPath $settingsDir -Recurse -File -Filter '*.run')
}
if ($Scenario -eq 'reward-ordinals') {
    # Model a blocked gold gain on the disposable right-hand copy only.
    $path = Join-Path $historyDir '1797358582.run'
    $history = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $stats = $history.map_point_history[0][6].player_stats[0]
    $stats.current_gold -= $stats.gold_gained
    $stats.gold_gained = 0
    $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
}
if ($Scenario -eq 'decisions-shop') {
    # Change only the disposable routes copies. Keep the actual Clumsy and Injury removals.
    $path = Join-Path $historyDir '1797618458.run'
    $history = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $first = $history.seedline_comparison.offers.Where({ $_.kind -eq 'shop' })[0]
    $first.actions = $first.actions[0..1]
    $first.items[7].value.id = 'RELIC.VAJRA'
    $first.items[7].initial_price = 153
    $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path

    $path = Join-Path $historyDir '1797618460.run'
    $history = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $record = $history.seedline_comparison
    $stock = $record.offers.Where({ $_.kind -eq 'shop' })[-1]
    $service = $record.offers.Where({ $_.kind -eq 'shop_removal' })[-1]
    $inventory = $record.inventories
    $entry = $inventory.rows.Where({ $_[0] -eq 37 -and $_[1] -eq 'entry' })[0]
    $next = $inventory.rows.Where({ $_[0] -eq 38 -and $_[1] -eq 'entry' })[0]
    $entry[3] += $inventory.states.Count
    $inventory.states += @(@{ id = 'RELIC.THE_COURIER'; floor_added_to_deck = 36 })
    $next[3][1]++ # Remove the added relic from the next inventory delta.
    foreach ($item in $stock.items) { $item.initial_price = [int][Math]::Floor($item.initial_price * .8) }
    $stock.actions = @(@{ order = 64; items = @(3); result = 'bought'; paid = 20 },
                       @{ order = 77; items = @(0); result = 'bought'; paid = 19 })
    $service.items[0].initial_price = $service.actions[0].paid = 40
    $shopIndex = [array]::IndexOf($record.offers, $stock)
    # Three successive reveals in slot 3, then a separate replacement in slot 0.
    $cards = 'ARMAMENTS','TRUE_GRIT','FLAME_BARRIER','HEADBUTT'
    $prices = 20,19,30,20
    foreach ($i in 0..3) {
        $slot = if ($i -eq 3) { 0 } else { 3 }
        $parent = if ($i -in 0,3) { @{ offer = $shopIndex; item = $slot } } else { @{ offer = $record.offers.Count - 1; item = 0 } }
        $address = @('Courier card identity', $(if ($i -eq 3) { 'Attack' } else { 'Skill' }),
            $(if ($i -eq 2) { 'Uncommon' } else { 'Common' }), $(if ($i -eq 1) { 1 } else { 0 })) | ConvertTo-Json -Compress
        $replacement = @{
            at = $stock.at; kind = 'shop'; source = 'MerchantEntry.RestockAfterPurchase'; state = 'closed'
            parent = $parent; address = $address; actions = @()
            items = @(@{ slot = $slot; type = 'card'; value = @{ id = "CARD.$($cards[$i])" }; entry = $address; initial_price = $prices[$i] })
        }
        if ($i -lt 2) { $replacement.actions += @{ order = 65 + $i; items = @(0); result = 'bought'; paid = $prices[$i] } }
        $record.offers += $replacement
    }
    $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
}
if ($Scenario -eq 'decisions-wing') {
    # Model the extra action on one run's card menus after Pael. Both runs originally skipped this offer.
    $path = Join-Path $historyDir '1797618460.run'
    $history = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    foreach ($offer in $history.seedline_comparison.offers) {
        if ($offer.kind -ne 'reward' -or $offer.at[0] -lt 1 -or $offer.items[0].type -ne 'card' -or
            $offer.alternatives -notcontains 'Skip') { continue }
        $offer.alternatives += 'SACRIFICE'
        if (($offer.at -join ',') -eq '1,5,0') { $offer.actions[0].alternative = 'SACRIFICE' }
    }
    $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
}
if ($Scenario -eq 'reward-inspection') {
    # Both runs heal on floor 16. Move a skipped reward there to isolate it from floor 8's Smith.
    $file = Join-Path $historyDir '1796629169.run'
    $history = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json -AsHashtable
    $offer = $history.seedline_comparison.offers.Where({ ($_.at -join ',') -eq '0,14,0' -and $_.address -like '*card triple*' })[0]
    $combat = $history.map_point_history[0][14].player_stats[0]
    $rest = $history.map_point_history[0][15].player_stats[0]
    if ($offer.actions[0].alternative -ne 'Skip' -or $rest.card_choices -or
        ($combat.card_choices.card.id -join ',') -ne ($offer.items.value.id -join ',')) {
        throw 'Expected a single skipped floor 15 card reward and no floor 16 card choices.'
    }
    $rest.card_choices = $combat.card_choices
    $combat.Remove('card_choices')
    $offer.at[1] = 15
    $offer.source = 'RELIC.DREAM_CATCHER'
    $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $file
}
if ($Scenario -eq 'inventory-overflow') {
    foreach ($file in $inspectionFixtures) {
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        $history.players[0].relics += @(@{ id = 'RELIC.CIRCLET' }) * 500
        $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $file.FullName
    }
}
if ($Scenario -in 'act-map-fur-coat', 'act-map-shared-coat') {
    # Saved by vanilla Fur Coat on the BOOTSCOMPASS197 Glory layout, including six off-route fights.
    $file = Join-Path $historyDir '1796580527.run'
    $history = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json -AsHashtable
    $history.players[0].relics += @{
        id = 'RELIC.FUR_COAT'; floor_added_to_deck = 36
        props = @{
            ints = @(@{ name = 'FurCoatActIndex'; value = 2 })
            bools = @(@{ name = 'FurCoatCoordsSet'; value = $true })
            int_arrays = @(@{ name = 'FurCoatCoordCols'; value = @(3,1,0,4,1,5,4,2) },
                          @{ name = 'FurCoatCoordRows'; value = @(8,9,6,12,8,12,10,11) })
        }
    }
    foreach ($point in 8,11) { $history.map_point_history[2][$point].player_stats[0].is_affected_by_fur_coat = $true }
    $history | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $file
    if ($Scenario -eq 'act-map-shared-coat') {
        # The other run lost its coat. Its missing saved coordinates must not turn the first run's marks blue.
        $file = Join-Path $historyDir '1796580546.run'
        $history = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json -AsHashtable
        $history.map_point_history[2][-1].player_stats[0].relics_removed += @('RELIC.FUR_COAT')
        $history | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $file
    }
}
if ($Scenario -eq 'act-map-modifiers') {
    # Hunter changes the branches. Keep the known start of each route and exercise Hunter + Spoils in Act 2.
    foreach ($file in $inspectionFixtures) {
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        $history.modifiers = @(@{ id = 'MODIFIER.BIG_GAME_HUNTER' })
        $history.players[0].deck += @{ id = 'CARD.SPOILS_MAP' }
        foreach ($environment in $history.seedline_comparison.environments) { $environment.seedline_version = '0.1.15' }
        $coords = $history.seedline_comparison.map_coords
        $points = $history.map_point_history
        # A console event can append a second room at the same coordinates without traveling.
        $history.map_point_history = @(@($points[0][0], $points[0][0]), @(,$points[1][0]))
        $history.seedline_comparison.map_coords = @(@($coords[0][0], $coords[0][0]), @(,$coords[1][0]))
        $history | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $file.FullName
    }
}
if ($Scenario -eq 'act-map-underdocks') {
    # The two opening acts have identical seeded topology. Substitute only the act and boss artwork in the disposable pair.
    foreach ($file in $inspectionFixtures) {
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        $history.acts[0] = 'ACT.UNDERDOCKS'
        $history.map_point_history[0][-1].rooms[0].model_id = 'ENCOUNTER.WATERFALL_GIANT_BOSS'
        $history.map_point_history[0][-1].rooms[0].monster_ids = @('MONSTER.WATERFALL_GIANT')
        $history | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $file.FullName
    }
}
if ($Scenario -in 'discovery-backup', 'discovery-legacy', 'discovery-picker-fallback') {
    $primary = Join-Path $historyDir '1796503033.run'
    if ($Scenario -eq 'discovery-picker-fallback') {
        # Leave the first matching pair intact so only the right picker reaches these files.
        $older = Get-Content -Raw -LiteralPath $primary | ConvertFrom-Json -AsHashtable
        $older.start_time = 1796503032
        $primary = Join-Path $historyDir '1796503032.run'
        $older | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath $primary
    }
    if ($Scenario -ne 'discovery-backup') {
        $older = Get-Content -Raw -LiteralPath $primary | ConvertFrom-Json -AsHashtable
        $older.schema_version = 11
        $older.start_time = if ($Scenario -eq 'discovery-legacy') { 1796503034 } else { 1796503031 }
        $older.seed = 'OTHERHISTORY'
        $older | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath (Join-Path $historyDir "$($older.start_time).run")
    }
    if ($Scenario -ne 'discovery-legacy') {
        Copy-Item -LiteralPath $primary -Destination "$primary.backup"
        Set-Content -LiteralPath $primary -Value '{"schema_version":12,"seedline":true,"seed":"WRONG","broken":!'
    }
}
if ($Scenario -eq 'discovery-dense') {
    # The newest candidate shares the seed but is in the wrong Ascension group.
    $sample = Get-Content -Raw -LiteralPath (Join-Path $historyDir '1796503033.run') | ConvertFrom-Json -AsHashtable
    $seed = $sample.seed
    foreach ($stamp in 1796503034..1796503055) {
        $sample.seed = if ($stamp -eq 1796503034) { 'OTHERHISTORY' } else { $seed }
        $sample.start_time = $stamp
        if ($stamp -eq 1796503055) { $sample.ascension = 0 }
        $sample | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath (Join-Path $historyDir "$stamp.run")
    }
}
if ($Scenario -eq 'discovery-same-start') {
    $newer, $older = $inspectionFixtures | Sort-Object Name -Descending
    $imported = Get-Content -Raw -LiteralPath $older.FullName | ConvertFrom-Json -AsHashtable
    $imported.start_time = (Get-Content -Raw -LiteralPath $newer.FullName | ConvertFrom-Json).start_time
    $imported | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $older.FullName
}
if ($Scenario -eq 'run-years') {
    # Date only the disposable copies. The selected pair is recent; the third row reveals the year column.
    $now = [DateTimeOffset]::Now
    $pair = @($inspectionFixtures | Sort-Object Name -Descending | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json -AsHashtable })
    $inspectionFixtures | Remove-Item
    $inspectionFixtures = @(foreach ($i in 0..2) {
        $history = $pair[$i % 2]
        $start = if ($i -eq 2) { $now.AddYears(-2) } else { $now.AddMinutes(-$i) }
        $history.start_time = $start.ToUnixTimeSeconds()
        $path = Join-Path $historyDir "$($history.start_time).run"
        $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
        Get-Item -LiteralPath $path
    })
}
if ($Scenario -eq 'long-duration') {
    foreach ($file in $inspectionFixtures) {
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        $history.run_time = 90000
        if ($file.Name -eq '1796503236.run') { $history.seedline_comparison.elapsed_ms = 90000000 }
        $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $file.FullName
    }
}
if (!$InspectionOnly -and $Scenario -in 'discovery-early', 'discovery-late', 'discovery-none', 'discovery-interrupt') {
    # The scan probes replace a seed pair below; manual inspection uses the original pair.
    $inspectionFixtures = $fixture.Files
    $source = Join-Path $historyDir '1796503033.run'
    $sample = Get-Content -Raw -LiteralPath $source | ConvertFrom-Json -AsHashtable
    if ($Scenario -ne 'discovery-early') {
        # Leave an incompatible neighbor for the Back / change selected history check.
        $sample.start_time = 1796503235
        $sample.seed = 'OTHERHISTORY'
        $sample | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath (Join-Path $historyDir '1796503235.run')
        $sample.start_time = if ($Scenario -eq 'discovery-late') { 1696499000 } else { 1796499000 }
        if ($Scenario -ne 'discovery-none') { $sample.seed = (Get-Content -Raw -LiteralPath $source | ConvertFrom-Json).seed }
        $sample | ConvertTo-Json -Compress -Depth 100 | Set-Content -LiteralPath (Join-Path $historyDir "$($sample.start_time).run")
        Remove-Item -LiteralPath $source
    }
    if ($Scenario -eq 'discovery-late') {
        # Leave 39 inspectable non-partners among the vanilla files for the 20/40/final page check.
        $sample.seed = 'OTHERHISTORY'
        $sample.start_time = 1234567890
        $inspectable = $sample | ConvertTo-Json -Compress -Depth 100
    }
    $sample.Remove('seedline')
    $sample.Remove('seedline_comparison')
    $sample.start_time = 1234567890
    $template = $sample | ConvertTo-Json -Compress -Depth 100
    $stamps = if ($Scenario -eq 'discovery-early') { 1796400000..1796400997 } else { 1796500000..1796500996 }
    foreach ($stamp in $stamps) {
        $row = if ($Scenario -eq 'discovery-late' -and $stamp % 25 -eq 24) { $inspectable } else { $template }
        [IO.File]::WriteAllText((Join-Path $historyDir "$stamp.run"), $row.Replace('"start_time":1234567890', ('"start_time":' + $stamp)))
    }
}
if (!$InspectionOnly -and $Scenario -in 'large-profile', 'live-no-match', 'live-unseeded') {
    $sample = Get-Content -Raw -LiteralPath (Join-Path $historyDir '1796503236.run') | ConvertFrom-Json -AsHashtable
    $sample.Remove('seedline')
    $sample.Remove('seedline_comparison')
    # One newer vanilla history and 97 older ones surround the two eligible fixtures.
    $stamps = if ($Scenario -eq 'large-profile') { @(1796503237) + (1796502935..1796503031) } else { 1796503237..1796503334 }
    foreach ($stamp in $stamps) {
        $sample.start_time = $stamp
        $sample | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath (Join-Path $historyDir "$stamp.run")
    }
}
$templates = @{}
if (!$InspectionOnly -and $fixture.Policy -eq 'Layout') {
    # Full-layout probes use synthetic current-build routes. Never relabel the inspection library.
    $fixture.Build = $gameBuild
    foreach ($file in $inspectionFixtures) {
        if ($KeepOpen) { $templates[$file.FullName] = [IO.File]::ReadAllBytes($file.FullName) }
        $history = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
        $history.build_id = $release.version
        foreach ($environment in $history.seedline_comparison.environments) { $environment.game_build = $fixture.Build }
        $history | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $file.FullName
    }
}
$project = Join-Path $repo 'tests/Seedline.ComparisonUi'
& dotnet build (Join-Path $project 'Seedline.ComparisonUi.csproj') -c Release --nologo -m:1 "-p:STS2_GAME_DIR=$game"
if ($LASTEXITCODE -ne 0) { throw 'Comparison UI build failed' }
& (Join-Path $PSScriptRoot 'copy-game-files.ps1') -GameDir $game -HostDir $runtime
# An open inspection window locks its mod DLLs. Share the cached game files, not the mods.
$hostDir = Join-Path $runDir 'host'
New-Item -ItemType Directory -Path $hostDir -Force | Out-Null
foreach ($file in Get-ChildItem -LiteralPath $runtime -File | Where-Object { $_.Extension -in '.dll', '.pck' -or $_.Name -in 'SlayTheSpire2.exe', 'release_info.json' }) {
    New-Item -ItemType HardLink -Path (Join-Path $hostDir $file.Name) -Target $file.FullName | Out-Null
}
$managed = 'data_sts2_windows_x86_64'
New-Item -ItemType Junction -Path (Join-Path $hostDir $managed) -Target (Join-Path $runtime $managed) | Out-Null
foreach ($name in 'Seedline', 'Seedline.Checks') {
    $modDir = Join-Path $hostDir "mods/$name"
    New-Item -ItemType Directory -Path $modDir -Force | Out-Null
    $source = if ($name -eq 'Seedline') { Join-Path $repo 'src/Seedline' } else { $project }
    Copy-Item -LiteralPath (Join-Path $source "bin/Release/net9.0/$name.dll"), (Join-Path $source "$name.json") -Destination $modDir -Force
}
@{
    schema_version = 8; volume_master = 0; fullscreen = $false; window_size = @{ X = 2560; Y = 1440 }
    mod_settings = @{ mods_enabled = $true; mod_list = @('Seedline','Seedline.Checks' | ForEach-Object { @{id=$_;source=1;is_enabled=$true} }) }
    skip_intro_logo = $true; seen_ea_disclaimer = $true; language = $Language; limit_fps_in_background = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $settingsDir 'settings.save')
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = Join-Path $hostDir 'SlayTheSpire2.exe'
$start.WorkingDirectory = $hostDir
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.Environment['APPDATA'] = $runDir
$start.Environment['LOCALAPPDATA'] = $runDir
$start.Environment['COMPAT_ROOT'] = $runDir
$start.Environment['COMPARISON_SCENARIO'] = $Scenario
$start.Environment['COMPARISON_FIXTURE_BUILD'] = $fixture.Build
$start.Environment['COMPARISON_KEEP_OPEN'] = if ($KeepOpen) { '1' } else { '0' }
$start.Environment['COMPARISON_INSPECT'] = '0'
$log = Join-Path $runDir 'game.log'
$gameArgs = '--windowed --resolution 1280x720 --position 100,100 --audio-driver Dummy --force-steam=off'
$start.Arguments = "$gameArgs --log-file `"$log`""

function Invoke-RenderProbe {
    $desktop = [ComparisonDesktop]::new()
    $p = $null
    try {
        $p = $desktop.Start($start)
        Write-Output "Rendering $Scenario ($Language) on a private desktop in $runDir"
        $deadline = [DateTime]::UtcNow.AddMinutes(3)
        while (!$p.WaitForExit(1000)) {
            if ([DateTime]::UtcNow -gt $deadline) { throw "$Scenario ($Language) timed out. Inspect $log" }
        }
        $resultFile = Join-Path $runDir 'result.json'
        $logNote = if (Test-Path -LiteralPath $log -PathType Leaf) { "See $log" } else { 'No game.log was written.' }
        if (!(Test-Path -LiteralPath $resultFile)) {
            $exitCode = '{0} / 0x{0:X8}' -f $p.ExitCode
            $last = if (Test-Path -LiteralPath $log -PathType Leaf) { Get-Content -LiteralPath $log -Tail 1 }
            throw "$Scenario ($Language) exited without a result ($exitCode) on $($desktop.Name). Run directory: $runDir. $logNote $last"
        }
        $result = Get-Content -Raw -LiteralPath $resultFile | ConvertFrom-Json
        if ($p.ExitCode -ne 0 -or $result.status -ne 'passed') { throw "$Scenario ($Language) failed (exit $($p.ExitCode)). $($result.error) $logNote" }
        Write-Output "$($result.checks.Count) rendered UI checks passed. Screenshots and results in $runDir"
    } finally {
        if ($p -and !$p.HasExited) { $p.Kill(); $p.WaitForExit() }
        if ($p) { $p.Dispose() }
        $desktop.Dispose()
    }
}

if (!$InspectionOnly) { Invoke-RenderProbe }
if (!$InspectionOnly -and $Scenario -eq 'live-partner-resume') {
    Move-Item -LiteralPath (Join-Path $runDir 'result.json') -Destination (Join-Path $runDir 'before-restart.json')
    $log = Join-Path $runDir 'continue.log'
    $start.Arguments = "$gameArgs --log-file `"$log`""
    Invoke-RenderProbe
}

if ($KeepOpen -or $InspectionOnly) {
    foreach ($path in $templates.Keys) { [IO.File]::WriteAllBytes($path, $templates[$path]) }
    # Start a clean, playable profile. Negative tests and replay checks can leave synthetic histories or a run save.
    $manualRoot = Join-Path $runDir 'inspection'
    $manualSettings = Join-Path $manualRoot 'SlayTheSpire2/default/1'
    $library = Join-Path $manualSettings 'modded/profile1/saves/history'
    New-Item -ItemType Directory -Path $library -Force | Out-Null
    if ($defaultWindow) {
        # The standard automated probe uses older histories than the replayable default window.
        $inspectionFixtures = $defaultLibrary.Files
        $start.Environment['COMPARISON_SCENARIO'] = 'inspection'
    } elseif ($Scenario -eq 'discovery-sparse') {
        # Load only the four anchors for unlocks, but keep the full library for discovery.
        $start.Environment['COMPARISON_FIXTURES'] = $fixture.Files.Name -join ','
    }
    $inspectionFixtures | Copy-Item -Destination $library
    if ($Scenario -eq 'cross-profile') { Initialize-ComparisonProfiles $manualSettings }
    $manual = Get-Content -Raw -LiteralPath (Join-Path $settingsDir 'settings.save') | ConvertFrom-Json -AsHashtable
    $manual.language = if ($PSBoundParameters.ContainsKey('Language')) { $Language } else { 'zhs' }
    $manual.target_display = -1
    $manual.window_position = @{ X = -1; Y = -1 }
    $manual.window_size = @{ X = 1280; Y = 720 }
    $manual.limit_fps_in_background = $true
    $manual | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $manualSettings 'settings.save')
    foreach ($key in 'APPDATA','LOCALAPPDATA','COMPAT_ROOT') { $start.Environment[$key] = $manualRoot }
    $start.Environment['COMPARISON_INSPECT'] = '1'
    $log = Join-Path $manualRoot 'inspection.log'
    # Only this disposable host reads the startup override. The normal game and render probe are unaffected.
    Set-Content -LiteralPath (Join-Path $hostDir 'override.cfg') -Value "[display]`nwindow/size/mode=1"
    # D3D12 can lose the device on restore. Use Vulkan only for the manual window.
    $start.Arguments = "--rendering-driver vulkan --resolution 1280x720 --audio-driver Dummy --force-steam=off --log-file `"$log`""
    # Serialize handoffs across worktrees. Keep the last working window until its replacement is ready.
    $handoff = [Threading.Mutex]::new($false, 'Local\SeedlineManualInspection')
    try {
        try { $null = $handoff.WaitOne() } catch [Threading.AbandonedMutexException] {}
        $requestedAt = (Get-Item -LiteralPath $runDir).CreationTimeUtc
        $newer = $null
        $previous = @(foreach ($old in Get-Process -Name SlayTheSpire2 -ErrorAction SilentlyContinue) {
            if ($old.Path -notmatch '[\\/][.]cache[\\/]comparison-ui-checks[\\/][a-f0-9]{32}[\\/]host[\\/]SlayTheSpire2[.]exe$') { continue }
            $dir = Get-Item -LiteralPath (Split-Path -Parent (Split-Path -Parent $old.Path))
            $record = Join-Path $dir.FullName 'game.pid'
            if (!(Test-Path -LiteralPath $record) -or (Get-Content -Raw -LiteralPath $record).Trim() -ne [string]$old.Id) { continue }
            if ($dir.CreationTimeUtc -gt $requestedAt -and
                (Test-Path -LiteralPath (Join-Path $dir.FullName 'inspection/inspection.ready'))) {
                $newer = $old
            }
            $old
        })
        if ($newer) {
            Write-Output "A newer manual inspection window is already ready (PID $($newer.Id)); leaving it open."
            return
        }
        $p = [ComparisonDesktop]::StartMinimized($start)
        try {
            Set-Content -LiteralPath (Join-Path $runDir 'game.pid') -Value $p.Id
            $deadline = [DateTime]::UtcNow.AddMinutes(1)
            $ready = Join-Path $manualRoot 'inspection.ready'
            while (!(Test-Path -LiteralPath $ready)) {
                if ($p.WaitForExit(250)) { throw "Manual inspection window exited before it was ready. See $log" }
                if ([DateTime]::UtcNow -gt $deadline) { throw "Manual inspection window timed out. See $log" }
            }
            foreach ($old in $previous) {
                if (!$old.HasExited) {
                    $old.Kill()
                    $old.WaitForExit()
                    Write-Output "Closed previous manual inspection window (PID $($old.Id))."
                }
            }
            Write-Output "Manual inspection window ready (PID $($p.Id), $($manual.language)). $(Get-Content -Raw -LiteralPath $ready)"
        } catch {
            if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() }
            throw
        } finally {
            $p.Dispose()
        }
    } finally {
        $handoff.ReleaseMutex()
        $handoff.Dispose()
    }
}
